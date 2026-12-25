# Shared helper library for Small Arena Cheat Test Suite (Windows PowerShell 5.1 & PowerShell 7 compatible).

function Get-CheatPlayModeFixtures {
    return @(
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests'
        'SmallArena.Tests.PlayMode.NetworkMovementTests'
        'SmallArena.Tests.PlayMode.NetworkCombatBallisticsTests'
        'SmallArena.Tests.PlayMode.NetworkRaycastOcclusionAndHudTests'
        'SmallArena.Tests.PlayMode.NetworkedCombatAndHUDTests'
        'SmallArena.Tests.PlayMode.NetworkRetainedReconnectTests'
        'SmallArena.Tests.PlayMode.NetworkTicketAdmissionTests'
        'SmallArena.Tests.PlayMode.MultiClientIntegrationTests'
        'SmallArena.Tests.PlayMode.M5_4E_SecurityAcceptanceTests'
        'SmallArena.Tests.PlayMode.LobbyGovernanceAndScreenTests'
        'SmallArena.Tests.PlayMode.NetworkMatchLifecycleTests'
    )
}

function Get-CheatPlayModeFilter {
    param([string[]]$Fixtures = (Get-CheatPlayModeFixtures))
    $patterns = @($Fixtures | ForEach-Object { '^' + [regex]::Escape($_) + '\.' })
    return ($patterns -join ';')
}

function Get-CheatRequiredUnityCases {
    return @(
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.OutOfRangeInputs_MovementAimDistancePitchAndPickup_AreRejectedOrClamped'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.OutOfRangeInputs_StageRestrictedWeaponCommands_AreRejected'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.NonFinitePayloads_NaNAndInfinity_AreRejectedAcrossMovementCombatAndThrow'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.CommandFlooding_MovementShotThrowChargePickupBurst_PreservesServerBudgets'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.ReplayAndStaleEpoch_DuplicateSequencesStaleLifeAndBinding_DoNotExecuteOrPoisonState'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.ActingInWrongPhase_CountdownAndPostMatchEnded_RejectAllCommands'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.ActingWhileDead_DuringRespawnDelay_RejectsAllCommands'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.RapidFireCooldownBypass_AllWeapons_EnforcesServerCooldownAndNonNegativeResources'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.LocalSpeedPositionAndStaminaTampering_ServerAuthorityHolds'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.IdentityAndOwnershipSpoofing_CrossPlayerCommandsAndNonHostLobbyActionsRejected'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.SessionHijack_BadReconnectProofsForgedAcksAndGraceExpiry_AreRejected'
        'SmallArena.Tests.PlayMode.NetworkCheatResistanceTests.SessionHijack_DedicatedAdmissionCrossRoomExpiredAndReplayedTickets_FailClosed'
    )
}

function Get-CheatRequiredGoCases {
    return @(
        'smallarena/room-directory/internal/auth.TestM54EAuthRateLimitNoStoreAndSanitizedErrors'
        'smallarena/room-directory/internal/directory.TestM54ESingleUseCrossRoomAndExpiredTickets'
        'smallarena/room-directory/internal/directory.TestTicketBindingAndManagementAuthentication'
        'smallarena/room-directory/internal/directory.TestConcurrentConsumeOneWinnerAndDuplicateUser'
        'smallarena/room-directory/internal/httpapi.TestM54ENonLoopbackBindRequiresExplicitSecureProxy'
        'smallarena/room-directory/internal/httpapi.TestM54ETrustedProxyHeadersAndInternalBoundary'
        'smallarena/room-directory/internal/httpapi.TestM54ELocalDevelopmentCannotForgeInternalAuthOrClientIP'
    )
}

