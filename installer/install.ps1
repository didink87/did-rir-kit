# DID RIR Kit installer. Copies the prebuilt plugin to the folder Rhino.Inside.Revit loads itself.
#
# Usage: double-click install.cmd (or uninstall.cmd), or
#        powershell -ExecutionPolicy Bypass -File install.ps1 [-Uninstall]
# Works while Revit is running: locked files are renamed to *.old (not loaded) and removed next time.
param([switch]$Uninstall)
$ErrorActionPreference = "Stop"

# The build references the Revit 2026 API, so this package installs for Revit 2026 only.
$year = "2026"
$files = "DID.RirKit.gha", "DID.RirKit.Core.dll", "DID.RirKit.Revit.dll"
$source = Join-Path $PSScriptRoot "plugin"
$dest = Join-Path $env:APPDATA "Grasshopper\Libraries-Inside-Revit-$year\DID-RirKit"
$legacy = Join-Path $env:APPDATA "Grasshopper\Libraries\DID-RirKit"
$script:pending = $false

# A file loaded by a running Revit cannot be deleted or overwritten, but it can be renamed.
function Remove-PluginFile($path) {
    if (-not (Test-Path -LiteralPath $path)) { return }
    try { Remove-Item -LiteralPath $path -Force }
    catch {
        Rename-Item -LiteralPath $path "$(Split-Path $path -Leaf).$(Get-Date -Format yyyyMMddHHmmssfff).old"
        $script:pending = $true
    }
}

function Remove-PluginFolder($folder) {
    if (-not (Test-Path -LiteralPath $folder)) { return }
    foreach ($f in $files) { Remove-PluginFile (Join-Path $folder $f) }
    Get-ChildItem -LiteralPath $folder -Filter *.old | ForEach-Object {
        try { Remove-Item -LiteralPath $_.FullName -Force } catch { }
    }
    if (@(Get-ChildItem -LiteralPath $folder -Force).Count -eq 0) { Remove-Item -LiteralPath $folder -Force }
}

try {
    if ($Uninstall) {
        Remove-PluginFolder $dest
        Remove-PluginFolder $legacy
        Write-Host "DID RIR Kit was removed." -ForegroundColor Green
        if ($script:pending) { Write-Host "Revit is running: restart Revit to unload the plugin." -ForegroundColor Yellow }
        exit 0
    }

    foreach ($f in $files) {
        if (-not (Test-Path -LiteralPath (Join-Path $source $f))) {
            throw "Missing 'plugin\$f'. Extract the whole ZIP first, then run install.cmd. (A source checkout has no 'plugin' folder: use deploy.ps1.)"
        }
    }

    $addins = "$env:ProgramData\Autodesk\Revit\Addins\$year", "$env:APPDATA\Autodesk\Revit\Addins\$year"
    if (-not ($addins | Where-Object { Test-Path (Join-Path $_ "RhinoInside.Revit*") })) {
        Write-Host "Warning: Rhino.Inside.Revit for Revit $year was not found. The kit needs it." -ForegroundColor Yellow
    }

    New-Item -ItemType Directory -Force $dest | Out-Null
    Get-ChildItem -LiteralPath $dest -Filter *.old | ForEach-Object {
        try { Remove-Item -LiteralPath $_.FullName -Force } catch { }
    }
    foreach ($f in $files) {
        $target = Join-Path $dest $f
        Remove-PluginFile $target
        Copy-Item -LiteralPath (Join-Path $source $f) $target -Force
        # Downloaded files carry the "blocked" mark, which can stop .NET from loading them.
        Unblock-File -LiteralPath $target
    }
    # A copy in the plain Libraries folder would be loaded first and silently skipped.
    Remove-PluginFolder $legacy

    Write-Host "DID RIR Kit installed to $dest" -ForegroundColor Green
    if ($script:pending) { Write-Host "Revit is running: restart Revit to load the new version." -ForegroundColor Yellow }
    else { Write-Host "Start Revit, then Rhino.Inside.Revit, then Grasshopper." }
    exit 0
} catch {
    Write-Host "Failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
