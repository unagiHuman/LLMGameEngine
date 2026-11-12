#Requires -Version 7
param([Parameter(Mandatory)][ValidateSet('before1','before1r','before2','after1','after2','final1','final2')][string]$Run)
. "$PSScriptRoot/common.ps1"
$game="$root/artifacts/rv-new";$product="$stage/new-$Run-product";$binlog="$stage/new-$Run.binlog"
if($Run.StartsWith('after')){$sdk="$work/artifacts/rv-candidate-sdk"}
if($Run.StartsWith('final')){$sdk="$work/artifacts/rv-candidate-sdk-final"}
With-Gpu "new-$Run-build" {Measure-Process "new-$Run-build" 'pwsh' @('-NoProfile','-File',"$sdk/build-game.ps1",'-Project',$game,'-Runtime','NativeAOT','-OutputDirectory',$product,'-Dotnet',$dotnet,'-BinaryLog',$binlog)}
