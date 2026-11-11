#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk'
$run=Join-Path $stage 'new-run';if(Test-Path $run){throw 'run already exists'};[IO.Directory]::CreateDirectory($run)|Out-Null
$game=Join-Path $root 'artifacts/bs2-new';$proxy=Join-Path $stage 'dotnet-proxy.ps1';$initial=Join-Path $run 'initial';$logic=Join-Path $run 'logic';$shader=Join-Path $run 'shader'
Measure-Process 'new-generate' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'new-game.ps1'),'-Template','browser-surface','-Name','BuildSpeed','-OutputDirectory',$game,'-Dotnet',$proxy)
function Replace-One([string]$text,[string]$old,[string]$new){if(([regex]::Matches($text,[regex]::Escape($old))).Count-ne1){throw "Expected one: $old"};return $text.Replace($old,$new)}
$desktop=Join-Path $game 'Desktop.cs';$s=[IO.File]::ReadAllText($desktop)
$s=Replace-One $s 'bool test=args.Contains("--self-test");' 'bool test=args.Contains("--self-test");bool one=args.Contains("--one-frame");'
$s=Replace-One $s 'if(args[a]=="--self-test")continue;' 'if(args[a]=="--self-test"||args[a]=="--one-frame")continue;'
$s=Replace-One $s 'string? capture=test?count switch' 'string? capture=one&&count==10?"near":test?count switch'
$s=Replace-One $s 'if(test&&count==180)break;' 'if((test&&count==180)||(one&&count==10))break;'
$s=Replace-One $s 'var observation=result.DriverPipelineCacheObservation();' 'var observation=result.DriverPipelineCacheObservation();Console.WriteLine("pipeline cache: "+observation);';[IO.File]::WriteAllText($desktop,$s)
$env:ENGINE_GAME_CACHE_DIRECTORY=Join-Path $run 'pipeline-cache'
With-Gpu 'new-initial' {Measure-Process 'new-initial-build' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-Runtime','CoreCLR','-OutputDirectory',$initial,'-Dotnet',$proxy)}
$s=[IO.File]::ReadAllText($desktop);$s=Replace-One $s 'Vector3 eye=new(6,4,8)' 'Vector3 eye=new(6.1f,4,8)';[IO.File]::WriteAllText($desktop,$s)
With-Gpu 'new-logic' {Measure-Process 'new-logic-build' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-Runtime','CoreCLR','-OutputDirectory',$logic,'-Dotnet',$proxy,'-PreviousCookedDirectory',($initial+'.render'))}
With-Gpu 'new-logic-capture' {Measure-Process 'new-logic-capture' $dotnet @((Join-Path $logic 'BuildSpeed.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $run 'logic-capture'),'--one-frame')}
$recipe=Join-Path $game 'SurfaceRecipe.cs';$s=[IO.File]::ReadAllText($recipe);$s=Replace-One $s 'g.Constant(.015f)' 'g.Constant(.016f)';[IO.File]::WriteAllText($recipe,$s)
With-Gpu 'new-shader' {Measure-Process 'new-shader-build' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-Runtime','CoreCLR','-OutputDirectory',$shader,'-Dotnet',$proxy)}
With-Gpu 'new-shader-capture' {Measure-Process 'new-shader-capture' $dotnet @((Join-Path $shader 'BuildSpeed.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $run 'shader-capture'),'--one-frame')}
With-Gpu 'new-startup' {Measure-Process 'new-startup' $dotnet @((Join-Path $shader 'BuildSpeed.dll'),'--window',(Join-Path $sdk 'shaders'),(Join-Path $run 'startup-capture'),'--one-frame')}
