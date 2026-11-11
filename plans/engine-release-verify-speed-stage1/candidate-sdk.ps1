. "$PSScriptRoot/common.ps1"
Set-Location -LiteralPath $work
With-Gpu 'candidate-sdk-export' {Measure-Process 'candidate-sdk-export' 'pwsh' @('-NoProfile','-File','eng/engine.ps1','sdk','build','--output',"$work/artifacts/rv-candidate-sdk")}
