#Requires -Version 7
param([switch]$Physics)
. "$PSScriptRoot/common.ps1"
$prefix=if($Physics){'smoke-physics'}else{'smoke'}
$sdk=Join-Path $stage 'sdk-fixture';$game=Join-Path $stage "$prefix/Probe"
$cmdArgs=@('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','Probe','-OutputDirectory',$game,'-Dotnet',$dotnet);if($Physics){$cmdArgs+='-Physics'}
Measure-Process "$prefix-generate" 'pwsh' $cmdArgs
With-Gpu 'skeleton-swap-smoke' { $cmdArgs=@('-NoProfile','-File',"$scripts/smoke-inner.ps1");if($Physics){$cmdArgs+='-Physics'};Measure-Process $prefix 'pwsh' $cmdArgs }
