@echo off
REM One-click activation (self-contained):
REM   1) disables ASUS fan control so ictmp can drive the motherboard fans
REM   2) registers the ictmp WIDGET to launch at logon (highest privileges)
REM   3) starts the widget now
REM Reversible: run "Enable ASUS fan control.cmd" and delete the "ictmp" scheduled task to undo.
REM Does NOT touch RGB / Aura. Approve the UAC prompt.

net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)

echo Turning OFF ASUS fan control (AsusFanControlService)...
sc stop AsusFanControlService >nul 2>&1
sc config AsusFanControlService start= disabled >nul 2>&1

echo Registering the ictmp widget to start at logon...
schtasks /Create /TN "ictmp" /TR "\"%~dp0ictmp-gui.exe\"" /SC ONLOGON /RL HIGHEST /F >nul 2>&1

echo Starting the widget...
start "" "%~dp0ictmp-gui.exe"

echo.
echo ================= Activation complete =================
echo ictmp is now controlling your fans, and the widget will
echo start automatically every time you log in.
echo.
echo If Armoury Crate is open, also turn off its Fan Xpert / fan control.
echo.
pause
