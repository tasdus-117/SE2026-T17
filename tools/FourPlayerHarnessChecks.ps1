$ErrorActionPreference = 'Stop'
function Get-FourPlayerProtocolVersion([string]$Path) {
    $source = [IO.File]::ReadAllText($Path)
    $source = [regex]::Replace($source, '(?s)/\*.*?\*/|(?m)//[^\r\n]*', '')
    $contract = [regex]::Match($source, '\bclass\s+ReconnectProtocol\s*\{([^}]*)\}')
    $constants = [regex]::Matches($contract.Groups[1].Value, '\bconst\s+int\s+Version\s*=\s*([1-9][0-9]*)\s*;')
    $version = 0
    if (-not $contract.Success -or $constants.Count -ne 1 -or -not [int]::TryParse($constants[0].Groups[1].Value, [ref]$version)) { throw 'Infrastructure: cannot read ReconnectProtocol.Version from the source contract.' }
    return $version
}
function Assert-FourPlayerProtocol([object]$Identity, [object]$Frame, [int]$Expected) {
    if ($Expected -le 0 -or $null -eq $Identity -or $Identity.ReconnectProtocol -ne $Expected -or $Identity.TelemetryVersion -ne 3 -or $Identity.SampleIntervalSeconds -ne .1) { throw 'Infrastructure: missing/mismatched build protocol or telemetry; rebuild.' }
    if ($null -ne $Frame -and ($Frame.reconnectProtocol -ne $Identity.ReconnectProtocol -or $Frame.telemetryVersion -ne $Identity.TelemetryVersion -or $Frame.sampleInterval -ne $Identity.SampleIntervalSeconds)) { throw 'Infrastructure: worker protocol/telemetry differs from verified build identity.' }
}
function Remove-FourPlayerSourceSnapshot([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\','/')
    $parent = [IO.Path]::GetDirectoryName($full)
    if ($parent -ne [IO.Path]::GetTempPath().TrimEnd('\','/') -or [IO.Path]::GetFileName($full) -notmatch '^sa4-[a-f0-9]{16}$') { throw 'Infrastructure: unsafe source snapshot cleanup path.' }
    Remove-Item -LiteralPath $full -Recurse -Force
}
function New-FourPlayerSourceSnapshot([string]$Root, [string]$Commit) {
    # A short owned temp path avoids legacy PowerShell/Mono MAX_PATH enumeration;
    # native Windows tar handles long Git archive entries without Expand-Archive.
    $snapshot = Join-Path ([IO.Path]::GetTempPath()) ('sa4-' + [guid]::NewGuid().ToString('N').Substring(0,16))
    New-Item -ItemType Directory -Path $snapshot | Out-Null
    try {
        $archive = Join-Path $snapshot 'source.tar'
        & git -C $Root archive --format=tar ('--output=' + $archive) $Commit Assets Packages ProjectSettings
        if ($LASTEXITCODE -ne 0) { throw 'Infrastructure: cannot export baseline source.' }
        & (Join-Path $env:SystemRoot 'System32/tar.exe') -xf $archive -C $snapshot
        if ($LASTEXITCODE -ne 0) { throw 'Infrastructure: native tar extraction failed.' }
        Remove-Item -LiteralPath $archive -Force
        return $snapshot
    } catch { Remove-FourPlayerSourceSnapshot $snapshot; throw }
}
function Assert-FourPlayerWorldWeapons([object]$Frame) {
    if (-not $Frame.session) { return }
    # Independent five-island oracle, checked against production metadata.
    $caps = @(0,8,6,6,10); $policies = @('None','SlipperOnly','BroomOnly','FishGunOnly','AllWeapons')
    $allowed = @(@(),@('DamageBuff'),@('Broom'),@('RangedWeapon'),@('DamageBuff','Broom','RangedWeapon'))
    $stage = [int]$Frame.stageIndex
    if ($null -eq $Frame.stageIndex -or $stage -lt 0 -or $stage -ge $caps.Count -or $Frame.stageWeaponCap -ne $caps[$stage] -or $Frame.stageWeaponPolicy -ne $policies[$stage]) { throw 'Product: invalid stage weapon contract.' }
    $weapons = @($Frame.loot | Where-Object { -not $_.bullet -and -not $_.collected })
    if ($Frame.lootCount -ne $weapons.Count -or $weapons.Count -gt $caps[$stage] -or @($weapons | Where-Object { $_.kind -notin $allowed[$stage] }).Count) { throw 'Product: authoritative stage weapon cap/policy exceeded or obsolete pickup spawned.' }
}
function New-FourPlayerBuildDrive([string]$Project) {
    $target = [IO.Path]::GetFullPath($Project).TrimEnd('\','/')
    if (-not (Test-Path -LiteralPath $target -PathType Container)) { throw 'Infrastructure: missing validation project for short build drive.' }
    $used = @([IO.DriveInfo]::GetDrives() | ForEach-Object { $_.Name.Substring(0,2) })
    foreach ($code in 90..68) {
        $drive = ([char]$code).ToString() + ':'
        if ($drive -in $used) { continue }
        & (Join-Path $env:SystemRoot 'System32/subst.exe') $drive $target
        if ($LASTEXITCODE -ne 0) { throw 'Infrastructure: cannot map short validation build drive.' }
        return [pscustomobject]@{ Drive=$drive; Target=$target; ProjectPath=($drive + '/') }
    }
    throw 'Infrastructure: no free drive letter for isolated Unity build.'
}
function Remove-FourPlayerBuildDrive([object]$Mapping) {
    if ($Mapping.Drive -notmatch '^[D-Z]:$') { throw 'Infrastructure: invalid build drive cleanup.' }
    $entries = @(& (Join-Path $env:SystemRoot 'System32/subst.exe'))
    $entry = @($entries | Where-Object { $_.StartsWith($Mapping.Drive + '\:') })
    if ($entry.Count -ne 1 -or ($entry[0] -split '=> ',2)[1].TrimEnd('\','/') -ne $Mapping.Target) { throw 'Infrastructure: build drive mapping changed; refusing to remove an unrelated mapping.' }
    & (Join-Path $env:SystemRoot 'System32/subst.exe') $Mapping.Drive /D
    if ($LASTEXITCODE -ne 0) { throw 'Infrastructure: short build drive cleanup failed.' }
}
function Test-FourPlayerInitialWeapons([object]$Frame) {
    if ($null -eq $Frame -or $Frame.lootCount -ne 3 -or $Frame.freshSpawns.Count -ne 3) { return $false }
    foreach ($kind in @('DamageBuff', 'RangedWeapon', 'Broom')) {
        if (@($Frame.loot | Where-Object { $_.kind -eq $kind -and -not $_.dropped }).Count -ne 1) { return $false }
    }
    return $true
}
function Write-FourPlayerJson([string]$Path, [object]$Value) {
    $temp = $Path + '.tmp'
    [IO.File]::WriteAllText($temp, ($Value | ConvertTo-Json -Compress -Depth 8))
    [IO.File]::Move($temp, $Path) # No overwrite: each control sequence has a unique immutable filename.
}
function Read-FourPlayerJson([string]$Path) {
    try { $stream = [IO.File]::Open($Path, 'Open', 'Read', ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)) }
    catch [IO.FileNotFoundException] { return $null }
    catch [IO.DirectoryNotFoundException] { return $null }
    catch [IO.IOException] {
        # Mono/Windows replacement can briefly hold the destination exclusively.
        if (($_.Exception.HResult -band 65535) -in @(32, 33)) { return $null }
        throw
    }
    $reader = New-Object IO.StreamReader($stream)
    try { return ($reader.ReadToEnd() | ConvertFrom-Json) } finally { $reader.Dispose() }
}
function Assert-FourPlayerDeadline([double]$Elapsed, [double]$Limit, [bool]$Expired = $false) {
    if ([double]::IsNaN($Elapsed) -or [double]::IsInfinity($Elapsed) -or $Elapsed -lt 0 -or $Limit -le 0 -or $Expired -or $Elapsed -ge $Limit) {
        throw 'Infrastructure: four-player watchdog deadline exceeded/invalid.'
    }
}
function Assert-FourPlayerStorage([long]$AvailableBytes) {
    if ($AvailableBytes -lt 512MB) { throw 'Infrastructure: at least 512 MiB free artifact storage required.' }
}
function Get-FourPlayerFailureCategory([string]$Text) {
    if ($Text -match '\[FOUR_PLAYER_FAILURE\] Infrastructure:') { return 'Infrastructure' }
    if ($Text -match '\[FOUR_PLAYER_FAILURE\] Product:|\b[\w.]*Exception\s*:|Unhandled exception|Fatal error|Crash!!!') { return 'Product' }
    return 'Infrastructure'
}
function Read-FourPlayerStream([string]$Path, [hashtable]$Cursor) {
    try { $stream = [IO.File]::Open($Path, 'Open', 'Read', ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)) }
    catch [IO.FileNotFoundException] { return $null }
    if (-not $Cursor.ContainsKey('Offset')) { $Cursor.Offset = 0L }
    $null = $stream.Seek($Cursor.Offset, [IO.SeekOrigin]::Begin)
    $reader = New-Object IO.StreamReader($stream)
    try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $end = $text.LastIndexOf("`n")
    if ($end -lt 0) { return $null } # The writer has not completed its last JSON record yet.
    $complete = $text.Substring(0, $end + 1)
    $frame = $null
    foreach ($record in @($complete -split '\r?\n' | Where-Object { $_.Trim() })) { $frame = $record | ConvertFrom-Json }
    $Cursor.Offset += [Text.Encoding]::UTF8.GetByteCount($complete)
    return $frame
}
function Resolve-FourPlayerFrame([hashtable]$Cache, [object]$Incoming, [double]$Now) {
    if ($null -ne $Incoming -and (-not $Cache.ContainsKey('Frame') -or $Incoming.sequence -gt $Cache.Frame.sequence)) {
        $Cache.Frame = $Incoming; $Cache.SampledAt = $Now
    }
    if (-not $Cache.ContainsKey('Frame')) { return $null }
    if ($Now - $Cache.SampledAt -gt 10) { throw 'Infrastructure: worker stopped publishing snapshots for 10 seconds.' }
    return $Cache.Frame
}
function Read-FourPlayerSegments([string]$Prefix, [hashtable]$Cursor) {
    if (-not $Cursor.ContainsKey('Segment')) { $Cursor.Segment = 0 }
    $latest = $null
    for ($count = 0; $count -lt 64; $count++) {
        $sample = Read-FourPlayerStream ($Prefix + $Cursor.Segment + '.jsonl') $Cursor
        if ($null -ne $sample) { $latest = $sample }
        if (-not (Test-Path -LiteralPath ($Prefix + ($Cursor.Segment + 1) + '.jsonl'))) { return $latest }
        $Cursor.Segment++; $Cursor.Offset = 0L
    }
    throw 'Infrastructure: excessive snapshot segment backlog.'
}
function Assert-FourPlayerLog([string]$Text) {
    if ($Text -match '(?im)\b[\w.]*Exception\s*:|Unhandled exception|Fatal error|Crash!!!') { throw ('Product: runtime error: ' + $Matches[0]) }
}
function Assert-FourPlayerEvents([string]$Text, [string[]]$Required) {
    $events = @($Text -split '\r?\n' | Where-Object { $_.Trim() } | ForEach-Object { ($_ | ConvertFrom-Json).event })
    foreach ($event in $Required) { if ($events -cnotcontains $event) { throw "Product: missing worker event $event" } }
}
function Get-FourPlayerContentHash([string]$Directory) {
    $manifest = @(Get-ChildItem -LiteralPath $Directory -File -Recurse | Where-Object { $_.Name -ne 'four-player-build.json' } |
        Sort-Object FullName | ForEach-Object {
            $_.FullName.Substring($Directory.TrimEnd('\', '/').Length + 1).Replace('\', '/') + ':' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        })
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($manifest -join "`n"))))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function Assert-FourPlayerConvergence([object[]]$Frames, [string]$Phase = 'InProgress', [double]$ClockTolerance = .75) {
    if ($Frames.Count -ne 4) { throw 'Not converged: four fresh observer snapshots required.' }
    if (@($Frames | Where-Object { $_.phase -ne $Phase -or $_.avatars -ne 4 -or @($_.scores).Count -ne 4 }).Count) { throw 'Not converged: phase/avatar/score count.' }
    if (@($Frames.session | Select-Object -Unique).Count -ne 1 -or -not $Frames[0].session) { throw 'Not converged: session IDs.' }
    if (@($Frames.localSlot | Select-Object -Unique).Count -ne 4) { throw 'Not converged: local ownership slots.' }
    foreach ($frame in $Frames) {
        if ([double]::IsNaN($frame.clock) -or [double]::IsInfinity($frame.clock) -or $frame.clock -lt 0) { throw 'Product: invalid match clock.' }
        if (@($frame.actors | Where-Object { $_.hp -lt 0 -or $_.hp -gt 10 -or $_.damage -notin @(1, 2) }).Count) { throw 'Product: invalid HP/damage metrics.' }
        if (@($frame.actors | Where-Object { $_.ammo -lt 0 -or $_.ammo -gt 12 -or $_.durability -lt 0 -or $_.durability -gt 12 -or
            $_.generation -lt 1 -or $_.weapon -notin @('Melee','Ranged') -or
            (-not $_.hasWeapon -and ($_.ammo -ne 0 -or $_.durability -ne 0 -or $_.weapon -ne 'Melee' -or $_.damage -ne 1)) -or
            ($_.hasWeapon -and $_.weapon -eq 'Melee' -and ($_.durability -le 0 -or $_.ammo -ne 0 -or $_.damage -ne 2)) -or
            ($_.hasWeapon -and $_.weapon -eq 'Ranged' -and ($_.durability -ne 0 -or $_.damage -ne 1)) }).Count) { throw 'Product: invalid finite loadout/binding.' }
        if ($Phase -eq 'Countdown' -and @($frame.actors | Where-Object canAct).Count) { throw 'Product: input enabled during Countdown.' }
    }
    $clock = $Frames | Measure-Object -Property clock -Minimum -Maximum
    if ($clock.Maximum - $clock.Minimum -gt $ClockTolerance) { throw 'Not converged: observer clocks.' }
    $keys = @($Frames | ForEach-Object {
        $scoreKey = (@($_.scores | Sort-Object slot | ForEach-Object { '{0}:{1}:{2}:{3}:{4}:{5}:{6}:{7}:{8}' -f $_.slot,$_.participantId,$_.rank,$_.kills,$_.deaths,$_.damage,$_.life,$_.lifeState,$_.connected }) -join '|')
        $actorKey = (@($_.actors | Sort-Object slot | ForEach-Object { '{0}:{1}:{2}:{3}:{4}:{5}:{6}:{7}:{8}:{9}:{10}' -f $_.slot,$_.hp,$_.damage,$_.life,$_.lifeState,$_.weapon,$_.ammo,$_.durability,$_.generation,$_.hasWeapon,$_.bindingReady }) -join '|')
        $lootKey = (@($_.loot | Sort-Object netId | ForEach-Object { '{0}:{1}:{2}:{3}:{4}:{5}' -f $_.netId,$_.kind,$_.dropped,$_.bullet,$_.ammo,$_.durability }) -join '|')
        $scoreKey + '/' + $actorKey + '/' + $lootKey + '/' + $_.winner
    } | Select-Object -Unique)
    if ($keys.Count -ne 1) { throw 'Not converged: health/life/buff/score/winner replicas.' }
}
function Assert-FourPlayerTimeoutDuration([object]$Start, [object]$Terminal) {
    if ($Start.phase -ne 'InProgress' -or $Terminal.phase -ne 'Ended' -or -not $Start.server -or -not $Terminal.server -or
        -not $Start.session -or $Start.session -ne $Terminal.session) { throw 'Infrastructure: timeout requires same-session authoritative phase samples.' }
    foreach ($value in @($Start.now,$Terminal.now,$Start.clock,$Terminal.clock)) {
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { throw 'Infrastructure: invalid timeout sample clock.' }
    }
    # Independent literal180s; .75s is observation tolerance, never a runtime early-end allowance.
    if ($Start.clock -lt 179.25 -or $Start.clock -gt 180 -or $Terminal.clock -ne 0) { throw 'Product: expected initial180s clock and terminal zero.' }
    $observedDuration = $Terminal.now - $Start.now + (180 - $Start.clock)
    if ($observedDuration -lt 179.25 -or $observedDuration -gt 180.75) { throw "Product: timeout observed duration=$observedDuration; expected180s within .75s observation tolerance." }
}
function Test-FourPlayerRetainedFlightCheckpoint([object]$HostFrame, [object]$Launch, [object]$Before) {
    if (-not $HostFrame.server -or $HostFrame.session -ne $Launch.session) { throw 'Infrastructure: reconnect ordering needs same-session authoritative host frame.' }
    if (@($HostFrame.actions | Where-Object { $_.impact -and $_.actor -eq $Launch.actor -and $_.sequence -eq $Launch.sequence -and $_.life -eq $Launch.life -and $_.generation -eq $Launch.generation }).Count) {
        throw 'Infrastructure: INCONCLUSIVE reconnect flight ordering; impact already observed before authoritative retained-plus-in-flight checkpoint.'
    }
    return @($HostFrame.actors | Where-Object { $_.slot -eq $Before.slot -and $_.netId -eq $Before.netId -and $_.life -eq $Before.life -and $_.generation -eq $Before.generation -and $_.hp -eq 10 -and -not $_.bindingReady }).Count -eq 1 -and
        @($HostFrame.scores | Where-Object { $_.slot -eq $Before.slot -and -not $_.connected }).Count -eq 1 -and
        @($HostFrame.loot | Where-Object { $_.bullet -and $_.actor -eq $Launch.actor -and $_.sequence -eq $Launch.sequence }).Count -eq 1
}
function Assert-FourPlayerTimeoutTie([object]$Frame) {
    if ($Frame.phase -ne 'Ended' -or @($Frame.scores).Count -ne 4 -or @($Frame.actors).Count -ne 4 -or $Frame.feedCount -ne 0) { throw 'Product: invalid timeout terminal snapshot.' }
    foreach ($slot in 0..3) {
        $rows = @($Frame.scores | Where-Object slot -eq $slot)
        if ($rows.Count -ne 1 -or $rows[0].kills -ne 0 -or $rows[0].deaths -ne 0 -or $rows[0].damage -ne 0 -or $rows[0].rank -ne $slot + 1) { throw 'Product: no-combat timeout tie ranking/ledger mismatch.' }
    }
    $winner = @($Frame.scores | Where-Object slot -eq 0)[0].participantId
    if ($Frame.winner -ne $winner) { throw 'Product: all-zero tie must select slot0, not Draw.' }
    foreach ($actor in $Frame.actors) {
        $expected = if ($actor.slot -eq 0) { 'Victory' } else { 'Defeat' }
        if ($actor.result -ne $expected -or $actor.canAct) { throw 'Product: timeout result/input freeze mismatch.' }
    }
}
function Assert-FourPlayerFinalScores([object]$Frame, [int]$VictimSlot) {
    $attacker = @($Frame.scores | Where-Object slot -eq 0)[0]
    $victim = @($Frame.scores | Where-Object slot -eq $VictimSlot)[0]
    if ($attacker.kills -ne 5 -or $attacker.deaths -ne 0 -or $attacker.damage -ne 50 -or $victim.deaths -ne 5 -or $victim.kills -ne 0 -or $Frame.winner -ne $attacker.participantId) {
        throw 'Product: expected host=5 kills/50 actual damage, victim=5 deaths, host winner.'
    }
    foreach ($row in $Frame.scores | Where-Object { $_.slot -ne 0 -and $_.slot -ne $VictimSlot }) {
        if ($row.kills -ne 0 -or $row.deaths -ne 0 -or $row.damage -ne 0) { throw 'Product: idle participant combat attribution changed.' }
    }
    # Independent oracle: do not call the production ranking function to calculate expected values.
    $ranked = @($Frame.scores | Sort-Object @{Expression='kills';Descending=$true},deaths,@{Expression='damage';Descending=$true},slot)
    for ($i = 0; $i -lt 4; $i++) { if ($ranked[$i].rank -ne $i + 1) { throw 'Product: deterministic ranking mismatch.' } }
    foreach ($actor in $Frame.actors) {
        $expected = if ($actor.slot -eq 0) { 'Victory' } else { 'Defeat' }
        if ($actor.result -ne $expected -or $actor.canAct) { throw 'Product: result/input freeze mismatch.' }
    }
}
