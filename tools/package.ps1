# Builds the release ZIP: dist\DID-RirKit-<version>-Revit2026.zip
# Usage: powershell -ExecutionPolicy Bypass -File tools\package.ps1 -Version 1.0.0
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root "dist"
$stage = Join-Path $dist "DID-RirKit-$Version-Revit2026"
$zip = "$stage.zip"

$ErrorActionPreference = "Continue"
# No debug symbols: the DLLs must not carry local build paths.
dotnet build (Join-Path $root "src\DID.RirKit.GH") -c Release --no-incremental --nologo -v q "-clp:ErrorsOnly" `
    -p:Version=$Version -p:DebugType=none -p:DebugSymbols=false "-p:PathMap=$root=/src"
$ErrorActionPreference = "Stop"
if ($LASTEXITCODE -ne 0) { Write-Host "Build failed." -ForegroundColor Red; exit 1 }

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force (Join-Path $stage "plugin") | Out-Null
$out = Join-Path $root "src\DID.RirKit.GH\bin\Release\net8.0-windows"
foreach ($f in "DID.RirKit.gha", "DID.RirKit.Core.dll", "DID.RirKit.Revit.dll") {
    Copy-Item (Join-Path $out $f) (Join-Path $stage "plugin")
}
Copy-Item (Join-Path $root "installer\*") $stage
Copy-Item (Join-Path $root "LICENSE"), (Join-Path $root "THIRD-PARTY-NOTICES.md") $stage
Compress-Archive -Path "$stage\*" -DestinationPath $zip
Write-Host "Created $zip" -ForegroundColor Green
