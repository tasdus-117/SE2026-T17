param(
    [string]$ServerExe = '',
    [ValidateRange(1, 65535)][int]$DirectoryPort = 18080,
    [ValidateRange(1, 65535)][int]$GamePort = 7777,
    # LOCAL1 contains O/1, which the runtime room-code alphabet excludes.
    [string]$RoomCode = 'LACAL2',
    [string]$RoomName = 'Local Test Arena',
    [ValidateSet(4)][int]$MaxPlayers = 4,
    [switch]$AllowGuest,
    [switch]$ResetDb
)
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'This local launcher requires Windows and a Windows Unity player.' }
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$serviceRoot = Join-Path $projectRoot 'services/room-directory'
$runtimeRoot = Join-Path $projectRoot 'Temp/local-online-stack'
$database = Join-Path $runtimeRoot 'auth.db'
$directoryUrl = 'http://127.0.0.1:' + $DirectoryPort
$RoomCode = $RoomCode.Trim().ToUpperInvariant()
if ($RoomCode -cnotmatch '^[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{6}$') {
    throw 'RoomCode must contain six characters from ABCDEFGHJKLMNPQRSTUVWXYZ23456789; LOCAL1 is invalid.'
}
$RoomName = $RoomName.Trim()
if ($RoomName.Length -eq 0 -or $RoomName.Length -gt 64 -or $RoomName.IndexOfAny([char[]]"`r`n`0") -ge 0) { throw 'RoomName must contain 1-64 characters without control-line separators.' }
if (-not (Test-Path -LiteralPath (Join-Path $serviceRoot 'cmd/room-directory/main.go') -PathType Leaf)) { throw 'Missing services/room-directory/cmd/room-directory/main.go.' }
$go = Get-Command go -CommandType Application -ErrorAction SilentlyContinue
if ($null -eq $go) { throw 'Install Go 1.23+ and make go.exe available on PATH.' }
if ($ServerExe -eq '') {
    $builds = Join-Path $projectRoot 'Builds'
    $candidates = if (Test-Path -LiteralPath $builds) {
        Get-ChildItem -LiteralPath $builds -Recurse -Filter '*.exe' -File | Where-Object {
            $_.Name -notlike 'UnityCrashHandler*' -and
            (Test-Path -LiteralPath (Join-Path $_.DirectoryName ($_.BaseName + '_Data')) -PathType Container) -and
            (Test-Path -LiteralPath (Join-Path $_.DirectoryName 'UnityPlayer.dll') -PathType Leaf)
        } | Sort-Object LastWriteTimeUtc -Descending
    }
    $candidate = @($candidates) | Select-Object -First 1
    if ($null -eq $candidate) { throw 'No Windows Unity player found under Builds/. Run tools/Build-WindowsStandalone.ps1 or specify -ServerExe.' }
    $ServerExe = $candidate.FullName
}
if (-not (Test-Path -LiteralPath $ServerExe -PathType Leaf) -or [IO.Path]::GetExtension($ServerExe) -ine '.exe') { throw 'ServerExe must point to an existing Windows Unity .exe build.' }
$ServerExe = (Get-Item -LiteralPath $ServerExe).FullName
$serverRoot = Split-Path -Parent $ServerExe
if (-not (Test-Path -LiteralPath (Join-Path $serverRoot ([IO.Path]::GetFileNameWithoutExtension($ServerExe) + '_Data')) -PathType Container) -or
    -not (Test-Path -LiteralPath (Join-Path $serverRoot 'UnityPlayer.dll') -PathType Leaf)) { throw 'ServerExe must have its matching *_Data folder and UnityPlayer.dll beside it.' }

