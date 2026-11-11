. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage3-sdk';$product=Join-Path $stage 'normal-final-product';$valid=Join-Path $stage 'session-two/generation-00003';$invalid=Join-Path $stage 'bad-generation-2'
With-Gpu 'stage3-gpu-failure' {Measure-Process 'gpu-failure' $dotnet @((Join-Path $product 'StageThree.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $stage 'gpu-failure-run'),'--self-test','--reload-test',$valid,$invalid)}
