$ErrorActionPreference = 'Stop'

function Initialize-LatencyProxyType {
    if (-not ('SmallArena.Tools.Latency.UdpImpairmentProxy' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'UdpImpairmentProxy.cs')
    }
}

function Test-LatencyFiniteRange {
    param(
        [double]$Value,
        [double]$Min,
        [double]$Max,
        [string]$Name
    )
    if ([double]::IsNaN($Value) -or [double]::IsInfinity($Value) -or $Value -lt $Min -or $Value -gt $Max) {
        throw "Invalid $Name value '$Value': must be finite and within [$Min, $Max]."
    }
}

function ConvertTo-LatencyProfile {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [double]$SymmetricRttMs = -1,
        [double]$OneWayDelayMs = -1,
        [double]$JitterMs = 0,
        [double]$LossPercent = 0,
        [double]$ReorderPercent = 0
    )
    if ([string]::IsNullOrWhiteSpace($Name)) { throw 'Profile Name is required.' }
    if ($SymmetricRttMs -ge 0 -and $OneWayDelayMs -ge 0) {
        throw 'Specify either SymmetricRttMs or OneWayDelayMs, not both.'
    }
    if ($SymmetricRttMs -lt 0 -and $OneWayDelayMs -lt 0) {
        $OneWayDelayMs = 0
        $SymmetricRttMs = 0
    } elseif ($SymmetricRttMs -ge 0) {
        Test-LatencyFiniteRange -Value $SymmetricRttMs -Min 0 -Max 4000 -Name 'SymmetricRttMs'
        $OneWayDelayMs = $SymmetricRttMs / 2.0
    } else {
        Test-LatencyFiniteRange -Value $OneWayDelayMs -Min 0 -Max 2000 -Name 'OneWayDelayMs'
        $SymmetricRttMs = $OneWayDelayMs * 2.0
    }

    Test-LatencyFiniteRange -Value $JitterMs -Min 0 -Max 500 -Name 'JitterMs'
    Test-LatencyFiniteRange -Value $LossPercent -Min 0 -Max 50 -Name 'LossPercent'
    Test-LatencyFiniteRange -Value $ReorderPercent -Min 0 -Max 50 -Name 'ReorderPercent'

    return [pscustomobject]@{
        Name = $Name.Trim()
        OneWayDelayMs = [Math]::Round($OneWayDelayMs, 3)
        SymmetricRttMs = [Math]::Round($SymmetricRttMs, 3)
        JitterMs = [Math]::Round($JitterMs, 3)
        LossPercent = [Math]::Round($LossPercent, 3)
        ReorderPercent = [Math]::Round($ReorderPercent, 3)
    }
}

function Get-LatencyDefaultMatrix {
    return @(
        (ConvertTo-LatencyProfile -Name 'Baseline_0ms' -SymmetricRttMs 0 -JitterMs 0 -LossPercent 0 -ReorderPercent 0),
        (ConvertTo-LatencyProfile -Name 'Low_50ms' -SymmetricRttMs 50 -JitterMs 0 -LossPercent 0 -ReorderPercent 0),
        (ConvertTo-LatencyProfile -Name 'Medium_100ms_J20_L1' -SymmetricRttMs 100 -JitterMs 20 -LossPercent 1 -ReorderPercent 1),
        (ConvertTo-LatencyProfile -Name 'High_200ms_J20_L5' -SymmetricRttMs 200 -JitterMs 20 -LossPercent 5 -ReorderPercent 2)
    )
}

function Assert-UdpPortReleased {
    param([Parameter(Mandatory = $true)][int]$Port)
    $udp = New-Object System.Net.Sockets.UdpClient([System.Net.Sockets.AddressFamily]::InterNetwork)
    try {
        $udp.Client.ExclusiveAddressUse = $true
        $udp.Client.Bind((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, $Port)))
    } finally {
        $udp.Dispose()
    }
}