function Read-UnityCheatXml {
    param([Parameter(Mandatory = $true)][string]$XmlPath)

    if (-not (Test-Path -LiteralPath $XmlPath -PathType Leaf)) {
        throw "Missing Unity XML report: $XmlPath"
    }
    $item = Get-Item -LiteralPath $XmlPath
    if ($item.Length -eq 0) {
        throw "Empty Unity XML report: $XmlPath"
    }

    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = $null
    $doc = New-Object System.Xml.XmlDocument
    $doc.XmlResolver = $null
    try {
        $reader = [System.Xml.XmlReader]::Create($item.FullName, $settings)
        $doc.Load($reader)
    } catch {
        throw "Malformed Unity XML report: $XmlPath. $($_.Exception.Message)"
    } finally {
        if ($null -ne $reader) { $reader.Dispose() }
    }

    $run = $doc.DocumentElement
    if ($null -eq $run -or $run.Name -ne 'test-run') {
        throw "Expected NUnit test-run root element in $XmlPath"
    }

    $cases = New-Object 'System.Collections.Generic.List[object]'
    $passed = 0
    $failed = 0
    $skipped = 0
    $inconclusive = 0

    foreach ($node in @($doc.SelectNodes('//test-case'))) {
        $fullName = $node.GetAttribute('fullname')
        if ([string]::IsNullOrWhiteSpace($fullName)) { $fullName = $node.GetAttribute('name') }
        $result = $node.GetAttribute('result')
        $durationText = $node.GetAttribute('duration')
        $duration = 0.0
        [void][double]::TryParse($durationText, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$duration)

        $message = ''
        $failNode = $node.SelectSingleNode('failure/message')
        if ($null -ne $failNode) { $message = $failNode.InnerText }
        else {
            $reasonNode = $node.SelectSingleNode('reason/message')
            if ($null -ne $reasonNode) { $message = $reasonNode.InnerText }
        }

        if ($result -eq 'Passed') { $passed++ }
        elseif ($result -eq 'Failed') { $failed++ }
        elseif ($null -ne $result -and $result.StartsWith('Skipped', [StringComparison]::Ordinal)) { $skipped++ }
        else { $inconclusive++ }

        $cases.Add([ordered]@{
            FullName = $fullName
            ClassName = $node.GetAttribute('classname')
            Name = $node.GetAttribute('name')
            Result = $result
            DurationSeconds = [Math]::Round($duration, 4)
            Message = $message
        })
    }

    $runDuration = 0.0
    [void][double]::TryParse($run.GetAttribute('duration'), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$runDuration)

    return [ordered]@{
        XmlPath = $item.FullName
        RunResult = $run.GetAttribute('result')
        Total = $cases.Count
        Passed = $passed
        Failed = $failed
        Skipped = $skipped
        Inconclusive = $inconclusive
        DurationSeconds = [Math]::Round($runDuration, 3)
        Cases = $cases.ToArray()
    }
}

function Read-GoTestJson {
    param(
        [Parameter(Mandatory = $true)][string]$JsonLinesPath,
        [int]$ProcessExitCode = 0
    )

    if (-not (Test-Path -LiteralPath $JsonLinesPath -PathType Leaf)) {
        throw "Missing Go test JSON log: $JsonLinesPath"
    }

    $lines = [IO.File]::ReadAllLines((Get-Item -LiteralPath $JsonLinesPath).FullName, [Text.UTF8Encoding]::new($false))
    $cases = New-Object 'System.Collections.Generic.List[object]'
    $packageFailures = New-Object 'System.Collections.Generic.List[string]'
    $passed = 0
    $failed = 0
    $skipped = 0
    $totalDuration = 0.0
    $eventCount = 0

    foreach ($line in $lines) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $trimmed = $line.Trim()
        if (-not $trimmed.StartsWith('{', [StringComparison]::Ordinal)) { continue }
        $evt = $null
        try {
            $evt = $trimmed | ConvertFrom-Json
        } catch {
            throw "Malformed Go test JSON event line: $trimmed"
        }
        $eventCount++
        $action = $evt.Action
        $pkg = [string]$evt.Package
        $testName = if ($null -ne $evt.PSObject.Properties['Test']) { [string]$evt.Test } else { '' }
        $elapsed = 0.0
        if ($null -ne $evt.PSObject.Properties['Elapsed'] -and $null -ne $evt.Elapsed) {
            $elapsed = [double]$evt.Elapsed
        }

        if ([string]::IsNullOrWhiteSpace($testName)) {
            if ($action -eq 'fail' -or $action -eq 'build-fail') {
                $label = if ([string]::IsNullOrWhiteSpace($pkg)) { '(build)' } else { $pkg }
                if (-not $packageFailures.Contains($label)) { $packageFailures.Add($label) }
            }
            if ($action -eq 'pass' -or $action -eq 'fail') { $totalDuration += $elapsed }
            continue
        }

        # Ignore subtests for top-level pass/fail counts only if needed? Keep all test outcomes, and avoid double counting by recording exact FullName.
        if ($action -in @('pass', 'fail', 'skip')) {
            $resultLabel = switch ($action) {
                'pass' { $passed++; 'Passed' }
                'fail' { $failed++; 'Failed' }
                'skip' { $skipped++; 'Skipped' }
            }
            $cases.Add([ordered]@{
                FullName = "$pkg.$testName"
                Package = $pkg
                Name = $testName
                Result = $resultLabel
                DurationSeconds = [Math]::Round($elapsed, 4)
            })
        }
    }

    return [ordered]@{
        LogPath = (Get-Item -LiteralPath $JsonLinesPath).FullName
        ExitCode = $ProcessExitCode
        EventCount = $eventCount
        Total = $cases.Count
        Passed = $passed
        Failed = $failed
        Skipped = $skipped
        PackageFailures = $packageFailures.ToArray()
        DurationSeconds = [Math]::Round($totalDuration, 3)
        Cases = $cases.ToArray()
    }
}

