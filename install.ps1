# Triggo — tek satırda kurulum:
#
#   irm https://raw.githubusercontent.com/emy-apps/triggo/main/install.ps1 | iex
#
# Yönetici izni gerekmez. En son sürümü GitHub'dan indirir,
# %LOCALAPPDATA%\Programs\Triggo içine koyar, Başlat menüsüne kısayol ekler ve açar.

$ErrorActionPreference = "Stop"
$repo = "emy-apps/triggo"
$dir = Join-Path $env:LOCALAPPDATA "Programs\Triggo"
$exe = Join-Path $dir "Triggo.exe"

Write-Host ""
Write-Host "  Triggo kuruluyor..." -ForegroundColor Magenta

$release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers @{ "User-Agent" = "triggo-installer" }
$asset = $release.assets | Where-Object { $_.name -eq "Triggo.exe" } | Select-Object -First 1
if (-not $asset) { throw "Son sürümde Triggo.exe bulunamadı." }

# Açıksa kapat (makrolar data klasöründe kalır)
Get-Process Triggo -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
New-Item -ItemType Directory -Force $dir | Out-Null

$tmp = "$exe.download"
Invoke-WebRequest $asset.browser_download_url -OutFile $tmp -UseBasicParsing
Move-Item $tmp $exe -Force

# Başlat menüsü kısayolu
$lnk = Join-Path ([Environment]::GetFolderPath("Programs")) "Triggo.lnk"
$shell = New-Object -ComObject WScript.Shell
$s = $shell.CreateShortcut($lnk)
$s.TargetPath = $exe
$s.WorkingDirectory = $dir
$s.Save()

Write-Host "  Triggo $($release.tag_name) kuruldu: $exe" -ForegroundColor Green
Write-Host "  Kaldırmak için: klasörü ve Başlat menüsündeki kısayolu silmen yeterli." -ForegroundColor DarkGray
Start-Process $exe
