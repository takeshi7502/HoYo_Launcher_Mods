param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [ValidateSet("x64", "x86", "ARM64")]
    [string]$Platform = "x64",
    [string]$OutputDir = "artifacts\HoYo_Launcher",
    [switch]$IncludeExtras
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

Write-Host "==> Building Rust / Tauri ($Configuration | $Platform)..." -ForegroundColor Cyan
npm.cmd ci
if ($LASTEXITCODE -ne 0) { throw "npm ci failed with exit code $LASTEXITCODE" }
$BuildArgs = @("run", "desktop:build", "--")
$TargetRoot = Join-Path $RepoRoot "src-tauri\target"
if ($Platform -ne "x64") {
    $Target = if ($Platform -eq "x86") { "i686-pc-windows-msvc" } else { "aarch64-pc-windows-msvc" }
    $BuildArgs += @("--target", $Target)
    $TargetRoot = Join-Path $TargetRoot $Target
}
if ($Configuration -eq "Debug") { $BuildArgs += "--debug" }
npm.cmd @BuildArgs
if ($LASTEXITCODE -ne 0) { throw "Tauri build failed with exit code $LASTEXITCODE" }
$Profile = $Configuration.ToLowerInvariant()
$Exe = Join-Path $TargetRoot "$Profile\hoyo-launcher.exe"
if (!(Test-Path -LiteralPath $Exe -PathType Leaf)) { throw "Executable missing: $Exe" }
$StageRoot = Join-Path $RepoRoot $OutputDir
New-Item -ItemType Directory -Path $StageRoot -Force | Out-Null
Copy-Item -LiteralPath $Exe -Destination (Join-Path $StageRoot "hoyo-launcher.exe") -Force
if ($IncludeExtras) {
    New-Item -ItemType Directory -Path (Join-Path $StageRoot "Docs") -Force | Out-Null
    Copy-Item "scripts\HoYoLauncher.bat" (Join-Path $StageRoot "HoYoLauncher.bat") -Force
    Copy-Item "docs\*" (Join-Path $StageRoot "Docs") -Recurse -Force
    Copy-Item "LICENSE" (Join-Path $StageRoot "LICENSE") -Force
}

Write-Host "==> Portable launcher: $StageRoot\hoyo-launcher.exe" -ForegroundColor Green

