#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[switch]$SelfTest)
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$taskCase=if($Runtime-ceq'NativeAOT'){'window-native-v2'}else{'window-core-v4'}
$taskEvidence=Join-Path $taskRoot ('artifacts/instant-game-g6-navigation-20261020/'+$taskCase)
$taskReport=Get-Content -LiteralPath (Join-Path $taskEvidence 'report.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'){throw 'VERIFIED_PRODUCT_REQUIRED'}
$taskArgs=@((Join-Path $taskRoot 'artifacts/instant-game-g5-sdk-20261020/EngineSdk-v3/shaders'),(Join-Path $taskRoot ('artifacts/navigation-npc-play/'+[Guid]::NewGuid().ToString('N'))))
if($SelfTest){$taskArgs+='--self-test'}
if($Runtime-ceq'CoreCLR'){& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $taskEvidence 'product/NavigationNpcStarter.dll') @taskArgs}
else{& (Join-Path $taskEvidence 'product/NavigationNpcStarter.exe') @taskArgs}
exit $LASTEXITCODE
