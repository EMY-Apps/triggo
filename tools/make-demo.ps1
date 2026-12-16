# README'deki tanıtım GIF'lerini üretir: docs\demo\<dil>\olustur.gif, adimlar.gif, cevir.gif
# Gerekenler: derlenmiş Triggo.exe (dotnet build) ve ffmpeg.
#   ./tools/make-demo.ps1                 # tr ve en
#   ./tools/make-demo.ps1 -Langs de       # başka bir dil
param([string[]]$Langs = @("tr", "en"))
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$exe = Get-ChildItem (Join-Path $root "src\Triggo\bin") -Recurse -Filter Triggo.exe |
    Where-Object { $_.FullName -notmatch "\\publish\\" } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $exe) { throw "Önce derle: dotnet build" }
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw "ffmpeg bulunamadı" }

# Senaryo ağır çekimde (MainWindow.Demo.cs: Slow = 2.5) oynatılır; GIF aynı oranda hızlandırılır
$speed = 2.5
foreach ($lang in $Langs) {
    $frames = Join-Path ([IO.Path]::GetTempPath()) "triggo-demo-$lang"
    Remove-Item $frames -Recurse -Force -ErrorAction SilentlyContinue
    $langArgs = if ($lang -eq "en") { @("--en") } else { @("--lang", $lang) }
    Start-Process $exe.FullName -ArgumentList (@("--demo", "`"$frames`"", "--light") + $langArgs) -Wait
    if (Test-Path (Join-Path $frames "hata.txt")) { throw (Get-Content (Join-Path $frames "hata.txt") -Raw) }

    $out = Join-Path $root "docs\demo\$lang"
    New-Item -ItemType Directory -Force $out | Out-Null
    foreach ($name in "olustur", "adimlar", "cevir") {
        Push-Location (Join-Path $frames $name)
        ffmpeg -v error -y -f concat -safe 0 -i kareler.txt `
            -vf "setpts=PTS/$speed,fps=12,scale=880:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=192:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle" `
            -loop 0 (Join-Path $out "$name.gif")
        Pop-Location
        $kb = [math]::Round((Get-Item (Join-Path $out "$name.gif")).Length / 1KB)
        Write-Host "docs\demo\$lang\$name.gif ($kb KB)"
    }
    Remove-Item $frames -Recurse -Force
}
