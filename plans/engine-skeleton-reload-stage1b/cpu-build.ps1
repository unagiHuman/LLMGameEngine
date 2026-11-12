#Requires -Version 7
param([string]$Suffix='final')
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage 'cpu/SkeletonNext'
Copy-Item -LiteralPath (Join-Path $work 'assets/templates/game-skeleton/Program.cs.template') -Destination (Join-Path $game 'Program.cs') -Force
Copy-Item -LiteralPath (Join-Path $work 'assets/templates/game-skeleton/GameShell.cs.template') -Destination (Join-Path $game 'GameShell.cs') -Force
Measure-Process "cpu-host-build-$Suffix" 'pwsh' @('-NoProfile','-File',"$sdk/build-game.ps1",'-Project',$game,'-Dotnet',$dotnet,'-OutputDirectory',(Join-Path $stage "cpu/product-$Suffix"))
Measure-Process "cpu-host-selftest-$Suffix" $dotnet @((Join-Path $stage "cpu/product-$Suffix/SkeletonNext.dll"),'--self-test')
