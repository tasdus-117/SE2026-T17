param(
    [string]$ProjectPath = (Split-Path -Parent $PSScriptRoot),
    [string]$EditorRoot = '',
    [switch]$ValidateOnly
)
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $ProjectPath).FullName
& (Join-Path $PSScriptRoot 'Assert-WindowsStandaloneBuild.ps1') -ProjectPath $root -ScenesOnly
$EditorRoot = & (Join-Path $PSScriptRoot 'Resolve-UnityEditor.ps1') -EditorRoot $EditorRoot
$support = Join-Path $EditorRoot 'Data/PlaybackEngines/LinuxStandaloneSupport/Variations/linux64_server_nondevelopment_mono'
if (-not (Test-Path -LiteralPath (Join-Path $support 'Data') -PathType Container)) {
    throw "Install Linux Dedicated Server Build Support (Mono) for Unity 6000.6.8f1 through Unity Hub. Missing: $support/Data"
}
foreach ($file in @('LinuxPlayer', 'UnityPlayer.so')) {
    $path = Join-Path $support $file
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
        throw "Missing Linux Dedicated Server Mono release requirement: $path"
    }
}
$entry = Join-Path $root 'Assets/_Project/Scripts/Editor/Build/SmallArenaBuildPipeline.cs'
if (-not (Test-Path -LiteralPath $entry -PathType Leaf)) { throw 'Missing SmallArenaBuildPipeline Editor entry point.' }
if ($ValidateOnly) { Write-Output 'PASS: Linux Server Mono preflight; no Editor execution or player build was performed.'; return }
if (Test-Path -LiteralPath (Join-Path $root 'Temp/UnityLockfile')) { throw 'Close the Editor for this project or use a separate validation copy.' }
$logs = Join-Path $root 'Logs/LinuxDedicatedServer'
$output = Join-Path $root 'Builds/LinuxDedicatedServer'
New-Item -ItemType Directory -Path $logs -Force | Out-Null
foreach ($relative in @('Builds/LinuxDedicatedServer/build-report.json', 'Logs/LinuxDedicatedServer/build.log', 'Logs/LinuxDedicatedServer/editor.log')) {
    $path = Join-Path $root $relative
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
}
$arguments = @('-quit', '-batchmode', '-nographics', '-silent-crashes', '-buildTarget', 'Linux64', '-standaloneBuildSubtarget', 'Server',
    '-projectPath', ('"' + $root + '"'), '-executeMethod', 'SmallArena.Tools.SmallArenaBuildPipeline.BuildLinuxDedicatedServer',
    '-logFile', ('"' + (Join-Path $logs 'editor.log') + '"'))
$process = Start-Process -FilePath (Join-Path $EditorRoot 'Unity.exe') -ArgumentList $arguments -WindowStyle Hidden -PassThru
$null = $process.Handle
$process.WaitForExit()
if ($process.ExitCode -ne 0) { throw "Unity Linux Server build failed: exit $($process.ExitCode). See $logs/editor.log" }
$manifest = Get-Content -LiteralPath (Join-Path $output 'build-report.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.Target -ne 'StandaloneLinux64' -or $manifest.Subtarget -ne 'Server' -or $manifest.Backend -ne 'Mono2x' -or
    $manifest.Result -ne 'Succeeded' -or $manifest.Errors -ne 0 -or $manifest.Bytes -le 0) { throw 'Invalid Linux Server BuildReport.' }
$expectedScenes = @('Assets/_Project/Scenes/Bootstrap.unity', 'Assets/_Project/Scenes/AuthMenu.unity', 'Assets/_Project/Scenes/MainMenu.unity', 'Assets/_Project/Scenes/Arena_MVP.unity')
if (($manifest.Scenes -join '|') -ne ($expectedScenes -join '|')) { throw 'Linux Server build scene order is inconsistent.' }
$binary = Join-Path $output 'SmallArenaServer.x86_64'
if (-not (Test-Path -LiteralPath $binary -PathType Leaf)) { throw 'Missing SmallArenaServer.x86_64.' }
$stream = [IO.File]::OpenRead($binary)
try {
    $header = New-Object byte[] 20
    if ($stream.Read($header, 0, $header.Length) -ne 20 -or $header[0] -ne 127 -or $header[1] -ne 69 -or
        $header[2] -ne 76 -or $header[3] -ne 70 -or $header[4] -ne 2 -or $header[5] -ne 1 -or
        $header[18] -ne 62 -or $header[19] -ne 0) { throw 'Expected a Linux x86-64 ELF executable.' }
} finally { $stream.Dispose() }
$data = Join-Path $output 'SmallArenaServer_Data'
if (-not (Test-Path -LiteralPath $data -PathType Container) -or -not (Get-ChildItem -LiteralPath $data -File -Recurse | Where-Object { $_.Length -gt 0 } | Select-Object -First 1)) {
    throw 'Missing or empty SmallArenaServer_Data.'
}
foreach ($asset in @('globalgamemanagers', 'level0')) {
    $path = Join-Path $data $asset
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) { throw "Missing or empty build asset: $asset" }
}
Write-Output "PASS: StandaloneLinux64 / Server / Mono2x, zero build errors. $binary"
Get-FileHash -LiteralPath $binary -Algorithm SHA256
