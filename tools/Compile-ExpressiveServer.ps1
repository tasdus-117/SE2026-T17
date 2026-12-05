param([string]$EditorRoot = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$EditorRoot = & (Join-Path $PSScriptRoot 'Resolve-UnityEditor.ps1') -EditorRoot $EditorRoot
$output = Join-Path $root 'TestResults/ExpressiveServerCompile'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$dotnet = Join-Path $EditorRoot 'Data/NetCoreRuntime/dotnet.exe'
$csc = Join-Path $EditorRoot 'Data/DotNetSdk/sdk/8.0.318/Roslyn/bincore/csc.dll'
$utf8 = New-Object Text.UTF8Encoding($false)
# Use the repository compiler's exact source/reference lists; change only build symbols/output.
foreach ($name in @('SmallArena.Shared.Domain','SmallArena.Shared.Protocol','SmallArena.Networking','SmallArena.Server','SmallArena.Client')) {
    $inputPath = Join-Path $root ('TestResults/Compilation/' + $name + '.rsp')
    $lines = [IO.File]::ReadAllLines($inputPath)
    $arguments = foreach ($line in $lines) {
        if ($line.StartsWith('/define:')) { '/define:UNITY_SERVER' }
        elseif ($line.StartsWith('/out:')) { '/out:"' + (Join-Path $output ($name + '.dll')) + '"' }
        elseif ($line.Contains('TestResults\Compilation\SmallArena.') -or $line.Contains('TestResults/Compilation/SmallArena.')) {
            $line.Replace('TestResults\Compilation\','TestResults\ExpressiveServerCompile\').Replace('TestResults/Compilation/','TestResults/ExpressiveServerCompile/')
        } else { $line }
    }
    $response = Join-Path $output ($name + '.rsp')
    [IO.File]::WriteAllLines($response, $arguments, $utf8)
    $diagnostics = @(& $dotnet $csc '/noconfig' ('@' + $response) 2>&1)
    $result = $LASTEXITCODE
    $diagnostics | Set-Content -LiteralPath (Join-Path $output ($name + '.log'))
    if ($result -ne 0) { throw ($name + ': ' + ($diagnostics -join "`n")) }
    Write-Output ('PASS: UNITY_SERVER ' + $name)
}
Write-Output 'Compile-only server compatibility; this is not a Linux executable build or runtime test.'
