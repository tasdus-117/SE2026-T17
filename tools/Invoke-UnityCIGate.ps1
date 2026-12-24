# Called inside the same Windows Editor image used by unity-test-runner.
param([Parameter(Mandatory = $true)][ValidateSet('All', 'Scaffold', 'Compilation', 'ArenaConfiguration', 'ArenaLayout')][string]$Gate)
$ErrorActionPreference = 'Stop'
$editor = & (Join-Path $PSScriptRoot 'Resolve-UnityEditor.ps1')
function Invoke-StrictCompilation {
    & (Join-Path $PSScriptRoot 'Compile-UnityAssemblies.ps1') -EditorRoot $editor
    & (Join-Path $PSScriptRoot 'Compile-UnityAssemblies.ps1') -EditorRoot $editor -DedicatedServer
}
switch ($Gate) {
    'All' {
        Write-Output '=== Gate 1/4: Scaffold ==='
        & (Join-Path $PSScriptRoot 'Verify-Scaffold.ps1') -EditorRoot $editor
        Write-Output '=== Gate 2/4: Client and Dedicated Server define compilation ==='
        Invoke-StrictCompilation
        Write-Output '=== Gate 3/4: ArenaConfiguration ==='
        & (Join-Path $PSScriptRoot 'Verify-ArenaConfiguration.ps1') -EditorRoot $editor
        Write-Output '=== Gate 4/4: ArenaLayout ==='
        & (Join-Path $PSScriptRoot 'Verify-ArenaLayout.ps1') -EditorRoot $editor -SkipCompilation
    }
    'Scaffold' { & (Join-Path $PSScriptRoot 'Verify-Scaffold.ps1') -EditorRoot $editor }
    'Compilation' { Invoke-StrictCompilation }
    'ArenaConfiguration' { & (Join-Path $PSScriptRoot 'Verify-ArenaConfiguration.ps1') -EditorRoot $editor }
    'ArenaLayout' { & (Join-Path $PSScriptRoot 'Verify-ArenaLayout.ps1') -EditorRoot $editor -SkipCompilation }
}
exit 0
