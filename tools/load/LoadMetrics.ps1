$ErrorActionPreference = 'Stop'
function Get-LoadRelativePath([string]$Root, [string]$Path) {
    $absolute = if ([IO.Path]::IsPathRooted($Path)) { [IO.Path]::GetFullPath($Path) } else { [IO.Path]::GetFullPath((Join-Path $Root $Path)) }
    $rootUri = New-Object Uri($Root.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar)
    return [Uri]::UnescapeDataString($rootUri.MakeRelativeUri((New-Object Uri($absolute))).ToString())
}
function Get-LoadStats([double[]]$Values) {
    $ordered = @($Values | Sort-Object)
    foreach ($value in $ordered) {
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value) -or $value -lt 0) { throw 'Invalid metric sample.' }
    }
    if ($ordered.Count -eq 0) { return [pscustomobject]@{ Count = 0; P50 = $null; P95 = $null; P99 = $null; Max = $null } }
    return [pscustomobject]@{
        Count = $ordered.Count
        P50 = $ordered[[int][Math]::Ceiling(.50 * $ordered.Count) - 1]
        P95 = $ordered[[int][Math]::Ceiling(.95 * $ordered.Count) - 1]
        P99 = $ordered[[int][Math]::Ceiling(.99 * $ordered.Count) - 1]
        Max = $ordered[-1]
    }
}
function Assert-LoadThreshold([object]$Stats, [double]$Limit, [switch]$Maximum) {
    $value = if ($Maximum) { $Stats.Max } else { $Stats.P95 }
    if ($Stats.Count -lt 1 -or $Limit -le 0 -or $null -eq $value -or [double]::IsNaN($value) -or [double]::IsInfinity($value) -or $value -lt 0 -or $value -gt $Limit) { throw 'Load threshold failed or samples missing.' }
}
function Assert-LoadReport([object]$Report) {
    foreach ($name in @('SchemaVersion','Kind','Commit','BinarySHA256','Hardware','OS','DurationSeconds','ClientCount','Processes','ClockSpreadSeconds','HostSnapshotIntervalMS','TickWorkMS','ErrorCount','CleanupVerified','Passed','Limitations')) {
        if ($null -eq $Report.PSObject.Properties[$name]) { throw "Report missing $name" }
    }
    if ($Report.SchemaVersion -ne 1 -or $Report.Kind -ne 'unity-four-player' -or $Report.Commit -notmatch '^[a-f0-9]{40}$') { throw 'Invalid report identity/schema.' }
    if ($Report.Passed -and (-not $Report.CleanupVerified -or $Report.Processes.Count -ne 4 -or $Report.ErrorCount -ne 0 -or $Report.ClockSpreadSeconds.Count -lt 1)) { throw 'Incomplete evidence cannot pass.' }
    if ($Report.Passed -and ($Report.BinarySHA256 -notmatch '^[a-f0-9]{64}$' -or $Report.ClientCount -ne 3 -or @($Report.Processes.Role | Select-Object -Unique).Count -ne 4)) { throw 'Invalid player/topology evidence.' }
    foreach ($process in $Report.Processes) {
        foreach ($name in @('Role','PID','CPUPercent','WorkingSetMB','PrivateMB','SampleCount')) {
            if ($null -eq $process.PSObject.Properties[$name]) { throw "Process report missing $name" }
        }
        if ($Report.Passed -and ($process.CPUPercent.Count -lt 1 -or $process.SampleCount -lt 2)) { throw 'Process sampling incomplete.' }
    }
}
function Get-LoadClockSpreads([object[]]$Observations) {
    # Reuse the harness's four-observer, same-phase/session convergence points.
    # Comparing arbitrary latest files would mix sample times and match phases.
    foreach ($observation in $Observations) {
        if ($null -ne $observation.PSObject.Properties['ClockSpread']) { [double]$observation.ClockSpread }
    }
}
function Get-LoadSnapshotIntervals([string]$Path) {
    $previous = $null
    foreach ($line in [IO.File]::ReadLines($Path)) {
        if (-not $line.Trim()) { continue }
        $frame = $line | ConvertFrom-Json
        if ($null -ne $previous -and $frame.server -and $previous.server -and $frame.session -and $frame.session -eq $previous.session -and $frame.phase -eq 'InProgress' -and $previous.phase -eq 'InProgress' -and $frame.sequence -gt $previous.sequence) {
            $delta = 1000 * ([double]$frame.now - [double]$previous.now)
            if ($delta -gt 0) { $delta }
        }
        $previous = $frame
    }
}
