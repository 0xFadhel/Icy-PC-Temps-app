@echo off
REM Undo "Optimize for gaming.cmd": Balanced power plan, Game DVR back on, remove exclusions.
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0revert-gaming.ps1"
echo.
pause
