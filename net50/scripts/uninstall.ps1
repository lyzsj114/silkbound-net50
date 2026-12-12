param(
    [string]$GameRoot = ""
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

if (Get-Process -Name "Hollow Knight Silksong" -ErrorAction SilentlyContinue) {
    throw "Close Hollow Knight: Silksong before uninstalling."
}
if ([string]::IsNullOrWhiteSpace($GameRoot)) {
    $GameRoot = "C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong"
}
$GameRoot = (Resolve-Path $GameRoot).Path
if (-not (Test-Path (Join-Path $GameRoot "Hollow Knight Silksong.exe"))) {
    throw "GameRoot does not contain Hollow Knight Silksong.exe: $GameRoot"
}

$backup = Join-Path $env:USERPROFILE ("Documents\SilkboundNet50-Backups\uninstall-" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
New-Item -ItemType Directory -Force $backup | Out-Null
foreach ($name in @("BepInEx", "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "VERSION.txt", "SOURCE.txt", "INSTALL.txt", "NET50-README.txt")) {
    $source = Join-Path $GameRoot $name
    if (Test-Path $source) {
        Copy-Item -LiteralPath $source -Destination $backup -Recurse -Force
        Remove-Item -LiteralPath $source -Recurse -Force
    }
}

Write-Host "Removed the manual Silkbound Net50 installation from $GameRoot"
Write-Host "A copy of removed files is in $backup"
Write-Host "Save data was not removed. It is under:"
Write-Host "$env:USERPROFILE\AppData\LocalLow\Team Cherry\Hollow Knight Silksong"
