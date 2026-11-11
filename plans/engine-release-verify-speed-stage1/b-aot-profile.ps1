#Requires -Version 7
# Additional diagnostic replay: identical restore/build/publish arguments, with a binary log.
# It does not run Cook or the game and uses a new output folder.
. "$PSScriptRoot/common.ps1"
$copy="$work/artifacts/rv-b1";$project="$copy/src/CoastalShallows/CoastalShallows.csproj"
$env:NUGET_PACKAGES="$copy/work/nuget-packages";$env:DOTNET_CLI_HOME="$copy/work/dotnet-home"
$nuget="$sdk/NuGet.Config";$output="$stage/b-aot-profile-output";$tool="$stage/b-aot-profile-tool"
if((Test-Path -LiteralPath $output) -or (Test-Path -LiteralPath $tool)){throw 'diagnostic output already exists'}
Measure-Process 'b-aot-profile-core-restore' $dotnet @('restore',$project,'-r','win-x64','--configfile',$nuget,'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-aot-profile-core-build' $dotnet @('build',$project,'-c','Release','-r','win-x64','--no-restore','-o',$tool,'-p:NuGetAudit=false')
Measure-Process 'b-aot-profile-restore' $dotnet @('restore',$project,'-r','win-x64','-p:PublishAot=true','--configfile',$nuget,'-p:NuGetAudit=false','--locked-mode')
Measure-Process 'b-aot-profile-publish' $dotnet @('publish',$project,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$output,'-p:NuGetAudit=false',"-bl:$stage/b-aot-profile.binlog")
