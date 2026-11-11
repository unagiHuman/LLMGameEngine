. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$work=Join-Path $root 'artifacts/worktrees/engine-iteration';$sdk=Join-Path $work 'artifacts/build-speed-stage2b-sdk'
Measure-Process 'sdk-reuse-regression' 'pwsh' @('-NoProfile','-File',(Join-Path $work 'eng/verify-sdk-iteration-reuse.ps1'),'-ToolDirectory',(Join-Path $sdk 'tools/surface-cook'),'-OutputDirectory',(Join-Path $stage 'sdk-reuse-regression'),'-Dotnet',$dotnet)
