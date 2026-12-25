<#
.SYNOPSIS
    Runs the Small Arena Cheat Test Suite (Unity PlayMode anti-cheat filter + Go room-directory security tests).
.DESCRIPTION
    Windows PowerShell 5.1 & PowerShell 7 compatible runner that:
      - Runs the curated Unity PlayMode cheat filter (including NetworkCheatResistanceTests and existing security fixtures)
        and validates the resulting XML via tools/Assert-UnityTestResults.ps1 (no skips, no stale XML, 0 failures).
      - Runs Go security/anti-tamper tests in services/room-directory with `go test -race -json ./...`.
      - Checks that all required cheat cases executed and passed, and emits structured JSON + Markdown reports
        under TestResults/Cheat/ (gitignored).
      - Supports -GoOnly, -UnityOnly, and -ValidateReportOnly modes.
#>
[CmdletBinding()]
param(
    [switch]$GoOnly,
    [switch]$UnityOnly,
    [switch]$ValidateReportOnly,
    [switch]$RequireRace,
    [string]$ReportPath = '',
    [string]$EditorRoot = '',
    [string]$OutputRoot = 'TestResults/Cheat',
    [string]$UnityTestFilter = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CheatSuiteLib.ps1')

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$toolsRoot = Split-Path -Parent $PSScriptRoot
$resolvedOutRoot = if ([IO.Path]::IsPathRooted($OutputRoot)) { $OutputRoot } else { Join-Path $repoRoot $OutputRoot }

$modeCount = @($GoOnly, $UnityOnly, $ValidateReportOnly | Where-Object { $_ }).Count
if ($modeCount -gt 1) {
    Write-Error 'Specify at most one of -GoOnly, -UnityOnly, or -ValidateReportOnly.'
    exit 1
}

if ($ValidateReportOnly) {
    $targetReport = if ([string]::IsNullOrWhiteSpace($ReportPath)) { Join-Path $resolvedOutRoot 'latest.json' }
        elseif ([IO.Path]::IsPathRooted($ReportPath)) { $ReportPath }
        else { Join-Path $repoRoot $ReportPath }
    if (-not (Test-Path -LiteralPath $targetReport -PathType Leaf)) {
        Write-Error "Cheat suite report not found: $targetReport"
        exit 1
    }
    try {
        $raw = [IO.File]::ReadAllText((Get-Item -LiteralPath $targetReport).FullName, [Text.UTF8Encoding]::new($false))
        $parsed = $raw | ConvertFrom-Json
        Assert-CheatSuiteReport -Report $parsed
        Write-Output "PASS: Validated cheat suite report ($targetReport): mode=$($parsed.Mode), unity=$($parsed.Unity.Passed)/$($parsed.Unity.Total), go=$($parsed.Go.Passed)/$($parsed.Go.Total)"
        exit 0
    } catch {
        Write-Error "Report validation failed: $($_.Exception.Message)"
        exit 1
    }
}

$mode = if ($GoOnly) { 'GoOnly' } elseif ($UnityOnly) { 'UnityOnly' } else { 'Full' }
$runId = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss') + '-' + ([guid]::NewGuid().ToString('N').Substring(0, 8))
$runDir = Join-Path $resolvedOutRoot $runId
New-Item -ItemType Directory -Path $runDir -Force | Out-Null

$gitCommit = ''
try {
    $psiGit = New-Object System.Diagnostics.ProcessStartInfo
    $psiGit.FileName = 'git'
    $psiGit.Arguments = 'rev-parse HEAD'
    $psiGit.WorkingDirectory = $repoRoot
    $psiGit.UseShellExecute = $false
    $psiGit.RedirectStandardOutput = $true
    $psiGit.RedirectStandardError = $true
    $pGit = [System.Diagnostics.Process]::Start($psiGit)
    $outGit = $pGit.StandardOutput.ReadToEnd()
    $pGit.WaitForExit()
    if ($pGit.ExitCode -eq 0) { $gitCommit = $outGit.Trim() }
} catch { }

$unityResult = $null
$unityValidatorPassed = $false
$unityValidatorError = ''
$missingUnityCases = @()

$goResult = $null
$goRaceDetector = 'NotExecuted'
$missingGoCases = @()

# 1. Go security & anti-tamper tests
if ($mode -in @('Full', 'GoOnly')) {
    $goDir = Join-Path $repoRoot 'services/room-directory'
    $goJsonPath = Join-Path $runDir 'go-test.jsonl'
    $goErrPath = Join-Path $runDir 'go-test.stderr.log'

    $ccName = if (-not [string]::IsNullOrWhiteSpace($env:CC)) { $env:CC } else { 'gcc' }
    $hasCc = $null -ne (Get-Command $ccName -ErrorAction SilentlyContinue)
    $useRace = $hasCc -or $RequireRace
    $goArgs = if ($useRace) { @('test', '-race', '-count=1', '-json', './...') } else { @('test', '-count=1', '-json', './...') }
    $goRaceDetector = if ($useRace) { 'Enabled' } else { 'UnavailableNoCgo' }

    if ($useRace) {
        Write-Output 'Running Go room-directory security tests (go test -race -count=1 -json ./...)...'
    } else {
        Write-Warning "C compiler ('$ccName') not found on PATH; running Go tests without -race (pass -RequireRace to fail closed). CI Linux runs -race."
        Write-Output 'Running Go room-directory security tests (go test -count=1 -json ./...)...'
    }

    $prevCgo = $env:CGO_ENABLED
    try {
        if ($useRace) { $env:CGO_ENABLED = '1' }
        $goProc = Start-Process -FilePath 'go' -ArgumentList $goArgs `
            -WorkingDirectory $goDir -NoNewWindow -PassThru -Wait `
            -RedirectStandardOutput $goJsonPath -RedirectStandardError $goErrPath
    } finally {
        if ($null -eq $prevCgo) { Remove-Item Env:CGO_ENABLED -ErrorAction SilentlyContinue }
        else { $env:CGO_ENABLED = $prevCgo }
    }

    $goResult = Read-GoTestJson -JsonLinesPath $goJsonPath -ProcessExitCode $goProc.ExitCode
    $goPassedNames = @($goResult.Cases | Where-Object { $_.Result -eq 'Passed' } | ForEach-Object { $_.FullName })
    $missingGoCases = @(Find-CheatMissingCases -ExpectedCases (Get-CheatRequiredGoCases) -ObservedPassedCases $goPassedNames)
    Write-Output "Go summary: exit=$($goResult.ExitCode), race=$goRaceDetector, total=$($goResult.Total), passed=$($goResult.Passed), failed=$($goResult.Failed), skipped=$($goResult.Skipped), missingRequired=$($missingGoCases.Count)"
}

# 2. Unity PlayMode curated cheat filter
if ($mode -in @('Full', 'UnityOnly')) {
    $resolvedEditorRoot = & (Join-Path $toolsRoot 'Resolve-UnityEditor.ps1') -EditorRoot $EditorRoot
    $unityExe = Join-Path $resolvedEditorRoot 'Unity.exe'
    $unityXmlPath = Join-Path $runDir 'playmode-cheat-results.xml'
    $unityLogPath = Join-Path $runDir 'unity-playmode.log'
    $filter = if ([string]::IsNullOrWhiteSpace($UnityTestFilter)) { Get-CheatPlayModeFilter } else { $UnityTestFilter }
    $runStartUtc = (Get-Date).ToUniversalTime().ToString('o')

    Write-Output "Running Unity PlayMode cheat filter via $unityExe ..."
    $unityArgs = @(
        '-batchmode', '-nographics',
        '-projectPath', ('"' + $repoRoot + '"'),
        '-runTests', '-testPlatform', 'PlayMode',
        '-testFilter', ('"' + $filter + '"'),
        '-testResults', ('"' + $unityXmlPath + '"'),
        '-logFile', ('"' + $unityLogPath + '"')
    )
    $uProc = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -WindowStyle Hidden -PassThru -Wait
    $unityExit = $uProc.ExitCode

    if (Test-Path -LiteralPath $unityXmlPath -PathType Leaf) {
        try {
            & (Join-Path $toolsRoot 'Assert-UnityTestResults.ps1') `
                -XmlPath $unityXmlPath `
                -MinPassedCount 1 `
                -MinProjectPassedCount 1 `
                -NotOlderThanUtc $runStartUtc | Out-Null
            $unityValidatorPassed = $true
        } catch {
            $unityValidatorPassed = $false
            $unityValidatorError = $_.Exception.Message
        }

        try {
            $unityResult = Read-UnityCheatXml -XmlPath $unityXmlPath
            if ([string]::IsNullOrWhiteSpace($UnityTestFilter)) {
                $unityPassedNames = @($unityResult.Cases | Where-Object { $_.Result -eq 'Passed' } | ForEach-Object { $_.FullName })
                $missingUnityCases = @(Find-CheatMissingCases -ExpectedCases (Get-CheatRequiredUnityCases) -ObservedPassedCases $unityPassedNames)
            }
        } catch {
            $unityValidatorPassed = $false
            $unityValidatorError = if ($unityValidatorError) { "$unityValidatorError; $($_.Exception.Message)" } else { $_.Exception.Message }
        }
    } else {
        $unityValidatorPassed = $false
        $unityValidatorError = "Unity exited with code $unityExit without writing $unityXmlPath (see $unityLogPath)."
    }

    if ($unityExit -ne 0 -and $unityValidatorPassed) {
        $unityValidatorPassed = $false
        $unityValidatorError = "Unity Editor exited with non-zero code $unityExit (see $unityLogPath)."
    }

    if ($null -ne $unityResult) {
        Write-Output "Unity PlayMode cheat summary: exit=$unityExit, total=$($unityResult.Total), passed=$($unityResult.Passed), failed=$($unityResult.Failed), skipped=$($unityResult.Skipped), validatorPassed=$unityValidatorPassed, missingRequired=$($missingUnityCases.Count)"
    } else {
        Write-Output "Unity PlayMode cheat summary: exit=$unityExit, validatorError=$unityValidatorError"
    }
}

$report = New-CheatSuiteReport `
    -RunId $runId `
    -Mode $mode `
    -GitCommit $gitCommit `
    -UnityResult $unityResult `
    -UnityValidatorPassed $unityValidatorPassed `
    -UnityValidatorError $unityValidatorError `
    -GoResult $goResult `
    -GoRaceDetector $goRaceDetector `
    -MissingUnityCases $missingUnityCases `
    -MissingGoCases $missingGoCases

$paths = Write-CheatSuiteReport -OutputDirectory $runDir -Report $report -LatestRoot $resolvedOutRoot
Write-Output "Reports written: $($paths.JsonPath), $($paths.MarkdownPath)"

if (-not $report.Passed) {
    Write-Output "FAIL: Cheat test suite failed: $($report.FailureReasons -join ' | ')"
    exit 1
}

Write-Output "PASS: Cheat test suite succeeded (mode=$mode)."
exit 0
