param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [string]$Repository,

    [string]$NotesFile = "",
    [switch]$Prerelease
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "GitHub CLI is required: https://cli.github.com/"
}
& gh auth status *> $null
if ($LASTEXITCODE -ne 0) {
    throw "GitHub CLI is not logged in. Run: gh auth login"
}

$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$zip = Join-Path $repo "artifacts\release\SilkboundNet50-$Version.zip"
$hash = "$zip.sha256"
if (-not (Test-Path $zip)) {
    throw "Release ZIP not found: $zip. Run package-release.ps1 first."
}
if (-not (Test-Path $hash)) {
    throw "Release hash not found: $hash"
}

$tag = "net50-v$Version"
$releaseArgs = @(
    "release", "create", $tag,
    $zip, $hash,
    "--repo", $Repository,
    "--title", "Silkbound Net50 $Version",
    "--target", "net50"
)
if ($Prerelease) {
    $releaseArgs += "--prerelease"
}
if (-not [string]::IsNullOrWhiteSpace($NotesFile)) {
    $releaseArgs += @("--notes-file", $NotesFile)
} else {
    $releaseArgs += @("--generate-notes")
}

& gh @releaseArgs
if ($LASTEXITCODE -ne 0) {
    throw "gh release create failed with exit code $LASTEXITCODE."
}
