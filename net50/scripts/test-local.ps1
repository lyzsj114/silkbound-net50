param(
    [string]$Dotnet = "..\..\work\.dotnet\dotnet.exe",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$repo = Split-Path -Parent $root
$dotnetPath = if ([IO.Path]::IsPathRooted($Dotnet)) {
    (Resolve-Path $Dotnet).Path
} else {
    (Resolve-Path (Join-Path $root $Dotnet)).Path
}

Push-Location $repo
try {
    & $dotnetPath build SSMP\SSMP.sln -c $Configuration
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnetPath test SSMP\SSMP.Tests\SSMP.Tests.csproj -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnetPath test BossRule.Tests\BossRule.Tests.csproj -c $Configuration
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnetPath test net50\Net50.Tests\Net50.Tests.csproj -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnetPath run --project net50\Net50.Smoke\Net50.Smoke.csproj -c $Configuration --no-build -- all
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
