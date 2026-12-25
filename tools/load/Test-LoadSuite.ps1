param([switch]$SkipGo)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'LoadMetrics.ps1')
$passed = 0
function Check([string]$Name, [scriptblock]$Action, [bool]$ShouldFail = $false) {
    $failed = $false
    try { & $Action } catch { $failed = $true; if (-not $ShouldFail) { throw } }
    if ($failed -ne $ShouldFail) { throw "FAIL: $Name; expected failure=$ShouldFail" }
    $script:passed++; Write-Output "PASS: $Name"
}
foreach ($file in @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1')) {
    Check ("syntax: " + $file.Name) {
        $tokens = $null; $errors = $null
        $null = [Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors)
        if (@($errors).Count) { throw ($errors -join '; ') }
    }
}
function HarnessEvidencePath([string]$RequestedRoot) {
    $root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'tools/Invoke-FourPlayerHarness.ps1'), [ref]$tokens, [ref]$errors)
    $blocks = @($ast.FindAll({ param($node)
        $node -is [Management.Automation.Language.IfStatementAst] -and $node.Extent.Text.StartsWith('if (-not [string]::IsNullOrWhiteSpace($LoadEvidenceRoot))')
    }, $true))
    if ($blocks.Count -ne 1) { throw 'Expected exactly one opt-in evidence path hook.' }
    $LoadEvidenceRoot = $RequestedRoot; $run = 'self-test-run'
    $directory = Join-Path $root ('TestResults/FourPlayerHarness/Runs/' + $run)
    . ([scriptblock]::Create($blocks[0].Extent.Text))
    return $directory
}
Check 'harness default evidence path preserved' {
    if ((HarnessEvidencePath '') -notlike '*TestResults\FourPlayerHarness\Runs\self-test-run') { throw 'Default output changed' }
}
Check 'harness accepts relative opt-in load path' {
    if ((HarnessEvidencePath 'TestResults/Load/fixture') -notlike '*TestResults\Load\fixture\self-test-run') { throw 'Load output not selected' }
}
Check 'harness accepts absolute opt-in load path' {
    $root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    if ((HarnessEvidencePath (Join-Path $root 'TestResults/Load/fixture')) -notlike '*TestResults\Load\fixture\self-test-run') { throw 'Absolute load output not selected' }
}
Check 'harness rejects traversal outside load output' { HarnessEvidencePath 'TestResults/Load/../../Logs' } $true
Check 'harness rejects similarly prefixed output' { HarnessEvidencePath 'TestResults/LoadOther/fixture' } $true
Check 'nearest-rank percentiles and input order' {
    $values = @(100..1); $s = Get-LoadStats $values
    if ($s.Count -ne 100 -or $s.P50 -ne 50 -or $s.P95 -ne 95 -or $s.P99 -ne 99 -or $s.Max -ne 100 -or $values[0] -ne 100) { throw 'Percentile mismatch' }
}
Check 'singleton sample' { if ((Get-LoadStats @(7)).P99 -ne 7) { throw 'Singleton mismatch' } }
Check 'absolute player path becomes harness-relative' {
    $root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $path = Join-Path $root 'TestResults/player folder/SmallArena.exe'
    if ((Get-LoadRelativePath $root $path) -ne 'TestResults/player folder/SmallArena.exe') { throw 'Absolute player resolution failed' }
    if ((Get-LoadRelativePath $root 'TestResults/player.exe') -ne 'TestResults/player.exe') { throw 'Relative player resolution failed' }
}
Check 'empty stats are not zero measurements' { if ($null -ne (Get-LoadStats @()).P95) { throw 'Empty must be null' } }
Check 'inclusive threshold' { Assert-LoadThreshold (Get-LoadStats @(500)) 500 }
Check 'slow p95 fails' { Assert-LoadThreshold (Get-LoadStats @(501)) 500 } $true
Check 'slow max fails' { Assert-LoadThreshold (Get-LoadStats @(1,10001)) 10000 -Maximum } $true
Check 'missing metrics fail' { Assert-LoadThreshold (Get-LoadStats @()) 500 } $true
Check 'NaN fails' { Get-LoadStats @([double]::NaN) } $true
Check 'infinity fails' { Get-LoadStats @([double]::PositiveInfinity) } $true
Check 'negative metrics fail' { Get-LoadStats @(-1) } $true
Check 'only convergence clock observations included' {
    $observations = @([pscustomobject]@{ ClockSpread = .2 }, [pscustomobject]@{ Label = 'other' }, [pscustomobject]@{ ClockSpread = .4 })
    $s = Get-LoadStats @(Get-LoadClockSpreads $observations)
    if ($s.Count -ne 2 -or $s.Max -ne .4) { throw 'Clock metric mismatch' }
}
Check 'host snapshot cadence excludes phase/session transitions' {
    $root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $out = Join-Path $root 'TestResults/Load/self-tests'
    New-Item -ItemType Directory -Path $out -Force | Out-Null
    $path = Join-Path $out ([guid]::NewGuid().ToString('N') + '.jsonl')
    $frames = @(
        @{sequence=1;server=$true;session='a';phase='InProgress';now=1},
        @{sequence=2;server=$true;session='a';phase='InProgress';now=1.1},
        @{sequence=3;server=$true;session='a';phase='Ended';now=1.5},
        @{sequence=4;server=$true;session='b';phase='InProgress';now=2},
        @{sequence=5;server=$true;session='b';phase='InProgress';now=2.2})
    try {
        [IO.File]::WriteAllLines($path, [string[]]@($frames | ForEach-Object { $_ | ConvertTo-Json -Compress }))
        $stats = Get-LoadStats @(Get-LoadSnapshotIntervals $path)
        if ($stats.Count -ne 2 -or [Math]::Abs($stats.P50 - 100) -gt .001 -or [Math]::Abs($stats.Max - 200) -gt .001) { throw 'Wrong cadence samples' }
    } finally { Remove-Item -LiteralPath $path -Force }
}
function ReportFixture {
    $s = Get-LoadStats @(1,2)
    return [pscustomobject]@{
        SchemaVersion = 1; Kind = 'unity-four-player'; Commit = ('a' * 40); BinarySHA256 = ('b' * 64); Hardware = @{}; OS = @{}; DurationSeconds = 5; ClientCount = 3
        Processes = @(0..3 | ForEach-Object { [pscustomobject]@{ Role = $_; PID = 100 + $_; CPUPercent = $s; WorkingSetMB = $s; PrivateMB = $s; SampleCount = 2 } })
        ClockSpreadSeconds = Get-LoadStats @(.1); HostSnapshotIntervalMS = $s; TickWorkMS = $null; ErrorCount = 0; CleanupVerified = $true; Passed = $true; Limitations = 'localhost'
    }
}
Check 'JSON report schema roundtrip' { Assert-LoadReport ((ReportFixture) | ConvertTo-Json -Depth 10 | ConvertFrom-Json) }
Check 'missing field rejected' { $r = ReportFixture; $r.PSObject.Properties.Remove('TickWorkMS'); Assert-LoadReport $r } $true
Check 'unverified cleanup cannot pass' { $r = ReportFixture; $r.CleanupVerified = $false; Assert-LoadReport $r } $true
Check 'three processes cannot pass' { $r = ReportFixture; $r.Processes = @($r.Processes[0..2]); Assert-LoadReport $r } $true
Check 'missing clock samples cannot pass' { $r = ReportFixture; $r.ClockSpreadSeconds = Get-LoadStats @(); Assert-LoadReport $r } $true
Check 'missing CPU samples cannot pass' { $r = ReportFixture; $r.Processes[0].CPUPercent = Get-LoadStats @(); Assert-LoadReport $r } $true
Check 'runtime errors cannot pass' { $r = ReportFixture; $r.ErrorCount = 1; Assert-LoadReport $r } $true
Check 'missing binary hash cannot pass' { $r = ReportFixture; $r.BinarySHA256 = $null; Assert-LoadReport $r } $true
Check 'duplicate roles cannot pass' { $r = ReportFixture; $r.Processes[3].Role = 0; Assert-LoadReport $r } $true
if (-not $SkipGo) {
    Push-Location $PSScriptRoot
    try {
        & go test -count=1 ./...
        if ($LASTEXITCODE -ne 0) { throw "Go self-tests failed, exit=$LASTEXITCODE" }
    } finally { Pop-Location }
}
Write-Output "Load suite self-tests: PowerShell passed=$passed, failed=0"
