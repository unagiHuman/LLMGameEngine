#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$fixture=Join-Path $stage 'sdk-fixture'
With-Gpu 'skeleton-release-baseline' {
 Measure-Process 'release-baseline' 'pwsh' @('-NoProfile','-File',"$work/eng/verify-game-skeleton.ps1",'-Sdk',$fixture,'-OutputDirectory',(Join-Path $stage 'release-baseline'))
}
