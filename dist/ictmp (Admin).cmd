@echo off
REM Opens an elevated console with ictmp on PATH. Approve the UAC prompt.
net session >nul 2>&1
if %errorlevel% NEQ 0 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
set "PATH=%~dp0;%PATH%"
title ictmp (admin)
echo.
echo  ictmp is ready in this window. Try:
echo     ictmp list
echo     ictmp temps
echo     ictmp set "CPU Fan" 40
echo     ictmp profile apply Balanced
echo     ictmp run --profile Balanced
echo.
cmd /k
