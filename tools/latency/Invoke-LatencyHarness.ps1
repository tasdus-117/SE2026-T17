<#
.SYNOPSIS
    Runs the Small Arena UDP impairment latency matrix and writes JSON/Markdown reports under TestResults/Latency/.
.DESCRIPTION
    Supports two modes (Windows PowerShell 5.1 and PowerShell 7 compatible):
      - ProxyProbe (default): Runs live localhost UDP probe & partition-recovery measurements through
        UdpImpairmentProxy across the docs/testing/test-plan.md RTT/jitter/loss matrix (impairs all UDP datagrams).
      - Standalone: Launches standalone server + client processes routed through UdpImpairmentProxy
        (or using Mirror --arena-sim-* flags with -ImpairmentLayer Mirror) and FAILS CLOSED unless real
        client connection/admission log evidence AND (for UdpProxy) bidirectional UDP traffic are observed.
        Production SmallArena.exe strips legacy --arena-server/--arena-client roles at the account gate,
        so Standalone mode requires either an instrumented fixture build or an authenticated dedicated-server
        directory flow (-DirectoryUrl / -DirectoryToken).
#>
[CmdletBinding()]
param(
    [ValidateSet('ProxyProbe', 'Standalone')][string]$Mode = 'ProxyProbe',
    [ValidateSet('UdpProxy', 'Mirror')][string]$ImpairmentLayer = 'UdpProxy',
    [string]$Player = '',
    [ValidateRange(5, 200)][int]$ProbeCount = 20,
    [int]$Seed = 1337,
    [string]$OutputRoot = 'TestResults/Latency',
    [ValidateRange(30, 1800)][int]$TimeoutSeconds = 180,
    [ValidateRange(1, 120)][int]$JoinTimeoutSeconds = 20,
    [ValidateRange(1, 4)][int]$MaxProfiles = 4,
    [string]$DirectoryUrl = '',
    [string]$DirectoryToken = ''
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

$matrix = @(Get-LatencyDefaultMatrix | Select-Object -First $MaxProfiles)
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
        $proxyPort = 0
        $connectPort = $serverPort
        $job = New-Object SmallArena.Tools.FourPlayerProcessJob($TimeoutSeconds)
        $profileDir = Join-Path $outDir $profile.Name
        New-Item -ItemType Directory -Path $profileDir -Force | Out-Null

        $serverLogPath = Join-Path $profileDir 'server.log'
        $clientLogPath = Join-Path $profileDir 'client.log'
        $serverProc = $null
        $clientProc = $null
        $reconnectOutcome = 'NotExecuted'
        $portReleased = $false
        $proxyStats = $null
        $eval = $null

        try {
            if (-not [string]::IsNullOrWhiteSpace($DirectoryUrl)) {
                $serverArgs = "-batchmode -nographics -silent-crashes --dedicated-server --port $serverPort --directory-url `"$DirectoryUrl`""
                if (-not [string]::IsNullOrWhiteSpace($DirectoryToken)) {
                    $serverArgs += " --directory-token `"$DirectoryToken`""
                }
                $serverArgs += " -logFile `"$serverLogPath`""
            } else {
                $serverArgs = "-batchmode -nographics -silent-crashes --arena-server --arena-port $serverPort -logFile `"$serverLogPath`""
            }

            if ($ImpairmentLayer -eq 'UdpProxy') {
                $proxy = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(
                    0, '127.0.0.1', $serverPort,
                    [double]$profile.OneWayDelayMs, [double]$profile.JitterMs,
                    [double]$profile.LossPercent, [double]$profile.ReorderPercent, $Seed)
                $proxyPort = $proxy.ListenPort
                $connectPort = $proxyPort
                if (-not [string]::IsNullOrWhiteSpace($DirectoryUrl)) {
                    $clientArgs = "-batchmode -nographics -silent-crashes --directory-url `"$DirectoryUrl`" -logFile `"$clientLogPath`""
                } else {
                    $clientArgs = "-batchmode -nographics -silent-crashes --arena-client --arena-address 127.0.0.1 --arena-port $connectPort -logFile `"$clientLogPath`""
                }
            } else {
                $simArgs = "--arena-sim-latency-ms $($profile.OneWayDelayMs) --arena-sim-jitter-ms $($profile.JitterMs) --arena-sim-loss-pct $($profile.LossPercent) --arena-sim-scramble-pct $($profile.ReorderPercent)"
                $serverArgs += ' ' + $simArgs
                if (-not [string]::IsNullOrWhiteSpace($DirectoryUrl)) {
                    $clientArgs = "-batchmode -nographics -silent-crashes --directory-url `"$DirectoryUrl`" $simArgs -logFile `"$clientLogPath`""
                } else {
                    $clientArgs = "-batchmode -nographics -silent-crashes --arena-client --arena-address 127.0.0.1 --arena-port $serverPort $simArgs -logFile `"$clientLogPath`""
                }
            }

            $workDir = Split-Path -Parent $playerPath
            $serverProc = $job.Start($playerPath, $serverArgs, $workDir, (Join-Path $profileDir 'server.out.log'), (Join-Path $profileDir 'server.err.log'))

            $bootWait = [Diagnostics.Stopwatch]::StartNew()
            while ($bootWait.Elapsed.TotalMilliseconds -lt 500 -and -not $serverProc.HasExited) {
                Start-Sleep -Milliseconds 100
            }

            $joinWatch = [Diagnostics.Stopwatch]::StartNew()
            $clientProc = $job.Start($playerPath, $clientArgs, $workDir, (Join-Path $profileDir 'client.out.log'), (Join-Path $profileDir 'client.err.log'))

            while ($joinWatch.Elapsed.TotalSeconds -lt $JoinTimeoutSeconds) {
                $serverAlive = -not $serverProc.HasExited
                $clientAlive = -not $clientProc.HasExited
                $serverLog = Read-LatencyLogText -Path $serverLogPath
                $clientLog = Read-LatencyLogText -Path $clientLogPath
                if ($null -ne $proxy) { $proxyStats = $proxy.GetStats() }

                $probeEval = Test-StandaloneSessionEvidence `
                    -ImpairmentLayer $ImpairmentLayer `
                    -ServerAlive $serverAlive `
                    -ClientAlive $clientAlive `
                    -ServerLogText $serverLog `
                    -ClientLogText $clientLog `
                    -ProxyStats $proxyStats `
                    -ObservedJoinTimeMs $joinWatch.Elapsed.TotalMilliseconds

                if ($probeEval.Passed) {
                    $eval = $probeEval
                    break
                }
                if (-not $serverAlive -or -not $clientAlive) {
                    $eval = Test-StandaloneSessionEvidence `
                        -ImpairmentLayer $ImpairmentLayer `
                        -ServerAlive $serverAlive `
                        -ClientAlive $clientAlive `
                        -ServerLogText $serverLog `
                        -ClientLogText $clientLog `
                        -ProxyStats $proxyStats `
                        -ObservedJoinTimeMs $null
                    break
                }
                Start-Sleep -Milliseconds 200
            }

            if ($null -eq $eval) {
                $serverAlive = -not $serverProc.HasExited
                $clientAlive = -not $clientProc.HasExited
                $serverLog = Read-LatencyLogText -Path $serverLogPath
                $clientLog = Read-LatencyLogText -Path $clientLogPath
                if ($null -ne $proxy) { $proxyStats = $proxy.GetStats() }
                $eval = Test-StandaloneSessionEvidence `
                    -ImpairmentLayer $ImpairmentLayer `
                    -ServerAlive $serverAlive `
                    -ClientAlive $clientAlive `
                    -ServerLogText $serverLog `
                    -ClientLogText $clientLog `
                    -ProxyStats $proxyStats `
                    -ObservedJoinTimeMs $null
            }
        } finally {
            if ($null -ne $proxy) { $proxy.Dispose() }
            $job.Dispose()
            if ($null -ne $serverProc) { $serverProc.Dispose() }
            if ($null -ne $clientProc) { $clientProc.Dispose() }
        }

        Assert-UdpPortReleased -Port $serverPort
        if ($proxyPort -gt 0) { Assert-UdpPortReleased -Port $proxyPort }
        $portReleased = $true

        $profilePassed = $eval.Passed -and $portReleased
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
            JoinTimeMs = $eval.JoinTimeMs
            ObservedRttMinMs = $null
            ObservedRttAvgMs = $(if ($null -ne $proxyStats -and $proxyStats.ObservedDelaySamples -gt 0) { [Math]::Round($proxyStats.ObservedDelayAvgMs * 2.0, 2) } else { $null })
            ObservedRttP95Ms = $null
            ObservedRttMaxMs = $(if ($null -ne $proxyStats -and $proxyStats.ObservedDelaySamples -gt 0) { [Math]::Round($proxyStats.ObservedDelayMaxMs * 2.0, 2) } else { $null })
            ProxyClientToServerReceived = $(if ($null -ne $proxyStats) { $proxyStats.ClientToServerReceived } else { 0 })
            ProxyClientToServerDropped = $(if ($null -ne $proxyStats) { $proxyStats.ClientToServerDropped } else { 0 })
            ProxyServerToClientReceived = $(if ($null -ne $proxyStats) { $proxyStats.ServerToClientReceived } else { 0 })
            ProxyServerToClientDropped = $(if ($null -ne $proxyStats) { $proxyStats.ServerToClientDropped } else { 0 })
            PartitionBlackoutVerified = $false
            ReconnectOutcome = $reconnectOutcome
            ClockSpreadSeconds = $null
            PositionDeltaMetres = $null
            CleanupPortReleased = $portReleased
            FailureReason = $eval.Reason
            Result = $(if ($profilePassed) { 'Passed' } else { 'Failed' })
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
