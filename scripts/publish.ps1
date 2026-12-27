<#
.SYNOPSIS
    Builds and publishes Textract as a self-contained or framework-dependent Windows release bundle.
.PARAMETER SelfContained
    Bundles the .NET 10 runtime so the output runs on any Windows 10/11 x64 PC without installing .NET.
.PARAMETER Configuration
    Build configuration (default: Release).
.PARAMETER Runtime
    Target Windows runtime identifier (default: win-x64; use win-arm64 for ARM64 PCs).
#>
param(
    [switch]$SelfContained = $true,
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjPath = Join-Path $RepoRoot "src\Textract.App\Textract.App.csproj"
$OutDir = Join-Path $RepoRoot "dist\Textract-$Runtime"

Write-Host "Publishing Textract ($Configuration, $Runtime, SelfContained=$SelfContained)..." -ForegroundColor Cyan

if (Test-Path $OutDir) {
    Remove-Item $OutDir -Recurse -Force
}

$scFlag = if ($SelfContained) { "true" } else { "false" }

dotnet publish $ProjPath `
    -c $Configuration `
    -r $Runtime `
    --self-contained $scFlag `
    -p:PublishSingleFile=false `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $OutDir `
    --nologo

if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code $LASTEXITCODE"
}

Write-Host ""
Write-Host "Done! Ready-to-run build created at:" -ForegroundColor Green
Write-Host "  $OutDir\Textract.exe" -ForegroundColor White
