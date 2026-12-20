param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$userDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if (Test-Path $userDotnet) {
    $env:DOTNET_ROOT = Join-Path $env:USERPROFILE ".dotnet"
    $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    Write-Host "Building CostCraft.sln ($Configuration)..." -ForegroundColor Cyan
    dotnet build CostCraft.sln -c $Configuration
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "Running unit tests..." -ForegroundColor Cyan
    dotnet test CostCraft.sln -c $Configuration --no-build --verbosity normal
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
