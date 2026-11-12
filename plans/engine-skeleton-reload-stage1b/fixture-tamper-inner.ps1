#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage 'cpu-fixture/ProbeCpu';$extra=Join-Path $fixture 'fixture-inventory-test.tmp'
if(Test-Path -LiteralPath $extra){throw 'FIXTURE_EXTRA_EXISTS'}
if(-not $env:ENGINE_BINARY_SDK_RECEIPT_NONCE){throw 'FIXTURE_SESSION_RECEIPT_MISSING'}
$env:ENGINE_SKELETON_DEV_SESSION_NONCE=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE
try{
 [IO.File]::WriteAllText($extra,'inventory change')
 try{Measure-Process 'fixture-tamper-build' 'pwsh' @('-NoProfile','-File',"$fixture/build-game.ps1",'-Project',$game,'-OutputDirectory',(Join-Path $stage 'cpu-fixture/tamper-build'),'-Dotnet',$dotnet,'-Development');throw 'TAMPER_ACCEPTED'}catch{if($_.Exception.Message -notmatch '^fixture-tamper-build failed'){throw}}
 $log=Get-Content -LiteralPath (Join-Path $stage 'fixture-tamper-build.log') -Raw
 if($log -notmatch 'SDK_BINARY_FILE_INVENTORY'){throw 'FULL_VERIFICATION_FALLBACK_NOT_OBSERVED'}
 Write-Host 'SDK_CHANGED_INVENTORY_REJECTED'
}finally{if(Test-Path -LiteralPath $extra){Remove-Item -LiteralPath $extra}}
