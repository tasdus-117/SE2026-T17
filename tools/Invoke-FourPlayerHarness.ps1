param(
    [string]$Player = 'TestResults/FourPlayerHarness/ValidationProject/Builds/WindowsStandalone/SmallArena.exe',
    [ValidateRange(1, 10)][int]$Rounds = 3,
    [ValidateRange(0, 65535)][int]$Port = 0,
    [ValidateRange(60, 3600)][int]$TimeoutSeconds = 900,
    [ValidateRange(5, 180)][int]$StepTimeoutSeconds = 90,
    [ValidateSet('ThreeRounds','TimeoutTie','Reconnect','SprintEnvironment')][string]$Scenario = 'ThreeRounds',
    [string]$ExpectedCommit = '',
    [string]$LoadEvidenceRoot = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'FourPlayerHarnessChecks.ps1')
if ($env:OS -ne 'Windows_NT') { throw 'Infrastructure: standalone harness requires Windows 10+/Server 2016+.' }
if (-not ('SmallArena.Tools.FourPlayerProcessJob' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'FourPlayerProcessJob.cs') }
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ExpectedCommit)) { $ExpectedCommit = 'HEAD' }
$ExpectedCommit = (& git -C $root rev-parse ($ExpectedCommit + '^{commit}')).Trim()
if ($LASTEXITCODE -ne 0 -or $ExpectedCommit -notmatch '^[a-f0-9]{40}$') { throw 'Infrastructure: invalid expected source commit.' }
$playerPath = [IO.Path]::GetFullPath((Join-Path $root $Player))
$buildDirectory = Split-Path -Parent $playerPath
$identity = Read-FourPlayerJson (Join-Path $buildDirectory 'four-player-build.json')
$protocol = Get-FourPlayerProtocolVersion (Join-Path $root 'Assets/_Project/Scripts/Shared/Protocol/ReconnectContracts.cs')
Assert-FourPlayerProtocol $identity $null $protocol
if (-not $identity.Instrumented -or $identity.Commit -ne $ExpectedCommit) { throw 'Infrastructure: missing/mismatched instrumented build identity; rebuild.' }
$binaryHash = (Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($binaryHash -ne $identity.BinarySHA256 -or (Get-FourPlayerContentHash $buildDirectory) -ne $identity.ContentSHA256) { throw 'Infrastructure: executable/data content hashes do not match the build identity.' }
$run = [guid]::NewGuid().ToString('N')
$directory = Join-Path $root ('TestResults/FourPlayerHarness/Runs/' + $run)
if (-not [string]::IsNullOrWhiteSpace($LoadEvidenceRoot)) {
    $loadRoot = [IO.Path]::GetFullPath((Join-Path $root 'TestResults/Load')).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $evidencePath = if ([IO.Path]::IsPathRooted($LoadEvidenceRoot)) { $LoadEvidenceRoot } else { Join-Path $root $LoadEvidenceRoot }
    $evidenceRoot = [IO.Path]::GetFullPath($evidencePath).TrimEnd('\', '/')
    if (-not $evidenceRoot.StartsWith($loadRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Infrastructure: load evidence must remain inside TestResults/Load.' }
    $directory = Join-Path $evidenceRoot $run
}
Assert-FourPlayerStorage ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($directory)).AvailableFreeSpace)
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$socket = New-Object Net.Sockets.UdpClient(0)
if ($Port -eq 0) { $Port = $socket.Client.LocalEndPoint.Port }
$socket.Dispose()
function Assert-PortReleased {
    $udp = New-Object Net.Sockets.UdpClient([Net.Sockets.AddressFamily]::InterNetwork)
    try { $udp.Client.ExclusiveAddressUse = $true; $udp.Client.Bind((New-Object Net.IPEndPoint([Net.IPAddress]::Any, $Port))) }
    finally { $udp.Dispose() }
}
Assert-PortReleased
$workers = @{}; $commands = @{}; $seen = @{}; $streams = @{}; $frameCaches = @{}; $observations = New-Object Collections.Generic.List[object]
$summary = [ordered]@{ Run = $run; Commit = $ExpectedCommit; BinarySHA256 = $binaryHash; ContentSHA256 = $identity.ContentSHA256;
    BuildToolingSHA256 = $identity.ToolingSHA256; Oracle = $identity.Oracle; TelemetryVersion = $identity.TelemetryVersion; SampleIntervalSeconds = .1; ReconnectProtocol = $protocol; Topology = 'Not established'; IntendedTopology = '1 host + 3 independent Guest clients; localhost KCP LAN challenge'; EstablishedPeerCount = 0;
    Port = $Port; Scenario = $Scenario; RoundsRequested = $(if ($Scenario -eq 'ThreeRounds') { $Rounds } else { 1 }); RoundsCompleted = 0; Result = 'Failed'; FailureCategory = ''; Error = ''; Cleanup = $false; Workers = @(); Observations = @() }
$summary.RunnerSources = @('Invoke-FourPlayerHarness.ps1','FourPlayerHarnessChecks.ps1','FourPlayerProcessJob.cs','Test-InvokeFourPlayerHarness.ps1') |
    ForEach-Object { @{ File = ('tools/' + $_); SHA256 = (Get-FileHash (Join-Path $PSScriptRoot $_) -Algorithm SHA256).Hash.ToLowerInvariant() } }
$sourceArchive = Join-Path $directory 'runner-source'; New-Item -ItemType Directory -Path $sourceArchive | Out-Null
foreach ($entry in $summary.RunnerSources) { Copy-Item -LiteralPath (Join-Path $root $entry.File) -Destination (Join-Path $sourceArchive (Split-Path -Leaf $entry.File)) }
$buildSourceArchive = Join-Path $directory 'build-source'; New-Item -ItemType Directory -Path $buildSourceArchive | Out-Null
foreach ($entry in $identity.ToolingFiles) {
    $source = Join-Path $root $entry.File
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() -ne $entry.SHA256) { throw 'Infrastructure: build instrumentation sources changed; rebuild before running.' }
    Copy-Item -LiteralPath $source -Destination (Join-Path $buildSourceArchive (Split-Path -Leaf $source))
}
$identity | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $directory 'build-identity.json') -Encoding UTF8
$watch = [Diagnostics.Stopwatch]::StartNew()
$job = New-Object SmallArena.Tools.FourPlayerProcessJob($TimeoutSeconds)
function Frame([int]$Id) {
    $prefix = Join-Path $directory ("stream-$Id-")
    if (-not $streams.ContainsKey($Id)) { $streams[$Id] = @{}; $frameCaches[$Id] = @{} }
    $frame = Read-FourPlayerSegments $prefix $streams[$Id]
    if ($null -ne $frame) {
        if ($frame.run -ne $run -or $frame.commit -ne $ExpectedCommit -or $frame.tooling -ne $identity.ToolingSHA256 -or $frame.process -ne $workers[$Id].Id) { throw "Infrastructure: stale/wrong worker identity $Id" }
        Assert-FourPlayerProtocol $identity $frame $protocol
        if ($Id -eq 0) { Assert-FourPlayerWorldWeapons $frame }
        if ($frame.fault) {
            $kind = if ($frame.fault.StartsWith('Infrastructure:')) { 'Infrastructure' } else { 'Product' }
            throw "${kind}: worker $Id reported $($frame.fault)"
        }
        $sourceFile = Get-Item -LiteralPath ($prefix + $streams[$Id].Segment + '.jsonl')
        if (((Get-Date).ToUniversalTime() - $sourceFile.LastWriteTimeUtc).TotalSeconds -gt 10) { throw "Infrastructure: worker $Id artifact stream is stale." }
        if (-not $seen.ContainsKey($Id) -or $frame.sequence -gt $seen[$Id]) {
            $seen[$Id] = $frame.sequence
            $frame | ConvertTo-Json -Compress -Depth 8 | Add-Content -LiteralPath (Join-Path $directory ("observed-$Id.jsonl"))
        }
    }
    return Resolve-FourPlayerFrame $frameCaches[$Id] $frame $watch.Elapsed.TotalSeconds
}
function Actor([int]$Observer, [int]$Slot) { $f = Frame $Observer; if ($null -ne $f) { return @($f.actors | Where-Object slot -eq $Slot)[0] } }
function Wait-State([string]$Label, [scriptblock]$Predicate, [string]$Category = 'Product', [int]$DeadlineSeconds = $StepTimeoutSeconds) {
    $step = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        Assert-FourPlayerDeadline $watch.Elapsed.TotalSeconds $TimeoutSeconds $job.TimedOut
        foreach ($id in $workers.Keys) {
            if ($workers[$id].HasExited) {
                $logs = @("player-$id.log", "player-$id.stderr.log") | ForEach-Object { $p = Join-Path $directory $_; if (Test-Path -LiteralPath $p) { [IO.File]::ReadAllText($p) } }
                $kind = Get-FourPlayerFailureCategory ($logs -join "`n")
                throw "${kind}: worker $id exited early ($($workers[$id].ExitCode)); step=$Label; inspect its player/stderr logs."
            }
        }
        if (& $Predicate) { Write-Host "PASS: $Label"; return }
        if ($step.Elapsed.TotalSeconds -ge $DeadlineSeconds) {
            $available = @($workers.Keys | ForEach-Object { Frame $_ } | Where-Object { $null -ne $_ }).Count
            $kind = if ($available -lt $workers.Count) { 'Infrastructure' } else { $Category }
            throw "${kind}: step timeout: $Label; fresh worker snapshots=$available/$($workers.Count); inspect $directory"
        }
        Start-Sleep -Milliseconds 100
    }
}
function Send([int]$Id, [string]$Action, [hashtable]$Fields = @{}, [bool]$SkipAcknowledgement = $false) {
    if ($Action -eq 'arrange' -and ($null -eq $Fields['slot'] -or $Fields['slot'] -notin @(1,2,3))) { throw 'Infrastructure: combat fixture requires an explicitly observed non-host slot.' }
    if ($Action -eq 'arrange' -and -not $Fields.ContainsKey('distance')) { $Fields['distance'] = 1.2 }
    if ($Action -eq 'loot' -and ($null -eq $Fields['slot'] -or $Fields['slot'] -notin @(0,1,2,3) -or -not $Fields['netId'])) { throw 'Infrastructure: pickup fixture requires owner slot and exact netId.' }
    if (-not $commands.ContainsKey($Id)) { $commands[$Id] = 0 }
    $commands[$Id]++
    $payload = @{ sequence = $commands[$Id]; action = $Action }
    foreach ($key in $Fields.Keys) { $payload[$key] = $Fields[$key] }
    $path = Join-Path $directory ("command-$Id-$($commands[$Id]).json")
    Write-FourPlayerJson $path $payload
    $payload | ConvertTo-Json -Compress | Add-Content -LiteralPath (Join-Path $directory ("commands-$Id.jsonl"))
    if (-not $SkipAcknowledgement) { Wait-State "worker $Id acknowledged $Action" { $f = Frame $Id; $null -ne $f -and $f.command -eq $commands[$Id] } }
}
function Converge([string]$Phase) {
    Wait-State "four observers converge: $Phase" {
        $frames = @(0..3 | ForEach-Object { Frame $_ } | Where-Object { $null -ne $_ })
        try { Assert-FourPlayerConvergence $frames $Phase; return $true }
        catch { if ($_.Exception.Message.StartsWith('Not converged:')) { return $false }; throw }
    }
    $frames = @(0..3 | ForEach-Object { Frame $_ }); $clock = $frames | Measure-Object clock -Minimum -Maximum
    $observations.Add(@{ Phase = $Phase; Session = $frames[0].session; ClockSpread = $clock.Maximum - $clock.Minimum; Frames = $frames })
}
function Lobby {
    Wait-State 'four lobby slots, no avatars/score/feed, all Not Ready' {
        @((0..3 | ForEach-Object { Frame $_ }) | Where-Object { $null -ne $_ -and $_.scene -eq 'MainMenu' -and $_.room -eq 'Waiting' -and $_.members.Count -eq 4 -and
            @($_.members | Where-Object IsReady).Count -eq 0 -and $_.avatars -eq 0 -and $_.identities -eq 0 -and $_.scores.Count -eq 0 -and $_.feedCount -eq 0 -and $_.loot.Count -eq 0 -and $_.actions.Count -eq 0 }).Count -eq 4
    }
}
function Start-Round {
    foreach ($id in 0..3) { Send $id 'ready' }
    Wait-State 'all four players Ready' { @((Frame 0).members | Where-Object IsReady).Count -eq 4 }
    Send 0 'start'
    Wait-State 'four avatars entered arena' { @((0..3 | ForEach-Object { Frame $_ }) | Where-Object { $_.scene -eq 'Arena_MVP' -and $_.avatars -eq 4 }).Count -eq 4 }
    Converge 'Countdown'
    if ((Frame 0).prepDuration -ne 10 -or (Frame 0).stageIndex -ne 0 -or (Frame 0).lootCount -ne 0) { throw 'Product: staged match must start with unarmed island and 10s preparation.' }
    Converge 'InProgress'
    $startFrame = Frame 0
    if ($startFrame.stageCount -gt 1 -and $Scenario -ne 'SprintEnvironment') {
        throw 'Infrastructure: legacy combat/timeout/reconnect oracle is not a five-stage acceptance oracle; use SprintEnvironment for the resource benchmark. Full staged scenario migration remains required.'
    }
    $script:roundStartFrame = @{ server = $startFrame.server; session = $startFrame.session; phase = $startFrame.phase; now = $startFrame.now; clock = $startFrame.clock }
    Wait-State 'all four participants Alive and can act' { @((Frame 0).actors | Where-Object { $_.canAct -and $_.hp -eq 10 }).Count -eq 4 }
    Start-Sleep -Milliseconds 1100 # Baseline spawn protection is 1 second; do not bypass it.
}
function Pickup([int]$Worker, [int]$Slot, [uint32]$NetId, [string]$Weapon, [int]$Uses, [double]$Deadline = -1) {
    Send 0 'loot' @{ slot = $Slot; netId = $NetId }
    Wait-State 'pickup owner within replicated interaction radius' {
        $f = Frame $Worker; $a = Actor $Worker $Slot; $item = @($f.loot | Where-Object netId -eq $NetId)[0]
        $null -ne $a -and $null -ne $item -and -not $item.flying -and -not $item.bullet -and
            [Math]::Pow($a.x - $item.position.x,2) + [Math]::Pow($a.y - $item.position.y,2) + [Math]::Pow($a.z - $item.position.z,2) -le 2.25
    }
    Send $Worker 'pickup' @{ netId = $NetId }
    Wait-State 'selected item consumed; finite weapon replicated to four observers' {
        @((0..3 | ForEach-Object { Frame $_ }) | Where-Object {
            @($_.loot | Where-Object netId -eq $NetId).Count -eq 0 -and
            @($_.actors | Where-Object { $_.slot -eq $Slot -and $_.hasWeapon -and $_.weapon -eq $Weapon -and
                $(if ($Weapon -eq 'Ranged') { $_.ammo } else { $_.durability }) -eq $Uses }).Count -eq 1 }).Count -eq 4
    }
    if ($Deadline -ge 0) {
        Wait-State 'recovery preserves cooldown deadline' {
            $a = Actor 0 $Slot; [Math]::Abs($a.cooldown - [Math]::Max(0, $Deadline - (Frame 0).now)) -le .15
        }
    }
}
function Hit([int]$VictimSlot, [int]$ExpectedHp, [long]$ExpectedDamage, [string]$Action = 'aimed') {
    Wait-State 'host accepted-attack deadline elapsed' { (Actor 0 0).cooldown -le 0 }
    Send 0 $Action @{ moveZ = 1 }
    Wait-State "authoritative $Action HP=$ExpectedHp damage=$ExpectedDamage on four observers" {
        @((0..3 | ForEach-Object { Frame $_ }) | Where-Object {
            @($_.actors | Where-Object { $_.slot -eq $VictimSlot -and $_.hp -eq $ExpectedHp }).Count -eq 1 -and
            @($_.scores | Where-Object { $_.slot -eq 0 -and $_.damage -eq $ExpectedDamage }).Count -eq 1 }).Count -eq 4
    }
}
function Observe-Impact([bool]$Thrown, [uint32]$TargetId) {
    Wait-State 'all observers received one matching launch/impact event' {
        $launch = @((Frame 0).actions | Where-Object { -not $_.impact -and $_.actor -eq (Actor 0 0).netId -and $_.thrown -eq $Thrown } | Select-Object -Last 1)[0]
        if ($null -eq $launch) { return $false }
        @((0..3 | ForEach-Object { Frame $_ }) | Where-Object {
            @($_.actions | Where-Object { $_.actor -eq $launch.actor -and $_.life -eq $launch.life -and $_.generation -eq $launch.generation -and
                $_.sequence -eq $launch.sequence -and $_.impact -and $_.target -eq $TargetId -and $_.damage -eq 1 }).Count -eq 1 }).Count -eq 4
    }
}
try {
    foreach ($id in 0..3) {
        $arguments = '-batchmode -nographics -silent-crashes --four-player-harness ' + $id + ' --four-results "' + $directory + '" --four-run ' + $run +
            ' --four-port ' + $Port + ' --arena-port ' + $Port + ' --four-max-runtime ' + $TimeoutSeconds + ' -logFile "' + (Join-Path $directory ("player-$id.log")) + '"'
        if ($id -gt 0) { $arguments += ' --four-code ' + (Frame 0).roomCode }
        $workers[$id] = $job.Start($playerPath, $arguments, $buildDirectory, (Join-Path $directory ("player-$id.stdout.log")), (Join-Path $directory ("player-$id.stderr.log")))
        $summary.Workers += @{ Role = $id; PID = $workers[$id].Id; Executable = $playerPath; Arguments = $arguments }
        Wait-State "process $id joined through MainMenu" { $f = Frame $id; $null -ne $f -and $f.connected -and $f.scene -eq 'MainMenu' -and $f.members.Count -eq $id + 1 } 'Infrastructure'
        $summary.EstablishedPeerCount = $id + 1
    }
    $summary.Topology = $summary.IntendedTopology
    Wait-State 'client ownership slot observed before fixture commands' { (Frame 1).localSlot -in @(1,2,3) }
    $victimSlot = (Frame 1).localSlot
    if ($victimSlot -eq 0) { throw 'Product: client owns host slot.' }
    $needTeardownRound = $true
    if ($Scenario -eq 'ThreeRounds') {
    for ($round = 1; $round -le $Rounds; $round++) {
        Lobby; Start-Round
        # Freeze ownership only after the complete roster and match baseline have converged.
        $victimSlot = (Frame 1).localSlot
        if ($victimSlot -notin @(1,2,3)) { throw 'Product: invalid client participant binding.' }
        if (@((Frame 0).scores | Where-Object { $_.kills -ne 0 -or $_.deaths -ne 0 -or $_.damage -ne 0 -or $_.life -ne 1 }).Count) { throw 'Product: new round retained old score/life.' }
        if (@((Frame 0).actors | Where-Object { $_.hasWeapon -or $_.ammo -ne 0 -or $_.durability -ne 0 -or -not $_.bindingReady }).Count) { throw 'Product: new round retained loadout or a closed baseline barrier.' }
        Wait-State 'initial Slipper, FishGun and Broom on all observers' {
            @((0..3 | ForEach-Object { Frame $_ }) | Where-Object { Test-FourPlayerInitialWeapons $_ }).Count -eq 4
        }
        $initial = (Frame 0).loot
        Pickup 1 $victimSlot (@($initial | Where-Object kind -eq 'DamageBuff')[0].netId) 'Melee' 12
        Pickup 0 0 (@($initial | Where-Object kind -eq 'RangedWeapon')[0].netId) 'Ranged' 12
        Send 0 'arrange' @{ slot = $victimSlot }
        for ($use = 1; $use -le 12; $use++) {
            Wait-State 'slipper cooldown elapsed' { (Actor 1 $victimSlot).cooldown -le 0 }
            Send 1 'aimed' @{ moveZ = 1 }
            Wait-State "slipper accepted miss $use consumes one finite use" {
                @((0..3 | ForEach-Object { Frame $_ }) | Where-Object {
                    @($_.actors | Where-Object { $_.slot -eq $victimSlot -and $_.durability -eq 12 - $use -and $_.hasWeapon -eq ($use -lt 12) }).Count -eq 1 }).Count -eq 4
            }
        }
        if (@((Frame 0).actors | Where-Object hp -ne 10).Count -or @((Frame 0).scores | Where-Object damage -ne 0).Count) { throw 'Product: slipper miss fixture damaged a participant.' }
        Hit $victimSlot 9 1; Observe-Impact $false (Actor 0 $victimSlot).netId
        Wait-State 'accepted bullet consumes one round' { (Actor 0 0).ammo -eq 11 }
        Hit $victimSlot 8 2 'throw'; Observe-Impact $true (Actor 0 $victimSlot).netId
        Wait-State 'gun throw settles and removes equipped weapon' {
            -not (Actor 0 0).hasWeapon -and @((Frame 0).loot | Where-Object { $_.dropped -and -not $_.flying -and $_.actor -eq (Actor 0 0).netId }).Count -eq 1
        }
        $drop = @((Frame 0).loot | Where-Object { $_.dropped -and $_.actor -eq (Actor 0 0).netId })[0]
        if ($drop.ammo -ne 11) { throw 'Product: thrown gun lost or refilled its remaining ammunition.' }
        Pickup 0 0 $drop.netId 'Ranged' 11 $drop.deadline
        $emptyGunChecked = $false
        for ($kill = 1; $kill -le 5; $kill++) {
            Send 0 'arrange' @{ slot = $victimSlot }
            $life = (Actor 0 $victimSlot).life
            $hp = (Actor 0 $victimSlot).hp
            while ($hp -gt 0) {
                $weapon = Actor 0 0; $action = 'aimed'
                if ($weapon.hasWeapon -and $weapon.weapon -eq 'Ranged' -and $weapon.ammo -eq 0) {
                    Wait-State 'empty gun cooldown elapsed' { (Actor 0 0).cooldown -le 0 }
                    $before = (Frame 0).actionCount
                    Send 0 'aimed' @{ moveZ = 1 }; Start-Sleep -Milliseconds 300
                    if ((Frame 0).actionCount -ne $before -or (Actor 0 $victimSlot).hp -ne $hp -or -not (Actor 0 0).hasWeapon -or (Actor 0 0).cooldown -gt 0) { throw 'Product: empty gun fired, unequipped or consumed cooldown.' }
                    $emptyGunChecked = $true; $action = 'throw'
                }
                Hit $victimSlot ($hp - 1) (($kill - 1) * 10 + 11 - $hp) $action
                if ($weapon.hasWeapon -and $weapon.ammo -gt 0) {
                    $remaining = $weapon.ammo - 1
                    Wait-State 'one accepted shot spends exactly one round on all observers' {
                        @((0..3 | ForEach-Object { Actor $_ 0 }) | Where-Object { $_.ammo -eq $remaining -and $_.hasWeapon }).Count -eq 4
                    }
                }
                $hp--
            }
            if ($kill -lt 5) {
                Wait-State 'new life restored to HP10/base1' { $a = Actor 1 $victimSlot; $null -ne $a -and $a.life -gt $life -and $a.lifeState -eq 'Alive' -and $a.hp -eq 10 -and $a.damage -eq 1 }
                if ((Actor 0 $victimSlot).hasWeapon) { throw 'Product: respawn retained a previous-life weapon.' }
                Start-Sleep -Milliseconds 1100
                Converge 'InProgress'
                if ($kill -eq 4) {
                    Wait-State 'periodic replenishment reaches four world weapons' { (Frame 0).lootCount -eq 4 }
                    $fresh = @((Frame 0).freshSpawns | Sort-Object firstSeen)
                    # The first three fresh weapons are initial placement, not 30s renewals.
                    for ($i = 3; $i -lt $fresh.Count; $i++) {
                        if ($fresh[$i].firstSeen - $fresh[$i - 1].firstSeen -lt 29.85) { throw 'Product: fresh replenishment interval is below 30s beyond sampling tolerance.' }
                    }
                    $freshCount = $fresh.Count; $renewalAt = $fresh[-1].firstSeen + 30.6
                    Wait-State 'full map remains capped through the next renewal deadline' { (Frame 0).now -ge $renewalAt }
                    if ((Frame 0).lootCount -ne 4 -or (Frame 0).freshSpawns.Count -ne $freshCount) { throw 'Product: replenishment exceeded cap or replaced a full-map item.' }
                    Converge 'InProgress'
                }
            }
        }
        if (-not $emptyGunChecked) { throw 'Infrastructure: finite-ammo scenario did not execute.' }
        Converge 'Ended'
        foreach ($id in 0..3) { Assert-FourPlayerFinalScores (Frame $id) $victimSlot }
        $idleSlot = (Frame 2).localSlot; $frozen = Actor 0 $idleSlot
        Send 2 'move' @{ moveX = 1; moveZ = 0; seconds = .3 }
        Send 0 'attack'; Start-Sleep -Milliseconds 400
        $afterFreeze = Actor 0 $idleSlot
        if ([Math]::Abs($afterFreeze.x - $frozen.x) -gt .05 -or [Math]::Abs($afterFreeze.z - $frozen.z) -gt .05) { throw 'Product: movement escaped Ended freeze.' }
        Assert-FourPlayerFinalScores (Frame 0) $victimSlot
        $summary.RoundsCompleted = $round
        Write-Host "PASS: complete round $round; host 5 kills/50 damage; victory/defeat and rankings agree."
        Lobby
    }
    } elseif ($Scenario -eq 'TimeoutTie') {
        Lobby; Start-Round
        Wait-State 'separate unchanged 180s timeout ends no-combat match' { (Frame 0).phase -eq 'Ended' } -DeadlineSeconds 190
        $terminal = Frame 0
        Assert-FourPlayerTimeoutDuration $roundStartFrame $terminal
        Converge 'Ended'
        foreach ($id in 0..3) { Assert-FourPlayerTimeoutTie (Frame $id) }
        $summary.RoundsCompleted = 1
        $observations.Add(@{ Label = 'TimeoutTie'; Expected = '180s; all zero; ranks slots0,1,2,3; slot0 winner, not Draw'; Start = $roundStartFrame; Terminal = $terminal; Actual = (Frame 0).scores })
        Lobby
    } elseif ($Scenario -eq 'Reconnect') {
        Lobby; Start-Round; $needTeardownRound = $false
        $victimSlot = (Frame 1).localSlot
        Wait-State 'reconnect scenario initial weapons' { Test-FourPlayerInitialWeapons (Frame 0) }
        $initial = (Frame 0).loot
        Pickup 0 0 (@($initial | Where-Object kind -eq 'RangedWeapon')[0].netId) 'Ranged' 12
        Pickup 1 $victimSlot (@($initial | Where-Object kind -eq 'Broom')[0].netId) 'Melee' 12
        Send 0 'arrange' @{ slot = $victimSlot; distance = 10 }
        $before = Actor 0 $victimSlot; $identityBefore = @((Frame 0).scores | Where-Object slot -eq $victimSlot)[0].participantId
        Send 0 'aimed' @{ moveZ = 1 }
        Wait-State 'actual projectile in flight before target transport disconnect' { @((Frame 0).loot | Where-Object bullet).Count -eq 1 -and (Actor 0 $victimSlot).hp -eq 10 }
        $launch = @((Frame 0).actions | Where-Object { -not $_.impact -and -not $_.thrown } | Select-Object -Last 1)[0]
        Send 1 'drop'
        Wait-State 'authoritative retained old binding while matching projectile is still in flight' {
            Test-FourPlayerRetainedFlightCheckpoint (Frame 0) $launch $before
        } 'Infrastructure'
        $observations.Add(@{ Label = 'Authoritative retained-flight ordering checkpoint'; Host = (Frame 0); Launch = $launch })
        Wait-State 'independent client enters normal reconnect flow' { (Frame 1).reconnecting }
        Wait-State 'matching baseline ACK and server commit restore current binding' {
            $f = Frame 1; $a = Actor 1 $victimSlot
            $f.connected -and $f.baselineReady -and -not $f.reconnecting -and -not $f.reconnectFailed -and $null -ne $a -and $a.bindingReady -and $a.generation -gt $before.generation
        }
        Converge 'InProgress'
        Wait-State 'one retained-target projectile impact; same participant/body/life/weapon resources' {
            @((0..3 | ForEach-Object { Frame $_ }) | Where-Object {
                @($_.actors | Where-Object { $_.slot -eq $victimSlot -and $_.netId -eq $before.netId -and $_.life -eq $before.life -and $_.hp -eq 9 -and $_.durability -eq 12 -and $_.hasWeapon }).Count -eq 1 -and
                @($_.scores | Where-Object { $_.slot -eq $victimSlot -and $_.participantId -eq $identityBefore -and $_.deaths -eq 0 }).Count -eq 1 -and
                @($_.scores | Where-Object { $_.slot -eq 0 -and $_.damage -eq 1 -and $_.kills -eq 0 }).Count -eq 1 }).Count -eq 4
        }
        Wait-State 'server and continuously connected clients recorded exactly one flight impact' {
            @((@(0,2,3) | ForEach-Object { Frame $_ }) | Where-Object {
                @($_.actions | Where-Object { $_.impact -and $_.actor -eq $launch.actor -and $_.life -eq $launch.life -and $_.generation -eq $launch.generation -and $_.sequence -eq $launch.sequence -and $_.target -eq $before.netId -and $_.damage -eq 1 }).Count -eq 1 }).Count -eq 3
        }
        Send 0 'arrange' @{ slot = $victimSlot }
        Wait-State 'restored client attack cooldown ready' { (Actor 1 $victimSlot).cooldown -le 0 }
        Send 1 'aimed' @{ moveZ = 1 }
        Wait-State 'fresh owning client attack works after baseline restoration' { (Actor 0 $victimSlot).durability -eq 11 }
        $motionBefore = Actor 0 $victimSlot
        Send 1 'move' @{ moveX = 0; moveZ = 1; seconds = .15 }
        Wait-State 'fresh owning client movement works after baseline restoration' { [Math]::Abs((Actor 0 $victimSlot).z - $motionBefore.z) -gt .2 }
        Wait-State 'restored client stopped' { -not (Frame 1).moveActive }
        Send 0 'arrange' @{ slot = $victimSlot }
        for ($hp = 8; $hp -ge 0; $hp--) { Hit $victimSlot $hp (10 - $hp) }
        Wait-State 'one retained-life death and single host credit' { $f = Frame 0; @($f.scores | Where-Object { $_.slot -eq 0 -and $_.kills -eq 1 -and $_.damage -eq 10 }).Count -eq 1 -and @($f.scores | Where-Object { $_.slot -eq $victimSlot -and $_.deaths -eq 1 }).Count -eq 1 -and $f.feedCount -eq 1 }
        Wait-State 'current-life respawn after reconnect is healthy and unarmed' { $a = Actor 0 $victimSlot; $a.hp -eq 10 -and $a.life -eq $before.life + 1 -and -not $a.hasWeapon }
        Converge 'InProgress'
        $observations.Add(@{ Label = 'Reconnect'; Expected = 'same body/life/resources; one impact; one later death/credit; fresh owning control'; Actual = (Frame 0).scores; ReconnectAttempts = (Frame 1).reconnectAttempts })
    } elseif ($Scenario -eq 'SprintEnvironment') {
        Lobby; Start-Round; $needTeardownRound = $false; $victimSlot = (Frame 1).localSlot
        foreach ($sprinting in @($false,$true)) {
            Send 0 'arrange' @{ slot = $victimSlot; distance = 6 }
            $origin = Actor 0 0
            if ($sprinting -and ($origin.stamina -lt 6 -or $origin.exhausted)) { throw 'Infrastructure: sprint fixture requires sufficient real stamina.' }
            Send 0 'move' @{ moveX = 0; moveZ = 1; seconds = .3; sprint = $sprinting }
            Wait-State 'commanded movement completed' { -not (Frame 0).moveActive }
            Start-Sleep -Milliseconds 350
            $destination = Actor 0 0; $distance = $destination.z - $origin.z
            $expected = if ($sprinting) { 2.4 } else { 1.5 }
            if ([Math]::Abs($distance - $expected) -gt .5) { throw "Product: sprint=$sprinting observed distance=$distance; expected approx $expected for .3s intent" }
            if ($sprinting -and ($destination.stamina -ge $origin.stamina -or $destination.exhausted)) { throw 'Product: short sprint must spend stamina without exhaustion.' }
            $observations.Add(@{ Label = 'Server pose movement'; Sprint = $sprinting; CommandSeconds = .3; ExpectedDistance = $expected; ActualDistance = $distance; StaminaBefore = $origin.stamina; StaminaAfter = $destination.stamina })
        }
        $life = (Actor 0 $victimSlot).life
        Send 0 'fall' @{ slot = $victimSlot }
        Wait-State 'actual production gap fall increments one environmental death without kill credit' { $f = Frame 0; @($f.scores | Where-Object { $_.slot -eq $victimSlot -and $_.deaths -eq 1 }).Count -eq 1 -and @($f.scores | Where-Object { $_.kills -ne 0 -or $_.damage -ne 0 }).Count -eq 0 -and $f.feedCount -eq 1 }
        Wait-State 'environment-death respawn publishes exactly one new healthy life' { $a = Actor 0 $victimSlot; $a.life -eq $life + 1 -and $a.hp -eq 10 }
        Converge 'InProgress'
        $observations.Add(@{ Label = 'Gap fall and respawn'; Expected = 'one environmental death; zero kills/damage; healthy next life'; Actual = (Frame 0).scores })
    }
    # A fourth partial match isolates teardown from the three completed acceptance rounds.
    if ($needTeardownRound) { Start-Round }
    $leavingSlot = (Frame 3).localSlot
    Send 3 'leave'
    Wait-State 'departing client back at MainMenu with no network identities' { $f = Frame 3; -not $f.connected -and $f.scene -eq 'MainMenu' -and $f.identities -eq 0 }
    Wait-State 'host/remaining clients removed departed avatar and retained live match' {
        @((0..2 | ForEach-Object { Frame $_ }) | Where-Object { $_.avatars -eq 3 -and $_.phase -eq 'InProgress' -and $_.members.Count -eq 3 -and
            @($_.actors | Where-Object slot -eq $leavingSlot).Count -eq 0 -and @($_.scores | Where-Object { $_.slot -eq $leavingSlot -and $_.lifeState -eq 'Disconnected' -and -not $_.connected }).Count -eq 1 }).Count -eq 3 -and (Frame 0).serverConnections -eq 3
    }
    $clockBeforeLeave = (Frame 0).clock
    Wait-State 'remaining host clock continues after client leave' { (Frame 0).clock -lt $clockBeforeLeave - .3 }
    Send 0 'leave'
    Wait-State 'host leave returns remaining clients to MainMenu; no singleton session/identity leak' {
        @((0..3 | ForEach-Object { Frame $_ }) | Where-Object { -not $_.connected -and -not $_.server -and $_.scene -eq 'MainMenu' -and $_.identities -eq 0 -and $_.members.Count -eq 0 }).Count -eq 4
    }
    foreach ($id in 0..3) { Send $id 'shutdown' @{} $true }
    foreach ($id in 0..3) {
        if (-not $workers[$id].WaitForExit(15000) -or $workers[$id].ExitCode -ne 0) { throw "Product: worker $id failed clean exit." }
        Assert-FourPlayerLog ([IO.File]::ReadAllText((Join-Path $directory ("player-$id.log"))))
        Assert-FourPlayerEvents ([IO.File]::ReadAllText((Join-Path $directory ("events-$id.jsonl")))) @('STARTED','GUEST_ENTRY','MENU_ENTRY','CLEAN_SHUTDOWN')
    }
    $summary.Result = 'Passed'
} catch {
    $summary.Error = $_.Exception.Message
    $summary.FailureCategory = if ($summary.Error.StartsWith('Product:')) { 'Product' } else { 'Infrastructure' }
    Write-Host $summary.Error
}
finally {
    try {
        $job.Dispose()
        foreach ($worker in $workers.Values) { if (-not $worker.HasExited) { throw 'Infrastructure: owned worker survived Job Object disposal.' } }
        Assert-PortReleased; $summary.Cleanup = $true
    } catch { $summary.Result = 'Failed'; $summary.FailureCategory = 'Infrastructure'; $summary.Error += '; Cleanup: ' + $_.Exception.Message }
    foreach ($worker in $workers.Values) { $worker.Dispose() }
    $summary.DurationSeconds = $watch.Elapsed.TotalSeconds; $summary.Observations = $observations.ToArray()
    $summary.FreeDiskBytesAtEnd = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($directory)).AvailableFreeSpace
    $summary | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $directory 'summary.json') -Encoding UTF8
    Write-Host ('Evidence: ' + $directory)
}
if ($summary.Result -ne 'Passed' -or -not $summary.Cleanup) { exit 1 }
Write-Host ('PASS: four real processes; all exited 0; zero owned survivors; UDP port reusable; source protocol=' + $protocol)
exit 0
