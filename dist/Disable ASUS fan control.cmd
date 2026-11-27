@echo off
REM Stops & disables ASUS's fan service so fanctl can control the motherboard fans.
REM Reversible with "Enable ASUS fan control.cmd". Does NOT touch RGB/Aura.
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
echo Turning OFF ASUS fan control (AsusFanControlService)...
sc stop AsusFanControlService
sc config AsusFanControlService start= disabled
echo.
echo Done. ASUS no longer controls your fans - fanctl now can.
echo If Armoury Crate is open, also turn off its Fan Xpert / fan control.
echo Re-enable anytime by running "Enable ASUS fan control.cmd".
echo.
pause
