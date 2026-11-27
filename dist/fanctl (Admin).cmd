@echo off
REM Opens an elevated console with fanctl on PATH. Approve the UAC prompt.
net session >nul 2>&1
if %errorlevel% NEQ 0 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
set "PATH=%~dp0;%PATH%"
title fanctl (admin)
echo.
echo  fanctl is ready in this window. Try:
echo     fanctl list
echo     fanctl temps
echo     fanctl set "CPU Fan" 40
echo     fanctl profile apply Balanced
echo     fanctl run --profile Balanced
echo.
cmd /k
