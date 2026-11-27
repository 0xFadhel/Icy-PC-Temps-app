# Self-elevating READ-ONLY collector: dumps fans, temps, and the full sensor tree.
# Does NOT change any profile. Approve the UAC prompt; share fan-report.txt.
$ErrorActionPreference = 'Continue'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator)) {
    Start-Process -FilePath (Get-Process -Id $PID).Path `
        -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`"" -Verb RunAs
    return
}

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $dir 'fanctl.exe'
$out = Join-Path $dir 'fan-report.txt'
$log = New-Object System.Collections.Generic.List[string]
$log.Add("fanctl hardware report  -  $(Get-Date)")
$log.Add("=================== CONTROLLABLE FANS ===================")
$log.Add((& $exe list  2>&1 | Out-String).TrimEnd())
$log.Add("")
$log.Add("===================== TEMPERATURES =====================")
$log.Add((& $exe temps 2>&1 | Out-String).TrimEnd())
$log.Add("")
$log.Add("================= FULL SENSOR TREE (debug) =============")
$log.Add((& $exe debug 2>&1 | Out-String).TrimEnd())

Set-Content -Path $out -Value ($log -join "`r`n") -Encoding utf8
Write-Host ""
Write-Host "Report written to: $out" -ForegroundColor Green
Start-Process notepad $out
Write-Host "Press Enter to close..."
[void][Console]::ReadLine()
