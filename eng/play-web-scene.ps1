[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='Wasm',[int]$Port=8789,
    [string]$ConsumerReport='artifacts/instant-game-web-scene-20261021/consumer-v3/report.json',[switch]$SelfTest)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport -Path (Join-Path $taskRoot $ConsumerReport)
if($taskReport.status-cne'passed'){throw 'Verified Source-free consumer required'}
$taskRun=@($taskReport.runs|Where-Object runtime -EQ $Runtime);if($taskRun.Count-ne1){throw 'Verified runtime product required'}
$taskGame=Get-Content -LiteralPath (Join-Path $taskRun[0].game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if((Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()-cne$taskGame.binarySdk.manifestSha256){throw 'SDK pin changed'}
$taskOutput=Join-Path $taskRoot ('artifacts/web-scene-play/'+[Guid]::NewGuid().ToString('N'))
if($Runtime-eq'Wasm'){
    Write-Output ('Open http://127.0.0.1:'+$Port+' ; Ctrl+C stops this local preview.')
    & node (Join-Path $taskReport.sdk 'tools/browser-host/preview.cjs') (Join-Path $taskRun[0].product 'site') $taskOutput $Port
}else{
    $taskArgs=@('--window',(Join-Path $taskReport.sdk 'shaders'),$taskOutput);if($SelfTest){$taskArgs+='--self-test'}
    if($Runtime-eq'CoreCLR'){& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $taskRun[0].product ($taskGame.gameName+'.dll')) @taskArgs}
    else{& (Join-Path $taskRun[0].product ($taskGame.gameName+'.exe')) @taskArgs}
}
exit $LASTEXITCODE
