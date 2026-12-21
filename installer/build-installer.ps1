# Builds the RoutEx installer: publishes the app (self-contained, without debug files) and runs Inno Setup.
# Usage:  .\installer\build-installer.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "RoutEx\RoutEx.csproj"

# Read the version (YY.MM.N) from the project file.
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> found in the project file." }

# Find Inno Setup.
$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command iscc -ErrorAction SilentlyContinue).Source }
if (-not $iscc) { throw "Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup" }

# Publish from scratch.
$pub = Join-Path $root "publish"
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
dotnet publish $proj -c Release -r win-x64 --self-contained -p:Platform=x64 -o $pub
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

# Build the installer.
& $iscc "/DAppVersion=$version" (Join-Path $PSScriptRoot "RoutEx.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed." }

Write-Host "Done: $(Join-Path $PSScriptRoot "Output\RoutEx-Setup-$version.exe")"
