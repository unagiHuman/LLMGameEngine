#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('camera','tween','sprite','flipbook','physics2d','tilemap')][string]$Game='tilemap',
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [string]$ConsumerReport='artifacts/instant-game-g4-sdk-20261020/consumer-v2/report.json',[switch]$SelfTest)
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport -Path (Join-Path $taskRoot $ConsumerReport)
if($taskReport.status-cne'passed'){throw 'G4_VERIFICATION_REQUIRED'}
$taskRun=@($taskReport.runs|Where-Object{$_.template-ceq('scene-'+$Game)-and$_.runtime-ceq$Runtime})
if($taskRun.Count-ne1){throw 'G4_PRODUCT_REQUIRED'}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskRun[0].game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
$taskSdk=[IO.Path]::GetFullPath((Join-Path $taskRun[0].game $taskManifest.binarySdk.sdkRoot))
if((Get-FileHash -LiteralPath (Join-Path $taskSdk 'binary-sdk.json')).Hash.ToLowerInvariant()-cne$taskManifest.binarySdk.manifestSha256){throw 'G4_SDK_PIN_CHANGED'}
$taskOutput=Join-Path $taskRoot ('artifacts/g4-sdk-play/'+$Game+'-'+[Guid]::NewGuid().ToString('N'))
$taskArgs=@((Join-Path $taskSdk 'shaders'),$taskOutput);if($SelfTest){$taskArgs+='--self-test'}
Write-Output ('Game output: '+$taskOutput)
if($Runtime-ceq'CoreCLR'){
    $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
    if(-not(Test-Path -LiteralPath $taskDotnet)){throw 'FIXED_DOTNET_REQUIRED'}
    & $taskDotnet (Join-Path $taskRun[0].product ($taskManifest.gameName+'.dll')) @taskArgs
}else{& (Join-Path $taskRun[0].product ($taskManifest.gameName+'.exe')) @taskArgs}
exit $LASTEXITCODE
