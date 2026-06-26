# install.ps1 — download the latest prebuilt ccimg.exe and launch it.
#
#   irm https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/windows/install.ps1 | iex
#
# No build required: this fetches the exe published by GitHub Releases.
$ErrorActionPreference = 'Stop'

$dir = Join-Path $HOME 'ccimg'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$exe = Join-Path $dir 'ccimg.exe'
$url = 'https://github.com/lkh8291/cc-paste-image/releases/latest/download/ccimg.exe'

Write-Host "Downloading ccimg.exe ..." -ForegroundColor Cyan
Invoke-WebRequest -Uri $url -OutFile $exe
Write-Host "Saved to $exe" -ForegroundColor Green

Start-Process $exe
Write-Host "ccimg.exe is running in the system tray. (Right-click the tray icon -> 'Start at login' to keep it.)" -ForegroundColor Green
