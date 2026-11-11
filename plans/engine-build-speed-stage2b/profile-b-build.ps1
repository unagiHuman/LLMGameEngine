. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$game=Join-Path $root 'artifacts/bs2b-profile';$project=Join-Path $game 'CoastalShallows.csproj';$product=Join-Path $stage 'profile-b/product'
Measure-Process 'profile-b-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'profile-b-build' $dotnet @('build',$project,'-c','Debug','-r','win-x64','--no-restore','-o',$product,'-p:NuGetAudit=false','-m:1','-nr:false','-p:UseSharedCompilation=false')
