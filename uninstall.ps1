$ErrorActionPreference = "SilentlyContinue"
Stop-Process -Name "Tasukuba" -Force
Start-Sleep -Milliseconds 300

Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "Tasukuba"
Remove-Item -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Tasukuba" -Recurse -Force
Remove-Item -Path (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Tasukuba.lnk") -Force

$installDir = Join-Path $env:LOCALAPPDATA "Programs\Tasukuba"
if (Test-Path $installDir) {
    Remove-Item -Path $installDir -Recurse -Force
}
Write-Host "Tasukuba uninstalled."