function Find-CheatMissingCases {
    param(
        [string[]]$ExpectedCases = @(),
        [string[]]$ObservedPassedCases = @()
    )
    $passedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($name in $ObservedPassedCases) {
        if (-not [string]::IsNullOrWhiteSpace($name)) { [void]$passedSet.Add($name) }
    }
    $missing = New-Object 'System.Collections.Generic.List[string]'
    foreach ($expected in $ExpectedCases) {
        if (-not [string]::IsNullOrWhiteSpace($expected) -and -not $passedSet.Contains($expected)) {
            $missing.Add($expected)
        }
    }
    return $missing.ToArray()
}

function New-CheatSuiteReport {
    param(
        [Parameter(Mandatory = $true)][string]$RunId,
        [Parameter(Mandatory = $true)][ValidateSet('Full', 'GoOnly', 'UnityOnly')][string]$Mode,
        [string]$GitCommit = '',
        [object]$UnityResult = $null,
        [bool]$UnityValidatorPassed = $false,
        [string]$UnityValidatorError = '',
        [object]$GoResult = $null,
        [string]$GoRaceDetector = 'Enabled',
        [string[]]$MissingUnityCases = @(),
        [string[]]$MissingGoCases = @()
    )

    $reasons = New-Object 'System.Collections.Generic.List[string]'

    if ($Mode -in @('Full', 'UnityOnly')) {
        if ($null -eq $UnityResult) {
            $reasons.Add('Unity PlayMode cheat test results are missing.')
        } else {
            if (-not $UnityValidatorPassed) {
                $err = if ([string]::IsNullOrWhiteSpace($UnityValidatorError)) { 'Assert-UnityTestResults.ps1 failed.' } else { $UnityValidatorError }
                $reasons.Add("Unity XML validation failed: $err")
            }
            if ($UnityResult.Total -le 0 -or $UnityResult.Passed -le 0) {
                $reasons.Add("Unity PlayMode executed zero passing tests (total=$($UnityResult.Total), passed=$($UnityResult.Passed)).")
            }
            if ($UnityResult.Failed -ne 0 -or $UnityResult.Inconclusive -ne 0) {
                $reasons.Add("Unity PlayMode reported failures/inconclusive (failed=$($UnityResult.Failed), inconclusive=$($UnityResult.Inconclusive)).")
            }
        }
        if (@($MissingUnityCases).Count -gt 0) {
            $reasons.Add("Missing required Unity cheat cases ($((@($MissingUnityCases)).Count)): $((@($MissingUnityCases) | Select-Object -First 5) -join ', ')")
        }
    }

    if ($Mode -in @('Full', 'GoOnly')) {
        if ($null -eq $GoResult) {
            $reasons.Add('Go security test results are missing.')
        } else {
            if ($GoResult.ExitCode -ne 0) {
                $reasons.Add("Go tests exited with code $($GoResult.ExitCode).")
            }
            if ($GoResult.Total -le 0 -or $GoResult.Passed -le 0) {
                $reasons.Add("Go tests executed zero passing tests (total=$($GoResult.Total), passed=$($GoResult.Passed)).")
            }
            if ($GoResult.Failed -ne 0 -or $GoResult.Skipped -ne 0 -or @($GoResult.PackageFailures).Count -gt 0) {
                $reasons.Add("Go tests had failed/skipped/package errors (failed=$($GoResult.Failed), skipped=$($GoResult.Skipped), packageFailures=$(@($GoResult.PackageFailures).Count)).")
            }
        }
        if (@($MissingGoCases).Count -gt 0) {
            $reasons.Add("Missing required Go security cases ($((@($MissingGoCases)).Count)): $((@($MissingGoCases) | Select-Object -First 5) -join ', ')")
        }
    }

    return [ordered]@{
        SchemaVersion = 1
        RunId = $RunId
        TimestampUtc = (Get-Date).ToUniversalTime().ToString('o')
        Mode = $Mode
        GitCommit = $GitCommit
        Passed = ($reasons.Count -eq 0)
        FailureReasons = $reasons.ToArray()
        Unity = if ($null -ne $UnityResult) {
            [ordered]@{
                Executed = $true
                ValidatorPassed = $UnityValidatorPassed
                ValidatorError = $UnityValidatorError
                XmlPath = $UnityResult.XmlPath
                Total = $UnityResult.Total
                Passed = $UnityResult.Passed
                Failed = $UnityResult.Failed
                Skipped = $UnityResult.Skipped
                Inconclusive = $UnityResult.Inconclusive
                DurationSeconds = $UnityResult.DurationSeconds
                MissingRequiredCases = @($MissingUnityCases)
            }
        } else {
            [ordered]@{
                Executed = $false
                ValidatorPassed = $false
                ValidatorError = $UnityValidatorError
                XmlPath = ''
                Total = 0
                Passed = 0
                Failed = 0
                Skipped = 0
                Inconclusive = 0
                DurationSeconds = 0
                MissingRequiredCases = @($MissingUnityCases)
            }
        }
        Go = if ($null -ne $GoResult) {
            [ordered]@{
                Executed = $true
                ExitCode = $GoResult.ExitCode
                RaceDetector = $GoRaceDetector
                LogPath = $GoResult.LogPath
                Total = $GoResult.Total
                Passed = $GoResult.Passed
                Failed = $GoResult.Failed
                Skipped = $GoResult.Skipped
                PackageFailures = @($GoResult.PackageFailures)
                DurationSeconds = $GoResult.DurationSeconds
                MissingRequiredCases = @($MissingGoCases)
            }
        } else {
            [ordered]@{
                Executed = $false
                ExitCode = -1
                RaceDetector = 'NotExecuted'
                LogPath = ''
                Total = 0
                Passed = 0
                Failed = 0
                Skipped = 0
                PackageFailures = @()
                DurationSeconds = 0
                MissingRequiredCases = @($MissingGoCases)
            }
        }
    }
}

