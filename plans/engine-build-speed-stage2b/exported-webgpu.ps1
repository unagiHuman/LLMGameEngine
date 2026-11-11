. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-export-v2'
foreach($profile in @('browser-surface','browser-scene')){$module=Join-Path $sdk "web/$profile/engine/webgpu-preparation.mjs";Measure-Process "exported-webgpu-$profile" 'node' @((Join-Path $stage 'webgpu-iteration-log.mjs'),$module)}
