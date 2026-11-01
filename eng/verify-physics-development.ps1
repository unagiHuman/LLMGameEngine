#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory,[switch]$Gpu)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if(-not$OutputDirectory){$OutputDirectory='artifacts/physics-ecs-dev/run-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a fresh directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskCommands=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskResumes=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Invoke-Dev([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$Expected=0){
 Write-Host ('Running '+$Name);$taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true;foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
 $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskWatch=[Diagnostics.Stopwatch]::StartNew();try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
 $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expected=$Expected;milliseconds=$taskWatch.Elapsed.TotalMilliseconds});if($taskExit-ne$Expected){throw ($Name+' failed. See '+$Name+'.log')}
}
function Build-Dev([string]$Name,[string]$Project,[string]$Runtime,[bool]$Development=$false){
 $taskBuild=Join-Path $taskOutput ('products-'+$Name);$taskArtifacts=Join-Path $taskOutput ('obj-'+$Name);$taskNative=$Runtime-ceq'NativeAOT';$taskAot=if($Development){$taskNative.ToString().ToLowerInvariant()}else{'true'}
 $taskRestore=@('restore',$Project,'-r','win-x64',('-p:PublishAot='+$taskAot),'-p:NuGetAudit=false','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskArtifacts);if($Development){$taskRestore+='-p:EnableGameDevelopment=true'}
 Invoke-Dev ('restore-'+$Name) $taskDotnet $taskRestore
 $taskBuildArgs=@($(if($taskNative){'publish'}else{'build'}),$Project,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskNative.ToString().ToLowerInvariant()),'--artifacts-path',$taskArtifacts,'-o',$taskBuild);if($Development){$taskBuildArgs+='-p:EnableGameDevelopment=true'}
 Invoke-Dev ('build-'+$Name) $taskDotnet $taskBuildArgs
 return (Join-Path $taskBuild ([IO.Path]::GetFileNameWithoutExtension($Project)+$(if($taskNative){'.exe'}else{'.dll'})))
}
function Run-Dev([string]$Name,[string]$Program,[string[]]$Arguments){if($Program.EndsWith('.dll')){Invoke-Dev $Name $taskDotnet (@($Program)+$Arguments)}else{Invoke-Dev $Name $Program $Arguments}}
function Compare-Dev([string]$Name,[string]$Expected,[string]$Actual){$taskE=[IO.File]::ReadAllBytes($Expected);$taskA=[IO.File]::ReadAllBytes($Actual);if(-not[Linq.Enumerable]::SequenceEqual[byte]($taskE,$taskA)){throw ('All bytes differ: '+$Name)};$taskComparisons.Add([ordered]@{name=$Name;bytes=$taskE.Length;sha256=(Get-FileHash -LiteralPath $Expected).Hash.ToLowerInvariant()})}
function Read-DevReport([string]$Name,[string]$Directory,[string]$Runtime){
 $taskReport=Get-Content -LiteralPath (Join-Path $Directory 'report.json') -Raw|ConvertFrom-Json;if($taskReport.status-cnotin@('passed','success')-or$taskReport.runtime-cne$Runtime-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId){throw ('Report identity failed: '+$Name)}
 $taskReports.Add([ordered]@{name=$Name;runtime=$Runtime;processId=$taskReport.processId;checks=$(if($taskReport.checks-is[array]){@($taskReport.checks).Count}else{$taskReport.checks});controls=$taskReport.controls;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $Directory 'report.json'));sha256=(Get-FileHash -LiteralPath (Join-Path $Directory 'report.json')).Hash.ToLowerInvariant()});return $taskReport
}
function Get-DevSources{
 $taskPaths=@(& rg --files src -g '*.cs' -g '*.csproj' -g '!**/obj/**' -g '!**/bin/**')+@(& rg --files assets/templates/physics-walk assets/templates/physics-walk-development)+@('Directory.Build.props','global.json','NuGet.Config','eng/verify-physics-development.ps1','eng/physics-console.ps1','eng/launch-physics-console.ps1','eng/engine.ps1','spec/physics-ecs-development-v1.md','eng/build-p6-shaders.ps1','eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang')
 @($taskPaths|Sort-Object -Unique|ForEach-Object{[ordered]@{path=$_.Replace('\','/');sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash.ToLowerInvariant()}})
}
$taskBefore=Get-DevSources;$taskBefore|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $taskOutput 'source-before.json')
try{
 $taskCli=Build-Dev 'cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj') 'CoreCLR';$taskConsole=Build-Dev 'console' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') 'CoreCLR'
 $taskSdk=Join-Path $taskOutput 'EcsSdk';Run-Dev 'create-sdk-v4' $taskCli @('project','create','--name','EcsSdk','--path',$taskSdk,'--template','PhysicsWalkDevelopment','--engine-root',$taskRoot)
 $taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'game-sdk-manifest.json') -Raw|ConvertFrom-Json;if($taskManifest.schemaVersion-ne4-or$taskManifest.templateId-cne'physics-walk-v2'-or$taskManifest.serializer-cne'DEVHOST1/PWECDEV1'){throw 'SDK v4 identity.'}
 foreach($taskSource in (Get-Content -LiteralPath (Join-Path $taskRoot 'assets/templates/physics-walk-development/sdk-template.json') -Raw|ConvertFrom-Json).sourceFiles){$taskOriginal=Join-Path $taskRoot ('src/Samples.PhysicsWalk/'+$taskSource.Replace('.template',''));$taskTemplate=Join-Path $taskRoot ('assets/templates/physics-walk-development/'+$taskSource);if((Get-FileHash -LiteralPath $taskOriginal).Hash-cne(Get-FileHash -LiteralPath $taskTemplate).Hash){throw ('Stale SDK source '+$taskSource)};if([IO.File]::ReadAllText($taskTemplate).Replace('namespace Samples.PhysicsWalk;','namespace Generated.EcsSdk;')-cne[IO.File]::ReadAllText((Join-Path $taskSdk $taskSource.Replace('.template','')))){throw 'SDK copied source mismatch.'}}
 foreach($taskFile in $taskManifest.files){if((Get-FileHash -LiteralPath (Join-Path $taskSdk $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'Generated manifest source identity.'}}
 $taskPrograms=@{};foreach($taskMode in @('CoreCLR','NativeAOT')){
  $taskPrograms['Ecs-'+$taskMode]=Build-Dev ('ecs-'+$taskMode) (Join-Path $taskRoot 'src/Engine.Physics.Probe/Engine.Physics.Probe.csproj') $taskMode
  $taskPrograms['Boundary-'+$taskMode]=Build-Dev ('boundary-'+$taskMode) (Join-Path $taskRoot 'src/Engine.Development.Probe/Engine.Development.Probe.csproj') $taskMode
  foreach($taskProfile in @('Sample','Sdk')){$taskProject=if($taskProfile-ceq'Sample'){Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'}else{Join-Path $taskSdk 'EcsSdk.csproj'};$taskPrograms[$taskProfile+'-'+$taskMode]=Build-Dev ($taskProfile+'-'+$taskMode) $taskProject $taskMode $true}
 }
 foreach($taskMode in @('CoreCLR','NativeAOT')){
  $taskEcsRun=Join-Path $taskOutput ('Ecs-'+$taskMode);Run-Dev ('ecs-'+$taskMode) $taskPrograms['Ecs-'+$taskMode] @('--ecs-only','--output',$taskEcsRun);$taskEcsReport=Read-DevReport ('Ecs-'+$taskMode) $taskEcsRun $taskMode
  $taskResume=Join-Path $taskOutput ('Ecs-'+$taskMode+'-resume');Run-Dev ('ecs-resume-'+$taskMode) $taskPrograms['Ecs-'+$taskMode] @('--resume-ecs',(Join-Path $taskEcsRun 'ecs-resume.bin'),'--output',$taskResume);$taskResumeReport=Read-DevReport ('Ecs-resume-'+$taskMode) $taskResume $taskMode
  if($taskEcsReport.processId-eq$taskResumeReport.processId){throw 'ECS resume must be a different PID.'};Compare-Dev ('ecs-suffix-'+$taskMode) (Join-Path $taskEcsRun 'ecs-resume-expected.tsv') (Join-Path $taskResume 'payload.tsv');Compare-Dev ('ecs-final-'+$taskMode) (Join-Path $taskEcsRun 'ecs-resume-final.bin') (Join-Path $taskResume 'final.bin')
  $taskBoundaryRun=Join-Path $taskOutput ('Boundary-'+$taskMode);Run-Dev ('boundary-'+$taskMode) $taskPrograms['Boundary-'+$taskMode] @('--output',$taskBoundaryRun);$null=Read-DevReport ('Boundary-'+$taskMode) $taskBoundaryRun $taskMode
  if($taskMode-ceq'NativeAOT'){Compare-Dev 'ecs-runtime-all-bytes' (Join-Path $taskOutput 'Ecs-CoreCLR/payload.tsv') (Join-Path $taskEcsRun 'payload.tsv');Compare-Dev 'boundary-runtime-all-bytes' (Join-Path $taskOutput 'Boundary-CoreCLR/payload.tsv') (Join-Path $taskBoundaryRun 'payload.tsv')}
 }
 foreach($taskProfile in @('Sample','Sdk')){foreach($taskMode in @('CoreCLR','NativeAOT')){
  $taskLabel=$taskProfile+'-'+$taskMode;$taskRun=Join-Path $taskOutput $taskLabel;Run-Dev ('game-'+$taskLabel) $taskPrograms[$taskLabel] @('--development-verify','--output',$taskRun);$taskReport=Read-DevReport $taskLabel $taskRun $taskMode
  foreach($taskDomain in @('normal','stage')){
   $taskResume=Join-Path $taskOutput ($taskLabel+'-'+$taskDomain+'-resume');Run-Dev ('resume-'+$taskLabel+'-'+$taskDomain) $taskPrograms[$taskLabel] @('--development-resume',(Join-Path $taskRun ($taskDomain+'-resume.devhost')),'--domain',$taskDomain,'--output',$taskResume);$taskResumeReport=Read-DevReport ($taskLabel+'-'+$taskDomain+'-resume') $taskResume $taskMode
   if($taskReport.processId-eq$taskResumeReport.processId){throw 'Game resume PID unchanged.'};Compare-Dev ($taskLabel+'-'+$taskDomain+'-suffix') (Join-Path $taskRun ($taskDomain+'-expected.tsv')) (Join-Path $taskResume 'states.tsv');Compare-Dev ($taskLabel+'-'+$taskDomain+'-final') (Join-Path $taskRun ($taskDomain+'-final.devhost')) (Join-Path $taskResume 'final.devhost');Compare-Dev ($taskLabel+'-'+$taskDomain+'-events') (Join-Path $taskRun ($taskDomain+'-events-expected.bin')) (Join-Path $taskResume 'events.bin');$taskResumes.Add([ordered]@{name=$taskLabel;domain=$taskDomain;mainPid=$taskReport.processId;resumePid=$taskResumeReport.processId;ticks=128})
  }
  if($taskLabel-cne'Sample-CoreCLR'){foreach($taskFile in @('states.tsv','normal-resume.devhost','stage-resume.devhost','normal-final.devhost','stage-final.devhost')){Compare-Dev ($taskLabel+'-'+$taskFile) (Join-Path $taskOutput ('Sample-CoreCLR/'+$taskFile)) (Join-Path $taskRun $taskFile)}}
  $taskOld=Join-Path $taskOutput ('old-'+$taskLabel);Run-Dev ('old-'+$taskLabel) $taskPrograms[$taskLabel] @('--verify','--output',$taskOld);$null=Read-DevReport ('old-'+$taskLabel) $taskOld $taskMode
  if((Get-FileHash -LiteralPath (Join-Path $taskOld 'states.tsv')).Hash.ToLowerInvariant()-cne'09a4244d182a310fc891392e6745e2c0a50f0b128e5b41c3fd8344628d249f7c'){throw 'Old PHYWALK1 payload changed.'}
 }}
 $taskShaders=$null;if($Gpu){$taskShaders=Join-Path $taskOutput 'shaders';Invoke-Dev 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)}
 foreach($taskProfile in @('Sample','Sdk')){foreach($taskMode in @('CoreCLR','NativeAOT')){
  $taskLabel=$taskProfile+'-'+$taskMode;$taskProject=if($taskProfile-ceq'Sample'){Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'}else{Join-Path $taskSdk 'EcsSdk.csproj'};$taskRun=Join-Path $taskOutput ('Console-'+$taskLabel)
  $taskArgs=@('--physics-development','--root',$taskRoot,'--project',$taskProject,'--program',$taskPrograms[$taskLabel],'--runtime',$taskMode,'--verify','--output',$taskRun);if($Gpu){$taskArgs+=@('--shaders',(Join-Path $taskShaders 'a'))};Run-Dev ('console-'+$taskLabel) $taskConsole $taskArgs;$null=Read-DevReport ('Console-'+$taskLabel) $taskRun $taskMode
  foreach($taskRunner in Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'runner-*'){
   $taskExit=Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'exit.json') -Raw|ConvertFrom-Json;if($taskExit.status-cne'passed'-or$taskExit.runtime-cne$taskMode){throw 'Runner exit failed.'}
   if($Gpu-and($taskExit.resources.live-ne0-or$taskExit.resources.allocationBytes-ne0-or$taskExit.resources.created-ne$taskExit.resources.destroyed-or$taskExit.resources.poisoned)){throw 'GPU resources not normally recovered.'}
   if($taskMode-ceq'CoreCLR'){$taskUnload=Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'module-unload.json') -Raw|ConvertFrom-Json;if(-not$taskUnload.unloaded-or@($taskUnload.registrationsAfter).Count-ne0){throw 'Collectible code owners retained.'}}
  }
  if($taskLabel-cne'Sample-CoreCLR'){Compare-Dev ('console-'+$taskLabel+'-full-final') (Join-Path $taskOutput 'Console-Sample-CoreCLR/final.devhost') (Join-Path $taskRun 'final.devhost');if($Gpu){Compare-Dev ('console-'+$taskLabel+'-rgba') (Join-Path $taskOutput 'Console-Sample-CoreCLR/console-game.png') (Join-Path $taskRun 'console-game.png')}}
 }}
}catch{$taskFailure=$_.Exception.ToString()}
$taskAfter=Get-DevSources;$taskAfter|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $taskOutput 'source-after.json');$taskChanges=@(Compare-Object @($taskBefore|ForEach-Object{$_.path+':'+$_.sha256}) @($taskAfter|ForEach-Object{$_.path+':'+$_.sha256}));if($taskChanges.Count-ne0-and-not$taskFailure){$taskFailure='Code/template/contract Source changed during verification.'}
[ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$Gpu.IsPresent;sourceCount=$taskBefore.Count;sourceChanges=$taskChanges;sourceScope='All repository C# and csproj (excluding bin/obj), both physics templates, declared scripts/contract/shader inputs. Package lock creation is preparation and separate from this code audit.';commands=$taskCommands.ToArray();reports=$taskReports.ToArray();resumes=$taskResumes.ToArray();byteComparisons=$taskComparisons.ToArray();scope='Windows x64 ECS and bounded development boundary, Sample/SDK v4 both game runtimes, CoreCLR Console host, real Method or rebuild switch, failure retention, optional Vulkan readback. Other Targets/general rigidbody topology/layout migration/G5/fresh clone/CI/formal checkpoint/performance not certified.'}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json')
if($taskFailure){Write-Error $taskFailure;exit 1};Write-Host ('Physics development verification passed: '+$taskOutput)
