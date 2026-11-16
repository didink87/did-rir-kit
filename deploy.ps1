# Build Release and install DID RIR Kit where Rhino.Inside.Revit loads it.
#
# RIR loads every .gha under %APPDATA%\Grasshopper\Libraries-Inside-Revit-<year> itself, after its own
# components (RhinoInside.Revit/GH/Guest.cs, GetAssembliesList). Plugins that reference
# RhinoInside.Revit.GH must live there: in the plain Libraries folder Grasshopper checks them before
# RIR is loaded, finds them incompatible and skips them without any error.
#
# Usage: powershell -ExecutionPolicy Bypass -File deploy.ps1 [-RevitYear 2026]
# Works while Revit is running: locked files are renamed to *.old (not loaded) and removed next time.
param([string]$RevitYear = "2026")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

$ErrorActionPreference = "Continue"
dotnet build (Join-Path $root "src\DID.RirKit.GH") -c Release --nologo -v q "-clp:ErrorsOnly"
$ErrorActionPreference = "Stop"
if ($LASTEXITCODE -ne 0) { Write-Host "Build gagal." -ForegroundColor Red; exit 1 }

$out = Join-Path $root "src\DID.RirKit.GH\bin\Release\net8.0-windows"
$dest = Join-Path $env:APPDATA "Grasshopper\Libraries-Inside-Revit-$RevitYear\DID-RirKit"
New-Item -ItemType Directory -Force $dest | Out-Null

# Leftovers from an earlier install that was locked by Revit.
Get-ChildItem $dest -Filter *.old -ErrorAction SilentlyContinue | ForEach-Object {
    try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch { }
}

$pending = $false
foreach ($f in "DID.RirKit.gha", "DID.RirKit.Core.dll", "DID.RirKit.Revit.dll") {
    $target = Join-Path $dest $f
    try {
        Copy-Item (Join-Path $out $f) $target -Force -ErrorAction Stop
    } catch {
        # Loaded by a running Revit: a loaded file can be renamed but not overwritten.
        $old = "$target.$(Get-Date -Format yyyyMMddHHmmss).old"
        Rename-Item $target $old
        Copy-Item (Join-Path $out $f) $target -Force
        $pending = $true
    }
}

# The plain Libraries folder must not hold a copy: Grasshopper would load it first and skip it.
$legacy = Join-Path $env:APPDATA "Grasshopper\Libraries\DID-RirKit"
if (Test-Path $legacy) {
    foreach ($file in @(Get-ChildItem $legacy -File)) {
        try { Remove-Item $file.FullName -Force -ErrorAction Stop }
        catch { Rename-Item $file.FullName "$($file.Name).$(Get-Date -Format yyyyMMddHHmmss).old"; $pending = $true }
    }
    if (@(Get-ChildItem $legacy -Force).Count -eq 0) { Remove-Item $legacy -Force }
}

Write-Host "Terpasang ke $dest" -ForegroundColor Green
if ($pending) { Write-Host "Revit sedang berjalan: versi baru aktif setelah Revit dibuka ulang." -ForegroundColor Yellow }
