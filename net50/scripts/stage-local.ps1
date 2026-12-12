param(
    [string]$GameRoot = "C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong",
    [string]$Configuration = "Release",
    [switch]$Install
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$repo = Split-Path -Parent $root
$managed = Join-Path $GameRoot "Hollow Knight Silksong_Data\Managed"
if (-not (Test-Path (Join-Path $managed "Assembly-CSharp.dll"))) {
    throw "Silksong managed assemblies were not found under '$GameRoot'."
}

$pluginRoot = Join-Path $GameRoot "BepInEx\plugins"
$ssmpTarget = Join-Path $pluginRoot "SSMP"
$bossTarget = Join-Path $pluginRoot "BossRule"
$ssmpBuild = Join-Path $repo "SSMP\bin\$Configuration\netstandard2.1"
$bossBuild = Join-Path $repo "BossRule\bin\$Configuration\netstandard2.1"

$files = @(
    (Join-Path $ssmpBuild "SSMP.dll"),
    (Join-Path $ssmpBuild "SSMP.pdb"),
    (Join-Path $ssmpBuild "SSMP.deps.json"),
    (Join-Path $ssmpBuild "SSMP.xml"),
    (Join-Path $ssmpBuild "Net50.Core.dll"),
    (Join-Path $ssmpBuild "Net50.Steam.dll")
)

foreach ($file in $files) {
    if (-not (Test-Path $file)) {
        throw "Build output missing: $file"
    }
}

if (-not $Install) {
    $files | ForEach-Object { "STAGE: $_ -> $ssmpTarget" }
    "Use -Install to copy the files after closing the game."
    exit 0
}

New-Item -ItemType Directory -Force $ssmpTarget, $bossTarget | Out-Null
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
foreach ($file in $files) {
    $destination = Join-Path $ssmpTarget (Split-Path -Leaf $file)
    if (Test-Path $destination) {
        Copy-Item $destination "$destination.$stamp.bak" -Force
    }
    Copy-Item $file $destination -Force
}

$bossDll = Join-Path $bossBuild "BossRule.dll"
if (Test-Path $bossDll) {
    $destination = Join-Path $bossTarget "BossRule.dll"
    if (Test-Path $destination) {
        Copy-Item $destination "$destination.$stamp.bak" -Force
    }
    Copy-Item $bossDll $destination -Force
}

"Installed net50 build into $pluginRoot"
