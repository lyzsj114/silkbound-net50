param(
    [string]$Dotnet = "..\..\work\.dotnet\dotnet.exe",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$repo = Split-Path -Parent $root
$dotnetPath = (Resolve-Path (Join-Path $root $Dotnet)).Path

Push-Location $repo
try {
    & $dotnetPath run --project net50\Net50.SteamProbe\Net50.SteamProbe.csproj -c $Configuration
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
