#Requires -Version 7.5
param(
    [Parameter(Mandatory)][string]$Project,
    [ValidateRange(1,7200)][int]$Frames=3600,
    [ValidateSet('live','exercise','restart')][string]$Mode='live',
    [string]$RuntimeJson = (Join-Path $env:LOCALAPPDATA 'MetaXR/MetaXrSimulator/76/meta_openxr_simulator.json')
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$common=git -C $root rev-parse --path-format=absolute --git-common-dir
if($LASTEXITCODE){throw 'Engine checkout required'}
$shared=Split-Path $common
$dotnet=Join-Path $shared '.tools/dotnet/dotnet.exe'
$projectDir=(Resolve-Path -LiteralPath $Project).Path
$runtime=(Resolve-Path -LiteralPath $RuntimeJson).Path
$manifest=Get-Content -LiteralPath (Join-Path $projectDir 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
if(!$manifest.binarySdk.sdkRoot){throw 'The project must be created with the published SDK'}
$sdk=[IO.Path]::GetFullPath($manifest.binarySdk.sdkRoot,$projectDir)
$hostDir=Join-Path $root 'src/Engine.Quest.Simulator'
$target=Join-Path (Split-Path $projectDir) ('.build/quest-sim-'+[guid]::NewGuid().ToString('N').Substring(0,10))
Push-Location $root
try {
    & $dotnet build $hostDir -r win-x64 -c Release -p:RestoreLockedMode=true
    if($LASTEXITCODE){throw 'Simulator build failed'}
    & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $projectDir -Runtime CoreCLR -OutputDirectory $target
    if($LASTEXITCODE){throw 'Game build failed'}
    & node (Join-Path $hostDir 'run.cjs') $target $Frames $Mode $runtime $sdk
    if($LASTEXITCODE){throw 'Simulator test failed. See session.log in the printed folder.'}
} finally {Pop-Location}
