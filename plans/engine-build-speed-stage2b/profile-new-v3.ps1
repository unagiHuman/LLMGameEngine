. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$game=Join-Path $root 'artifacts/bs2b-new';$run=Join-Path $stage 'profile-new-v3';[IO.Directory]::CreateDirectory($run)|Out-Null;$env:ENGINE_BUILD_TIMING='1'
foreach($kind in @('standard','iteration')){
 $product=Join-Path $run $kind;$buildParams=@('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$dotnet);if($kind -eq 'iteration'){$buildParams+='-ShaderIteration'}
 With-Gpu "profile-new-v3-$kind-build" {Measure-Process "profile-new-v3-$kind-build" 'pwsh' $buildParams}
 $env:ENGINE_GPU_PROFILE_DIRECTORY=Join-Path $run "$kind-gpu";[IO.Directory]::CreateDirectory($env:ENGINE_GPU_PROFILE_DIRECTORY)|Out-Null;$env:ENGINE_GAME_CACHE_DIRECTORY=Join-Path $run "$kind-driver-cache"
 With-Gpu "profile-new-v3-$kind-capture" {Measure-Process "profile-new-v3-$kind-capture" $dotnet @((Join-Path $product 'BuildSpeed.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $run "$kind-capture"),'--one-frame')}
}