function Read-LatencyLogText {
    param([Parameter(Mandatory = $true)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return '' }
    try {
        $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $reader = New-Object IO.StreamReader($stream)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } catch [IO.IOException] {
        return ''
    }
}

function Test-StandaloneSessionEvidence {
    param(
        [Parameter(Mandatory = $true)][ValidateSet('UdpProxy', 'Mirror')][string]$ImpairmentLayer,
        [Parameter(Mandatory = $true)][bool]$ServerAlive,
        [Parameter(Mandatory = $true)][bool]$ClientAlive,
        [string]$ServerLogText = '',
        [string]$ClientLogText = '',
        [object]$ProxyStats = $null,
        [object]$ObservedJoinTimeMs = $null
    )

    if (-not $ServerAlive -or -not $ClientAlive) {
        return [pscustomobject]@{
            Passed = $false
            JoinTimeMs = $null
            Reason = "Process exited before establishing a network session (serverAlive=$ServerAlive, clientAlive=$ClientAlive)."
        }
    }

    $errorPattern = '(?im)\b[\w.]*Exception\s*:|Unhandled exception|Fatal error|Crash!!!'
    if ($ServerLogText -match $errorPattern) {
        return [pscustomobject]@{
            Passed = $false
            JoinTimeMs = $null
            Reason = "Server log reported a runtime error: $($Matches[0])."
        }
    }
    if ($ClientLogText -match $errorPattern) {
        return [pscustomobject]@{
            Passed = $false
            JoinTimeMs = $null
            Reason = "Client log reported a runtime error: $($Matches[0])."
        }
    }

    $admissionPattern = '(?m)\[TV1\] (?:Client connected|Room admission):|\[FOUR_PLAYER\] (?:connected|admitted)'
    $hasAdmission = ($ServerLogText -match $admissionPattern)
    if (-not $hasAdmission) {
        return [pscustomobject]@{
            Passed = $false
            JoinTimeMs = $null
            Reason = 'No client connection or room admission observed in server log (production SmallArena.exe strips legacy --arena-server/--arena-client roles and requires an authenticated/dedicated or instrumented harness flow).'
        }
    }

    if ($ImpairmentLayer -eq 'UdpProxy') {
        $c2s = if ($null -ne $ProxyStats) { [long]$ProxyStats.ClientToServerReceived } else { 0L }
        $s2c = if ($null -ne $ProxyStats) { [long]$ProxyStats.ServerToClientReceived } else { 0L }
        if ($null -eq $ProxyStats -or $c2s -le 0 -or $s2c -le 0) {
            return [pscustomobject]@{
                Passed = $false
                JoinTimeMs = $null
                Reason = "No bidirectional UDP traffic observed through UdpImpairmentProxy (C2S=$c2s, S2C=$s2c)."
            }
        }
    }

    if ($null -eq $ObservedJoinTimeMs) {
        return [pscustomobject]@{
            Passed = $false
            JoinTimeMs = $null
            Reason = 'No measured join timestamp was recorded upon connection/admission.'
        }
    }

    $joinValue = [double]$ObservedJoinTimeMs
    if ([double]::IsNaN($joinValue) -or [double]::IsInfinity($joinValue) -or $joinValue -lt 0.0) {
        return [pscustomobject]@{
            Passed = $false
            JoinTimeMs = $null
            Reason = "Invalid observed join time: $ObservedJoinTimeMs."
        }
    }

    return [pscustomobject]@{
        Passed = $true
        JoinTimeMs = [Math]::Round($joinValue, 2)
        Reason = ''
    }
}

function Get-Percentile {
    param(
        [double[]]$Values,
        [double]$Percentile
    )
    if ($null -eq $Values -or $Values.Count -eq 0) { return 0.0 }
    $sorted = @($Values | Sort-Object)
    $index = [Math]::Ceiling(($Percentile / 100.0) * $sorted.Count) - 1
    if ($index -lt 0) { $index = 0 }
    if ($index -ge $sorted.Count) { $index = $sorted.Count - 1 }
    return [double]$sorted[$index]
}

function Invoke-UdpProxyProbe {
    param(
        [Parameter(Mandatory = $true)][object]$Profile,
        [int]$ProbeCount = 20,
        [int]$Seed = 1337,
        [int]$ReceiveTimeoutMs = 1500
    )
    Initialize-LatencyProxyType

    $echoServer = New-Object SmallArena.Tools.Latency.UdpEchoServer(0)
    $echoPort = $echoServer.Port
    $proxy = $null
    $client = $null
    $proxyPort = 0

    $rtts = New-Object System.Collections.Generic.List[double]
    $sent = 0
    $received = 0
    $corrupted = 0
    $partitionDropped = $false
    $reconnectRecovered = $false
    $portReleased = $false
    $joinTimeMs = 0.0

    try {
        $proxy = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(
            0, '127.0.0.1', $echoPort,
            [double]$Profile.OneWayDelayMs, [double]$Profile.JitterMs,
            [double]$Profile.LossPercent, [double]$Profile.ReorderPercent, $Seed)
        $proxyPort = $proxy.ListenPort

        $client = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
        $client.Client.ReceiveTimeout = $ReceiveTimeoutMs
        $proxyEndpoint = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, $proxyPort)

        # Measure initial handshake/join probe RTT
        $joinWatch = [Diagnostics.Stopwatch]::StartNew()
        $hello = [Text.Encoding]::UTF8.GetBytes('HELLO-0')
        $joined = $false
        for ($attempt = 0; $attempt -lt 5 -and -not $joined; $attempt++) {
            [void]$client.Send($hello, $hello.Length, $proxyEndpoint)
            try {
                $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
                $reply = $client.Receive([ref]$from)
                if ([Text.Encoding]::UTF8.GetString($reply) -eq 'HELLO-0') { $joined = $true }
            } catch [System.Net.Sockets.SocketException] { }
        }
        $joinWatch.Stop()
        $joinTimeMs = if ($joined) { [Math]::Round($joinWatch.Elapsed.TotalMilliseconds, 2) } else { -1.0 }

        for ($i = 0; $i -lt $ProbeCount; $i++) {
            $tag = 'PROBE-' + $i
            $bytes = [Text.Encoding]::UTF8.GetBytes($tag)
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $sent++
            [void]$client.Send($bytes, $bytes.Length, $proxyEndpoint)
            try {
                $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
                $reply = $client.Receive([ref]$from)
                $sw.Stop()
                $text = [Text.Encoding]::UTF8.GetString($reply)
                if ($text -eq $tag) {
                    $received++
                    $rtts.Add($sw.Elapsed.TotalMilliseconds)
                } elseif ($text.StartsWith('PROBE-')) {
                    # Late reordered packet from an earlier probe: still valid UDP delivery, drain once for current tag.
                    $received++
                } else {
                    $corrupted++
                }
            } catch [System.Net.Sockets.SocketException] {
                $sw.Stop()
            }
        }

        # Drain any stale late packets before testing partition blackout & reconnect recovery
        $client.Client.ReceiveTimeout = 150
        while ($true) {
            try {
                $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
                [void]$client.Receive([ref]$from)
            } catch [System.Net.Sockets.SocketException] { break }
        }

        # Simulate brief network partition blackout, verify drop, lift partition, verify reconnect recovery
        $proxy.SetPartitioned($true)
        $client.Client.ReceiveTimeout = [Math]::Max(300, [int]($Profile.SymmetricRttMs + $Profile.JitterMs * 2 + 150))
        $partBytes = [Text.Encoding]::UTF8.GetBytes('PARTITION-CHECK')
        [void]$client.Send($partBytes, $partBytes.Length, $proxyEndpoint)
        try {
            $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
            [void]$client.Receive([ref]$from)
            $partitionDropped = $false
        } catch [System.Net.Sockets.SocketException] {
            $partitionDropped = $true
        }

        $proxy.SetPartitioned($false)
        $client.Client.ReceiveTimeout = $ReceiveTimeoutMs
        $resumeBytes = [Text.Encoding]::UTF8.GetBytes('RECONNECT-OK')
        for ($attempt = 0; $attempt -lt 5 -and -not $reconnectRecovered; $attempt++) {
            [void]$client.Send($resumeBytes, $resumeBytes.Length, $proxyEndpoint)
            try {
                $from = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
                $reply = $client.Receive([ref]$from)
                if ([Text.Encoding]::UTF8.GetString($reply) -eq 'RECONNECT-OK') { $reconnectRecovered = $true }
            } catch [System.Net.Sockets.SocketException] { }
        }

        $stats = $proxy.GetStats()
    } finally {
        if ($null -ne $client) { $client.Dispose() }
        if ($null -ne $proxy) { $proxy.Dispose() }
        if ($null -ne $echoServer) { $echoServer.Dispose() }
    }

    if ($proxyPort -gt 0) {
        Assert-UdpPortReleased -Port $proxyPort
        $portReleased = $true
    }

    $rttArray = $rtts.ToArray()
    $avgRtt = if ($rttArray.Count -gt 0) { [Math]::Round(($rttArray | Measure-Object -Average).Average, 2) } else { 0.0 }
    $minRtt = if ($rttArray.Count -gt 0) { [Math]::Round(($rttArray | Measure-Object -Minimum).Minimum, 2) } else { 0.0 }
    $maxRtt = if ($rttArray.Count -gt 0) { [Math]::Round(($rttArray | Measure-Object -Maximum).Maximum, 2) } else { 0.0 }
    $p95Rtt = [Math]::Round((Get-Percentile -Values $rttArray -Percentile 95), 2)
    $passed = $joined -and ($corrupted -eq 0) -and $partitionDropped -and $reconnectRecovered -and $portReleased -and ($received -gt 0)

    return [ordered]@{
        Profile = $Profile.Name
        Mode = 'ProxyProbe'
        ImpairmentScope = 'UDP proxy bidirectional one-way (all datagrams: reliable + unreliable)'
        ConfiguredOneWayMs = $Profile.OneWayDelayMs
        ConfiguredSymmetricRttMs = $Profile.SymmetricRttMs
        ConfiguredJitterMs = $Profile.JitterMs
        ConfiguredLossPercent = $Profile.LossPercent
        ConfiguredReorderPercent = $Profile.ReorderPercent
        ProbesSent = $sent
        ProbesReceived = $received
        CorruptedPackets = $corrupted
        JoinTimeMs = $joinTimeMs
        ObservedRttMinMs = $minRtt
        ObservedRttAvgMs = $avgRtt
        ObservedRttP95Ms = $p95Rtt
        ObservedRttMaxMs = $maxRtt
        ProxyClientToServerReceived = $stats.ClientToServerReceived
        ProxyClientToServerDropped = $stats.ClientToServerDropped
        ProxyServerToClientReceived = $stats.ServerToClientReceived
        ProxyServerToClientDropped = $stats.ServerToClientDropped
        PartitionBlackoutVerified = $partitionDropped
        ReconnectOutcome = $(if ($reconnectRecovered) { 'Recovered' } else { 'Failed' })
        ClockSpreadSeconds = $null
        PositionDeltaMetres = $null
        CleanupPortReleased = $portReleased
        Result = $(if ($passed) { 'Passed' } else { 'Failed' })
    }
}