function Assert-CheatSuiteReport {
    param([Parameter(Mandatory = $true)][object]$Report)

    if ($null -eq $Report) { throw 'Report object is null.' }
    foreach ($field in @('SchemaVersion', 'RunId', 'TimestampUtc', 'Mode', 'Passed', 'FailureReasons', 'Unity', 'Go')) {
        if ($null -eq $Report.PSObject.Properties[$field]) {
            throw "Report missing required field: $field"
        }
    }
    if ([int]$Report.SchemaVersion -ne 1) {
        throw "Unsupported cheat report schemaVersion: $($Report.SchemaVersion)"
    }
    if ($Report.Mode -notin @('Full', 'GoOnly', 'UnityOnly')) {
        throw "Invalid cheat report Mode: $($Report.Mode)"
    }
    if ($Report.Passed -ne $true) {
        $detail = @($Report.FailureReasons) -join '; '
        throw "Cheat suite report indicates failure: $detail"
    }
    if (@($Report.FailureReasons).Count -gt 0) {
        throw "Cheat suite report marked Passed=true but has FailureReasons: $(@($Report.FailureReasons) -join '; ')"
    }

    if ($Report.Mode -in @('Full', 'UnityOnly')) {
        $u = $Report.Unity
        if (-not $u.Executed -or -not $u.ValidatorPassed -or $u.Passed -le 0 -or $u.Failed -ne 0 -or $u.Inconclusive -ne 0) {
            throw "Unity section failed report validation (executed=$($u.Executed), validator=$($u.ValidatorPassed), passed=$($u.Passed), failed=$($u.Failed), inconclusive=$($u.Inconclusive))."
        }
        if (@($u.MissingRequiredCases).Count -gt 0) {
            throw "Unity section has missing required cheat cases: $(@($u.MissingRequiredCases) -join ', ')"
        }
    }

    if ($Report.Mode -in @('Full', 'GoOnly')) {
        $g = $Report.Go
        if (-not $g.Executed -or $g.ExitCode -ne 0 -or $g.Passed -le 0 -or $g.Failed -ne 0 -or $g.Skipped -ne 0 -or @($g.PackageFailures).Count -gt 0) {
            throw "Go section failed report validation (executed=$($g.Executed), exit=$($g.ExitCode), passed=$($g.Passed), failed=$($g.Failed), skipped=$($g.Skipped))."
        }
        if (@($g.MissingRequiredCases).Count -gt 0) {
            throw "Go section has missing required security cases: $(@($g.MissingRequiredCases) -join ', ')"
        }
    }
}

