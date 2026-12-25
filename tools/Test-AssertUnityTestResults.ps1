# No Pester dependency: exercise the public CLI and its real process exit code.
$ErrorActionPreference = 'Stop'
$engine = (Get-Process -Id $PID).Path
$validator = Join-Path $PSScriptRoot 'Assert-UnityTestResults.ps1'
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('SmallArena-XmlGate-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$pass = '<test-case fullname="SmallArena.Tests.Example.One" result="Passed" />'
$skip = '<test-case fullname="Unity.KnownIgnored" result="Skipped" label="Ignored"><reason><message>Approved synthetic package fixture</message></reason></test-case>'
function Report([string]$Attributes = 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"', [string]$Cases = $pass, [string]$Result = 'Passed') {
    return "<test-run result='$Result' $Attributes><test-suite result='Passed'>$Cases</test-suite></test-run>"
}
$valid = Report
$fixtures = @(
    @{ Name = 'valid report'; Xml = $valid; Pass = $true },
    @{ Name = 'minimum exactly met'; Xml = (Report 'total="2" passed="2" failed="0" inconclusive="0" skipped="0"' ($pass + $pass)); Min = 2; Pass = $true },
    @{ Name = 'mixed pass and two vendor skips'; Xml = (Report 'total="3" passed="1" failed="0" inconclusive="0" skipped="2"' ($pass + $skip + $skip) 'Skipped:Ignored'); Pass = $true },
    @{ Name = 'failed test'; Xml = (Report 'total="1" passed="0" failed="1" inconclusive="0" skipped="0"' '<test-case result="Failed" />' 'Failed'); Diagnostic = 'minimum' },
    @{ Name = 'failure with passed tests'; Xml = (Report 'total="2" passed="1" failed="1" inconclusive="0" skipped="0"' ($pass + '<test-case result="Failed" />')); Diagnostic = 'unexpected run status' },
    @{ Name = 'all skipped'; Xml = (Report 'total="1" passed="0" failed="0" inconclusive="0" skipped="1"' $skip 'Skipped:Ignored'); Diagnostic = 'Zero/all-skipped' },
    @{ Name = 'zero tests'; Xml = (Report 'total="0" passed="0" failed="0" inconclusive="0" skipped="0"' ''); Diagnostic = 'minimum' },
    @{ Name = 'inconclusive'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="1" skipped="0"' ($pass + '<test-case result="Inconclusive" />')); Diagnostic = 'inconclusive' },
    @{ Name = 'empty XML'; Xml = ''; Diagnostic = 'Empty Unity results' },
    @{ Name = 'whitespace XML'; Xml = ' '; Diagnostic = 'Malformed Unity XML' },
    @{ Name = 'corrupted XML'; Xml = '<test-run'; Diagnostic = 'Malformed Unity XML' },
    @{ Name = 'wrong root'; Xml = '<test-results />'; Diagnostic = 'test-run root' },
    @{ Name = 'missing XML'; Missing = 'editmode'; Diagnostic = 'Missing Unity results' },
    @{ Name = 'missing second platform'; Missing = 'playmode'; Diagnostic = 'Missing Unity results' },
    @{ Name = 'corrupt second platform'; Xml = $valid; CorruptSecond = $true; Diagnostic = 'Malformed Unity XML' },
    @{ Name = 'directory instead of report'; Directory = $true; Diagnostic = 'Missing Unity results' },
    @{ Name = 'missing passed count'; Xml = (Report 'total="1" failed="0" inconclusive="0" skipped="0"'); Diagnostic = 'missing' },
    @{ Name = 'nonnumeric count'; Xml = (Report 'total="one" passed="1" failed="0" inconclusive="0" skipped="0"'); Diagnostic = 'Invalid' },
    @{ Name = 'negative count'; Xml = (Report 'total="1" passed="1" failed="-1" inconclusive="0" skipped="0"'); Diagnostic = 'Invalid' },
    @{ Name = 'overflow count'; Xml = (Report 'total="9999999999999999999999" passed="1" failed="0" inconclusive="0" skipped="0"'); Diagnostic = 'Invalid' },
    @{ Name = 'below minimum'; Xml = $valid; Min = 2; Diagnostic = 'minimum=2' },
    @{ Name = 'invalid minimum zero'; Xml = $valid; Min = 0; Diagnostic = 'MinPassedCount' },
    @{ Name = 'failed leaf hidden by counters'; Xml = (Report 'total="2" passed="2" failed="0" inconclusive="0" skipped="0"' ($pass + '<test-case result="Failed" />')); Diagnostic = 'inconsistent' },
    @{ Name = 'inconclusive leaf hidden by counters'; Xml = (Report 'total="2" passed="2" failed="0" inconclusive="0" skipped="0"' ($pass + '<test-case result="Inconclusive" />')); Diagnostic = 'inconsistent' },
    @{ Name = 'unknown leaf result'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case result="Error" />')); Diagnostic = 'inconsistent' },
    @{ Name = 'missing leaves'; Xml = (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' ''); Diagnostic = 'inconsistent' },
    @{ Name = 'mismatched total'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="0"'); Diagnostic = 'inconsistent' },
    @{ Name = 'failed setup suite'; Xml = $valid.Replace("test-suite result='Passed'", "test-suite result='Failed'"); Diagnostic = 'test-suite result' },
    @{ Name = 'errored aggregate'; Xml = $valid.Replace('<test-run ', '<test-run errors="1" '); Diagnostic = 'error state' },
    @{ Name = 'errored leaf'; Xml = $valid.Replace('<test-case ', '<test-case errored="1" '); Diagnostic = 'error state' },
    @{ Name = 'error label hidden by Passed'; Xml = $valid.Replace('<test-case ', '<test-case label="Error" '); Diagnostic = 'failure/error detail' },
    @{ Name = 'hidden setup failure detail'; Xml = $valid.Replace('</test-suite>', '<failure><message>Setup failed</message></failure></test-suite>'); Diagnostic = 'failure/error detail' },
    @{ Name = 'unexpected run status'; Xml = (Report -Result 'Error'); Diagnostic = 'unexpected run status' },
    @{ Name = 'DTD prohibited'; Xml = '<!DOCTYPE test-run [<!ENTITY x "content">]>' + $valid; Diagnostic = 'Malformed Unity XML' },
    @{ Name = 'project namespace skip'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case fullname="SmallArena.Tests.MustRun" result="Skipped" />') 'Skipped:Ignored'); Diagnostic = 'SmallArena.Tests.MustRun' },
    @{ Name = 'project classname skip'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case classname="SmallArena.Tests.Class" name="class-case" result="Skipped:Ignored" />')); Diagnostic = 'class-case' },
    @{ Name = 'project assembly skip'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-suite type="Assembly" name="SmallArena.Tests.Other.dll"><test-case name="assembly-case" result="Skipped" /></test-suite>')); Diagnostic = 'assembly-case' },
    @{ Name = 'project beats vendor namespace'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-suite type="Assembly" name="SmallArena.Tests.Other.dll"><test-case fullname="Unity.MustNotHide" result="Skipped" /></test-suite>')); Diagnostic = 'Skipped project tests' },
    @{ Name = 'approved vendor namespace and reason'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + $skip)); Pass = $true },
    @{ Name = 'approved vendor assembly and reason'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-suite type="Assembly" name="Unity.InputSystem.IntegrationTests.dll"><test-case fullname="IntegrationTests.Windows" result="Skipped"><reason><message>Unstable due to 1252825</message></reason></test-case></test-suite>')); Pass = $true },
    @{ Name = 'unapproved vendor skip'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case fullname="Other.Unknown" result="Skipped" />')); Diagnostic = 'Unapproved vendor skip' },
    @{ Name = 'missing vendor reason'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case fullname="Unity.Missing" result="Skipped" />')); Diagnostic = 'Missing vendor skip reason' },
    @{ Name = 'empty vendor reason'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case fullname="Unity.Empty" result="Skipped"><reason><message> </message></reason></test-case>')); Diagnostic = 'Missing vendor skip reason' },
    @{ Name = 'vendor budget overflow'; Xml = (Report 'total="12" passed="1" failed="0" inconclusive="0" skipped="11"' ($pass + ($skip * 11))); Diagnostic = 'Vendor skip budget exceeded' },
    @{ Name = 'project pass floor fails'; Xml = $valid; ProjectMin = 2; Diagnostic = 'project minimum=2' },
    @{ Name = 'vendor passes cannot meet project floor'; Xml = (Report -Cases '<test-case fullname="Unity.Package" result="Passed" />'); ProjectMin = 1; Diagnostic = 'projectPassed=0' },
    @{ Name = 'project assembly meets floor'; Xml = (Report -Cases '<test-suite type="Assembly" name="SmallArena.Tests.Custom.dll"><test-case name="plain" result="Passed" /></test-suite>'); ProjectMin = 1; Pass = $true },
    @{ Name = 'legacy XmlPath and minimum'; Xml = $valid; Legacy = $true; Pass = $true },
    @{ Name = 'legacy XmlPath still rejects project skip'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case fullname="SmallArena.Tests.Legacy" result="Skipped" />')); Legacy = $true; Diagnostic = 'Skipped project tests' },
    @{ Name = 'actual PlayMode assembly project skip'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-suite type="Assembly" name="SmallArena.PlayMode.Tests.dll"><test-case fullname="Unity.MustNotHide" result="Skipped" /></test-suite>')); Diagnostic = 'Skipped project tests' },
    @{ Name = 'actual EditMode assembly meets project floor'; Xml = (Report -Cases '<test-suite type="Assembly" name="SmallArena.EditMode.Tests.dll"><test-case name="plain" result="Passed" /></test-suite>'); ProjectMin = 1; Pass = $true },
    @{ Name = 'custom vendor allowlist'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + $skip.Replace('Unity.KnownIgnored','Other.KnownIgnored'))); Prefix = 'Other.'; Pass = $true },
    @{ Name = 'custom zero skip budget'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + $skip)); Budget = 0; Diagnostic = 'Vendor skip budget exceeded' },
    @{ Name = 'default skip budget exactly met'; Xml = (Report 'total="11" passed="1" failed="0" inconclusive="0" skipped="10"' ($pass + ($skip * 10))); Pass = $true },
    @{ Name = 'explicit optional reason policy'; Xml = (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' ($pass + '<test-case fullname="Unity.OptionalReason" result="Skipped" />')); OptionalReason = $true; Pass = $true },
    @{ Name = 'fresh XML accepted'; Xml = $valid; NotOlderThanUtc = (Get-Date).ToUniversalTime().AddMinutes(-5).ToString('o'); Pass = $true },
    @{ Name = 'stale XML rejected'; Xml = $valid; NotOlderThanUtc = (Get-Date).ToUniversalTime().AddMinutes(5).ToString('o'); Diagnostic = 'Stale Unity results' },
    @{ Name = 'invalid timestamp rejected'; Xml = $valid; NotOlderThanUtc = 'not-a-date'; Diagnostic = 'Invalid NotOlderThanUtc' },
    @{ Name = 'inventory exact match passes'; Xml = $valid; Inventory = '{"schemaVersion":1,"editmode":["SmallArena.Tests.Example.One"],"playmode":["SmallArena.Tests.Example.One"]}'; ExactInventory = $true; Pass = $true },
    @{ Name = 'inventory missing test rejected'; Xml = $valid; Inventory = '{"schemaVersion":1,"editmode":["SmallArena.Tests.Example.One","SmallArena.Tests.Example.Missing"],"playmode":["SmallArena.Tests.Example.One"]}'; Diagnostic = 'Missing expected project tests' },
    @{ Name = 'inventory extra test allowed without exact flag'; Xml = (Report 'total="2" passed="2" failed="0" inconclusive="0" skipped="0"' ($pass + '<test-case fullname="SmallArena.Tests.Example.Two" result="Passed" />')); Inventory = '{"schemaVersion":1,"editmode":["SmallArena.Tests.Example.One"],"playmode":["SmallArena.Tests.Example.One"]}'; Pass = $true },
    @{ Name = 'inventory extra test rejected with exact flag'; Xml = (Report 'total="2" passed="2" failed="0" inconclusive="0" skipped="0"' ($pass + '<test-case fullname="SmallArena.Tests.Example.Two" result="Passed" />')); Inventory = '{"schemaVersion":1,"editmode":["SmallArena.Tests.Example.One"],"playmode":["SmallArena.Tests.Example.One"]}'; ExactInventory = $true; Diagnostic = 'Unlisted project tests' },
    @{ Name = 'corrupt inventory rejected'; Xml = $valid; Inventory = '{broken'; Diagnostic = 'Malformed Unity test inventory' },
    @{ Name = 'missing inventory file rejected'; Xml = $valid; MissingInventory = $true; Diagnostic = 'Missing Unity test inventory' },
    @{ Name = 'sharded disjoint union passes inventory'; Shards = @((Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Shard.A" result="Passed" />'), (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Shard.B" result="Passed" />')); Inventory = '{"schemaVersion":1,"editmode":[],"playmode":["SmallArena.Tests.Shard.A","SmallArena.Tests.Shard.B"]}'; ExactInventory = $true; Min = 2; ProjectMin = 2; Pass = $true },
    @{ Name = 'sharded duplicate project test rejected'; Shards = @((Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Shard.A" result="Passed" />'), (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Shard.A" result="Passed" />')); Min = 2; ProjectMin = 2; Diagnostic = 'Duplicate project tests across shards' },
    @{ Name = 'sharded missing test rejected by inventory'; Shards = @((Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Shard.A" result="Passed" />'), (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Shard.B" result="Passed" />')); Inventory = '{"schemaVersion":1,"editmode":[],"playmode":["SmallArena.Tests.Shard.A","SmallArena.Tests.Shard.B","SmallArena.Tests.Shard.C"]}'; Min = 2; ProjectMin = 2; Diagnostic = 'Missing expected project tests' }
)
$fixtures += @{ Name = 'unregistered fixture caught by complement shard and exact gate'; Shards = @((Report -Cases $pass), (Report -Cases '<test-case fullname="SmallArena.Tests.Unregistered.NewTest" result="Passed" />')); Inventory = '{"schemaVersion":1,"editmode":[],"playmode":["SmallArena.Tests.Example.One"]}'; ExactInventory = $true; Diagnostic = 'Unlisted project tests' }
$ipv6Case = 'SmallArena.Tests.PlayMode.OnlineDirectoryIntegrationTests.PackagedJson_UsesPublicUrlValidation_AndMalformedConfigDisablesOnline("{\"directoryUrl\":\"https://[2001:db8::1]:8443\"}","https://[2001:db8::1]:8443")'
$ipv6EscapedXml = [Security.SecurityElement]::Escape($ipv6Case)
$ipv6Json = $ipv6Case | ConvertTo-Json
$fixtures += @{ Name = 'parameterized IPv6 and port case passes exact sharded inventory'; Shards = @((Report -Cases $pass), (Report -Cases "<test-case fullname=`"$ipv6EscapedXml`" result=`"Passed`" />")); Inventory = "{`"schemaVersion`":1,`"editmode`":[],`"playmode`":[`"SmallArena.Tests.Example.One`",$ipv6Json]}"; ExactInventory = $true; Min = 2; ProjectMin = 2; Pass = $true }
$fixtures += @{ Name = 'unlisted parameterized IPv6 and port case rejected by exact gate'; Shards = @((Report -Cases $pass), (Report -Cases "<test-case fullname=`"$ipv6EscapedXml`" result=`"Passed`" />")); Inventory = '{"schemaVersion":1,"editmode":[],"playmode":["SmallArena.Tests.Example.One"]}'; ExactInventory = $true; Min = 2; ProjectMin = 2; Diagnostic = 'Unlisted project tests' }
$shardChecks = 0
$failed = 0
try {
    foreach ($fixture in $fixtures) {
        foreach ($platform in @('editmode', 'playmode')) {
            $path = Join-Path $scratch ($platform + '-results.xml')
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
            if ($fixture.Missing -eq $platform) { continue }
            if ($fixture.Directory -and $platform -eq 'editmode') { New-Item -ItemType Directory -Path $path | Out-Null; continue }
            $xml = if ($fixture.ContainsKey('Xml')) { $fixture.Xml } else { $valid }
            if ($fixture.CorruptSecond -and $platform -eq 'playmode') { $xml = '<broken' }
            [IO.File]::WriteAllText($path, $xml)
        }
        $invPath = Join-Path $scratch 'inventory.json'
        if (Test-Path -LiteralPath $invPath) { Remove-Item -LiteralPath $invPath -Force }
        if ($fixture.Inventory) { [IO.File]::WriteAllText($invPath, $fixture.Inventory) }
        $shardPaths = @()
        if ($fixture.Shards) {
            for ($si = 0; $si -lt $fixture.Shards.Count; $si++) {
                $sp = Join-Path $scratch ("shard-$si.xml")
                [IO.File]::WriteAllText($sp, $fixture.Shards[$si])
                $shardPaths += $sp
            }
        }
        $minimum = if ($fixture.ContainsKey('Min')) { $fixture.Min } else { 1 }
        try {
            $ErrorActionPreference = 'Continue'
            $cli = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $validator)
            if ($fixture.Shards) {
                $quotedShards = ($shardPaths | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ','
                $cmd = "& '" + $validator.Replace("'", "''") + "' -XmlPaths @($quotedShards) -ShardPlatform playmode -MinPassedCount $minimum"
                if ($fixture.ProjectMin) { $cmd += " -MinProjectPassedCount $($fixture.ProjectMin)" }
                if ($fixture.Inventory) { $cmd += " -InventoryPath '" + $invPath.Replace("'", "''") + "'" }
                if ($fixture.ExactInventory) { $cmd += ' -RequireExactInventory' }
                $cli = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-Command', $cmd)
            } else {
                if ($fixture.Legacy) { $cli += @('-XmlPath', (Join-Path $scratch 'editmode-results.xml')) }
                else { $cli += @('-ResultsRoot', $scratch) }
                $cli += @('-MinPassedCount', $minimum)
                if ($fixture.ProjectMin) { $cli += @('-MinProjectPassedCount', $fixture.ProjectMin) }
                if ($fixture.Prefix) { $cli += @('-AllowedVendorSkipPrefixes', $fixture.Prefix) }
                if ($fixture.ContainsKey('Budget')) { $cli += @('-MaxVendorSkippedCount', $fixture.Budget) }
                if ($fixture.NotOlderThanUtc) { $cli += @('-NotOlderThanUtc', $fixture.NotOlderThanUtc) }
                if ($fixture.Inventory) { $cli += @('-InventoryPath', $invPath) }
                if ($fixture.MissingInventory) { $cli += @('-InventoryPath', (Join-Path $scratch 'does-not-exist.json')) }
                if ($fixture.ExactInventory) { $cli += '-RequireExactInventory' }
                if ($fixture.OptionalReason) {
                    $command = "& '" + $validator.Replace("'", "''") + "' -XmlPath '" + (Join-Path $scratch 'editmode-results.xml').Replace("'", "''") + "' -RequireSkipReason `$false"
                    $cli = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-Command', $command)
                }
            }
            $messages = @(& $engine @cli 2>&1)
            $code = $LASTEXITCODE
        } finally { $ErrorActionPreference = 'Stop' }
        $expected = if ($fixture.Pass) { $code -eq 0 } else { $code -eq 1 -and ($messages -join "`n") -like ('*' + $fixture.Diagnostic + '*') }
        if (-not $expected) { $failed++; Write-Output "FAIL: $($fixture.Name) (exit=$code)`n$($messages -join "`n")" }
        else { Write-Output "PASS: $($fixture.Name) (exit=$code)" }
    }
    # Exercise Unity's native positive/!negative group-filter semantics with an unknown fixture.
    $filterTool = Join-Path $PSScriptRoot 'Get-UnityPlayModeShardFilter.ps1'
    $filterInventory = Join-Path $scratch 'filter-inventory.json'
    $known = @('SmallArena.Tests.PlayMode.A.One', 'SmallArena.Tests.PlayMode.B.Two', 'SmallArena.Tests.PlayMode.C.Three', $ipv6Case)
    [IO.File]::WriteAllText($filterInventory, (@{ schemaVersion = 1; editmode = @(); playmode = $known } | ConvertTo-Json))
    $universe = $known + @('SmallArena.Tests.PlayMode.Unregistered.NewTest', 'SmallArena.Tests.PlayMode.A_Extra.NewTest', 'SmallArena.Tests.PlayMode.A.NewMethod', 'Unity.Package.VendorTest')
    foreach ($count in @(1, 2, 3)) {
        $shardChecks++
        $assignments = @{}
        foreach ($name in $universe) { $assignments[$name] = 0 }
        for ($index = 1; $index -le $count; $index++) {
            $filter = & $filterTool -ShardIndex $index -ShardCount $count -InventoryPath $filterInventory
            $parts = @($filter -split ';')
            foreach ($name in $universe) {
                $positive = @($parts | Where-Object { -not $_.StartsWith('!') })
                $negative = @($parts | Where-Object { $_.StartsWith('!') })
                $included = $positive.Count -eq 0 -or @($positive | Where-Object { $name -cmatch $_ }).Count -gt 0
                $excluded = @($negative | Where-Object { $name -cmatch $_.Substring(1) }).Count -gt 0
                if ($included -and -not $excluded) { $assignments[$name]++ }
            }
        }
        $bad = @($universe | Where-Object { $assignments[$_] -ne 1 })
        if ($bad.Count -gt 0) { $failed++; Write-Output "FAIL: shard partition $count (missing/duplicate: $($bad -join ', '))" }
        else { Write-Output "PASS: shard partition $count covers known, unregistered, alias-prefix and vendor tests exactly once" }
    }
    # Verify Update-UnityTestInventory.ps1 cannot silently swap a removed test for a new test or accept project skips.
    $updater = Join-Path $PSScriptRoot 'Update-UnityTestInventory.ps1'
    $invFile = Join-Path $scratch 'updater-inv.json'
    [IO.File]::WriteAllText($invFile, '{"schemaVersion":1,"editmode":["SmallArena.Tests.Example.A"],"playmode":["SmallArena.Tests.Example.P"]}', [Text.UTF8Encoding]::new($false))
    $swapDir = Join-Path $scratch 'swap'
    New-Item -ItemType Directory -Path $swapDir -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $swapDir 'editmode-results.xml'), (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Example.B" result="Passed" />'))
    [IO.File]::WriteAllText((Join-Path $swapDir 'playmode-results.xml'), (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Example.P" result="Passed" />'))
    $skipDir = Join-Path $scratch 'skip'
    New-Item -ItemType Directory -Path $skipDir -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $skipDir 'editmode-results.xml'), (Report 'total="2" passed="1" failed="0" inconclusive="0" skipped="1"' '<test-case fullname="SmallArena.Tests.Example.A" result="Passed" /><test-case fullname="SmallArena.Tests.Example.S" result="Skipped" />'))
    [IO.File]::WriteAllText((Join-Path $skipDir 'playmode-results.xml'), (Report 'total="1" passed="1" failed="0" inconclusive="0" skipped="0"' '<test-case fullname="SmallArena.Tests.Example.P" result="Passed" />'))
    foreach ($check in @(
        @{ Name = 'updater rejects swap-removal'; Dir = $swapDir; Diag = 'Refusing to remove' },
        @{ Name = 'updater rejects project skip'; Dir = $skipDir; Diag = 'Skipped project tests' }
    )) {
        try {
            $ErrorActionPreference = 'Continue'
            $out = @(& $engine -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $updater -ResultsRoot $check.Dir -InventoryPath $invFile 2>&1)
            $uCode = $LASTEXITCODE
        } finally { $ErrorActionPreference = 'Stop' }
        if ($uCode -ne 1 -or ($out -join "`n") -notlike ('*' + $check.Diag + '*')) {
            $failed++; Write-Output "FAIL: $($check.Name) (exit=$uCode)`n$($out -join "`n")"
        } else { Write-Output "PASS: $($check.Name) (exit=$uCode)" }
    }
} finally {
    # Only this invocation's newly created temporary directory is ever removed.
    $resolved = [IO.Path]::GetFullPath($scratch)
    if ((Split-Path -Parent $resolved) -ne [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)) { throw 'Unsafe temporary cleanup path.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
$totalChecks = $fixtures.Count + 2 + $shardChecks
Write-Output "XML validator regression: total=$totalChecks, passed=$($totalChecks - $failed), failed=$failed; $($PSVersionTable.PSVersion)"
if ($failed -gt 0) { exit 1 }
exit 0
