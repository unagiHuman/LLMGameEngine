#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Set-Location $work
$game=Join-Path $stage 'cpu/SkeletonCpu'
$product=Join-Path $stage 'cpu/product'
Measure-Process 'cpu-generate' 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','SkeletonCpu','-OutputDirectory',$game)
Measure-Process 'cpu-build' 'pwsh' @('-NoProfile','-File',"$sdk/build-game.ps1",'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$dotnet)
Measure-Process 'cpu-self-test' $dotnet @("$product/SkeletonCpu.dll",'--self-test')
