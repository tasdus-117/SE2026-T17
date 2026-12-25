$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LatencyHarnessLib.ps1')

$passed = 0
function Check([string]$Name, [scriptblock]$Action, [bool]$ShouldFail = $false) {
    $caught = $false
    $detail = ''
    try { & $Action }
    catch { $caught = $true; $detail = $_.Exception.Message }
    if ($caught -ne $ShouldFail) {
        throw "FAIL: $Name (failure=$caught, expected=$ShouldFail): $detail"
    }
    $script:passed++
    Write-Output "PASS: $Name"
}

# 1. PowerShell syntax validation across all latency scripts
foreach ($scriptFile in @('LatencyHarnessLib.ps1', 'Invoke-LatencyHarness.ps1', 'Test-LatencyHarness.ps1')) {
    Check "PowerShell syntax: $scriptFile" {
        $tokens = $null
        $errors = $null
        [void][Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $scriptFile), [ref]$tokens, [ref]$errors)
        if (@($errors).Count -gt 0) { throw ($errors -join '; ') }
    }
}

# 2. Default matrix and profile conversion checks
Check 'default matrix matches test-plan RTT 0/50/100/200 ms' {
    $matrix = Get-LatencyDefaultMatrix
    if ($matrix.Count -ne 4) { throw "Expected 4 profiles, got $($matrix.Count)" }
    if (($matrix.SymmetricRttMs -join ',') -ne '0,50,100,200') { throw "Unexpected RTTs: $($matrix.SymmetricRttMs -join ',')" }
    if (($matrix.OneWayDelayMs -join ',') -ne '0,25,50,100') { throw "Unexpected one-way delays: $($matrix.OneWayDelayMs -join ',')" }
    if (($matrix.JitterMs -join ',') -ne '0,0,20,20') { throw "Unexpected jitter: $($matrix.JitterMs -join ',')" }
    if (($matrix.LossPercent -join ',') -ne '0,0,1,5') { throw "Unexpected loss: $($matrix.LossPercent -join ',')" }
}

Check 'ConvertTo-LatencyProfile computes symmetric RTT from one-way delay' {
    $p = ConvertTo-LatencyProfile -Name 'Custom' -OneWayDelayMs 75 -JitterMs 10 -LossPercent 2.5 -ReorderPercent 3
    if ($p.SymmetricRttMs -ne 150 -or $p.OneWayDelayMs -ne 75 -or $p.JitterMs -ne 10 -or $p.LossPercent -ne 2.5 -or $p.ReorderPercent -ne 3) {
        throw 'Unexpected profile values'
    }
}

Check 'ConvertTo-LatencyProfile rejects specifying both RTT and one-way' {
    [void](ConvertTo-LatencyProfile -Name 'Bad' -SymmetricRttMs 100 -OneWayDelayMs 50)
} $true

Check 'ConvertTo-LatencyProfile rejects out-of-range latency' {
    [void](ConvertTo-LatencyProfile -Name 'Bad' -OneWayDelayMs 2001)
} $true

Check 'ConvertTo-LatencyProfile rejects negative jitter' {
    [void](ConvertTo-LatencyProfile -Name 'Bad' -OneWayDelayMs 10 -JitterMs -1)
} $true

Check 'ConvertTo-LatencyProfile rejects NaN loss' {
    [void](ConvertTo-LatencyProfile -Name 'Bad' -OneWayDelayMs 10 -LossPercent ([double]::NaN))
} $true

Check 'ConvertTo-LatencyProfile rejects excessive loss > 50%' {
    [void](ConvertTo-LatencyProfile -Name 'Bad' -OneWayDelayMs 10 -LossPercent 55)
} $true

# 3. UdpImpairmentProxy constructor validation
Initialize-LatencyProxyType
Check 'proxy rejects invalid target port' {
    $p = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(0, '127.0.0.1', 0, 0, 0, 0, 0, 1)
    $p.Dispose()
} $true

Check 'proxy rejects negative delay' {
    $p = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(0, '127.0.0.1', 9999, -1, 0, 0, 0, 1)
    $p.Dispose()
} $true

# 4. Live localhost UDP proxy forwarding, delay measurement, loss injection, partition recovery, multi-client isolation, and port release
Check 'live UDP proxy baseline 0ms forwards intact payloads and releases port' {
    $profile = ConvertTo-LatencyProfile -Name 'Zero' -SymmetricRttMs 0
    $res = Invoke-UdpProxyProbe -Profile $profile -ProbeCount 10 -Seed 42
    if ($res.Result -ne 'Passed' -or $res.ProbesReceived -ne 10 -or $res.CorruptedPackets -ne 0 -or -not $res.CleanupPortReleased) {
        throw "Baseline probe failed: $($res | ConvertTo-Json -Compress)"
    }
}

