#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$CandidateSourceRoot,[Parameter(Mandatory)][string]$BaselineDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[string]$ReuseBaselineResultsDirectory)
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskCandidate=[IO.Path]::GetFullPath($CandidateSourceRoot)
$taskBaseline=[IO.Path]::GetFullPath($BaselineDirectory,$taskRoot);$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_MODIFIABLE_ASSEMBLIES='debug'
$taskSave=Join-Path $taskBaseline 'artifacts/cdev-v1/Console-Sample-CoreCLR/user.devhost';$taskShaders=Join-Path $taskBaseline 'artifacts/cdev-v1/shaders/a'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskFailure=$null
$taskChangePaths=@('src/Engine.Physics.Session/MutableControllerSession.cs','src/Engine.Physics.Session/MutableControllerSnapshot.cs','src/Samples.PhysicsMutableController/MutableControllerGame.cs','src/Engine.Physics/CapsuleControllerWorld.cs')
function Hash-CL([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Json-CL([string]$Path,$Value){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 100),[Text.UTF8Encoding]::new($false))}
function Check-CL([string]$Name,[bool]$Value){$taskChecks.Add([ordered]@{name=$Name;passed=$Value});if(-not$Value){throw $Name}}
function Inventory-CL{
 foreach($taskDirectory in @('src','tests/Engine.Physics.ControllerLoad.Probe','assets/templates/physics-mutable-controller-development')){foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Recurse|Sort-Object FullName){if($taskFile.FullName-notmatch '[\\/](bin|obj)[\\/]'){
  [ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/');bytes=$taskFile.Length;sha256=Hash-CL $taskFile.FullName}
 }}}
 foreach($taskFile in @('Directory.Build.props','global.json','eng/verify-physics-controller-load.ps1','eng/measure-physics-controller-load.ps1')){[ordered]@{path=$taskFile;bytes=(Get-Item (Join-Path $taskRoot $taskFile)).Length;sha256=Hash-CL (Join-Path $taskRoot $taskFile)}}
}
function InheritedInventory-CL([string]$Directory){
 foreach($name in @('before-probe','before-console-CoreCLR','before-console-NativeAOT','products-before-probe','products-before-console')){
  foreach($item in Get-ChildItem -LiteralPath (Join-Path $Directory $name) -File -Recurse|Sort-Object FullName){[ordered]@{path=$item.FullName;bytes=$item.Length;sha256=Hash-CL $item.FullName}}
 }
 foreach($name in @('report.json','before-inputs.json','before-after-inputs.json','after-inputs.json','candidate-inputs.json')){$path=Join-Path $Directory $name;[ordered]@{path=$path;bytes=(Get-Item $path).Length;sha256=Hash-CL $path}}
}
function Equal-CL([string]$Name,[string]$First,[string]$Second){$a=[IO.File]::ReadAllBytes($First);$b=[IO.File]::ReadAllBytes($Second);$same=[Linq.Enumerable]::SequenceEqual[byte]($a,$b);$taskComparisons.Add([ordered]@{name=$Name;passed=$same;bytes=$a.Length;first=$First;second=$Second;sha256=Hash-CL $First});Check-CL $Name $same}
function Run-CL([string]$Name,[string]$Executable,[string[]]$Arguments){
 $taskLog=Join-Path $taskOutput ($Name+'.log');$taskClock=[Diagnostics.Stopwatch]::StartNew()
 & $Executable @Arguments *> $taskLog;$taskExit=$LASTEXITCODE;$taskClock.Stop();$taskCommands.Add([ordered]@{name=$Name;program=$Executable;arguments=$Arguments;exitCode=$taskExit;elapsedMs=$taskClock.Elapsed.TotalMilliseconds;log=$taskLog})
 if($taskExit-ne0){throw ('Failed '+$Name+'; '+$taskLog)}
}
function Build-CL([string]$Name,[string]$Project,[string]$Phase,[bool]$Native=$false){
 $taskArtifacts=Join-Path $taskOutput ('obj-'+$Phase+$(if($Native){'-native'}else{'-core'}));$taskProducts=Join-Path $taskOutput ('products-'+$Name)
 $taskPrivate=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskArtifacts 'unused.lock.json')),'-p:NuGetAudit=false','-p:EnableGameDevelopment=true')
 Run-CL ('restore-'+$Name) $taskDotnet (@('restore',$Project,'-r','win-x64',('-p:PublishAot='+$Native.ToString().ToLowerInvariant()),'--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskArtifacts)+$taskPrivate)
 Run-CL ('build-'+$Name) $taskDotnet (@($(if($Native){'publish'}else{'build'}),$Project,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$Native.ToString().ToLowerInvariant()),'--artifacts-path',$taskArtifacts,'-o',$taskProducts)+$taskPrivate)
 Join-Path $taskProducts (([IO.Path]::GetFileNameWithoutExtension($Project))+$(if($Native){'.exe'}else{'.dll'}))
}
function Report-CL([string]$Name,[string]$Directory){$p=Join-Path $Directory 'report.json';$r=Get-Content -LiteralPath $p -Raw|ConvertFrom-Json -Depth 100;Check-CL ($Name+'-passed') ($r.status-ceq'passed');$taskReports.Add([ordered]@{name=$Name;path=$p;sha256=Hash-CL $p;result=$r});return $r}
function Console-CL([string]$Name,[string]$Console,[string]$Program,[string]$Runtime,[int]$Count,[string]$Project){
 $dir=Join-Path $taskOutput $Name
 Run-CL $Name $taskDotnet @($Console,'--physics-development','--root',$taskRoot,'--project',$Project,'--profile','controller','--runtime',$Runtime,'--output',$dir,'--program',$Program,'--shaders',$taskShaders,'--measure-controller-load',$taskSave,'--measure-controller-load-iterations',$Count.ToString())
 $r=Report-CL $Name $dir;$t=Get-Content (Join-Path $dir 'load-timings.json') -Raw|ConvertFrom-Json;Json-CL (Join-Path $dir 'timing-summary.json') $t
 $e=Get-Content (Join-Path $dir 'runner-0001/exit.json') -Raw|ConvertFrom-Json -Depth 100;Check-CL ($Name+'-normal-owner-zero') ($e.status-ceq'passed'-and$e.resources.created-eq$e.resources.destroyed-and$e.resources.live-eq0-and$e.resources.allocationBytes-eq0)
 if($Runtime-ceq'CoreCLR'){$u=Get-Content (Join-Path $dir 'runner-0001/module-unload.json') -Raw|ConvertFrom-Json;Check-CL ($Name+'-unloaded') ($u.unloaded-and@($u.registrationsAfter).Count-eq0-and@($u.retainedOwners).Count-eq0)}
 Equal-CL ($Name+'-fixed-full-save') $taskSave (Join-Path $dir 'loaded.devhost');return $t
}
try{
 $taskBefore=@(Inventory-CL);Json-CL (Join-Path $taskOutput $(if($ReuseBaselineResultsDirectory){'candidate-start-inputs.json'}else{'before-inputs.json'})) $taskBefore
 $taskCandidateInputs=foreach($p in $taskChangePaths){[ordered]@{path=$p;bytes=(Get-Item (Join-Path $taskCandidate $p)).Length;sha256=Hash-CL (Join-Path $taskCandidate $p)}};Json-CL (Join-Path $taskOutput 'candidate-inputs.json') $taskCandidateInputs
 Check-CL 'fixed-original-save' ((Get-Item $taskSave).Length-eq109820-and(Hash-CL $taskSave)-ceq'50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3')
 $taskProbeProject=Join-Path $taskRoot 'tests/Engine.Physics.ControllerLoad.Probe/Engine.Physics.ControllerLoad.Probe.csproj';$taskConsoleProject=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj';$taskGameProject=Join-Path $taskRoot 'src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj'
 $taskBeforeResults=$taskOutput
 if($ReuseBaselineResultsDirectory){
  $taskBeforeResults=[IO.Path]::GetFullPath($ReuseBaselineResultsDirectory,$taskRoot)
  $taskInheritedReportPath=Join-Path $taskBeforeResults 'report.json';$taskInherited=Get-Content -LiteralPath $taskInheritedReportPath -Raw|ConvertFrom-Json -Depth 100
  Check-CL 'inherited-failed-verification-only' ($taskInherited.status-ceq'failed'-and$taskInherited.failure.Contains('Failed after-probe-CoreCLR'))
  $taskFailedProbe=Get-Content -LiteralPath (Join-Path $taskBeforeResults 'after-probe-CoreCLR/report.json') -Raw|ConvertFrom-Json -Depth 100
  Check-CL 'inherited-failure-is-test-offset' (@($taskFailedProbe.checks|Where-Object{-not$_.passed}).Count-eq1-and@($taskFailedProbe.checks|Where-Object{-not$_.passed})[0].name-ceq'ownership-strict-stage-binary-progress-present')
  Check-CL 'inherited-baseline-source-fixed' (@($taskInherited.checks|Where-Object{$_.name-ceq'baseline-source-fixed'-and$_.passed}).Count-eq1)
  Check-CL 'inherited-parent-recorded-checks-all-passed' (@($taskInherited.checks|Where-Object{-not$_.passed}).Count-eq0)
  $taskInheritedAfter=Get-Content -LiteralPath (Join-Path $taskBeforeResults 'after-inputs.json') -Raw|ConvertFrom-Json -Depth 100
  $taskAllowedVerification=@('tests/Engine.Physics.ControllerLoad.Probe/ControllerOwnershipChecks.cs','eng/verify-physics-controller-load.ps1')
  $taskInheritedChanges=foreach($item in $taskBefore){$old=@($taskInheritedAfter|Where-Object{$_.path-ceq$item.path});if($old.Count-ne1-or$old[0].sha256-cne$item.sha256){$item.path}}
  Check-CL 'inherited-source-only-test-and-orchestration-repair' (@($taskInheritedChanges|Where-Object{$_-cnotin$taskAllowedVerification}).Count-eq0-and$taskInheritedAfter.Count-eq$taskBefore.Count)
  foreach($item in $taskInherited.candidateInputs){Check-CL ('inherited-prior-authority-pinned-'+$item.path) ((Hash-CL (Join-Path $taskRoot $item.path))-ceq$item.sha256)}
  foreach($name in @('before-probe','before-console-CoreCLR','before-console-NativeAOT')){
   $entry=@($taskInherited.reports|Where-Object{$_.name-ceq$name});Check-CL ($name+'-inherited-hash') ($entry.Count-eq1-and(Hash-CL $entry[0].path)-ceq$entry[0].sha256);$null=Report-CL $name (Join-Path $taskBeforeResults $name)
  }
  $taskInheritedFiles=@(InheritedInventory-CL $taskBeforeResults);Json-CL (Join-Path $taskOutput 'inherited-files-before.json') $taskInheritedFiles
  $taskInheritedReceipt=[ordered]@{failedParent=$taskInheritedReportPath;sha256=Hash-CL $taskInheritedReportPath;verificationOnlyChanges=@($taskInheritedChanges);priorCandidateInputs=$taskInherited.candidateInputs;rawFiles=Join-Path $taskOutput 'inherited-files-before.json';scope='Reuse only passed baseline CPU and two real Console reports from the failed parent. Original reports retained. Candidate ownership test repaired after its incorrect binary offset assertion failed. The first candidate was not accepted; the new declared candidate source is copied only after verifying the preserved prior authority and timed frontend. Raw results and measurement bundles pinned before continuation and rechecked afterwards, separate from the original source guard.'}
  Json-CL (Join-Path $taskOutput 'inherited-baseline.json') $taskInheritedReceipt
  $taskBeforeTimes=@{};foreach($rt in @('CoreCLR','NativeAOT')){
   $dir=Join-Path $taskBeforeResults ('before-console-'+$rt);$t=Get-Content -LiteralPath (Join-Path $dir 'load-timings.json') -Raw|ConvertFrom-Json -Depth 100;$taskBeforeTimes[$rt]=$t
   Check-CL ($rt+'-inherited-timing-input') ($t.runtime-ceq$rt-and$t.inputBytes-eq109820-and$t.inputSha256-ceq(Hash-CL $taskSave)-and@($t.samples).Count-eq1-and$t.samples[0].milliseconds-gt0-and$t.samples[0].saveSha256-ceq(Hash-CL $taskSave))
   Check-CL ($rt+'-inherited-timing-image') ((Get-Item (Join-Path $dir 'restore.rgba')).Length-eq262144-and(Hash-CL (Join-Path $dir 'restore.rgba'))-ceq$t.samples[0].imageSha256)
   Equal-CL ($rt+'-inherited-full-save') $taskSave (Join-Path $dir 'loaded.devhost')
   $e=Get-Content -LiteralPath (Join-Path $dir 'runner-0001/exit.json') -Raw|ConvertFrom-Json -Depth 100;Check-CL ($rt+'-inherited-normal-owner-zero') ($e.status-ceq'passed'-and$e.resources.created-eq$e.resources.destroyed-and$e.resources.live-eq0-and$e.resources.allocationBytes-eq0)
   if($rt-ceq'CoreCLR'){$u=Get-Content -LiteralPath (Join-Path $dir 'runner-0001/module-unload.json') -Raw|ConvertFrom-Json -Depth 100;Check-CL ($rt+'-inherited-unloaded') ($u.unloaded-and@($u.registrationsAfter).Count-eq0-and@($u.retainedOwners).Count-eq0)}
  }
 }else{
 $taskBeforeProbe=Build-CL 'before-probe' $taskProbeProject 'before';$taskBeforeConsole=Build-CL 'before-console' $taskConsoleProject 'before'
 Run-CL 'before-probe' $taskDotnet @($taskBeforeProbe,'--save',$taskSave,'--output',(Join-Path $taskOutput 'before-probe'),'--iterations','1');$null=Report-CL 'before-probe' (Join-Path $taskOutput 'before-probe')
 $taskBeforeTimes=@{}
 foreach($rt in @('CoreCLR','NativeAOT')){$program=Join-Path $taskBaseline ('artifacts/cdev-v1/products-Sample-'+$rt+'/Samples.PhysicsMutableController'+$(if($rt-ceq'CoreCLR'){'.dll'}else{'.exe'}));$taskBeforeTimes[$rt]=Console-CL ('before-console-'+$rt) $taskBeforeConsole $program $rt 1 $taskGameProject}
 $taskBeforeAfter=@(Inventory-CL);Json-CL (Join-Path $taskOutput 'before-after-inputs.json') $taskBeforeAfter
 Check-CL 'baseline-source-fixed' (@(Compare-Object @($taskBefore|ForEach-Object{$_.path+':'+$_.sha256}) @($taskBeforeAfter|ForEach-Object{$_.path+':'+$_.sha256}) -CaseSensitive).Count-eq0)
 }
 foreach($p in $taskCandidateInputs){Check-CL ('candidate-source-pinned-'+$p.path) ((Hash-CL (Join-Path $taskCandidate $p.path))-ceq$p.sha256);Copy-Item -LiteralPath (Join-Path $taskCandidate $p.path) -Destination (Join-Path $taskRoot $p.path)}
 $taskAfter=@(Inventory-CL);Json-CL (Join-Path $taskOutput 'after-inputs.json') $taskAfter
 $taskAfterProbe=Build-CL 'after-probe-CoreCLR' $taskProbeProject 'after';$taskAfterConsole=Build-CL 'after-console' $taskConsoleProject 'after'
 $taskAfterCore=Build-CL 'after-game-CoreCLR' $taskGameProject 'after';$taskAfterNative=Build-CL 'after-game-NativeAOT' $taskGameProject 'after' $true
 $taskAfterNativeProbe=Build-CL 'after-probe-NativeAOT' $taskProbeProject 'after' $true
 foreach($rt in @('CoreCLR','NativeAOT')){
  $program=if($rt-ceq'CoreCLR'){$taskAfterProbe}else{$taskAfterNativeProbe};$arguments=@('--save',$taskSave,'--output',(Join-Path $taskOutput ('after-probe-'+$rt)),'--iterations','3','--verify');if($rt-ceq'CoreCLR'){$arguments=@($program)+$arguments;Run-CL ('after-probe-'+$rt) $taskDotnet $arguments}else{Run-CL ('after-probe-'+$rt) $program $arguments};$null=Report-CL ('after-probe-'+$rt) (Join-Path $taskOutput ('after-probe-'+$rt))
 }
 foreach($rt in @('CoreCLR','NativeAOT')){foreach($name in @('game.bin','session.bin')){Equal-CL ($rt+'-before-after-'+$name) (Join-Path $taskBeforeResults ('before-probe/'+$name)) (Join-Path $taskOutput ('after-probe-'+$rt+'/'+$name))}}
 $taskAfterTimes=@{}
 foreach($rt in @('CoreCLR','NativeAOT')){$program=if($rt-ceq'CoreCLR'){$taskAfterCore}else{$taskAfterNative};$taskAfterTimes[$rt]=Console-CL ('after-console-'+$rt) $taskAfterConsole $program $rt 3 $taskGameProject;Equal-CL ($rt+'-before-after-image') (Join-Path $taskBeforeResults ('before-console-'+$rt+'/restore.rgba')) (Join-Path $taskOutput ('after-console-'+$rt+'/restore.rgba'))}
 foreach($rt in @('CoreCLR','NativeAOT')){foreach($mode in @('mixed','stage')){
  $input=Join-Path $taskBaseline ('artifacts/cdev-v1/Sample-'+$rt+'/'+$(if($mode-ceq'stage'){'stage/'}else{''})+'pending.devhost');$dir=Join-Path $taskOutput ('resume-'+$rt+'-'+$mode);$program=if($rt-ceq'CoreCLR'){$taskAfterCore}else{$taskAfterNative};$arguments=@('--resume128',$input,'--output',$dir);if($rt-ceq'CoreCLR'){Run-CL ('resume-'+$rt+'-'+$mode) $taskDotnet (@($program)+$arguments)}else{Run-CL ('resume-'+$rt+'-'+$mode) $program $arguments};$null=Report-CL ('resume-'+$rt+'-'+$mode) $dir
 }}
 $taskCli=Build-CL 'after-cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj') 'after';$taskSdk=Join-Path $taskOutput 'LoadSdk'
 Run-CL 'generate-sdk8' $taskDotnet @($taskCli,'project','create','--template','PhysicsMutableControllerDevelopment','--name','LoadSdk','--path',$taskSdk,'--engine-root',$taskRoot)
 $taskSdkProject=Join-Path $taskSdk 'LoadSdk.csproj';$taskSdkProgram=Build-CL 'after-sdk-CoreCLR' $taskSdkProject 'after';$taskSdkTimes=Console-CL 'after-sdk-console-CoreCLR' $taskAfterConsole $taskSdkProgram 'CoreCLR' 3 $taskSdkProject
 Equal-CL 'sdk8-sample-image' (Join-Path $taskOutput 'after-console-CoreCLR/restore.rgba') (Join-Path $taskOutput 'after-sdk-console-CoreCLR/restore.rgba')
 $taskFinal=@(Inventory-CL);Json-CL (Join-Path $taskOutput 'final-inputs.json') $taskFinal;Check-CL 'candidate-source-fixed' (@(Compare-Object @($taskAfter|ForEach-Object{$_.path+':'+$_.sha256}) @($taskFinal|ForEach-Object{$_.path+':'+$_.sha256}) -CaseSensitive).Count-eq0)
 if($ReuseBaselineResultsDirectory){$taskInheritedFinal=@(InheritedInventory-CL $taskBeforeResults);Json-CL (Join-Path $taskOutput 'inherited-files-after.json') $taskInheritedFinal;Check-CL 'inherited-products-and-raw-results-fixed' (@(Compare-Object @($taskInheritedFiles|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256}) @($taskInheritedFinal|ForEach-Object{$_.path+':'+$_.bytes+':'+$_.sha256}) -CaseSensitive).Count-eq0)}
 $taskTimingSummary=foreach($rt in @('CoreCLR','NativeAOT')){$values=@($taskAfterTimes[$rt].samples|ForEach-Object{[double]$_.milliseconds}|Sort-Object);$before=[double]$taskBeforeTimes[$rt].samples[0].milliseconds;$median=$values[1];[ordered]@{runtime=$rt;beforeSampleCount=1;beforeMilliseconds=$before;afterSampleCount=3;afterMilliseconds=$values;afterMedianMilliseconds=$median;ratio=$before/$median;scope='Same fixed input and shader products, one old versus three new real visible Console Load actions. Initial fixture startup/Build excluded; full strict replay/capture/checkpoint/GUI included. Limited sample, no general tail latency/long-time claim.'}}
}catch{$taskFailure=$_.Exception.ToString()}
Json-CL (Join-Path $taskOutput 'report.json') ([ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;checks=$taskChecks.ToArray();commands=$taskCommands.ToArray();reports=$taskReports.ToArray();comparisons=$taskComparisons.ToArray();consoleTiming=$taskTimingSummary;candidateInputs=$taskCandidateInputs;inheritedBaseline=$taskInheritedReceipt;scope='Windows x64 fixed Tick228/457command strict Load improvement; before CPU/CoreCLR and actual CoreCLR/NativeAOT GUI, after both CPU runtimes/owned alias/strict semantic mutation/late rollback, two modes of four separatePID128Tick resumes, generated SDK8 CoreCLR GUI. Codec/complete saved bytes unchanged. Fixed existing rendering dependency snapshot, four production authority files changed. Timed measurement frontend identical in both phases; verification-only binary-offset repair and inherited baseline recorded separately when present. Before first long Load versus after three raw samples/median is a limited comparison, not identical warm conditions. Not full old suite/G5/clone/CI/otherTargets/formal checkpoint.'})
if($taskFailure){throw $taskFailure}
Write-Output ('Controller Load verification passed: '+$taskOutput)
