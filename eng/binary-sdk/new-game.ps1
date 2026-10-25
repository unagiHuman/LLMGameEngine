#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development','scene-game','scene-window','scene-ui','scene-audio','scene-events','scene-kit','scene-flow','scene-camera','scene-tween','scene-sprite','scene-flipbook','scene-physics2d','scene-tilemap','scene-skeletal','scene-animation-mixer','scene-animation-state','scene-navigation-npc','scene-combat','scene-spawn-wave','scene-inventory','scene-dialogue','scene-host','browser-host','browser-scene','browser-surface')][string]$Template='gravity-gate-development',
      [Parameter(Mandatory)][string]$Name,[string]$OutputDirectory,[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
if(-not $OutputDirectory){$OutputDirectory=Join-Path (Get-Location).Path $Name}
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(-not $PSBoundParameters.ContainsKey('Dotnet')){
    . (Join-Path $sdk 'dotnet-host.ps1')
    $Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
}
& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --binarySdk $sdk --template (Join-Path $sdk ('templates/'+$Template)) --name $Name --output $output
if($LASTEXITCODE -eq 0){Write-Host "Game created: $output"}
exit $LASTEXITCODE
