# build.ps1 — Build all projects in the BizEnergy Driver SDK repo
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

Write-Host "Building BizEnergy Driver SDK ($Configuration)..."
dotnet build "$RepoRoot\BizEnergy.Drivers.sln" --configuration $Configuration

Write-Host ""
Write-Host "Build complete!" -ForegroundColor Green
