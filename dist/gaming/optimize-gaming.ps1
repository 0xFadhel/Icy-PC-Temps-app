# Safe, reversible gaming tweaks. Run elevated (the .cmd self-elevates). Undo with revert-gaming.ps1.
$ErrorActionPreference = 'Continue'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = New-Object System.Collections.Generic.List[string]
$log.Add("Gaming optimization  -  $(Get-Date)")
$log.Add("")

# 1) High Performance power plan (prevents CPU down-clock stutter)
$hp = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
powercfg /setactive $hp 2>&1 | Out-Null
$log.Add("[1] Power plan  -> " + ((powercfg /getactivescheme) -replace 'Power Scheme GUID: ',''))

# 2) Disable Game DVR / Xbox background recording (classic stutter source)
New-ItemProperty -Path 'HKCU:\System\GameConfigStore' -Name GameDVR_Enabled -Value 0 -PropertyType DWord -Force | Out-Null
New-Item -Path 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\GameDVR' -Force | Out-Null
New-ItemProperty -Path 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\GameDVR' -Name AllowGameDVR -Value 0 -PropertyType DWord -Force | Out-Null
$log.Add("[2] Game DVR     -> disabled")

# 3) Defender exclusions for the game (stops real-time scans hitching streaming)
#    Process exclusion follows the game even if you move it to your SSD.
Add-MpPreference -ExclusionProcess 'DS2.exe' -ErrorAction SilentlyContinue
Add-MpPreference -ExclusionPath 'F:\Games\DEATH STRANDING 2 - ON THE BEACH (2025-2026)' -ErrorAction SilentlyContinue
Add-MpPreference -ExclusionPath 'C:\Games' -ErrorAction SilentlyContinue   # in case you move it here
$log.Add("[3] Defender     -> excluded DS2.exe + game folder (+ C:\Games)")

$log.Add("")
$log.Add("Done. Reversible with 'Revert gaming tweaks.cmd'.")
Set-Content -Path (Join-Path $dir 'optimize-report.txt') -Value ($log -join "`r`n") -Encoding utf8
