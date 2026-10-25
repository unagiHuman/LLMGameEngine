[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'};$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskCases=@(@('camera','verify-camera-rig.ps1'),@('tween','verify-tween.ps1'),@('sprite','verify-sprites.ps1'),@('flipbook','verify-flipbook.ps1'),@('physics2d','verify-physics2d.ps1'),@('tilemap','verify-tilemap.ps1'))
$taskShell=(Get-Command pwsh).Source
foreach($taskCase in $taskCases){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $taskLabel=$taskCase[0]+'-'+$taskRuntime.ToLowerInvariant();$taskOutput=Join-Path $OutputDirectory $taskLabel
    & $taskShell -NoProfile -File (Join-Path $PSScriptRoot $taskCase[1]) -EngineProductRoot (Join-Path $SdkRoot ('lib/scene-window/'+$taskRuntime.ToLowerInvariant())) -OutputDirectory $taskOutput -Runtime $taskRuntime
    if($LASTEXITCODE-ne0){throw ('G4_CPU_FAILED: '+$taskLabel)}
}}