function Write-CheatSuiteReport {
    param(
        [Parameter(Mandatory = $true)][string]$OutputDirectory,
        [Parameter(Mandatory = $true)][object]$Report,
        [string]$LatestRoot = ''
    )

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $utf8 = New-Object Text.UTF8Encoding($false)
    $jsonPath = Join-Path $OutputDirectory 'results.json'
    $mdPath = Join-Path $OutputDirectory 'report.md'

    $json = ($Report | ConvertTo-Json -Depth 8).Replace("`r`n", "`n") + "`n"
    [IO.File]::WriteAllText($jsonPath, $json, $utf8)

    $statusText = if ($Report.Passed) { 'PASSED' } else { 'FAILED' }
    $md = New-Object System.Collections.Generic.List[string]
    $md.Add('# Small Arena Cheat Test Suite Report')
    $md.Add('')
    $md.Add("- **Run ID:** ``$($Report.RunId)``")
    $md.Add("- **Timestamp (UTC):** ``$($Report.TimestampUtc)``")
    $md.Add("- **Mode:** ``$($Report.Mode)``")
    if (-not [string]::IsNullOrWhiteSpace($Report.GitCommit)) {
        $md.Add("- **Git Commit:** ``$($Report.GitCommit)``")
    }
    $md.Add("- **Overall Status:** **$statusText**")
    $md.Add('')
    $md.Add('| Suite | Executed | Total | Passed | Failed | Skipped | Duration (s) | Missing Required |')
    $md.Add('|---|---:|---:|---:|---:|---:|---:|---:|')
    $goLabel = if ($Report.Go.RaceDetector -eq 'Enabled') { 'Go Room-Directory (`-race`)' } else { 'Go Room-Directory (`' + $Report.Go.RaceDetector + '`)' }
    $md.Add("| Unity PlayMode Cheat Filter | $($Report.Unity.Executed) | $($Report.Unity.Total) | $($Report.Unity.Passed) | $($Report.Unity.Failed) | $($Report.Unity.Skipped) | $($Report.Unity.DurationSeconds) | $(@($Report.Unity.MissingRequiredCases).Count) |")
    $md.Add("| $goLabel | $($Report.Go.Executed) | $($Report.Go.Total) | $($Report.Go.Passed) | $($Report.Go.Failed) | $($Report.Go.Skipped) | $($Report.Go.DurationSeconds) | $(@($Report.Go.MissingRequiredCases).Count) |")
    $md.Add('')

    if (@($Report.FailureReasons).Count -gt 0) {
        $md.Add('## Failure Reasons')
        $md.Add('')
        foreach ($reason in @($Report.FailureReasons)) {
            $md.Add("- $reason")
        }
        $md.Add('')
    }

    $mdText = ($md -join "`n") + "`n"
    [IO.File]::WriteAllText($mdPath, $mdText, $utf8)

    if (-not [string]::IsNullOrWhiteSpace($LatestRoot)) {
        New-Item -ItemType Directory -Path $LatestRoot -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $LatestRoot 'latest.json'), $json, $utf8)
        [IO.File]::WriteAllText((Join-Path $LatestRoot 'latest.md'), $mdText, $utf8)
    }

    return [ordered]@{
        JsonPath = $jsonPath
        MarkdownPath = $mdPath
    }
}
