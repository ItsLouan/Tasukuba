$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$installDir = Join-Path $env:LOCALAPPDATA "Programs\Tasukuba"

Stop-Process -Name "Tasukuba" -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

New-Item -ItemType Directory -Force -Path $installDir | Out-Null

$prebuiltDir = Join-Path $root "app"
if (Test-Path (Join-Path $prebuiltDir "Tasukuba.exe")) {
    Copy-Item "$prebuiltDir\*" $installDir -Recurse -Force
} else {
    Push-Location $root
    try {
        dotnet publish "Tasukuba.csproj" -c Release -o $installDir --nologo
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
    } finally {
        Pop-Location
    }
}

$exePath = Join-Path $installDir "Tasukuba.exe"
$wsh = New-Object -ComObject WScript.Shell
$lnkPath = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\Tasukuba.lnk"
$lnk = $wsh.CreateShortcut($lnkPath)
$lnk.TargetPath = $exePath
$lnk.WorkingDirectory = $installDir
$lnk.Description = "Minimal Windows 11 taskbar monitor, weather, Recycle Bin & launcher"
$lnk.Save()

$uninstallScript = Join-Path $installDir "uninstall.ps1"
if (Test-Path (Join-Path $root "uninstall.ps1")) {
    Copy-Item (Join-Path $root "uninstall.ps1") $uninstallScript -Force
}

$regPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Tasukuba"
New-Item -Path $regPath -Force | Out-Null
Set-ItemProperty -Path $regPath -Name "DisplayName" -Value "Tasukuba"
Set-ItemProperty -Path $regPath -Name "DisplayVersion" -Value "1.0.0"
Set-ItemProperty -Path $regPath -Name "Publisher" -Value "Louan"
Set-ItemProperty -Path $regPath -Name "InstallLocation" -Value $installDir
Set-ItemProperty -Path $regPath -Name "DisplayIcon" -Value $exePath
Set-ItemProperty -Path $regPath -Name "UninstallString" -Value "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$uninstallScript`""
Set-ItemProperty -Path $regPath -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $regPath -Name "NoRepair" -Value 1 -Type DWord
$sizeKb = [int][math]::Ceiling((Get-ChildItem $installDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1KB)
Set-ItemProperty -Path $regPath -Name "EstimatedSize" -Value $sizeKb -Type DWord

Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "Tasukuba" -Value "`"$exePath`""

Start-Process -FilePath $exePath
Write-Host "Tasukuba installed to $installDir"
