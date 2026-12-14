[CmdletBinding(DefaultParameterSetName = 'Platforms')]
param(
    [Parameter(ParameterSetName = 'Platforms')]
    [string]$ResultsRoot = 'TestResults/CI',
    [ValidateRange(1, 2147483647)][int]$MinPassedCount = 1,
    [Parameter(ParameterSetName = 'Platforms')]
    [ValidateSet('editmode', 'playmode')][string[]]$TestPlatform = @('editmode', 'playmode'),
    [Parameter(Mandatory = $true, ParameterSetName = 'Xml')][string]$XmlPath,
    [Parameter(Mandatory = $true, ParameterSetName = 'Shards')][string[]]$XmlPaths,
    [Parameter(ParameterSetName = 'Shards')][ValidateSet('editmode', 'playmode')][string]$ShardPlatform = 'playmode',
    [ValidateRange(0, 2147483647)][int]$MinProjectPassedCount = 0,
    [string[]]$AllowedVendorSkipPrefixes = @('UnityEngine.', 'Unity.', 'UnityEditor.'),
    [ValidateRange(0, 2147483647)][int]$MaxVendorSkippedCount = 10,
    [bool]$RequireSkipReason = $true,
    [string]$NotOlderThanUtc = '',
    [string]$InventoryPath = '',
    [switch]$RequireExactInventory
)

$ErrorActionPreference = 'Stop'

function Test-Prefix([string]$Value, [string[]]$Prefixes) {
    foreach ($prefix in $Prefixes) {
        if (-not [string]::IsNullOrWhiteSpace($prefix) -and $Value.StartsWith($prefix, [StringComparison]::Ordinal)) { return $true }
    }
    return $false
}

$minTimestampUtc = $null
if (-not [string]::IsNullOrWhiteSpace($NotOlderThanUtc)) {
    $parsed = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($NotOlderThanUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$parsed)) {
        throw "Invalid NotOlderThanUtc timestamp: $NotOlderThanUtc"
    }
    $minTimestampUtc = $parsed.UtcDateTime.AddSeconds(-2)
}

$inventory = $null
if (-not [string]::IsNullOrWhiteSpace($InventoryPath)) {
    if (-not (Test-Path -LiteralPath $InventoryPath -PathType Leaf)) { throw "Missing Unity test inventory: $InventoryPath" }
    try {
        $inventory = [IO.File]::ReadAllText((Get-Item -LiteralPath $InventoryPath).FullName, [Text.UTF8Encoding]::new($false)) | ConvertFrom-Json
    } catch {
        throw "Malformed Unity test inventory: $InventoryPath. $($_.Exception.Message)"
    }
    if ($null -eq $inventory -or $inventory.schemaVersion -ne 1) {
        throw "Invalid Unity test inventory schemaVersion in $InventoryPath"
    }
}

