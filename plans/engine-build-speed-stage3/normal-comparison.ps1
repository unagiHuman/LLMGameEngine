. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$game=Join-Path $root 'artifacts/bs3-new';$product=Join-Path $stage 'normal-comparison-product';$generation=Join-Path $stage 'scene-session/generation-00007';$env:ENGINE_BUILD_TIMING='1'
With-Gpu 'stage3-normal-comparison' {
  Measure-Process 'normal-comparison-build' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$dotnet,'-ShaderIteration','-CookedDirectory',$generation)
  Measure-Process 'normal-comparison-capture' $dotnet @((Join-Path $product 'StageThree.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $stage 'normal-comparison-run'),'--self-test')
}
