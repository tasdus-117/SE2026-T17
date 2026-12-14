[CmdletBinding()]
param(
    [string]$ResultsRoot = 'TestResults/CI',
    [string]$InventoryPath = 'tools/unity-test-inventory.json',
    [switch]$AllowRemovals
)

$ErrorActionPreference = 'Stop'

function Test-ProjectCase([System.Xml.XmlElement]$Case) {
    $identities = @($Case.GetAttribute('fullname'), $Case.GetAttribute('classname'))
    $assemblies = @($Case.SelectNodes('ancestor::test-suite[@type="Assembly"]') | ForEach-Object { $_.GetAttribute('name') })
    $identities += $assemblies
    foreach ($id in $identities) {
        if (-not [string]::IsNullOrWhiteSpace($id) -and $id.StartsWith('SmallArena.Tests.', [StringComparison]::Ordinal)) {
            return $true
        }
    }
    foreach ($asm in $assemblies) {
        if ([IO.Path]::GetFileNameWithoutExtension($asm) -in @('SmallArena.EditMode.Tests', 'SmallArena.PlayMode.Tests')) {
            return $true
        }
    }
    return $false
}

function Read-ProjectTestNames([string]$Platform, [string]$XmlPath) {
    & (Join-Path $PSScriptRoot 'Assert-UnityTestResults.ps1') -XmlPath $XmlPath -MinPassedCount 1 -MinProjectPassedCount 1 | Out-Null
    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [System.Xml.XmlReader]::Create((Get-Item -LiteralPath $XmlPath).FullName, $settings)
    try {
        $doc = New-Object System.Xml.XmlDocument
        $doc.XmlResolver = $null
        $doc.Load($reader)
    } finally { $reader.Dispose() }

    $names = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($case in $doc.SelectNodes('//test-case')) {
        if (-not (Test-ProjectCase $case)) { continue }
        $full = $case.GetAttribute('fullname')
        if ([string]::IsNullOrWhiteSpace($full)) { throw "Unnamed project test in $XmlPath" }
        if (-not $names.Add($full)) { throw "Duplicate project test '$full' in $XmlPath" }
    }
    $sorted = @($names)
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    return $sorted
}

$editXml = Join-Path $ResultsRoot 'editmode-results.xml'
$playXml = Join-Path $ResultsRoot 'playmode-results.xml'
$editNames = @(Read-ProjectTestNames -Platform 'editmode' -XmlPath $editXml)
$playNames = @(Read-ProjectTestNames -Platform 'playmode' -XmlPath $playXml)

if ((Test-Path -LiteralPath $InventoryPath -PathType Leaf) -and -not $AllowRemovals) {
    $prev = [IO.File]::ReadAllText((Get-Item -LiteralPath $InventoryPath).FullName, [Text.UTF8Encoding]::new($false)) | ConvertFrom-Json
    foreach ($pair in @(@{ Name = 'editmode'; Prev = @($prev.editmode); Next = $editNames }, @{ Name = 'playmode'; Prev = @($prev.playmode); Next = $playNames })) {
        $nextSet = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
        foreach ($n in $pair.Next) { [void]$nextSet.Add($n) }
        $removed = @($pair.Prev | Where-Object { -not $nextSet.Contains($_) })
        if ($removed.Count -gt 0) {
            throw "Refusing to remove $($removed.Count) $($pair.Name) test(s) from $InventoryPath without -AllowRemovals: $(($removed | Select-Object -First 5) -join ', ')"
        }
    }
}

$payload = [ordered]@{
    schemaVersion = 1
    editmode = $editNames
    playmode = $playNames
}
$json = ($payload | ConvertTo-Json -Depth 4).Replace("`r`n", "`n") + "`n"
$dir = Split-Path -Parent $InventoryPath
if (-not [string]::IsNullOrWhiteSpace($dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
[IO.File]::WriteAllText($InventoryPath, $json, [Text.UTF8Encoding]::new($false))
Write-Output "Updated $InventoryPath`: editmode=$($editNames.Count), playmode=$($playNames.Count)"
