param(
    [string]$GameRoot = "",
    [string]$PackageZip = "",
    [string]$Repository = "lyzsj114/silkbound-net50",
    [switch]$NoSaveBackup,
    [switch]$Launch
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Find-SilksongRoot {
    $candidates = [System.Collections.Generic.List[string]]::new()
    $default = "C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong"
    $candidates.Add($default)

    $steam = Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue
    if ($steam -and $steam.SteamPath) {
        $steamRoot = $steam.SteamPath.Replace("/", "\")
        $candidates.Add((Join-Path $steamRoot "steamapps\common\Hollow Knight Silksong"))
        $libraries = Join-Path $steamRoot "steamapps\libraryfolders.vdf"
        if (Test-Path $libraries) {
            $text = Get-Content $libraries -Raw
            foreach ($match in [regex]::Matches($text, '"path"\s+"([^"]+)"')) {
                $library = $match.Groups[1].Value.Replace("\\", "\")
                $candidates.Add((Join-Path $library "steamapps\common\Hollow Knight Silksong"))
            }
        }
    }

    foreach ($candidate in $candidates | Select-Object -Unique) {
        if (Test-Path (Join-Path $candidate "Hollow Knight Silksong.exe")) {
            return (Resolve-Path $candidate).Path
        }
    }
    return $null
}

function Download-LatestPackage {
    param([string]$Repo)

    if ([string]::IsNullOrWhiteSpace($Repo)) {
        throw "No release package was supplied and no -Repository owner/name was provided."
    }
    $releases = Invoke-RestMethod `
        -Headers @{ "User-Agent" = "SilkboundNet50-Installer" } `
        -Uri "https://api.github.com/repos/$Repo/releases?per_page=20"
    $release = $releases |
        Where-Object {
            -not $_.draft -and
            ($_.assets | Where-Object { $_.name -like "SilkboundNet50-*.zip" })
        } |
        Select-Object -First 1
    if (-not $release) {
        throw "Repository $Repo does not have a published SilkboundNet50 ZIP."
    }
    $asset = $release.assets |
        Where-Object { $_.name -like "SilkboundNet50-*.zip" } |
        Select-Object -First 1

    $downloadDir = Join-Path $env:TEMP "SilkboundNet50"
    New-Item -ItemType Directory -Force $downloadDir | Out-Null
    $path = Join-Path $downloadDir $asset.name
    Invoke-WebRequest -Headers @{ "User-Agent" = "SilkboundNet50-Installer" } `
        -Uri $asset.browser_download_url -OutFile $path

    $hashAsset = $release.assets |
        Where-Object { $_.name -eq "$($asset.name).sha256" } |
        Select-Object -First 1
    $expectedHash = $null
    if ($hashAsset) {
        $hashContent = (Invoke-WebRequest -UseBasicParsing `
            -Headers @{ "User-Agent" = "SilkboundNet50-Installer" } `
            -Uri $hashAsset.browser_download_url).Content
        $hashText = if ($hashContent -is [byte[]]) {
            [Text.Encoding]::UTF8.GetString($hashContent)
        } else {
            [string]$hashContent
        }
        $hashText = $hashText.Trim()
        $expectedHash = ($hashText -split '\s+')[0].ToLowerInvariant()
    }
    return [pscustomobject]@{
        Path = $path
        Sha256 = $expectedHash
    }
}

function Copy-PackageTree {
    param([string]$Source, [string]$Destination)

    foreach ($file in Get-ChildItem $Source -Recurse -File -Force) {
        $relative = $file.FullName.Substring($Source.Length + 1)
        if ($relative -eq "install.ps1" -or $relative -eq "uninstall.ps1") {
            continue
        }
        if ($relative.StartsWith("BepInEx\config\", [StringComparison]::OrdinalIgnoreCase)) {
            $existing = Join-Path $Destination $relative
            if (Test-Path $existing) {
                continue
            }
        }
        $target = Join-Path $Destination $relative
        New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
    }
}

if (Get-Process -Name "Hollow Knight Silksong" -ErrorAction SilentlyContinue) {
    throw "Close Hollow Knight: Silksong before installing or updating."
}

if ([string]::IsNullOrWhiteSpace($GameRoot)) {
    $GameRoot = Find-SilksongRoot
}
if ([string]::IsNullOrWhiteSpace($GameRoot)) {
    throw "Silksong was not found. Pass -GameRoot 'D:\SteamLibrary\steamapps\common\Hollow Knight Silksong'."
}
$GameRoot = (Resolve-Path $GameRoot).Path
if (-not (Test-Path (Join-Path $GameRoot "Hollow Knight Silksong.exe"))) {
    throw "GameRoot does not contain Hollow Knight Silksong.exe: $GameRoot"
}

if ([string]::IsNullOrWhiteSpace($PackageZip)) {
    $download = Download-LatestPackage -Repo $Repository
    $PackageZip = $download.Path
    $expectedHash = $download.Sha256
} else {
    $hashFile = "$PackageZip.sha256"
    $expectedHash = if (Test-Path $hashFile) {
        ((Get-Content $hashFile -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
    } else {
        $null
    }
}
if (-not (Test-Path $PackageZip)) {
    throw "Release ZIP not found: $PackageZip"
}
$PackageZip = (Resolve-Path $PackageZip).Path
if ($expectedHash) {
    $actualHash = (Get-FileHash $PackageZip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne $expectedHash) {
        throw "Release ZIP hash mismatch. Expected $expectedHash, got $actualHash."
    }
    Write-Host "Verified release SHA256: $actualHash"
}

$work = Join-Path $env:TEMP ("SilkboundNet50-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    Expand-Archive -LiteralPath $PackageZip -DestinationPath $work
    $versionFile = Join-Path $work "VERSION.txt"
    if (-not (Test-Path $versionFile)) {
        throw "Invalid release ZIP: VERSION.txt is missing."
    }
    foreach ($required in @(
        "BepInEx\plugins\SSMP\SSMP.dll",
        "BepInEx\plugins\SSMP\Net50.Core.dll",
        "BepInEx\plugins\SSMP\Net50.Steam.dll",
        "BepInEx\plugins\BossRule\BossRule.dll",
        "BepInEx\core\BepInEx.Preloader.dll",
        "winhttp.dll"
    )) {
        if (-not (Test-Path (Join-Path $work $required))) {
            throw "Invalid release ZIP: missing $required"
        }
    }

    $backupRoot = Join-Path $env:USERPROFILE ("Documents\SilkboundNet50-Backups\" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
    $pluginBackup = Join-Path $backupRoot "plugins"
    foreach ($plugin in @("SSMP", "BossRule")) {
        $source = Join-Path $GameRoot "BepInEx\plugins\$plugin"
        if (Test-Path $source) {
            $target = Join-Path $pluginBackup $plugin
            New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
            Copy-Item -LiteralPath $source -Destination $target -Recurse -Force
        }
    }
    $oldVersion = Join-Path $GameRoot "VERSION.txt"
    if (Test-Path $oldVersion) {
        New-Item -ItemType Directory -Force $backupRoot | Out-Null
        Copy-Item -LiteralPath $oldVersion -Destination (Join-Path $backupRoot "VERSION.txt.before-net50") -Force
    }

    if (-not $NoSaveBackup) {
        $saves = Join-Path $env:USERPROFILE "AppData\LocalLow\Team Cherry\Hollow Knight Silksong"
        if ((Test-Path $saves) -and (Get-ChildItem $saves -Force | Select-Object -First 1)) {
            New-Item -ItemType Directory -Force $backupRoot | Out-Null
            $saveZip = Join-Path $backupRoot ("saves-" + (Get-Date -Format "yyyyMMdd-HHmmss-fff") + ".zip")
            Compress-Archive -Path (Join-Path $saves "*") -DestinationPath $saveZip -CompressionLevel Optimal
            Write-Host "Save backup: $saveZip"
        }
    }

    Copy-PackageTree -Source $work -Destination $GameRoot
    Write-Host "Installed $(Get-Content $versionFile -TotalCount 1) into $GameRoot"
    Write-Host "Plugin backup: $backupRoot"

    if ($Launch) {
        Start-Process (Join-Path $GameRoot "Hollow Knight Silksong.exe") -WorkingDirectory $GameRoot
    }
} finally {
    if (Test-Path $work) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
