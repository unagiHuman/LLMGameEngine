#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$run=Join-Path $stage 'b-run';if(Test-Path $run){throw 'run already exists'};[IO.Directory]::CreateDirectory($run)|Out-Null
$source=Join-Path $root 'artifacts/engine-speed-parts-integration/I2/b-iteration-20261110-182806/new-game'
$game=Join-Path $root 'artifacts/bs1-b';if(Test-Path $game){throw 'game already exists'};[IO.Directory]::CreateDirectory($game)|Out-Null
Get-ChildItem -LiteralPath $source -File | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $game}
Get-ChildItem -LiteralPath $source -Directory | Where-Object Name -notin @('bin','obj','.cache') | ForEach-Object {Copy-Item -LiteralPath $_.FullName -Destination $game -Recurse}
$old='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine-integration/artifacts/i1-private-sdk-v1';$sdkSlash=$sdk.Replace('\','/')
$project=Join-Path $game 'CoastalShallows.csproj';$s=[IO.File]::ReadAllText($project).Replace($old,$sdkSlash).Replace('fcc3462d3c933ffecf28231f01ad38c04846b2cecf72923e960ff8e731ab87b9','4127764253357d05de2a4fea02f9e6d1f2ad7a95a9279c9ba8e672d4a806de01');[IO.File]::WriteAllText($project,$s)
$manifest=Join-Path $game 'game-sdk-manifest.json';$m=Get-Content $manifest -Raw|ConvertFrom-Json;$m.binarySdk.sdkRoot=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/');$m.binarySdk.manifestSha256='4127764253357d05de2a4fea02f9e6d1f2ad7a95a9279c9ba8e672d4a806de01';$m|ConvertTo-Json -Depth 100|Set-Content $manifest -Encoding utf8
$program=Join-Path $game 'Program.cs';$s=[IO.File]::ReadAllText($program)
$s=$s.Replace('sdkRoot = Path.GetFullPath(sdkRoot); output = Path.GetFullPath(output);','var measure = System.Diagnostics.Stopwatch.StartNew(); void MarkCook(string name) => Console.WriteLine($"MEASURE_COOK {name} {measure.Elapsed.TotalSeconds:F3}"); MarkCook("begin"); sdkRoot = Path.GetFullPath(sdkRoot); output = Path.GetFullPath(output);')
$s=$s.Replace('var caps = ForwardRenderer.CreateDefault(basePaths).Capabilities;','var caps = ForwardRenderer.CreateDefault(basePaths).Capabilities; MarkCook("capabilities");')
$s=$s.Replace('foreach (var d in result.Diagnostics)','MarkCook("authoring-job"); foreach (var d in result.Diagnostics)')
$s=$s.Replace('var bytes = DevelopmentPipelinePackage.Create','MarkCook("base-material"); var bytes = DevelopmentPipelinePackage.Create')
$s=$s.Replace('File.WriteAllBytes(output, bytes);','MarkCook("package-create"); File.WriteAllBytes(output, bytes); MarkCook("package-write");');[IO.File]::WriteAllText($program,$s)
$env:COAST_SLANG_CACHE=Join-Path $run 'shader-cache';$env:I2_PIPELINE_CACHE=Join-Path $run 'pipeline-cache'
$initial=Join-Path $run 'initial';$logic=Join-Path $run 'logic';$shader=Join-Path $run 'shader';$basePackage=Join-Path $run 'base/coast.dpv';$changed=Join-Path $run 'changed/coast.dpv'
Measure-Process 'b-prepare-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-prepare-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$initial,'-p:NuGetAudit=false','-clp:PerformanceSummary')
With-Gpu 'b-prepare-cook' {Measure-Process 'b-prepare-cook' $dotnet @((Join-Path $initial 'CoastalShallows.dll'),'--cook',$sdk,$basePackage)}
$app=Join-Path $game 'App.cs';$s=[IO.File]::ReadAllText($app);$a='Math.Max(0, (int)Math.Round(o.Capture.Value * 60) + o.Frames)';if(-not $s.Contains($a)){throw 'logic fixture missing'};$s=$s.Replace($a,'Math.Max(0, (int)Math.Round(o.Capture.Value * 60) + o.Frames + 0)');[IO.File]::WriteAllText($app,$s)
Measure-Process 'b-logic-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-logic-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$logic,'-p:NuGetAudit=false','-clp:PerformanceSummary')
With-Gpu 'b-logic-capture' {Measure-Process 'b-logic-capture' $dotnet @((Join-Path $logic 'CoastalShallows.dll'),'--package',$basePackage,'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $run 'logic.png'),'--verbose')}
$recipe=Join-Path $game 'SurfaceRecipe.cs';$s=[IO.File]::ReadAllText($recipe);$a='near ? 0.201f : 1.5f';if(-not $s.Contains($a)){throw 'shader fixture missing'};[IO.File]::WriteAllText($recipe,$s.Replace($a,'near ? 0.202f : 1.5f'))
Measure-Process 'b-shader-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-shader-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$shader,'-p:NuGetAudit=false','-clp:PerformanceSummary')
With-Gpu 'b-shader-cook' {Measure-Process 'b-shader-cook' $dotnet @((Join-Path $shader 'CoastalShallows.dll'),'--cook',$sdk,$changed)}
With-Gpu 'b-shader-capture' {Measure-Process 'b-shader-capture' $dotnet @((Join-Path $shader 'CoastalShallows.dll'),'--package',$changed,'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $run 'shader.png'),'--verbose')}
With-Gpu 'b-startup' {Measure-Process 'b-startup' $dotnet @((Join-Path $shader 'CoastalShallows.dll'),'--package',$changed,'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $run 'startup.png'),'--verbose')}
Measure-Process 'b-native-restore' $dotnet @('restore',$project,'-r','win-x64','-p:PublishAot=true','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-native-publish' $dotnet @('publish',$project,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',(Join-Path $run 'native'),'-p:NuGetAudit=false','-clp:PerformanceSummary')
$template=Join-Path $root 'artifacts/engine-speed-parts-integration/I2/b-distribution-20261110-184249/new-product';$product=Join-Path $run 'product';Copy-Item -LiteralPath $template -Destination $product -Recurse
Copy-Item -LiteralPath (Join-Path $run 'native/CoastalShallows.exe') -Destination (Join-Path $product 'CoastalShallows.exe') -Force;Copy-Item -LiteralPath $changed -Destination (Join-Path $product 'render/coast.dpv') -Force
$hashes=Get-Content (Join-Path $product 'product-files.sha256')|ForEach-Object { $hash,$rel=$_ -split '  ',2;((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $product $rel)).Hash.ToLowerInvariant()+'  '+$rel) };Set-Content -LiteralPath (Join-Path $product 'product-files.sha256') -Value $hashes -Encoding utf8
