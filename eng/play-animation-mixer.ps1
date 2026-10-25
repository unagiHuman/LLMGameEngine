#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[switch]$SelfTest)
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$taskCase=if($Runtime-ceq'NativeAOT'){'window-native-v1'}else{'window-coreclr-v1'}
$taskEvidence=Join-Path $taskRoot ('artifacts/instant-game-animation-mixer-20261020/'+$taskCase)
$taskReport=Get-Content -LiteralPath (Join-Path $taskEvidence 'report.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'){throw 'VERIFIED_PRODUCT_REQUIRED'}
$taskArgs=@((Join-Path $taskRoot 'artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2/shaders'),(Join-Path $taskRoot 'assets/models/fox/Fox.glb'),(Join-Path $taskRoot ('artifacts/animation-mixer-play/'+[Guid]::NewGuid().ToString('N'))))
if($SelfTest){$taskArgs+='--self-test'}
if($Runtime-ceq'CoreCLR'){& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $taskEvidence 'product/AnimationMixerStarter.dll') @taskArgs}
else{& (Join-Path $taskEvidence 'product/AnimationMixerStarter.exe') @taskArgs}
exit $LASTEXITCODE
