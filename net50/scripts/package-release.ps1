param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z.-]*$')]
    [string]$Version,

    [string]$BaselineVersion = "0.3.38",
    [string]$BaselineSha256 = "F0FF3ACF7B4FDB8657B9564FB094DC56B9E465D7944C2C112DEB43848C39FC26",
    [string]$RepositoryUrl = "",
    [string]$OutputDirectory = "",
    [string]$Dotnet = "",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$scripts = $PSScriptRoot
$net50Root = Split-Path -Parent $scripts
$repo = Split-Path -Parent $net50Root
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repo "artifacts\release"
}

if ([string]::IsNullOrWhiteSpace($Dotnet)) {
    $localDotnet = Join-Path (Split-Path -Parent $repo) "work\.dotnet\dotnet.exe"
    $Dotnet = if (Test-Path $localDotnet) { $localDotnet } else { "dotnet" }
}

if ([string]::IsNullOrWhiteSpace($RepositoryUrl)) {
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_REPOSITORY)) {
        $RepositoryUrl = "https://github.com/$env:GITHUB_REPOSITORY"
    } elseif (Test-Path (Join-Path $repo ".git")) {
        $origin = (& git -C $repo remote get-url origin 2>$null)
        if ($LASTEXITCODE -eq 0 -and $origin -match '^https://github\.com/') {
            $RepositoryUrl = $origin -replace '\.git$', ''
        }
    }
}

$baselineName = "SilksongCoop-$BaselineVersion.zip"
$baselineUrl = "https://github.com/Dahshan228/silkbound/releases/download/v$BaselineVersion/$baselineName"
$cacheDir = Join-Path $repo ".cache\release"
$baselineZip = Join-Path $cacheDir $baselineName
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
$staging = Join-Path $outputRoot "staging-$Version"
$resolvedStaging = [IO.Path]::GetFullPath($staging)
$outputPrefix = $outputRoot.TrimEnd(
    [IO.Path]::DirectorySeparatorChar,
    [IO.Path]::AltDirectorySeparatorChar
) + [IO.Path]::DirectorySeparatorChar
if (-not $resolvedStaging.StartsWith($outputPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Release staging directory escaped the output directory."
}

New-Item -ItemType Directory -Force $cacheDir, $outputRoot | Out-Null

if (-not (Test-Path $baselineZip)) {
    Write-Host "Downloading pinned Silkbound baseline $BaselineVersion..."
    Invoke-WebRequest -Uri $baselineUrl -OutFile $baselineZip
}

$actualSha = (Get-FileHash $baselineZip -Algorithm SHA256).Hash
if ($actualSha -ne $BaselineSha256.ToUpperInvariant()) {
    throw "Baseline archive hash mismatch. Expected $BaselineSha256, got $actualSha."
}

$localProps = Join-Path $repo "SSMP\SSMP\LocalBuildProperties.props"
if (-not (Test-Path $localProps)) {
    throw "Missing $localProps. Copy LocalBuildProperties_example.props and point GameLibsDir at a licensed Silksong install."
}
$localConfig = Get-Content $localProps -Raw
if ($localConfig -notmatch '<UseInstalledGameLibs>true</UseInstalledGameLibs>') {
    throw "The release build must use installed game libraries. Set UseInstalledGameLibs=true in LocalBuildProperties.props."
}

Push-Location $repo
try {
    if (-not $SkipTests) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $scripts "test-local.ps1") -Dotnet $Dotnet
        if ($LASTEXITCODE -ne 0) {
            throw "Local test suite failed with exit code $LASTEXITCODE."
        }
    }

    & $Dotnet build "SSMP\SSMP.sln" -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "SSMP solution build failed with exit code $LASTEXITCODE."
    }

    & $Dotnet build "BossRule\BossRule.csproj" -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "BossRule build failed with exit code $LASTEXITCODE."
    }
} finally {
    Pop-Location
}

if (Test-Path $staging) {
    Remove-Item -LiteralPath $staging -Recurse -Force
}
Expand-Archive -LiteralPath $baselineZip -DestinationPath $staging

$ssmpBuild = Join-Path $repo "SSMP\bin\Release\netstandard2.1"
$bossBuild = Join-Path $repo "BossRule\bin\Release\netstandard2.1"
$ssmpTarget = Join-Path $staging "BepInEx\plugins\SSMP"
$bossTarget = Join-Path $staging "BepInEx\plugins\BossRule"
New-Item -ItemType Directory -Force $ssmpTarget, $bossTarget | Out-Null

$ssmpFiles = @(
    "SSMP.dll",
    "SSMP.deps.json",
    "Net50.Core.dll",
    "Net50.Steam.dll",
    "BouncyCastle.Cryptography.dll"
)
foreach ($name in $ssmpFiles) {
    $source = Join-Path $ssmpBuild $name
    if (-not (Test-Path $source)) {
        throw "Build output missing: $source"
    }
    Copy-Item -LiteralPath $source -Destination (Join-Path $ssmpTarget $name) -Force
}

