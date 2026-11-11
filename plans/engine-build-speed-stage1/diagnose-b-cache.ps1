#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$game=Join-Path $root 'artifacts/bs1-b';$source=Join-Path $game 'Program.cs';$s=[IO.File]::ReadAllText($source)
$a='MarkCook("authoring-job"); foreach (var d in result.Diagnostics)';$b='MarkCook("authoring-job"); Console.WriteLine($"CACHE_DIAG hits={cooker.PersistentCacheHits} misses={cooker.PersistentCacheMisses} rejected={cooker.PersistentCacheRejected} writes={cooker.PersistentCacheWrites} writeFailures={cooker.PersistentCacheWriteFailures} compilerStarts={cooker.CompilerStarts} compilerMs={cooker.CompilerMilliseconds:F3} diagnostic={cooker.PersistentCacheLastDiagnostic}"); foreach (var d in result.Diagnostics)'
if(-not $s.Contains($a)){throw 'diagnostic fixture missing'};[IO.File]::WriteAllText($source,$s.Replace($a,$b))
$env:COAST_SLANG_CACHE=Join-Path $stage 'b-run/shader-cache'
$out=Join-Path $stage 'b-run/diagnostic';$project=Join-Path $game 'CoastalShallows.csproj'
Measure-Process 'b-diagnostic-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-diagnostic-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$out,'-p:NuGetAudit=false')
With-Gpu 'b-diagnostic-cook' {Measure-Process 'b-diagnostic-cook' $dotnet @((Join-Path $out 'CoastalShallows.dll'),'--cook',$sdk,(Join-Path $stage 'b-run/diagnostic-cook/coast.dpv'))}
