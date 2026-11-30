# Throwaway (Task 1 spike): builds tests/DID.RirKit.Spike to a uniquely named DLL and prints its path.
$root = Split-Path -Parent $PSScriptRoot
$name = "DIDSpike_" + (Get-Date -Format "yyyyMMddHHmmss")
$out = Join-Path $root "tests\DID.RirKit.Spike\bin\live"
& dotnet build (Join-Path $root "tests\DID.RirKit.Spike\DID.RirKit.Spike.csproj") -c Debug "-p:AssemblyName=$name" -o $out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output (Join-Path $out ($name + ".dll"))
