@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-LocalOnlineStack.ps1" %*
if errorlevel 1 (
    echo Local Online Stack failed to start. See the error above.
    pause
    exit /b 1
)
