# Undo everything optimize-gaming.ps1 changed.
$ErrorActionPreference = 'Continue'
# Power plan back to Balanced
powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e 2>&1 | Out-Null
# Re-enable Game DVR
New-ItemProperty -Path 'HKCU:\System\GameConfigStore' -Name GameDVR_Enabled -Value 1 -PropertyType DWord -Force | Out-Null
Remove-ItemProperty -Path 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\GameDVR' -Name AllowGameDVR -ErrorAction SilentlyContinue
# Remove Defender exclusions
Remove-MpPreference -ExclusionProcess 'DS2.exe' -ErrorAction SilentlyContinue
Remove-MpPreference -ExclusionPath 'F:\Games\DEATH STRANDING 2 - ON THE BEACH (2025-2026)' -ErrorAction SilentlyContinue
Remove-MpPreference -ExclusionPath 'C:\Games' -ErrorAction SilentlyContinue
Write-Host "Reverted: Balanced power plan, Game DVR re-enabled, Defender exclusions removed."
