# Teste puis recompile Publish\OptiLorz.exe. Nécessite le SDK .NET 10.
$ErrorActionPreference = 'Stop'
$env:PATH = "$env:USERPROFILE\.dotnet;$env:PATH"
$env:DOTNET_NOLOGO = '1'

dotnet test "$PSScriptRoot\Tests\OptiLorz.Tests"
if ($LASTEXITCODE -ne 0) { throw 'Des tests échouent : publication annulée.' }

dotnet publish "$PSScriptRoot\src\OptiLorz.App" -c Release -o "$PSScriptRoot\Publish" -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'La publication a échoué.' }

Get-FileHash "$PSScriptRoot\Publish\OptiLorz.exe" | Format-List Path, Hash
