# Unity-free self-tests for tools/cheat/ (Windows PowerShell 5.1 & PowerShell 7 compatible).
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CheatSuiteLib.ps1')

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

# 1. PowerShell syntax validation across all scripts in tools/cheat/
foreach ($file in @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1')) {
    Check "syntax: $($file.Name)" {
        $tokens = $null
        $errors = $null
        [void][Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors)
        if (@($errors).Count -gt 0) { throw ($errors -join '; ') }
    }
}

# 2. Curated filter & required cases checks
Check 'curated PlayMode filter includes NetworkCheatResistanceTests and anchors exact prefix' {
    $filter = Get-CheatPlayModeFilter
    if (-not $filter.Contains('^SmallArena\.Tests\.PlayMode\.NetworkCheatResistanceTests\.')) {
        throw "Filter missing NetworkCheatResistanceTests: $filter"
    }
    if ((Get-CheatRequiredUnityCases).Count -ne 12) {
        throw "Expected 12 required Unity cheat cases, got $((Get-CheatRequiredUnityCases).Count)"
    }
    if ((Get-CheatRequiredGoCases).Count -lt 5) {
        throw "Expected >= 5 required Go security cases, got $((Get-CheatRequiredGoCases).Count)"
    }
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('SmallArena-CheatSelfTest-' + [guid]::NewGuid().ToString('N'))
$utf8 = New-Object Text.UTF8Encoding($false)
try {
    New-Item -ItemType Directory -Path $scratch -Force | Out-Null

    # 3. Unity NUnit XML parsing (passing, failing, malformed)
    $passCasesXml = ((Get-CheatRequiredUnityCases) | ForEach-Object {
        $short = $_.Substring($_.LastIndexOf('.') + 1)
        "<test-case fullname=`"$_`" classname=`"SmallArena.Tests.PlayMode.NetworkCheatResistanceTests`" name=`"$short`" result=`"Passed`" duration=`"0.25`" />"
    }) -join "`n"
    $validXmlPath = Join-Path $scratch 'unity-pass.xml'
    $count = (Get-CheatRequiredUnityCases).Count
    [IO.File]::WriteAllText($validXmlPath, "<test-run result=`"Passed`" total=`"$count`" passed=`"$count`" failed=`"0`" inconclusive=`"0`" skipped=`"0`" duration=`"3.0`"><test-suite type=`"Assembly`" name=`"SmallArena.PlayMode.Tests.dll`" result=`"Passed`">$passCasesXml</test-suite></test-run>", $utf8)

    $failXmlPath = Join-Path $scratch 'unity-fail.xml'
    [IO.File]::WriteAllText($failXmlPath, '<test-run result="Failed" total="2" passed="1" failed="1" inconclusive="0" skipped="0" duration="1.0"><test-case fullname="SmallArena.Tests.PlayMode.A.Pass" result="Passed" duration="0.1" /><test-case fullname="SmallArena.Tests.PlayMode.A.Fail" result="Failed" duration="0.2"><failure><message>boom</message></failure></test-case></test-run>', $utf8)

    $badXmlPath = Join-Path $scratch 'unity-malformed.xml'
    [IO.File]::WriteAllText($badXmlPath, '<test-run><broken', $utf8)

    Check 'Read-UnityCheatXml parses passing XML cleanly' {
        $res = Read-UnityCheatXml -XmlPath $validXmlPath
        if ($res.Total -ne $count -or $res.Passed -ne $count -or $res.Failed -ne 0 -or $res.Skipped -ne 0) {
            throw "Unexpected Unity XML counts: $($res | ConvertTo-Json -Compress)"
        }
    }

    Check 'Read-UnityCheatXml captures failing case and failure message' {
        $res = Read-UnityCheatXml -XmlPath $failXmlPath
        if ($res.Total -ne 2 -or $res.Passed -ne 1 -or $res.Failed -ne 1 -or $res.Cases[1].Message -ne 'boom') {
            throw "Unexpected failing XML parse: $($res | ConvertTo-Json -Compress)"
        }
    }

    Check 'Read-UnityCheatXml rejects malformed XML' {
        [void](Read-UnityCheatXml -XmlPath $badXmlPath)
    } $true

    # 4. Go test -json parsing (passing, failing, skipped, package build failure)
    $goPassPath = Join-Path $scratch 'go-pass.jsonl'
    $goPassLines = New-Object 'System.Collections.Generic.List[string]'
    foreach ($full in (Get-CheatRequiredGoCases)) {
        $idx = $full.LastIndexOf('.')
        $pkg = $full.Substring(0, $idx)
        $name = $full.Substring($idx + 1)
        $goPassLines.Add("{`"Action`":`"pass`",`"Package`":`"$pkg`",`"Test`":`"$name`",`"Elapsed`":0.05}")
    }
    $goPassLines.Add('{"Action":"pass","Package":"smallarena/room-directory/internal/auth","Elapsed":0.20}')
    [IO.File]::WriteAllLines($goPassPath, $goPassLines.ToArray(), $utf8)

    $goFailPath = Join-Path $scratch 'go-fail.jsonl'
    [IO.File]::WriteAllLines($goFailPath, @(
        '{"Action":"pass","Package":"smallarena/room-directory/internal/auth","Test":"TestOk","Elapsed":0.01}'
        '{"Action":"fail","Package":"smallarena/room-directory/internal/directory","Test":"TestM54ESingleUseCrossRoomAndExpiredTickets","Elapsed":0.02}'
        '{"Action":"fail","Package":"smallarena/room-directory/internal/directory","Elapsed":0.03}'
    ), $utf8)

    $goBuildFailPath = Join-Path $scratch 'go-build-fail.jsonl'
    [IO.File]::WriteAllLines($goBuildFailPath, @(
        '{"Action":"build-fail","Package":"smallarena/room-directory/internal/directory"}'
    ), $utf8)

    Check 'Read-GoTestJson parses passing NDJSON cleanly' {
        $g = Read-GoTestJson -JsonLinesPath $goPassPath -ProcessExitCode 0
        $expectedGo = (Get-CheatRequiredGoCases).Count
        if ($g.Total -ne $expectedGo -or $g.Passed -ne $expectedGo -or $g.Failed -ne 0 -or @($g.PackageFailures).Count -ne 0) {
            throw "Unexpected Go pass parse: $($g | ConvertTo-Json -Compress)"
        }
    }

    Check 'Read-GoTestJson captures failing test and package failure' {
        $g = Read-GoTestJson -JsonLinesPath $goFailPath -ProcessExitCode 1
        if ($g.Passed -ne 1 -or $g.Failed -ne 1 -or @($g.PackageFailures).Count -ne 1) {
            throw "Unexpected Go fail parse: $($g | ConvertTo-Json -Compress)"
        }
    }

    Check 'Read-GoTestJson records package build failure even with zero tests' {
        $g = Read-GoTestJson -JsonLinesPath $goBuildFailPath -ProcessExitCode 2
        if ($g.Total -ne 0 -or @($g.PackageFailures).Count -ne 1) {
            throw "Build failure not recorded: $($g | ConvertTo-Json -Compress)"
        }
    }

    # 5. Missing-case detection
    Check 'Find-CheatMissingCases detects omitted required case and passes when complete' {
        $req = Get-CheatRequiredUnityCases
        $noneMissing = @(Find-CheatMissingCases -ExpectedCases $req -ObservedPassedCases $req)
        if ($noneMissing.Count -ne 0) { throw "Expected 0 missing, got $($noneMissing.Count)" }
        $subset = @($req | Select-Object -Skip 1)
        $oneMissing = @(Find-CheatMissingCases -ExpectedCases $req -ObservedPassedCases $subset)
        if ($oneMissing.Count -ne 1 -or $oneMissing[0] -ne $req[0]) {
            throw "Expected 1 missing ($($req[0])), got $($oneMissing -join ',')"
        }
    }

    # 6. Report generation, schema validation, and Run-CheatTests.ps1 -ValidateReportOnly exit-code propagation
    $uPass = Read-UnityCheatXml -XmlPath $validXmlPath
    $gPass = Read-GoTestJson -JsonLinesPath $goPassPath -ProcessExitCode 0
    $goodReport = New-CheatSuiteReport -RunId 'selftest-pass' -Mode 'Full' -GitCommit ('a' * 40) `
        -UnityResult $uPass -UnityValidatorPassed $true -GoResult $gPass
    $goodDir = Join-Path $scratch 'report-pass'
    $goodPaths = Write-CheatSuiteReport -OutputDirectory $goodDir -Report $goodReport -LatestRoot $scratch

    Check 'Write-CheatSuiteReport produces valid JSON and Markdown and passes Assert-CheatSuiteReport' {
        $parsed = [IO.File]::ReadAllText($goodPaths.JsonPath, $utf8) | ConvertFrom-Json
        Assert-CheatSuiteReport -Report $parsed
        $md = [IO.File]::ReadAllText($goodPaths.MarkdownPath, $utf8)
        if (-not $md.Contains('**PASSED**') -or -not $md.Contains('selftest-pass')) {
            throw 'Markdown report missing expected summary content.'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $scratch 'latest.json'))) {
            throw 'latest.json was not written.'
        }
    }

    $missingCaseReport = New-CheatSuiteReport -RunId 'selftest-missing' -Mode 'Full' `
        -UnityResult $uPass -UnityValidatorPassed $true -GoResult $gPass `
        -MissingUnityCases @('SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.MissingCase')
    $missingPaths = Write-CheatSuiteReport -OutputDirectory (Join-Path $scratch 'report-missing') -Report $missingCaseReport

    $failedGo = Read-GoTestJson -JsonLinesPath $goFailPath -ProcessExitCode 1
    $failedReport = New-CheatSuiteReport -RunId 'selftest-fail' -Mode 'GoOnly' -GoResult $failedGo
    $failedPaths = Write-CheatSuiteReport -OutputDirectory (Join-Path $scratch 'report-fail') -Report $failedReport

    $psExe = (Get-Process -Id $PID).Path
    $runner = Join-Path $PSScriptRoot 'Run-CheatTests.ps1'

    Check 'Run-CheatTests.ps1 -ValidateReportOnly exits 0 on passing report' {
        $p = Start-Process -FilePath $psExe -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner,
            '-ValidateReportOnly', '-ReportPath', $goodPaths.JsonPath
        ) -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -ne 0) { throw "Expected exit 0, got $($p.ExitCode)" }
    }

    Check 'Run-CheatTests.ps1 -ValidateReportOnly exits non-zero on missing-case report' {
        $p = Start-Process -FilePath $psExe -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner,
            '-ValidateReportOnly', '-ReportPath', $missingPaths.JsonPath
        ) -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -eq 0) { throw 'Expected non-zero exit code for missing-case report!' }
    }

    Check 'Run-CheatTests.ps1 -ValidateReportOnly exits non-zero on failed Go report' {
        $p = Start-Process -FilePath $psExe -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner,
            '-ValidateReportOnly', '-ReportPath', $failedPaths.JsonPath
        ) -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -eq 0) { throw 'Expected non-zero exit code for failed report!' }
    }

    Check 'Run-CheatTests.ps1 rejects conflicting mode flags with non-zero exit code' {
        $p = Start-Process -FilePath $psExe -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner,
            '-GoOnly', '-UnityOnly'
        ) -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -eq 0) { throw 'Expected non-zero exit code for conflicting mode switches!' }
    }

    Check 'Assert-CheatSuiteReport rejects tampered report with Passed=true and Failed=1' {
        $tampered = [IO.File]::ReadAllText($goodPaths.JsonPath, $utf8) | ConvertFrom-Json
        $tampered.Unity.Failed = 1
        Assert-CheatSuiteReport -Report $tampered
    } $true
} finally {
    if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force }
}

Write-Output "Cheat suite self-tests: passed=$passed, failed=0"
exit 0
