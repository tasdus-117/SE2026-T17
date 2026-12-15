[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidateRange(1, 16)][int]$ShardIndex,
    [Parameter(Mandatory = $true)][ValidateRange(1, 16)][int]$ShardCount,
    [string]$InventoryPath = 'tools/unity-test-inventory.json'
)

$ErrorActionPreference = 'Stop'
if ($ShardIndex -gt $ShardCount) { throw "ShardIndex ($ShardIndex) cannot exceed ShardCount ($ShardCount)." }
if (-not (Test-Path -LiteralPath $InventoryPath -PathType Leaf)) { throw "Missing inventory: $InventoryPath" }

$inv = [IO.File]::ReadAllText((Get-Item -LiteralPath $InventoryPath).FullName, [Text.UTF8Encoding]::new($false)) | ConvertFrom-Json
$tests = @($inv.playmode | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
if ($tests.Count -eq 0) { throw "PlayMode inventory is empty: $InventoryPath" }

# Group test cases by fixture prefix (everything before the method name, stripping any '(...)' args first).
$byFixture = @{}
foreach ($full in $tests) {
    $base = $full
    $paren = $base.IndexOf('(')
    if ($paren -gt 0) { $base = $base.Substring(0, $paren) }
    $lastDot = $base.LastIndexOf('.')
    if ($lastDot -le 0) { throw "Cannot resolve fixture prefix for PlayMode test: $full" }
    $fixture = $base.Substring(0, $lastDot)
    if (-not $byFixture.ContainsKey($fixture)) { $byFixture[$fixture] = 0 }
    $byFixture[$fixture]++
}

# Known measured duration weights (seconds) for the heaviest fixtures so greedy LPT balances wall-clock time.
$knownWeights = @{
    'SmallArena.Tests.PlayMode.NetworkCombatBallisticsTests'   = 125
    'SmallArena.Tests.PlayMode.OfflineFiveIslandBotTests'      = 48
    'SmallArena.Tests.PlayMode.WeaponRespawnAndObstaclesTests' = 47
    'SmallArena.Tests.PlayMode.NetworkMovementTests'           = 39
    'SmallArena.Tests.PlayMode.CombatTests'                    = 35
    'SmallArena.Tests.PlayMode.BeanVisualTests'                = 34
    'SmallArena.Tests.PlayMode.NetworkMatchLifecycleTests'     = 34
    'SmallArena.Tests.PlayMode.M6AuthMenuRedesignTests'        = 32
}

# Greedy longest-processing-time (by known weight or test count, tie-broken ordinally by fixture name).
$ordered = @($byFixture.GetEnumerator() | Sort-Object -Property @{ Expression = { if ($knownWeights.ContainsKey($_.Key)) { $knownWeights[$_.Key] } else { $_.Value } }; Descending = $true }, @{ Expression = { $_.Key }; Ascending = $true })
$loads = New-Object 'int[]' $ShardCount
$buckets = @()
for ($i = 0; $i -lt $ShardCount; $i++) { $buckets += ,(New-Object 'System.Collections.Generic.List[string]') }

foreach ($entry in $ordered) {
    $best = 0
    for ($i = 1; $i -lt $ShardCount; $i++) {
        if ($loads[$i] -lt $loads[$best]) { $best = $i }
    }
    $buckets[$best].Add($entry.Key)
    $weight = if ($knownWeights.ContainsKey($entry.Key)) { $knownWeights[$entry.Key] } else { $entry.Value }
    $loads[$best] += $weight
}

$selected = @($buckets[$ShardIndex - 1] | Sort-Object)
if ($selected.Count -eq 0) { throw "Shard $ShardIndex/$ShardCount has zero assigned fixtures." }

# The last shard is the complement of all earlier shards. Unity's native ! filters
# include unknown fixtures here, so exact inventory validation rejects unregistered additions.
if ($ShardIndex -eq $ShardCount) {
    $excluded = @($buckets | Select-Object -First ($ShardCount - 1) | ForEach-Object { $_ } | Sort-Object)
    $filter = if ($excluded.Count -eq 0) { '.*' } else {
        ($excluded | ForEach-Object { '!^' + [regex]::Escape($_) + '\.' }) -join ';'
    }
} else {
    # Literal trailing dot keeps FixtureA distinct from FixtureA_Extra.
    $filter = ($selected | ForEach-Object { '^' + [regex]::Escape($_) + '\.' }) -join ';'
}
Write-Output $filter
