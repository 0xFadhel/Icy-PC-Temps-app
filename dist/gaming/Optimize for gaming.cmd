@echo off
REM One-click SAFE gaming tweaks: High Performance power plan, disable Game DVR,
REM Defender exclusions for the game. Fully reversible via "Revert gaming tweaks.cmd".
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0optimize-gaming.ps1"
echo.
echo ===================== Applied =====================
type "%~dp0optimize-report.txt"
echo.
echo Manual wins (biggest first):
echo   1. Move Death Stranding 2 from F: (HDD) to C: (NVMe SSD).
echo   2. Set Wallpaper Engine to pause on fullscreen (or close while gaming).
echo   3. Turn OFF NVIDIA ShadowPlay OR Game DVR (not both), and close OP.GG.
echo.
pause
