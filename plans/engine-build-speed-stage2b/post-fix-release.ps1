. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$game=Join-Path $root 'artifacts/bs2b-new';$env:ENGINE_BUILD_TIMING='1'
Measure-Process 'post-fix-release' 'pwsh' @('-NoProfile','-File',(Join-Path $sdk 'build-game.ps1'),'-Project',$game,'-Dotnet',$dotnet,'-CookedDirectory',(Join-Path $stage 'profile-new-v3/standard.render'),'-OutputDirectory',(Join-Path $stage 'post-fix-release'))
$log=Get-Content -Raw (Join-Path $stage 'post-fix-release.log');if($log-notmatch'SDK_BINARY_FULL_VERIFICATION' -or $log-notmatch'SDK_BINARY_RECEIPT_MATCH'){throw 'receipt path fix wrapper verification missing'}
