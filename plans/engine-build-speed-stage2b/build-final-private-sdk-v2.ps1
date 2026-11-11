. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$work=Join-Path $root 'artifacts/worktrees/engine-iteration';Set-Location -LiteralPath $work
With-Gpu 'private-final-sdk-v2' {Measure-Process 'private-final-sdk-v2' 'pwsh' @('-NoProfile','-File','eng/engine.ps1','sdk','build','--output',(Join-Path $work 'artifacts/build-speed-stage2b-export-v2'))}
