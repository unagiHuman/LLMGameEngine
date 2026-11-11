. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$game=Join-Path $root 'artifacts/bs3-new';$product=Join-Path $stage 'normal-final-product';$generation=Join-Path $stage 'session-two/product-00005.render';$env:ENGINE_BUILD_TIMING='1'
With-Gpu 'stage3-normal-final' {
  Measure-Process 'normal-final-build' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$dotnet,'-ShaderIteration','-CookedDirectory',$generation)
  Measure-Process 'normal-final-capture' $dotnet @((Join-Path $product 'StageThree.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $stage 'normal-final-run'),'--self-test')
  Measure-Process 'restart-state' 'pwsh' @('-NoProfile','-File',(Join-Path $stage 'restart-state-test.ps1'))
}