Check 'live UDP proxy injects bidirectional 100ms symmetric RTT (50ms one-way)' {
    $profile = ConvertTo-LatencyProfile -Name 'RTT100' -SymmetricRttMs 100
    $res = Invoke-UdpProxyProbe -Profile $profile -ProbeCount 6 -Seed 42
    if ($res.Result -ne 'Passed' -or $res.ProbesReceived -ne 6 -or $res.ObservedRttAvgMs -lt 85.0) {
        throw "Expected avg RTT >= 85ms for 100ms symmetric profile, got $($res.ObservedRttAvgMs)ms (received=$($res.ProbesReceived))"
    }
    if (-not $res.PartitionBlackoutVerified -or $res.ReconnectOutcome -ne 'Recovered') {
        throw 'Partition blackout or reconnect recovery failed.'
    }
}

Check 'live UDP proxy enforces packet drop rate across both directions' {
    $echo = New-Object SmallArena.Tools.Latency.UdpEchoServer(0)
    $proxy = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(0, '127.0.0.1', $echo.Port, 0, 0, 50, 0, 2026)
    $client = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
    $client.Client.ReceiveTimeout = 100
    $ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, $proxy.ListenPort)
    try {
        for ($i = 0; $i -lt 40; $i++) {
            $b = [Text.Encoding]::UTF8.GetBytes("DROP-$i")
            [void]$client.Send($b, $b.Length, $ep)
            try { $f = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0); [void]$client.Receive([ref]$f) } catch { }
        }
        Start-Sleep -Milliseconds 100
        $stats = $proxy.GetStats()
        if ($stats.ClientToServerReceived -ne 40) { throw "Expected 40 C2S packets, got $($stats.ClientToServerReceived)" }
        if ($stats.ClientToServerDropped -lt 5 -or $stats.ClientToServerDropped -gt 35) {
            throw "Expected substantial drops at 50% loss, got $($stats.ClientToServerDropped)/40"
        }
    } finally {
        $client.Dispose()
        $listenPort = $proxy.ListenPort
        $proxy.Dispose()
        $echo.Dispose()
        Assert-UdpPortReleased -Port $listenPort
    }
}

Check 'live UDP proxy isolates two concurrent clients cleanly' {
    $echo = New-Object SmallArena.Tools.Latency.UdpEchoServer(0)
    $proxy = New-Object SmallArena.Tools.Latency.UdpImpairmentProxy(0, '127.0.0.1', $echo.Port, 10, 0, 0, 0, 7)
    $c1 = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
    $c2 = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
    $c1.Client.ReceiveTimeout = 1000
    $c2.Client.ReceiveTimeout = 1000
    $ep = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, $proxy.ListenPort)
    try {
        $b1 = [Text.Encoding]::UTF8.GetBytes('CLIENT-ONE')
        $b2 = [Text.Encoding]::UTF8.GetBytes('CLIENT-TWO')
        [void]$c1.Send($b1, $b1.Length, $ep)
        [void]$c2.Send($b2, $b2.Length, $ep)
        $f1 = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
        $f2 = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
        $r1 = [Text.Encoding]::UTF8.GetString($c1.Receive([ref]$f1))
        $r2 = [Text.Encoding]::UTF8.GetString($c2.Receive([ref]$f2))
        if ($r1 -ne 'CLIENT-ONE' -or $r2 -ne 'CLIENT-TWO') {
            throw "Client cross-talk detected: r1='$r1', r2='$r2'"
        }
        if ($proxy.GetStats().ActiveClientSessions -ne 2) {
            throw "Expected 2 client sessions, got $($proxy.GetStats().ActiveClientSessions)"
        }
    } finally {
        $c1.Dispose(); $c2.Dispose()
        $listenPort = $proxy.ListenPort
        $proxy.Dispose()
        $echo.Dispose()
        Assert-UdpPortReleased -Port $listenPort
    }
}

# 5. Report writer validation
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('SmallArena-LatencyTest-' + [guid]::NewGuid().ToString('N'))
try {
    Check 'Write-LatencyReport produces valid JSON and Markdown reports' {
        $summary = [ordered]@{
            RunId = 'self-test'
            TimestampUtc = (Get-Date).ToUniversalTime().ToString('o')
            Mode = 'ProxyProbe'
            Result = 'Passed'
            Profiles = @([ordered]@{
                Profile = 'Baseline_0ms'
                ConfiguredOneWayMs = 0
                ConfiguredSymmetricRttMs = 0
                ConfiguredJitterMs = 0
                ConfiguredLossPercent = 0
                JoinTimeMs = 1.5
                ObservedRttAvgMs = 0.8
                ObservedRttP95Ms = 1.2
                ReconnectOutcome = 'Recovered'
                CleanupPortReleased = $true
                Result = 'Passed'
            })
        }
        $paths = Write-LatencyReport -OutputDirectory $scratch -Summary $summary
        $parsed = [IO.File]::ReadAllText($paths.JsonPath) | ConvertFrom-Json
        $md = [IO.File]::ReadAllText($paths.MarkdownPath)
        if ($parsed.RunId -ne 'self-test' -or $parsed.Profiles.Count -ne 1 -or -not $md.Contains('Baseline_0ms')) {
            throw 'Generated latency report content mismatch.'
        }
    }
} finally {
    if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force }
}

Write-Output "Latency harness self-tests: passed=$passed, failed=0"
exit 0
