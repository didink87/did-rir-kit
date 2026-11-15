<#
.SYNOPSIS
  Builds the live Revit tests as a uniquely named DLL and prints the C# snippet
  to paste into mcp__revit__send_code_to_revit. See tests/live/README.md.
.PARAMETER Filter
  Only tests whose method name contains this text run (empty = all).
#>
param(
    [string]$Filter = ""
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "tests\DID.RirKit.LiveTests\DID.RirKit.LiveTests.csproj"
$outDir = Join-Path $root "tests\DID.RirKit.LiveTests\bin\live"
$assemblyName = "DIDLive_" + (Get-Date -Format "yyyyMMddHHmmss")

# A fresh assembly name each build lets Revit load the new bytes next to the old ones.
& dotnet build $project -c Debug "-p:AssemblyName=$assemblyName" -o $outDir --nologo -v quiet
if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed (exit $LASTEXITCODE)."
    exit $LASTEXITCODE
}

$dll = Join-Path $outDir ($assemblyName + ".dll")
if (-not (Test-Path $dll)) {
    Write-Error "Built DLL not found: $dll"
    exit 1
}

$filterLiteral = $Filter.Replace('\', '\\').Replace('"', '\"')

Write-Output ""
Write-Output "// Paste into mcp__revit__send_code_to_revit:"
Write-Output "var asm = System.Reflection.Assembly.Load(System.IO.File.ReadAllBytes(@""$dll""));"
Write-Output "var run = asm.GetType(""DID.RirKit.LiveTests.LiveRunner"").GetMethod(""RunAll"");"
Write-Output "return (string) run.Invoke(null, new object[] { document, ""$filterLiteral"" });"
