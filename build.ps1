# Triggo'yu derler: testleri çalıştırır, tek dosyalık Triggo.exe üretir,
# Inno Setup kuruluysa Triggo-Setup.exe kurulum dosyasını da üretir.
#
#   powershell -ExecutionPolicy Bypass -File build.ps1
#   powershell -ExecutionPolicy Bypass -File build.ps1 -SkipTests
#
# Çıktılar ana klasöre gelir: Triggo.exe  ve  Triggo-Setup.exe

param(
    [switch]$SkipTests,
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$proj = Join-Path $root "src\Triggo\Triggo.csproj"

if (-not $Version) {
    $Version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
Write-Host "Triggo $Version derleniyor..." -ForegroundColor Cyan

if (-not $SkipTests) {
    dotnet test (Join-Path $root "tests\Triggo.Tests\Triggo.Tests.csproj") -c Release -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Testler başarısız" }
}

$exe = Join-Path $root "Triggo.exe"
$open = Get-Process Triggo -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($open) { throw "Triggo.exe açık. Önce tepsi simgesinden Çıkış ile kapat." }

$publish = Join-Path $root "src\Triggo\bin\publish"

dotnet publish $proj -c Release -r win-x64 --self-contained true -nologo -v q `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:Version=$Version `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "Derleme başarısız" }

Copy-Item (Join-Path $publish "Triggo.exe") $exe -Force
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Triggo.exe hazır ($size MB)" -ForegroundColor Green

# Kurulum dosyası (Inno Setup 6 varsa)
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iscc) {
    & $iscc "/DAppVersion=$Version" "/DSourceExe=$exe" "/O$root" (Join-Path $root "installer\Triggo.iss") | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Kurulum dosyası üretilemedi" }
    Write-Host "Triggo-Setup.exe hazır" -ForegroundColor Green
} else {
    Write-Host "Inno Setup bulunamadı: sadece taşınabilir Triggo.exe üretildi." -ForegroundColor Yellow
    Write-Host "Kurulum dosyası için: winget install JRSoftware.InnoSetup" -ForegroundColor Yellow
}