function Validate-SingleXml([string]$Platform, [string]$Path, [bool]$IsSharded) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Missing Unity results: $Path" }
    $item = Get-Item -LiteralPath $Path
    if ($item.Length -eq 0) { throw "Empty Unity results: $Path" }
    if ($null -ne $minTimestampUtc -and $item.LastWriteTimeUtc -lt $minTimestampUtc) {
        throw "Stale Unity results ($Platform): $Path last modified $($item.LastWriteTimeUtc.ToString('o')) is older than run start $($minTimestampUtc.AddSeconds(2).ToString('o'))"
    }

    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = $null
    try {
        $reader = [System.Xml.XmlReader]::Create($item.FullName, $settings)
        $report = New-Object System.Xml.XmlDocument
        $report.XmlResolver = $null
        $report.Load($reader)
    } catch { throw "Malformed Unity XML ($Platform): $Path. $($_.Exception.Message)" }
    finally { if ($null -ne $reader) { $reader.Dispose() } }

    $run = $report.DocumentElement
    if ($run.Name -ne 'test-run') { throw "Expected NUnit test-run root: $Path" }
    $counts = @{}
    foreach ($name in @('total', 'passed', 'failed', 'inconclusive', 'skipped')) {
        $count = 0L
        if (-not [long]::TryParse($run.GetAttribute($name), [ref]$count) -or $count -lt 0) {
            throw "Invalid or missing '$name' count in $Path"
        }
        $counts[$name] = $count
    }
    if (-not $IsSharded -and $counts.passed -lt $MinPassedCount) {
        throw "Unity $Platform passed=$($counts.passed); minimum=$MinPassedCount. Zero/all-skipped runs are not success: $Path"
    }
    if ($counts.failed -ne 0 -or $counts.inconclusive -ne 0 -or
        $run.GetAttribute('result') -notin @('Passed', 'Skipped:Ignored')) {
        throw "Unity $Platform has failed, inconclusive, or unexpected run status: $Path"
    }
    foreach ($node in $report.SelectNodes('//*[@errors or @errored]')) {
        foreach ($attribute in @('errors', 'errored')) {
            if ($node.HasAttribute($attribute) -and $node.GetAttribute($attribute) -ne '0') {
                throw "Unexpected error state ($attribute): $Path"
            }
        }
    }
    # Aggregate success must not hide failed setup/teardown or failing leaves.
    if ($report.SelectNodes('//failure|//*[@label="Error" or @label="Invalid" or @label="Cancelled"]').Count -gt 0) {
        throw "Unexpected failure/error detail: $Path"
    }
    if ($report.SelectNodes('//test-suite[@result and @result!="Passed" and @result!="Skipped" and @result!="Skipped:Ignored"]').Count -gt 0) {
        throw "Unexpected test-suite result: $Path"
    }
    $cases = @($report.SelectNodes('//test-case'))
    $passed = @($cases | Where-Object { $_.GetAttribute('result') -eq 'Passed' }).Count
    $skipped = @($cases | Where-Object { $_.GetAttribute('result').StartsWith('Skipped', [StringComparison]::Ordinal) }).Count
    if ($cases.Count -ne $counts.total -or $passed -ne $counts.passed -or
        $skipped -ne $counts.skipped -or $passed + $skipped -ne $cases.Count -or
        $counts.total -ne $counts.passed + $counts.skipped) {
        throw "Unity $Platform has inconsistent counters, missing cases, or unexpected test-case states: $Path"
    }

    $projectPassedNames = New-Object 'System.Collections.Generic.List[string]'
    $vendorPassed = 0
    $vendorSkipped = 0
    $projectSkips = New-Object 'System.Collections.Generic.List[string]'
    foreach ($case in $cases) {
        $identities = @($case.GetAttribute('fullname'), $case.GetAttribute('classname'))
        $assemblies = @($case.SelectNodes('ancestor::test-suite[@type="Assembly"]') | ForEach-Object { $_.GetAttribute('name') })
        $identities += $assemblies
        $project = @($identities | Where-Object { Test-Prefix $_ @('SmallArena.Tests.') }).Count -gt 0
        # The two real repository asmdefs predate the SmallArena.Tests.* assembly convention.
        if (@($assemblies | Where-Object { [IO.Path]::GetFileNameWithoutExtension($_) -in @('SmallArena.EditMode.Tests', 'SmallArena.PlayMode.Tests') }).Count) { $project = $true }
        $display = $case.GetAttribute('fullname')
        if (-not $display) { $display = $case.GetAttribute('name') }
        if (-not $display) { $display = '(unnamed test)' }
        if ($case.GetAttribute('result') -eq 'Passed') {
            if ($project) { $projectPassedNames.Add($display) } else { $vendorPassed++ }
            continue
        }
        if ($project) { $projectSkips.Add($display); continue }
        $vendorSkipped++
        if (@($identities | Where-Object { Test-Prefix $_ $AllowedVendorSkipPrefixes }).Count -eq 0) {
            throw "Unapproved vendor skip: $display ($Path)"
        }
        $reason = $case.SelectSingleNode('reason/message')
        if ($RequireSkipReason -and ($null -eq $reason -or [string]::IsNullOrWhiteSpace($reason.InnerText))) {
            throw "Missing vendor skip reason: $display ($Path)"
        }
    }
    if ($projectSkips.Count -gt 0) { throw "Skipped project tests are forbidden: $($projectSkips -join ', ') ($Path)" }
    return @{
        Path = $Path
        Total = $counts.total
        Passed = $passed
        VendorPassed = $vendorPassed
        VendorSkipped = $vendorSkipped
        ProjectPassedNames = $projectPassedNames
    }
}

