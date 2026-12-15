@echo off
setlocal DisableDelayedExpansion
if not exist "%~dp0GeareoModLoader-Setup.ps1" (
    echo Extract the entire ZIP before running Install.cmd.
    pause
    exit /b 1
)
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0GeareoModLoader-Setup.ps1" %*
set "setupExitCode=%errorlevel%"
echo.
pause
exit /b %setupExitCode%
