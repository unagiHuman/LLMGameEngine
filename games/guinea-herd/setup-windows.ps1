#Requires -Version 7.0
# Creates a Windows project of this game from the published engine SDK (template js-ecs-fast) and copies the game into it.
#   pwsh games/guinea-herd/setup-windows.ps1 -OutputDirectory C:\games\guinea-herd
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,
      [string]$Sdk,
      [string]$EngineSdkRoot='C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk')
$ErrorActionPreference='Stop'
if(-not $Sdk){$Sdk=(Get-Content -LiteralPath (Join-Path $EngineSdkRoot 'current.json') -Raw | ConvertFrom-Json).sdk}
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if(Test-Path -LiteralPath $out){throw "Output already exists: $out"}
& (Join-Path $Sdk 'new-game.ps1') -Template js-ecs-fast -Name GuineaHerd -OutputDirectory $out
if(-not (Test-Path -LiteralPath (Join-Path $out 'GuineaHerd.csproj'))){throw 'new-game.ps1 did not create GuineaHerd.csproj'}
# The template's own sample files are replaced by the game's.
foreach($f in 'Program.cs','Swarm.cs','Boxes.cs','src/index.js','src/index.html'){Remove-Item -LiteralPath (Join-Path $out $f)}
Copy-Item -Path (Join-Path $PSScriptRoot '*.cs') -Destination $out
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tsconfig.json') -Destination $out
Copy-Item -Path (Join-Path $PSScriptRoot 'src/*') -Destination (Join-Path $out 'src') -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'types') -Destination $out -Recurse
Write-Output "Created $out"
Write-Output "Build: & '$Sdk/build-game.ps1' -Project '$out' -OutputDirectory '$out-product'"
Write-Output "Run:   dotnet '$out-product/GuineaHerd.dll' --scene valley"