$bossDll = Join-Path $bossBuild "BossRule.dll"
if (-not (Test-Path $bossDll)) {
    throw "Build output missing: $bossDll"
}
Copy-Item -LiteralPath $bossDll -Destination (Join-Path $bossTarget "BossRule.dll") -Force

$oldSourceZip = Get-ChildItem $staging -Filter "SSMP-source-*.zip" -File -ErrorAction SilentlyContinue
$oldSourceZip | Remove-Item -Force

$commit = (& git -C $repo rev-parse --short=12 HEAD 2>$null)
if ($LASTEXITCODE -ne 0) {
    $commit = "working-tree"
}
$builtAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$versionText = @"
SilkboundNet50 $Version
Baseline Silkbound $BaselineVersion
Net50 source: $RepositoryUrl
Commit: $commit
Built: $builtAt
Experimental build: both players must install the same release.
"@
Set-Content -LiteralPath (Join-Path $staging "VERSION.txt") -Value $versionText -Encoding UTF8

$sourceText = @"
Silkbound Net50 $Version

Source repository:
$RepositoryUrl

Revision:
$commit

This release is based on Silkbound $BaselineVersion. SSMP remains licensed
under LGPL-2.1; its corresponding source is the SSMP directory in the source
repository above. BossRule is licensed under MIT.
"@
Set-Content -LiteralPath (Join-Path $staging "SOURCE.txt") -Value $sourceText -Encoding UTF8

$releaseReadme = @"
Silkbound Net50 $Version
=========================

This is the experimental net50 co-op build. Both players must install exactly
the same ZIP before testing together.

Install:
1. Exit Silksong and Steam completely.
2. Back up saves if this is your first test.
3. Run install.ps1 from this folder in PowerShell, or unzip this archive into
   the Silksong game folder while the game is closed.
4. Start Silksong normally from Steam.

Updates:
Download the newer ZIP and run install.ps1 again. The installer keeps save data,
configuration and BossRule marks.

Net50 commands:
Use the in-game chat (Y). Host with /net50 hostlobby, then /net50 invite.
The guest can use the Steam invite or /net50 joinlobby <lobbyId>.
Direct connection testing is available with /net50 host and
/net50 join <host SteamID64>.

Do not use the upstream Silkbound Launcher to update this experimental build:
it points at the stable upstream release and would replace these DLLs.
"@
Set-Content -LiteralPath (Join-Path $staging "NET50-README.txt") -Value $releaseReadme -Encoding UTF8

Copy-Item -LiteralPath (Join-Path $scripts "install.ps1") -Destination (Join-Path $staging "install.ps1") -Force
Copy-Item -LiteralPath (Join-Path $scripts "uninstall.ps1") -Destination (Join-Path $staging "uninstall.ps1") -Force

$manifestFiles = Get-ChildItem $staging -Recurse -File -Force |
    Where-Object { $_.Name -ne "SHA256SUMS.txt" } |
    ForEach-Object {
        $relative = $_.FullName.Substring($staging.Length + 1).Replace("\", "/")
        [pscustomobject]@{
            path = $relative
            size = $_.Length
            sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    } |
    Sort-Object path

$manifest = [pscustomobject]@{
    product = "SilkboundNet50"
    version = $Version
    baselineVersion = $BaselineVersion
    commit = $commit
    builtAtUtc = $builtAt
    files = $manifestFiles
}
$manifest | ConvertTo-Json -Depth 4 |
    Set-Content -LiteralPath (Join-Path $staging "net50-release-manifest.json") -Encoding UTF8

$manifestFiles |
    ForEach-Object { "$($_.sha256)  $($_.path)" } |
    Set-Content -LiteralPath (Join-Path $staging "SHA256SUMS.txt") -Encoding ASCII

$packageName = "SilkboundNet50-$Version.zip"
$packagePath = Join-Path $outputRoot $packageName
if (Test-Path $packagePath) {
    Remove-Item -LiteralPath $packagePath -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open(
    $packagePath,
    [IO.Compression.ZipArchiveMode]::Create
)
try {
    foreach ($file in Get-ChildItem $staging -Recurse -File -Force) {
        $entryName = $file.FullName.Substring($staging.Length + 1).Replace("\", "/")
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive,
            $file.FullName,
            $entryName,
            [IO.Compression.CompressionLevel]::Optimal
        ) | Out-Null
    }
} finally {
    $archive.Dispose()
}

$packageHash = (Get-FileHash $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$packagePath.sha256" -Value "$packageHash  $packageName" -Encoding ASCII

$resolvedPackage = (Resolve-Path $packagePath).Path
Write-Host "RELEASE_ZIP=$resolvedPackage"
Write-Host "RELEASE_SHA256=$packageHash"
