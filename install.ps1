# Lyrics kurulum betiği
#  - Uygulamayı derler ve %LOCALAPPDATA%\Programs\Lyrics klasörüne kurar
#  - Windows açılışında otomatik başlatır (HKCU\...\Run)
#  - Masaüstüne ve Başlat menüsüne kısayol ekler
# Kullanım:   powershell -ExecutionPolicy Bypass -File install.ps1
# Kaldırma:   powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$appName    = 'Lyrics'
$installDir = Join-Path $env:LOCALAPPDATA "Programs\$appName"
$exe        = Join-Path $installDir "$appName.exe"
$runKey     = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$approvedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$desktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) "$appName.lnk"
$startLnk   = Join-Path ([Environment]::GetFolderPath('Programs')) "$appName.lnk"

# Çalışan kopyayı kapat (dosya kilitli kalmasın)
Get-Process $appName -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if ($Uninstall) {
    Remove-ItemProperty -Path $runKey -Name $appName -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $approvedKey -Name $appName -ErrorAction SilentlyContinue
    Remove-Item $desktopLnk, $startLnk -ErrorAction SilentlyContinue
    Remove-Item $installDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host 'Lyrics kaldırıldı. (Ayarlar: %APPDATA%\Lyrics, önbellek: %LOCALAPPDATA%\Lyrics)'
    return
}

$src = $PSScriptRoot
if (-not (Test-Path (Join-Path $src 'app.ico'))) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $src 'tools\make-icon.ps1')
}
dotnet publish (Join-Path $src 'Lyrics.csproj') -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:DebugType=None -o $installDir
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }

Set-ItemProperty -Path $runKey -Name $appName -Value "`"$exe`" --autostart"
# Görev Yöneticisi > Başlangıç uygulamaları: "Etkin" olarak işaretle
# (bazı Windows 11 kurulumları işaretsiz kayıtları açılışta başlatmıyor)
if (-not (Test-Path $approvedKey)) { New-Item -Path $approvedKey -Force | Out-Null }
New-ItemProperty -Path $approvedKey -Name $appName -PropertyType Binary -Value ([byte[]](2,0,0,0,0,0,0,0,0,0,0,0)) -Force | Out-Null

$shell = New-Object -ComObject WScript.Shell
foreach ($lnk in $desktopLnk, $startLnk) {
    $s = $shell.CreateShortcut($lnk)
    $s.TargetPath       = $exe
    $s.WorkingDirectory = $installDir
    $s.IconLocation     = "$exe,0"
    $s.Description      = 'Spotify şarkı sözlerini ekranda göster'
    $s.Save()
}

Start-Process $exe -ArgumentList '--autostart'
Write-Host "Kuruldu: $exe"
Write-Host 'Masaüstü ve Başlat menüsü kısayolu eklendi, Windows açılışında otomatik başlayacak.'
