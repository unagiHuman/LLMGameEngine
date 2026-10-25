[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='Wasm',[int]$Port=8877,
    [string]$ConsumerReport='',[switch]$SelfTest)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
if(-not$ConsumerReport){$ConsumerReport='artifacts/instant-game-nature-grass-performance-20261025/consumer-final3/report.json'}
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReportPath=if([IO.Path]::IsPathRooted($ConsumerReport)){[IO.Path]::GetFullPath($ConsumerReport)}else{Join-Path $taskRoot $ConsumerReport};$taskReport=Read-SdkConsumerReport -Path $taskReportPath
if($taskReport.status-cne'passed'){throw 'Verified Source-free consumer required'}
$taskRun=@($taskReport.runs|Where-Object runtime -EQ $Runtime);if($taskRun.Count-ne1){throw 'Verified runtime product required'}
$taskGame=Get-Content -LiteralPath (Join-Path $taskRun[0].game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if((Get-FileHash -LiteralPath (Join-Path $taskReport.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()-cne$taskGame.binarySdk.manifestSha256){throw 'SDK pin changed'}
$taskOutput=Join-Path $taskRoot ('artifacts/nature-grass-quality-play/'+[Guid]::NewGuid().ToString('N'))
if($Runtime-eq'Wasm'){
    try{
        $taskExisting=Invoke-RestMethod -Uri ('http://127.0.0.1:'+$Port+'/publication.json') -TimeoutSec 2
        if($taskExisting.sdkManifestSha256-ceq$taskGame.binarySdk.manifestSha256-and$taskExisting.gameName-ceq$taskGame.gameName){Write-Output ('Already serving verified game: http://127.0.0.1:'+$Port);return}
    }catch{}
    Write-Output ('Open http://127.0.0.1:'+$Port+' ; Ctrl+C stops this local preview.')
    & node (Join-Path $PSScriptRoot 'preview-ssgi-mesh-probe.cjs') (Join-Path $taskRun[0].product 'site') $taskOutput $Port
}else{
    $taskArgs=@('--window',(Join-Path $taskReport.sdk 'shaders'),$taskOutput);if($SelfTest){$taskArgs+='--self-test'}
    if($Runtime-eq'CoreCLR'){& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') (Join-Path $taskRun[0].product ($taskGame.gameName+'.dll')) @taskArgs}
    else{& (Join-Path $taskRun[0].product ($taskGame.gameName+'.exe')) @taskArgs}
}
exit $LASTEXITCODE
