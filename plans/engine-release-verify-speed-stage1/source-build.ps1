. "$PSScriptRoot/common.ps1"
$project="$work/src/Engine.Rendering.Vulkan/Engine.Rendering.Vulkan.csproj"
Measure-Process 'source-vulkan-restore' $dotnet @('restore',$project,'-r','win-x64','-p:PublishAot=false','--configfile',"$work/NuGet.Config",'--locked-mode','-p:NuGetAudit=false')
Measure-Process 'source-vulkan-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','-p:PublishAot=false','--no-restore','-m:1','-nr:false','-p:UseSharedCompilation=false')
