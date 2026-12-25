param(
    [string]$Player = 'TestResults/FourPlayerHarness/ValidationProject/Builds/WindowsStandalone/SmallArena.exe',
    [ValidateRange(1,10)][int]$Rounds = 3,
    [ValidateSet('ThreeRounds','TimeoutTie','Reconnect','SprintEnvironment')][string]$Scenario = 'ThreeRounds',
    [ValidateRange(60,3600)][int]$TimeoutSeconds = 900,
    [ValidateRange(100,5000)][int]$SampleIntervalMS = 500,
    [string]$ExpectedCommit = 'HEAD'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LoadMetrics.ps1')
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root ('TestResults/Load/unity-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out -Force | Out-Null
$commit = (& git -C $root rev-parse ($ExpectedCommit + '^{commit}')).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve expected commit.' }
$playerArgument = Get-LoadRelativePath $root $Player
$playerPath = [IO.Path]::GetFullPath((Join-Path $root $playerArgument))
$report = [pscustomobject][ordered]@{
    SchemaVersion = 1; Kind = 'unity-four-player'; Commit = $commit; BinarySHA256 = $null
    StartedUTC = [DateTime]::UtcNow.ToString('o'); DurationSeconds = 0; ClientCount = 0; RequestedClientCount = 3; EstablishedPeerCount = 0
    Topology = 'Not established'; IntendedTopology = '1 host + 3 clients; localhost KCP; batchmode/nographics'
    Scenario = $Scenario; RoundsRequested = $Rounds; SampleIntervalMS = $SampleIntervalMS
    ReconnectProtocol = $null; TelemetryVersion = $null; BuildToolingSHA256 = $null
    CPUConvention = '100% = one logical core; delta TotalProcessorTime / wall time'
    MemoryUnit = 'MiB (bytes / 1048576)'; Hardware = $null; OS = $null
    PowerShellVersion = $PSVersionTable.PSVersion.ToString(); Processes = @()
    ClockSpreadSeconds = Get-LoadStats @(); TickWorkMS = $null
    HostSnapshotIntervalMS = Get-LoadStats @()
    TickMeasurement = 'Unavailable: existing harness emits 0.1s observer snapshots and match clock, not fixed-step work timings.'
    ErrorCount = 0; Error = ''; HarnessExitCode = $null; HarnessSummary = $null
    CleanupVerified = $false; Passed = $false
    Limitations = 'Localhost, instrumented, unrendered processes on one PC. No rendered multi-PC, WAN, bandwidth, GC pause, fixed-step CPU or production VPS acceptance.'
}
$watch = [Diagnostics.Stopwatch]::StartNew(); $worker = $null; $owned = @{}; $previous = @{}
$samples = New-Object Collections.Generic.List[object]
try {
    if ($env:OS -ne 'Windows_NT') { throw 'Unity load runner requires Windows.' }
    $cpus = @(Get-CimInstance Win32_Processor)
    $computer = Get-CimInstance Win32_ComputerSystem
    $system = Get-CimInstance Win32_OperatingSystem
    $report.Hardware = @{ CPU = @($cpus | ForEach-Object { $_.Name.Trim() }); LogicalProcessors = [Environment]::ProcessorCount; RAMBytes = $computer.TotalPhysicalMemory }
    $report.OS = @{ Caption = $system.Caption; Version = $system.Version; Architecture = $system.OSArchitecture }
    if (-not (Test-Path -LiteralPath $playerPath -PathType Leaf)) { throw "Missing instrumented player: $playerPath. Run tools/Build-FourPlayerHarness.ps1 first." }
    $report.BinarySHA256 = (Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $engine = (Get-Process -Id $PID).Path
    $harness = Join-Path $root 'tools/Invoke-FourPlayerHarness.ps1'
    # Start the harness in a child engine because it deliberately calls exit.
    $arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $harness + '" -Player "' + $playerArgument + '" -Rounds ' + $Rounds + ' -Scenario ' + $Scenario + ' -TimeoutSeconds ' + $TimeoutSeconds + ' -ExpectedCommit ' + $commit + ' -LoadEvidenceRoot "' + (Join-Path $out 'harness') + '"'
    $worker = Start-Process -FilePath $engine -ArgumentList $arguments -WindowStyle Hidden -WorkingDirectory $root -RedirectStandardOutput (Join-Path $out 'harness.stdout.log') -RedirectStandardError (Join-Path $out 'harness.stderr.log') -PassThru
    $null = $worker.Handle
    while (-not $worker.HasExited) {
        if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds + 30) { throw 'Wrapper watchdog deadline exceeded.' }
        # Parent PID + exact binary + role argument prevents sampling unrelated players.
        foreach ($child in @(Get-CimInstance Win32_Process -Filter ("ParentProcessId = " + $worker.Id))) {
            if ($child.ExecutablePath -ne $playerPath -or $child.CommandLine -notmatch '--four-player-harness\s+([0-3])\b') { continue }
            $role = [int]$Matches[1]; $processId = [int]$child.ProcessId
            try { $process = Get-Process -Id $processId -ErrorAction Stop } catch { continue }
            try {
                $now = $watch.Elapsed.TotalSeconds; $cpu = $process.TotalProcessorTime.TotalSeconds
                $identity = $process.StartTime.ToUniversalTime().Ticks
                $owned[$processId] = @{ Role = $role; StartTicks = $identity }
                $percent = $null
                if ($previous.ContainsKey($processId) -and $previous[$processId].StartTicks -eq $identity) {
                    $delta = $now - $previous[$processId].Seconds
                    if ($delta -gt 0) { $percent = 100 * ($cpu - $previous[$processId].CPUSeconds) / $delta }
                }
                $previous[$processId] = @{ Seconds = $now; CPUSeconds = $cpu; StartTicks = $identity }
                $samples.Add([pscustomobject]@{ Seconds = $now; PID = $processId; Role = $role; CPUPercent = $percent; WorkingSetMB = $process.WorkingSet64 / 1MB; PrivateMB = $process.PrivateMemorySize64 / 1MB })
            } finally { $process.Dispose() }
        }
        Start-Sleep -Milliseconds $SampleIntervalMS
        $worker.Refresh()
    }
    $worker.WaitForExit(); $report.HarnessExitCode = $worker.ExitCode
    $summaries = @(Get-ChildItem -LiteralPath (Join-Path $out 'harness') -Filter 'summary.json' -Recurse -ErrorAction SilentlyContinue)
    if ($summaries.Count -ne 1) { throw 'Expected exactly one harness summary; inspect harness stdout/stderr.' }
    $summary = Get-Content -LiteralPath $summaries[0].FullName -Raw | ConvertFrom-Json
    $report.ReconnectProtocol = $summary.ReconnectProtocol
    $report.TelemetryVersion = $summary.TelemetryVersion
    $report.BuildToolingSHA256 = $summary.BuildToolingSHA256
    $report.EstablishedPeerCount = $summary.EstablishedPeerCount
    $report.ClientCount = [Math]::Max(0, $summary.EstablishedPeerCount - 1)
    $report.Topology = $summary.Topology
    $report.HarnessSummary = $summaries[0].FullName
    $report.ClockSpreadSeconds = Get-LoadStats @(Get-LoadClockSpreads $summary.Observations)
    $hostObservations = Join-Path $summaries[0].DirectoryName 'observed-0.jsonl'
    if (Test-Path -LiteralPath $hostObservations) { $report.HostSnapshotIntervalMS = Get-LoadStats @(Get-LoadSnapshotIntervals $hostObservations) }
    # Count matching error lines (not the number of exception instances).
    foreach ($file in @(Get-ChildItem -LiteralPath $summaries[0].DirectoryName -File | Where-Object { $_.Name -match '^player-\d+(\.stderr)?\.log$' })) {
        $report.ErrorCount += @(Select-String -LiteralPath $file.FullName -Pattern '\b[\w.]*Exception\s*:|Unhandled exception|Fatal error|Crash!!!|\[FOUR_PLAYER_FAILURE\]').Count
    }
    $survivors = 0
    foreach ($entry in $summary.Workers) {
        $p = Get-Process -Id $entry.PID -ErrorAction SilentlyContinue
        if ($null -ne $p) {
            try { if ($p.Path -eq $playerPath) { $survivors++ } } finally { $p.Dispose() }
        }
    }
    $report.CleanupVerified = $summary.Cleanup -and $survivors -eq 0
    if ($worker.ExitCode -ne 0 -or $summary.Result -ne 'Passed') { throw ("Harness failed: " + $summary.Error) }
    if ($summary.EstablishedPeerCount -ne 4 -or $owned.Count -ne 4) { throw 'Four players were not established and sampled.' }
    if (-not $report.CleanupVerified -or $report.ErrorCount -ne 0) { throw 'Errors or teardown failure.' }
    $report.Passed = $true
} catch {
    $report.Error = $_.Exception.Message; $report.Passed = $false
} finally {
    if ($null -ne $worker) {
        if (-not $worker.HasExited) { $worker.Kill(); $null = $worker.WaitForExit(10000) }
        $worker.Dispose()
    }
    $report.DurationSeconds = $watch.Elapsed.TotalSeconds
    foreach ($group in @($samples | Group-Object PID)) {
        $values = @($group.Group)
        $report.Processes += [pscustomobject]@{
            Role = $values[0].Role; PID = $values[0].PID; SampleCount = $values.Count
            CPUPercent = Get-LoadStats @($values | Where-Object { $null -ne $_.CPUPercent } | ForEach-Object { $_.CPUPercent })
            WorkingSetMB = Get-LoadStats @($values | ForEach-Object { $_.WorkingSetMB })
            PrivateMB = Get-LoadStats @($values | ForEach-Object { $_.PrivateMB })
        }
    }
    try { Assert-LoadReport $report } catch { $report.Passed = $false; $report.Error += '; ' + $_.Exception.Message }
    ConvertTo-Json -InputObject @($samples.ToArray()) -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'process-samples.json') -Encoding UTF8
    $report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $out 'unity.json') -Encoding UTF8
    $lines = @('# Unity four-player localhost resource benchmark', '', ('Commit: `' + $report.Commit + '`; binary SHA256: `' + $report.BinarySHA256 + '`.'),
        ('Duration: ' + $report.DurationSeconds + 's; established clients: ' + $report.ClientCount + '; scenario: ' + $Scenario + '; passed: ' + $report.Passed + '.'),
        ('Source protocol: ' + $report.ReconnectProtocol + '; telemetry: ' + $report.TelemetryVersion + '; tooling SHA256: ' + $report.BuildToolingSHA256),
        ('Hardware: ' + ($report.Hardware | ConvertTo-Json -Compress)), ('OS: ' + ($report.OS | ConvertTo-Json -Compress)),
        '', 'CPU: percent of one logical core. Memory: MiB. Nearest-rank percentiles.', '',
        '|Role|PID|samples|CPU p50/p95/max|WorkingSet p50/p95/max|Private p50/p95/max|', '|---|---:|---:|---|---|---|')
    foreach ($p in $report.Processes) {
        $lines += ('|{0}|{1}|{2}|{3:N2}/{4:N2}/{5:N2}|{6:N2}/{7:N2}/{8:N2}|{9:N2}/{10:N2}/{11:N2}|' -f $p.Role,$p.PID,$p.SampleCount,$p.CPUPercent.P50,$p.CPUPercent.P95,$p.CPUPercent.Max,$p.WorkingSetMB.P50,$p.WorkingSetMB.P95,$p.WorkingSetMB.Max,$p.PrivateMB.P50,$p.PrivateMB.P95,$p.PrivateMB.Max)
    }
    $lines += @('', ('Clock spread seconds: ' + ($report.ClockSpreadSeconds | ConvertTo-Json -Compress)),
        ('Host observed snapshot intervals ms (telemetry cadence, not simulation tick work): ' + ($report.HostSnapshotIntervalMS | ConvertTo-Json -Compress)), $report.TickMeasurement,
        ('Errors: ' + $report.ErrorCount + '; cleanup verified: ' + $report.CleanupVerified + '; harness exit: ' + $report.HarnessExitCode),
        ('Failure: ' + $report.Error), '', $report.Limitations)
    $lines | Set-Content -LiteralPath (Join-Path $out 'unity.md') -Encoding UTF8
    Write-Output ('Evidence: ' + $out)
}
if (-not $report.Passed) { throw $report.Error }
