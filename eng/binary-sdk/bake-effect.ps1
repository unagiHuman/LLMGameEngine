#Requires -Version 7.0
# Computes a fire, a rising smoke or an explosion as a fluid and films it for a js-three game (`Film`, js/engine/film.js):
#   bake-effect.ps1 fire|smoke|explosion src\fire.json [-Wide 1] [-Tall 1] [-Wind 0] [-Wild 1] [-Seed 1] [-Draft] [-Look sheet.png]
# Writes src\fire.json and src\fire.png, and shows eight moments in one picture (EFFECT_LOOK). One to three minutes on the processor; -Draft: some seconds, coarse, to choose by.
[CmdletBinding()]
param([Parameter(Mandatory,Position=0)][ValidateSet('fire','smoke','explosion')][string]$Kind,[Parameter(Mandatory,Position=1)][string]$Out,
      [double]$Wide=1,[double]$Tall=1,[double]$Wind=0,[double]$Wild=1,[int]$Seed=1,[switch]$Draft,[string]$Look,[string]$Node,[string]$Dotnet)
$ErrorActionPreference='Stop'
if(-not $Node){$Node=(Get-Command node -ErrorAction SilentlyContinue)?.Source}
if(-not $Node){Write-Host 'EFFECT_BAKE_NODE: this tool runs on Node.js 22 or later; install it or pass -Node <node.exe>.' -ForegroundColor Red;exit 1}
$paths=$ExecutionContext.SessionState.Path;$culture=[Globalization.CultureInfo]::InvariantCulture;$file=$paths.GetUnresolvedProviderPathFromPSPath($Out)
if([IO.Path]::GetExtension($file) -ne '.json'){Write-Host 'EFFECT_BAKE: the file to write ends in .json (src\fire.json)' -ForegroundColor Red;exit 1}
$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
$sheet=if($Look){$paths.GetUnresolvedProviderPathFromPSPath($Look)}else{Join-Path ([IO.Path]::GetTempPath()) ('effect-look/'+[IO.Path]::GetFileNameWithoutExtension($file)+'.png')}
$more=@('--wide',$Wide.ToString($culture),'--tall',$Tall.ToString($culture),'--wind',$Wind.ToString($culture),'--wild',$Wild.ToString($culture),'--seed',"$Seed",'--look',$sheet);if($Draft){$more+='--draft'}
& $Node (Join-Path $PSScriptRoot 'tools/effect/bake.mjs') $Kind $file @more
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
Write-Output "EFFECT_LOOK $sheet"
