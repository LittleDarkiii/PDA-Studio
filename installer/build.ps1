# Builds Installer-Ausgabe\PDA-Studio-<version>-Setup.exe. The setup brings .NET with it.
# Inno Setup: https://jrsoftware.org/isdl.php (path can be given with -Iscc)
param([string]$Iscc = "$PSScriptRoot\..\..\tools\InnoSetup\ISCC.exe")
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Iscc)) { throw "Inno Setup nicht gefunden: $Iscc" }
$root = Split-Path $PSScriptRoot -Parent
# a fresh folder, so that nothing left over from an older build gets into the setup
$publish = Join-Path $root "output\installer-$(Get-Date -Format yyyyMMdd-HHmmss)"
dotnet publish "$root\src\PdaStudio.App" -c Release -r win-x64 --self-contained true -o $publish
if ($LASTEXITCODE) { throw 'Bauen fehlgeschlagen' }
& $Iscc "/DSource=$publish" "$PSScriptRoot\PdaStudio.iss"
if ($LASTEXITCODE) { throw 'Installer fehlgeschlagen' }
