[CmdletBinding()]param([int]$Port=8788,[string]$ConsumerReport='artifacts/instant-game-web-sdk-20261021/consumer-v3/report.json')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
$taskReport=Read-SdkConsumerReport -Path (Join-Path $taskRoot $ConsumerReport)
if($taskReport.status-cne'passed'){throw 'Verified Source-free consumer required'}
$taskWasm=@($taskReport.runs|Where-Object runtime -CEQ 'Wasm');if($taskWasm.Count-ne1){throw 'WASM product required'}
$taskOutput=Join-Path $taskRoot ('artifacts/web-host-sdk-play/'+[Guid]::NewGuid().ToString('N'))
Write-Output ('Open http://127.0.0.1:'+$Port+' ; Ctrl+C stops this localhost preview.')
& node (Join-Path $taskReport.sdk 'tools/browser-host/preview.cjs') (Join-Path $taskWasm[0].product 'site') $taskOutput $Port
