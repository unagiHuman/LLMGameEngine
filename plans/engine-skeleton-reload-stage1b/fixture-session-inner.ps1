#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'cpu-fixture/ProbeCpu'
if(-not $env:ENGINE_BINARY_SDK_RECEIPT_NONCE){throw 'FIXTURE_SESSION_RECEIPT_MISSING'}
$env:ENGINE_SKELETON_DEV_SESSION_NONCE=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE
Measure-Process 'fixture-session-build' 'pwsh' @('-NoProfile','-File',"$fixture/build-game.ps1",'-Project',$game,'-OutputDirectory',(Join-Path $stage 'cpu-fixture/session-build'),'-Dotnet',$dotnet,'-Development')
