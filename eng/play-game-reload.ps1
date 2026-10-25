[CmdletBinding()]param([ValidateSet('Wasm','CoreCLR','NativeAOT')][string]$Runtime='Wasm',[int]$Port=8791)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport (Join-Path $taskRoot 'artifacts/instant-game-reload-20261021/consumer-v2/report.json')
$taskRun=$taskReport.runs|Where-Object runtime -CEQ $Runtime
if($Runtime-ceq'Wasm'){
    $taskSite=Join-Path $taskRun.rebuiltProduct 'site';$taskPreview=Join-Path $taskReport.sdk 'tools/browser-host/preview.cjs'
    $taskExpected=Get-Content -LiteralPath (Join-Path $taskSite 'publication.json') -Raw|ConvertFrom-Json
    try{$taskServing=Invoke-RestMethod -Uri ('http://127.0.0.1:'+$Port+'/publication.json') -TimeoutSec 2;$taskExpectedWasm=$taskExpected.files|Where-Object name -CEQ 'SurfaceGame.wasm';$taskServedWasm=$taskServing.files|Where-Object name -CEQ 'SurfaceGame.wasm';if($taskServing.sdkManifestSha256-ceq$taskExpected.sdkManifestSha256-and$taskServing.gameName-ceq$taskExpected.gameName-and$taskExpectedWasm.sha256-and$taskServedWasm.sha256-ceq$taskExpectedWasm.sha256){Write-Output ('http://127.0.0.1:'+$Port+'/');return}}catch{}
    $taskEvidence=Join-Path $taskRoot ('artifacts/game-reload-play/'+[Guid]::NewGuid().ToString('N'))
    & node $taskPreview $taskSite $taskEvidence $Port
}else{
    $taskOutput=Join-Path $taskRoot ('artifacts/game-reload-play/'+[Guid]::NewGuid().ToString('N'))
    $taskArgs=@('--window',(Join-Path $taskReport.sdk 'shaders'),$taskOutput,'--reload',(Join-Path $taskRun.rebuiltProduct 'render'))
    if($Runtime-ceq'CoreCLR'){& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $taskRun.product 'SurfaceGame.dll') @taskArgs}
    else{& (Join-Path $taskRun.product 'SurfaceGame.exe') @taskArgs}
}
