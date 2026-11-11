. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$game=Join-Path $root 'artifacts/bs2b-cachepolicy';$author=Join-Path $stage 'new-run/shader.render.work/authoring';$run=Join-Path $stage 'cache-policy'
foreach($kind in @('standard-cold','explicit','standard-warm')){
 $name="cache-policy-$kind";$params=@('-NoProfile','-File',(Join-Path $sdk 'cook-game.ps1'),'-Project',$game,'-OutputDirectory',(Join-Path $run $kind),'-AuthoringDirectory',$author,'-Dotnet',$dotnet);if($kind-eq'explicit'){$params+=@('-ShaderCacheFileBytes','2097152')}
 With-Gpu $name {Measure-Process $name 'pwsh' $params}
}
$log=Get-Content -Raw (Join-Path $stage 'cache-policy-standard-warm.log');if($log -notmatch 'GAME_SHADER_CACHE_NAMESPACE_SPLIT' -or $log -notmatch 'GAME_SHADER_CACHE_NATIVE:.*hits=5 misses=0' -or $log -notmatch 'GAME_SHADER_CACHE_WEB:.*hits=7 misses=0'){throw 'separate compatibility cache did not hit'}
if(-not(Test-Path (Join-Path $game '.cache/shader-budget/native')) -or -not(Test-Path (Join-Path $game '.cache/shader-standard/native'))){throw 'separate cache roots missing'}
