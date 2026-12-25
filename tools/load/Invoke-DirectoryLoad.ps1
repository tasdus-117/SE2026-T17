param(
    [ValidateRange(40,128)][int]$Concurrency = 48,
    [ValidateRange(17,3600)][int]$DurationSeconds = 18
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $PSScriptRoot
try {
    & go run . -root $root -concurrency $Concurrency -duration ($DurationSeconds.ToString() + 's')
    if ($LASTEXITCODE -ne 0) { throw "Directory load failed, exit=$LASTEXITCODE; inspect TestResults/Load/directory-*/directory.json" }
} finally { Pop-Location }
