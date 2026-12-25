#Requires -Version 7.0
# Cuts one large .glb or .gltf into a folder of squares that a js-three game loads as it goes (`World`, js/engine/world.js):
#   split-world.ps1 town.glb src\town [-Size 64] [-Far 2.5]
# Then in the game: await world.open('./town/', new GLTFLoader()). The folder is made anew each time; the .glb itself is not needed by the game.
[CmdletBinding()]
param([Parameter(Mandatory,Position=0)][string]$File,[Parameter(Mandatory,Position=1)][string]$Folder,
      [double]$Size=64,[double]$Far=2.5,[string]$Node,[string]$Dotnet)
$ErrorActionPreference='Stop'
if(-not $Node){$Node=(Get-Command node -ErrorAction SilentlyContinue)?.Source}
if(-not $Node){Write-Host 'JS_SPLIT_NODE: this tool runs on Node.js 22 or later; install it or pass -Node <node.exe>.' -ForegroundColor Red;exit 1}
$culture=[Globalization.CultureInfo]::InvariantCulture
& $Node (Join-Path $PSScriptRoot 'tools/world/split.mjs') $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($File) $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder) --size $Size.ToString($culture) --far $Far.ToString($culture)
exit $LASTEXITCODE
