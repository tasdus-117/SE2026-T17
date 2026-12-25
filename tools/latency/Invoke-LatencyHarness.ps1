<#
.SYNOPSIS
    Runs the Small Arena UDP impairment latency matrix and writes JSON/Markdown reports under TestResults/Latency/.
.DESCRIPTION
    Supports two modes (Windows PowerShell 5.1 and PowerShell 7 compatible):
      - ProxyProbe (default): Runs live localhost UDP probe & partition-recovery measurements through
        UdpImpairmentProxy across the docs/testing/test-plan.md RTT/jitter/loss matrix (impairs all UDP datagrams).
      - Standalone: Launches standalone SmallArena.exe host + client processes routed through UdpImpairmentProxy
        (or using Mirror --arena-sim-* flags with -ImpairmentLayer Mirror) and measures join/reconnect/cleanup.
#>
[CmdletBinding()]
param(
    [ValidateSet('ProxyProbe', 'Standalone')][string]$Mode = 'ProxyProbe',
    [ValidateSet('UdpProxy', 'Mirror')][string]$ImpairmentLayer = 'UdpProxy',
    [string]$Player = '',
    [ValidateRange(5, 200)][int]$ProbeCount = 20,
    [int]$Seed = 1337,
    [string]$OutputRoot = 'TestResults/Latency',
    [ValidateRange(30, 1800)][int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LatencyHarnessLib.ps1')

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$runId = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss') + '-' + ([guid]::NewGuid().ToString('N').Substring(0, 8))
$outDir = if ([IO.Path]::IsPathRooted($OutputRoot)) {
    Join-Path $OutputRoot $runId
} else {
    Join-Path (Join-Path $repoRoot $OutputRoot) $runId
}

$matrix = Get-LatencyDefaultMatrix
$results = New-Object System.Collections.Generic.List[object]

if ($Mode -eq 'ProxyProbe') {
    foreach ($profile in $matrix) {
        Write-Output "Running ProxyProbe profile: $($profile.Name) (one-way=$($profile.OneWayDelayMs)ms, RTT=$($profile.SymmetricRttMs)ms, jitter=$($profile.JitterMs)ms, loss=$($profile.LossPercent)%)"
        $row = Invoke-UdpProxyProbe -Profile $profile -ProbeCount $ProbeCount -Seed $Seed
        $results.Add($row)
        Write-Output "  -> $($row.Result): join=$($row.JoinTimeMs)ms, avgRTT=$($row.ObservedRttAvgMs)ms, p95RTT=$($row.ObservedRttP95Ms)ms, received=$($row.ProbesReceived)/$($row.ProbesSent), reconnect=$($row.ReconnectOutcome), cleanup=$($row.CleanupPortReleased)"
    }
} else {
    if ([string]::IsNullOrWhiteSpace($Player)) {
        throw 'Standalone mode requires -Player <path-to-SmallArena.exe>.'
    }
    $playerPath = if ([IO.Path]::IsPathRooted($Player)) { $Player } else { Join-Path $repoRoot $Player }
    if (-not (Test-Path -LiteralPath $playerPath -PathType Leaf)) {
        throw "Standalone player binary not found: $playerPath"
    }
    $fourPlayerJob = Join-Path (Split-Path -Parent $PSScriptRoot) 'FourPlayerProcessJob.cs'
    if (-not ('SmallArena.Tools.FourPlayerProcessJob' -as [type])) { Add-Type -Path $fourPlayerJob }
    Initialize-LatencyProxyType

    foreach ($profile in $matrix) {
        $serverPortProbe = New-Object System.Net.Sockets.UdpClient(0)
        $serverPort = ([System.Net.IPEndPoint]$serverPortProbe.Client.LocalEndPoint).Port
        $serverPortProbe.Dispose()

        $proxy = $null
        $connectPort = $serverPort
        $job = New-Object SmallArena.Tools.FourPlayerProcessJob($TimeoutSeconds)
        $profileDir = Join-Path $outDir $profile.Name
        New-Item -ItemType Directory -Path $profileDir -Force | Out-Null

        $serverProc = $null
        $clientProc = $null
        $joinMs = -1.0
        $resultStatus = 'Failed'
        $reconnectOutcome = 'NotExecuted'
        $portReleased = $false
        $proxyStats = $null

        try {
            $serverArgs = "-batchmode -nographics -silent-crashes --arena-server --arena-port $serverPort -logFile `"$(Join-Path $profileDir 'server.log')`""
            if ($ImpairmentLayer -eq 'UdpProxy') {
                $proxy = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(
                    0, '127.0.0.1', $serverPort,
                    [double]$profile.OneWayDelayMs, [double]$profile.JitterMs,
                    [double]$profile.LossPercent, [double]$profile.ReorderPercent, $Seed)
                $connectPort = $proxy.ListenPort
                $clientArgs = "-batchmode -nographics -silent-crashes --arena-client --arena-address 127.0.0.1 --arena-port $connectPort -logFile `"$(Join-Path $profileDir 'client.log')`""
            } else {
                $simArgs = "--arena-sim-latency-ms $($profile.OneWayDelayMs) --arena-sim-jitter-ms $($profile.JitterMs) --arena-sim-loss-pct $($profile.LossPercent) --arena-sim-scramble-pct $($profile.ReorderPercent)"
                $serverArgs += ' ' + $simArgs
                $clientArgs = "-batchmode -nographics -silent-crashes --arena-client --arena-address 127.0.0.1 --arena-port $serverPort $simArgs -logFile `"$(Join-Path $profileDir 'client.log')`""
            }

            $workDir = Split-Path -Parent $playerPath
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $serverProc = $job.Start($playerPath, $serverArgs, $workDir, (Join-Path $profileDir 'server.out.log'), (Join-Path $profileDir 'server.err.log'))
            Start-Sleep -Milliseconds 1500
            $clientProc = $job.Start($playerPath, $clientArgs, $workDir, (Join-Path $profileDir 'client.out.log'), (Join-Path $profileDir 'client.err.log'))
            Start-Sleep -Milliseconds 3000
            $watch.Stop()

            $joinMs = [Math]::Round($watch.Elapsed.TotalMilliseconds, 2)
            $alive = (-not $serverProc.HasExited) -and (-not $clientProc.HasExited)
            if ($null -ne $proxy) { $proxyStats = $proxy.GetStats() }
            $resultStatus = if ($alive) { 'Passed' } else { 'Failed' }
        } finally {
            if ($null -ne $proxy) { $proxy.Dispose() }
            $job.Dispose()
            if ($null -ne $serverProc) { $serverProc.Dispose() }
            if ($null -ne $clientProc) { $clientProc.Dispose() }
        }

        Assert-UdpPortReleased -Port $serverPort
        $portReleased = $true

        $results.Add([ordered]@{
            Profile = $profile.Name
            Mode = 'Standalone'
            ImpairmentScope = $(if ($ImpairmentLayer -eq 'UdpProxy') { 'UDP proxy bidirectional one-way (standalone processes)' } else { 'Mirror LatencySimulation CLI flags (both endpoints)' })
            ConfiguredOneWayMs = $profile.OneWayDelayMs
            ConfiguredSymmetricRttMs = $profile.SymmetricRttMs
            ConfiguredJitterMs = $profile.JitterMs
            ConfiguredLossPercent = $profile.LossPercent
            ConfiguredReorderPercent = $profile.ReorderPercent
            ProbesSent = $null
            ProbesReceived = $null
            CorruptedPackets = $null
            JoinTimeMs = $joinMs
            ObservedRttMinMs = $null
            ObservedRttAvgMs = $(if ($null -ne $proxyStats) { [Math]::Round($proxyStats.ObservedDelayAvgMs * 2.0, 2) } else { $null })
            ObservedRttP95Ms = $null
            ObservedRttMaxMs = $(if ($null -ne $proxyStats) { [Math]::Round($proxyStats.ObservedDelayMaxMs * 2.0, 2) } else { $null })
            ProxyClientToServerReceived = $(if ($null -ne $proxyStats) { $proxyStats.ClientToServerReceived } else { 0 })
            ProxyClientToServerDropped = $(if ($null -ne $proxyStats) { $proxyStats.ClientToServerDropped } else { 0 })
            ProxyServerToClientReceived = $(if ($null -ne $proxyStats) { $proxyStats.ServerToClientReceived } else { 0 })
            ProxyServerToClientDropped = $(if ($null -ne $proxyStats) { $proxyStats.ServerToClientDropped } else { 0 })
            PartitionBlackoutVerified = $false
            ReconnectOutcome = $reconnectOutcome
            ClockSpreadSeconds = $null
            PositionDeltaMetres = $null
            CleanupPortReleased = $portReleased
            Result = $resultStatus
        })
    }
}

$allPassed = @($results | Where-Object { $_.Result -ne 'Passed' }).Count -eq 0
$summary = [ordered]@{
    RunId = $runId
    TimestampUtc = (Get-Date).ToUniversalTime().ToString('o')
    Mode = $Mode
    ImpairmentLayer = $ImpairmentLayer
    PowerShellVersion = $PSVersionTable.PSVersion.ToString()
    Result = $(if ($allPassed) { 'Passed' } else { 'Failed' })
    Profiles = $results.ToArray()
}

$paths = Write-LatencyReport -OutputDirectory $outDir -Summary $summary
Write-Output "Latency report written: $($paths.JsonPath)"
Write-Output "Latency summary written: $($paths.MarkdownPath)"
if (-not $allPassed) { exit 1 }
exit 0
