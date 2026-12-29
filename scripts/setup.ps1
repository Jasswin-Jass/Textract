<#
.SYNOPSIS
    One-step setup script for Textract on Windows 10/11.
    Checks prerequisites, builds Release binaries, runs tests, and optionally creates a Desktop/Start Menu shortcut.
.PARAMETER CreateShortcuts
    Creates Start Menu and Desktop shortcuts pointing to the built Textract.exe.
.PARAMETER LaunchAfterSetup
    Starts Textract in the system tray immediately after setup completes.
.PARAMETER SkipTests
    Skips running automated unit tests.
#>
param(
    [switch]$CreateShortcuts,
    [switch]$LaunchAfterSetup,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

Write-Host "=== Textract Setup ===" -ForegroundColor Cyan

# 1. Check .NET 10 SDK
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK 10 is required to build from source. Install via: winget install Microsoft.DotNet.SDK.10"
}
$sdks = dotnet --list-sdks
$hasNet10 = $sdks | Where-Object { $_ -match '^10\.' }
if (-not $hasNet10) {
    $found = if ($sdks) { ($sdks -join ", ") } else { "none" }
    throw ".NET 10 SDK is required (installed SDKs: $found). Install via: winget install Microsoft.DotNet.SDK.10"
}
$sdkVersion = dotnet --version
Write-Host ".NET SDK detected: $sdkVersion" -ForegroundColor Green

# 1b. Check Microsoft Visual C++ 2015-2022 Redistributable (required by onnxruntime.dll)
$vcDll = Join-Path $env:SystemRoot "System32\msvcp140_1.dll"
$vcRtDll = Join-Path $env:SystemRoot "System32\vcruntime140_1.dll"
if (-not (Test-Path $vcDll) -or -not (Test-Path $vcRtDll)) {
    Write-Warning "Microsoft Visual C++ 2015-2022 Redistributable (x64) appears to be missing (needed by PP-OCRv5 / onnxruntime.dll)."
    Write-Warning "Install it via: winget install Microsoft.VCRedist.2015+.x64"
}

# 2. Check Windows Desktop runtime / restore & build
Write-Host "`nBuilding Textract (Release)..." -ForegroundColor Cyan
dotnet build (Join-Path $RepoRoot "Textract.sln") -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

# 3. Run Tests
if (-not $SkipTests) {
    Write-Host "`nRunning automated tests..." -ForegroundColor Cyan
    dotnet test (Join-Path $RepoRoot "Textract.sln") -c Release --no-build --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

$ExePath = Join-Path $RepoRoot "src\Textract.App\bin\Release\net10.0-windows10.0.19041.0\Textract.exe"
if (-not (Test-Path $ExePath)) {
    throw "Expected executable not found at $ExePath"
}

# 5. Optional Shortcuts
if ($CreateShortcuts) {
    $shell = New-Object -ComObject WScript.Shell
    $exeDir = Split-Path -Parent $ExePath
    $shortcutIco = Join-Path $exeDir "textract-txt.ico"
    $srcIco = Join-Path $RepoRoot "src\Textract.App\Assets\textract.ico"
    if (Test-Path $srcIco) {
        Copy-Item $srcIco $shortcutIco -Force
    }
    $iconLocation = if (Test-Path $shortcutIco) { "$shortcutIco,0" } else { "$ExePath,0" }

    $locations = @(
        (Join-Path ([Environment]::GetFolderPath("Desktop")) "Textract.lnk"),
        (Join-Path ([Environment]::GetFolderPath("StartMenu")) "Programs\Textract.lnk")
    )
    foreach ($lnkPath in $locations) {
        $parent = Split-Path -Parent $lnkPath
        if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent | Out-Null }
        $sc = $shell.CreateShortcut($lnkPath)
        $sc.TargetPath = $ExePath
        $sc.WorkingDirectory = $exeDir
        $sc.IconLocation = $iconLocation
        $sc.Description = "Textract — Live on-screen text & code extractor"
        $sc.Save()
        Write-Host "Shortcut created: $lnkPath" -ForegroundColor Green
    }
    Start-Process -FilePath "ie4uinit.exe" -ArgumentList "-show" -NoNewWindow -ErrorAction SilentlyContinue
}

Write-Host "`nSetup complete!" -ForegroundColor Green
Write-Host "Executable: $ExePath"
Write-Host "Shortcut: Ctrl+Alt+Space (Select an area & copy text in exact format)"

if ($LaunchAfterSetup) {
    Start-Process -FilePath $ExePath
    Write-Host "Textract launched in the system tray." -ForegroundColor Cyan
}
