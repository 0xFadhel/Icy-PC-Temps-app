@echo off
REM Restores ASUS's fan service (undoes "Disable ASUS fan control.cmd").
REM Stop any running fanctl daemon first so they don't fight.
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
echo Re-enabling ASUS fan control (AsusFanControlService)...
sc config AsusFanControlService start= auto
sc start AsusFanControlService
echo.
echo Done. ASUS fan control restored.
echo.
pause
