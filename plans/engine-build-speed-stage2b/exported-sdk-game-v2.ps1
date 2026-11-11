. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-export-v2';$game=Join-Path $root 'artifacts/bs2b-final-v2';$run=Join-Path $stage 'exported-sdk-game-v2';$env:ENGINE_BUILD_TIMING='1'
Measure-Process 'exported-v2-game-generate' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'new-game.ps1'),'-Template','browser-surface','-Name','StageTwoB','-OutputDirectory',$game,'-Dotnet',$dotnet)
function Replace-One([string]$text,[string]$old,[string]$new){if(([regex]::Matches($text,[regex]::Escape($old))).Count-ne1){throw "Expected one: $old"};return $text.Replace($old,$new)}
$desktop=Join-Path $game 'Desktop.cs';$s=[IO.File]::ReadAllText($desktop)
$s=Replace-One $s 'bool test=args.Contains("--self-test");' 'bool test=args.Contains("--self-test");bool one=args.Contains("--one-frame");'
$s=Replace-One $s 'if(args[a]=="--self-test")continue;' 'if(args[a]=="--self-test"||args[a]=="--one-frame")continue;'
$s=Replace-One $s 'string? capture=test?count switch' 'string? capture=one&&count==10?"near":test?count switch'
$s=Replace-One $s 'if(test&&count==180)break;' 'if((test&&count==180)||(one&&count==10))break;';[IO.File]::WriteAllText($desktop,$s)
foreach($kind in @('standard','iteration')){$out=Join-Path $run $kind;$buildParams=@('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-OutputDirectory',$out,'-Dotnet',$dotnet);if($kind -eq 'iteration'){$buildParams+='-ShaderIteration'}
 With-Gpu "exported-v2-$kind-build" {Measure-Process "exported-v2-$kind-build" 'pwsh' $buildParams}
 $env:ENGINE_GPU_PROFILE_DIRECTORY=Join-Path $run "$kind-gpu";[IO.Directory]::CreateDirectory($env:ENGINE_GPU_PROFILE_DIRECTORY)|Out-Null;$env:ENGINE_GAME_CACHE_DIRECTORY=Join-Path $run "$kind-driver-cache"
 With-Gpu "exported-v2-$kind-capture" {Measure-Process "exported-v2-$kind-capture" $dotnet @((Join-Path $out 'StageTwoB.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $run "$kind-capture"),'--one-frame')}
}
$log=Join-Path $run 'release-rejection.log';& pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime NativeAOT -Dotnet $dotnet -OutputDirectory (Join-Path $run 'reject-aot') -CookedDirectory ((Join-Path $run 'iteration')+'.render') *> $log
if($LASTEXITCODE-eq0 -or (Get-Content -Raw $log) -notmatch 'GAME_SHADER_ITERATION_NOT_RELEASABLE'){throw 'exported SDK NativeAOT did not reject iteration generation'}
