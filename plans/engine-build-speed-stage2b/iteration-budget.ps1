. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$game=Join-Path $root 'artifacts/bs2b-cachepolicy';$author=Join-Path $stage 'new-run/shader.render.work/authoring';$out=Join-Path $stage 'cache-policy/iteration-budget'
With-Gpu 'iteration-budget' {Measure-Process 'iteration-budget' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'cook-game.ps1'),'-Project',$game,'-OutputDirectory',$out,'-AuthoringDirectory',$author,'-Dotnet',$dotnet,'-ShaderCacheFileBytes','2097152','-ShaderIteration')}
if(-not(Test-Path (Join-Path $game '.cache/shader-iteration-budget/native'))){throw 'iteration budget namespace missing'}
