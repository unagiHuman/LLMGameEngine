. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$game=Join-Path $root 'artifacts/bs2b-new';$run=Join-Path $stage 'profile-new-change';$env:ENGINE_BUILD_TIMING='1';$warm=Join-Path $run 'warmup'
With-Gpu 'profile-new-warmup' {Measure-Process 'profile-new-warmup' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$warm,'-Dotnet',$dotnet,'-ShaderIteration')}
$source=Join-Path $game 'SurfaceRecipe.cs';$s=[IO.File]::ReadAllText($source);if(-not $s.Contains('g.Constant(.017f)')){throw 'unexpected new game shader'};[IO.File]::WriteAllText($source,$s.Replace('g.Constant(.017f)','g.Constant(.019f)'));$product=Join-Path $run 'shader'
With-Gpu 'profile-new-change-build' {Measure-Process 'profile-new-change-build' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$product,'-Dotnet',$dotnet,'-ShaderIteration')}
$env:ENGINE_GAME_CACHE_DIRECTORY=Join-Path $run 'driver-cache'
With-Gpu 'profile-new-change-capture' {Measure-Process 'profile-new-change-capture' $dotnet @((Join-Path $product 'BuildSpeed.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $run 'shader-capture'),'--one-frame')}
