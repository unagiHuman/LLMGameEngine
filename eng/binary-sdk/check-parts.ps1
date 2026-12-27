#Requires -Version 7.0
# The borders between the parts of a js-three-parts game: who writes where, who knows whom, what they promised each other (docs/js-parts.md).
#   check-parts.ps1 [-Project <game>] [-Part enemies [-Base main]]
# With -Part and -Base also: what changed since <Base>, committed or not, is in that part only. Some hundred milliseconds; runs nothing of the game.
[CmdletBinding()]
param([Parameter(Position=0)][string]$Part,[string]$Base,[string]$Project='.',[string]$Node,[string]$Dotnet)
$ErrorActionPreference='Stop'
if(-not $Node){$Node=(Get-Command node -ErrorAction SilentlyContinue)?.Source}
if(-not $Node){Write-Host 'PARTS_NODE: this tool runs on Node.js 22 or later; install it or pass -Node <node.exe>.' -ForegroundColor Red;exit 1}
if($Base -and -not $Part){Write-Host 'PARTS_BASE: -Base needs the part whose changes are looked at: engine parts enemies -Base main' -ForegroundColor Red;exit 1}
$more=@();if($Part){$more+='--part',$Part};if($Base){$more+='--base',$Base}
& $Node (Join-Path $PSScriptRoot 'tools/parts/parts.mjs') $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Project) @more
exit $LASTEXITCODE
