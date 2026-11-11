. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$compiler=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk/tools/surface-cook/root/.tools/slang-2026.19/bin/slangc.exe'
$source=Join-Path $root 'artifacts/engine-build-speed/stage2/b/default-cold.work/cook/cook-0011/post.slang'
With-Gpu 'slang-detail-O1' {Measure-Process 'slang-detail-O1' $compiler @($source,'-target','spirv','-profile','spirv_1_3','-entry','authoredMain','-stage','compute','-O1','-o',(Join-Path $stage 'slang-detail-O1.spv'),'-reflection-json',(Join-Path $stage 'slang-detail-O1.json'),'-report-detailed-perf-benchmark','-report-downstream-time')}