# Fail before ResetDb or process startup if another local stack owns either port.
$tcp = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $DirectoryPort)
try { $tcp.Start() } catch { throw "Directory TCP port $DirectoryPort is unavailable. Stop its owner or choose -DirectoryPort." } finally { $tcp.Stop() }
$udp = [Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
try {
    $udp.ExclusiveAddressUse = $true
    $udp.Client.Bind([Net.IPEndPoint]::new([Net.IPAddress]::Any, $GamePort))
} catch { throw "Game UDP port $GamePort is unavailable. Stop its owner or choose -GamePort." } finally { $udp.Dispose() }
New-Item -ItemType Directory -Path $runtimeRoot -Force | Out-Null
$directoryExe = Join-Path $runtimeRoot 'room-directory.exe'
Write-Host 'Building Go directory (cold compilation may take a while)...'
Push-Location -LiteralPath $serviceRoot
try {
    & $go.Source build -v -o $directoryExe ./cmd/room-directory
    if ($LASTEXITCODE -ne 0) { throw "Go directory build failed (exit $LASTEXITCODE). No services were started." }
} finally { Pop-Location }
if ($ResetDb) {
    $files = @(Get-ChildItem -LiteralPath $runtimeRoot -Filter 'auth.db*' -File)
    # Never unlink a SQLite database/sidecar still held open by another local process.
    foreach ($file in $files) {
        $handle = [IO.File]::Open($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $handle.Dispose()
    }
    foreach ($file in $files) { Remove-Item -LiteralPath $file.FullName -Force }
    Write-Host 'Reset local auth database (accounts and sessions removed).'
}

function Quote-PowerShellLiteral([string]$Value) { return "'" + $Value.Replace("'", "''") + "'" }
function Start-StackConsole([string]$Title, [string]$Directory, [string]$Command) {
    $bootstrap = @"
`$ErrorActionPreference = 'Continue'
`$Host.UI.RawUI.WindowTitle = $(Quote-PowerShellLiteral $Title)
Set-Location -LiteralPath $(Quote-PowerShellLiteral $Directory)
$Command 2>&1 | ForEach-Object { ([string]`$_).Replace(`$env:ROOM_DIRECTORY_AUTH_TOKEN, '[redacted]') }
exit `$LASTEXITCODE
"@
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($bootstrap))
    # Visible service consoles are intentional for this interactive local launcher.
    $powershell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
    Start-Process -FilePath $powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) -WindowStyle Normal -PassThru
}

$bytes = New-Object byte[] 32
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $random.GetBytes($bytes) } finally { $random.Dispose() }
$token = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
$environment = @{
    ROOM_DIRECTORY_ADDR = '127.0.0.1:' + $DirectoryPort
    ROOM_DIRECTORY_AUTH_TOKEN = $token
    AUTH_DB_PATH = $database
    SMALLARENA_ALLOW_GUEST = 'false'
}
$previousEnvironment = @{}
$directoryProcess = $serverProcess = $null
try {
    foreach ($name in $environment.Keys) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $environment[$name], 'Process')
    }
    $directoryProcess = Start-StackConsole 'Small Arena - Directory + Auth' $serviceRoot ('& ' + (Quote-PowerShellLiteral $directoryExe))
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    $ready = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($directoryProcess.HasExited) { throw 'Go directory exited before health readiness. Check Go dependencies/configuration and retry.' }
        try {
            $response = Invoke-WebRequest -Uri ($directoryUrl + '/healthz') -UseBasicParsing -TimeoutSec 1 -MaximumRedirection 0
            if ($response.StatusCode -eq 200 -and ($response.Content | ConvertFrom-Json).status -eq 'ok') { $ready = $true; break }
        } catch { }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) { throw 'Go /healthz did not become ready within 30s. Check the Directory console for startup errors.' }
    $arguments = @('-batchmode', '-nographics', '--dedicated-server', '--port', [string]$GamePort,
        '--public-host', '127.0.0.1', '--room-code', $RoomCode, '--room-name', $RoomName,
        '--max-players', [string]$MaxPlayers, '--directory-url', $directoryUrl, '-logFile', '-')
    if ($AllowGuest) { $arguments += '--allow-guest' }
    $quoted = @($arguments | ForEach-Object { Quote-PowerShellLiteral $_ })
    # Only the worker reads the inherited secret; it is never embedded in the encoded command or a file.
    $command = '& ' + (Quote-PowerShellLiteral $ServerExe) + ' ' + ($quoted -join ' ') + ' --directory-token $env:ROOM_DIRECTORY_AUTH_TOKEN'
    $serverProcess = Start-StackConsole 'Small Arena - Dedicated Server' (Split-Path -Parent $ServerExe) $command
    Write-Host "Directory URL: $directoryUrl"
    Write-Host "Game Server Address: 127.0.0.1:$GamePort | Room Code: $RoomCode"
    Write-Host "AllowGuest: $([bool]$AllowGuest) | Auth DB: $database"
    Write-Host "Directory console PID: $($directoryProcess.Id) | Server console PID: $($serverProcess.Id)"
    Write-Host 'Go is healthy; watch the Dedicated console for room registration. Start the client with --directory-url above.'
    Write-Host 'Stop: Ctrl+C in the Dedicated console first, then the Go console. If needed, force-stop only a printed console tree with taskkill /PID <PID> /T /F.'
} catch {
    foreach ($process in @($serverProcess, $directoryProcess)) {
        if ($null -ne $process -and -not $process.HasExited) { & taskkill.exe /PID $process.Id /T /F 2>&1 | Out-Null }
    }
    throw
} finally {
    foreach ($name in $previousEnvironment.Keys) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process') }
    $token = $null
}