function Assert-Inventory([string]$Platform, [System.Collections.Generic.List[string]]$ActualNames, [string]$SourceLabel) {
    if ($null -eq $inventory) { return }
    $prop = $inventory.PSObject.Properties[$Platform]
    if ($null -eq $prop -or $null -eq $prop.Value) {
        throw "Unity test inventory missing '$Platform' section: $InventoryPath"
    }
    $expected = @($prop.Value | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($expected.Count -eq 0) {
        throw "Unity test inventory '$Platform' section is empty: $InventoryPath"
    }
    $actualSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($name in $ActualNames) { [void]$actualSet.Add($name) }
    $expectedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $missing = New-Object 'System.Collections.Generic.List[string]'
    foreach ($name in $expected) {
        [void]$expectedSet.Add($name)
        if (-not $actualSet.Contains($name)) { $missing.Add($name) }
    }
    if ($missing.Count -gt 0) {
        $preview = ($missing | Select-Object -First 10) -join ', '
        throw "Missing expected project tests ($Platform, missing=$($missing.Count)): $preview ($SourceLabel). Update tools/unity-test-inventory.json only if tests were intentionally removed."
    }
    $extra = New-Object 'System.Collections.Generic.List[string]'
    foreach ($name in $ActualNames) {
        if (-not $expectedSet.Contains($name)) { $extra.Add($name) }
    }
    if ($RequireExactInventory -and $extra.Count -gt 0) {
        $preview = ($extra | Select-Object -First 10) -join ', '
        throw "Unlisted project tests ($Platform, added=$($extra.Count)): $preview ($SourceLabel). Run ./tools/Update-UnityTestInventory.ps1 to record intentional additions."
    }
}

$groups = if ($PSCmdlet.ParameterSetName -eq 'Xml') {
    @(@{ Platform = 'xml'; Paths = @($XmlPath) })
} elseif ($PSCmdlet.ParameterSetName -eq 'Shards') {
    if ($XmlPaths.Count -eq 0) { throw 'XmlPaths must contain at least one XML report.' }
    @(@{ Platform = $ShardPlatform.ToLowerInvariant(); Paths = $XmlPaths })
} else {
    @($TestPlatform | ForEach-Object { @{ Platform = $_.ToLowerInvariant(); Paths = @((Join-Path $ResultsRoot ($_.ToLowerInvariant() + '-results.xml'))) } })
}

foreach ($group in $groups) {
    $platform = $group.Platform
    $total = 0L; $passed = 0; $vendorPassed = 0; $vendorSkipped = 0
    $projectNames = New-Object 'System.Collections.Generic.List[string]'
    $seenAcrossShards = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $duplicates = New-Object 'System.Collections.Generic.List[string]'
    $isSharded = $group.Paths.Count -gt 1

    foreach ($path in $group.Paths) {
        $res = Validate-SingleXml -Platform $platform -Path $path -IsSharded $isSharded
        $total += $res.Total
        $passed += $res.Passed
        $vendorPassed += $res.VendorPassed
        $vendorSkipped += $res.VendorSkipped
        foreach ($name in $res.ProjectPassedNames) {
            if ($isSharded -and -not $seenAcrossShards.Add($name)) {
                $duplicates.Add($name)
            }
            $projectNames.Add($name)
        }
    }

    $sourceLabel = $group.Paths -join ', '
    if ($duplicates.Count -gt 0) {
        $preview = ($duplicates | Select-Object -First 10) -join ', '
        throw "Duplicate project tests across shards ($platform, count=$($duplicates.Count)): $preview ($sourceLabel)"
    }
    if ($passed -lt $MinPassedCount) {
        throw "Unity $platform passed=$passed; minimum=$MinPassedCount. Zero/all-skipped runs are not success: $sourceLabel"
    }
    if ($vendorSkipped -gt $MaxVendorSkippedCount) {
        throw "Vendor skip budget exceeded: $vendorSkipped > $MaxVendorSkippedCount ($sourceLabel)"
    }
    if ($projectNames.Count -lt $MinProjectPassedCount) {
        throw "Unity $platform projectPassed=$($projectNames.Count); project minimum=$MinProjectPassedCount ($sourceLabel)"
    }
    Assert-Inventory -Platform $platform -ActualNames $projectNames -SourceLabel $sourceLabel
    Write-Output "$platform`: total=$total, passed=$passed, projectPassed=$($projectNames.Count), vendorPassed=$vendorPassed, vendorSkipped=$vendorSkipped, failed=0, inconclusive=0; minimum=$MinPassedCount; projectMinimum=$MinProjectPassedCount"
}
