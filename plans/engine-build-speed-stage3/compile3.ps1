. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$game=Join-Path $root 'artifacts/bs3-new';$env:ENGINE_BUILD_TIMING='1'
$generation=Join-Path $root 'artifacts/engine-build-speed/stage2b/exported-sdk-game-v2/iteration.render'
Measure-Process 'development-build-3' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',(Join-Path $stage 'development-product-3'),'-Dotnet',$dotnet,'-ShaderIteration','-Development','-CookedDirectory',$generation)
