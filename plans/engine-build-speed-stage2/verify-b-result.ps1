#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$source=Join-Path $root 'artifacts/bs2-b';$game=Join-Path $root 'artifacts/bs2-result';if(Test-Path $game){throw 'fixture exists'};[IO.Directory]::CreateDirectory($game)|Out-Null
Get-ChildItem $source -File|Copy-Item -Destination $game;Get-ChildItem $source -Directory|Where-Object Name -notin @('bin','obj','.cache')|ForEach-Object{Copy-Item $_.FullName -Destination $game -Recurse}
$program=Join-Path $game 'Program.cs';$s=[IO.File]::ReadAllText($program);$a='var result = job.Build(SurfaceRecipe.ComposePipeline, RenderTargetProfile.WindowsDeferred, caps);';$b=$a+@'

        var rt = typeof(RenderAuthoringBuildResult);
        Console.WriteLine($"RESULT_DISK hits={rt.GetProperty("PersistentCacheHits")!.GetValue(result)} misses={rt.GetProperty("PersistentCacheMisses")!.GetValue(result)} oversize={rt.GetProperty("PersistentCacheOversizeWrites")!.GetValue(result)} diagnostic={rt.GetProperty("PersistentCacheOversizeDiagnostic")!.GetValue(result)}");
'@;if(-not $s.Contains($a)){throw 'fixture missing'};[IO.File]::WriteAllText($program,$s.Replace($a,$b))
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$project=Join-Path $game 'CoastalShallows.csproj';$product=Join-Path $stage 'b/result-tool'
Measure-Process 'b-result-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $privateSdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-result-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$product,'-p:NuGetAudit=false')
Copy-Item -LiteralPath (Join-Path $stage 'tool-timings-products/bin/Engine.Rendering.Vulkan/release/Engine.Rendering.Vulkan.dll') -Destination (Join-Path $product 'Engine.Rendering.Vulkan.dll') -Force
$exe=Join-Path $product 'CoastalShallows.dll';$out=Join-Path $stage 'b'
foreach($kind in @('default','budget')){$env:COAST_SLANG_CACHE=Join-Path $out "$kind-cache";if($kind -eq 'budget'){$env:B_SHADER_CACHE_FILE_BYTES='2097152'}else{Remove-Item Env:B_SHADER_CACHE_FILE_BYTES -ErrorAction SilentlyContinue};$name="b-result-$kind";With-Gpu $name {Measure-Process $name $dotnet @($exe,'--cook',$privateSdk,(Join-Path $out "result-$kind/coast.dpv"))}}
$a=Get-Content (Join-Path $stage 'b-result-default.log') -Raw;$b=Get-Content (Join-Path $stage 'b-result-budget.log') -Raw
if($a -notmatch 'RESULT_DISK hits=13 misses=1 oversize=1 diagnostic=AUTHORING_PERSISTENT_CACHE_FILE_LIMIT' -or $b -notmatch 'RESULT_DISK hits=14 misses=0 oversize=0'){throw 'job result counters differ'}
if((Get-FileHash (Join-Path $out 'result-default/coast.dpv')).Hash -ne (Get-FileHash (Join-Path $out 'result-budget/coast.dpv')).Hash){throw 'job result packages differ'}
