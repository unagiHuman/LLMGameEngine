#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$compiler=Join-Path $privateSdk 'tools/surface-cook/root/.tools/slang-2026.19/bin/slangc.exe'
$source=Join-Path $stage 'b/default-cold.work/cook/cook-0011/post.slang';if(-not (Test-Path $source)){throw 'large shader source missing'}
foreach($level in @('O2','O0')){$name="slang-detail-$level";$output=Join-Path $stage "$name.spv";$reflection=Join-Path $stage "$name.json";With-Gpu $name {Measure-Process $name $compiler @($source,'-target','spirv','-profile','spirv_1_3','-entry','authoredMain','-stage','compute',"-$level",'-o',$output,'-reflection-json',$reflection,'-report-detailed-perf-benchmark','-report-downstream-time')}}