function Write-LatencyReport {
    param(
        [Parameter(Mandatory = $true)][string]$OutputDirectory,
        [Parameter(Mandatory = $true)][object]$Summary
    )
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $utf8 = New-Object Text.UTF8Encoding($false)

    $jsonPath = Join-Path $OutputDirectory 'results.json'
    $json = ($Summary | ConvertTo-Json -Depth 10).Replace("`r`n", "`n") + "`n"
    [IO.File]::WriteAllText($jsonPath, $json, $utf8)

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# Small Arena Latency Harness Report')
    $lines.Add('')
    $lines.Add("- **Run ID:** $($Summary.RunId)")
    $lines.Add("- **Timestamp (UTC):** $($Summary.TimestampUtc)")
    $lines.Add("- **Mode:** $($Summary.Mode)")
    $lines.Add("- **Semantics:** One-way per direction (`Symmetric RTT = 2 x One-Way`)")
    $lines.Add("- **Overall Result:** $($Summary.Result)")
    $lines.Add('')
    $lines.Add('| Profile | One-Way (ms) | Symmetric RTT (ms) | Jitter (ms) | Loss (%) | Join (ms) | Observed RTT Avg / P95 (ms) | Reconnect | Cleanup | Result |')
    $lines.Add('| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- | --- |')
    foreach ($row in $Summary.Profiles) {
        $rttCell = if ($null -ne $row.ObservedRttAvgMs) { "$($row.ObservedRttAvgMs) / $($row.ObservedRttP95Ms)" } else { 'N/A' }
        $joinCell = if ($null -ne $row.JoinTimeMs) { "$($row.JoinTimeMs)" } else { 'N/A' }
        $cleanupCell = if ($row.CleanupPortReleased) { 'PortReleased' } else { 'Failed' }
        $lines.Add("| $($row.Profile) | $($row.ConfiguredOneWayMs) | $($row.ConfiguredSymmetricRttMs) | $($row.ConfiguredJitterMs) | $($row.ConfiguredLossPercent) | $joinCell | $rttCell | $($row.ReconnectOutcome) | $cleanupCell | $($row.Result) |")
    }
    $failures = @($Summary.Profiles | Where-Object { $_.PSObject.Properties['FailureReason'] -and -not [string]::IsNullOrWhiteSpace($_.FailureReason) })
    if ($failures.Count -gt 0) {
        $lines.Add('')
        $lines.Add('## Diagnostics')
        foreach ($row in $failures) {
            $lines.Add("- **$($row.Profile):** $($row.FailureReason)")
        }
    }
    $lines.Add('')

    $mdPath = Join-Path $OutputDirectory 'report.md'
    [IO.File]::WriteAllText($mdPath, (($lines -join "`n") + "`n"), $utf8)
    return [pscustomobject]@{ JsonPath = $jsonPath; MarkdownPath = $mdPath }
}
