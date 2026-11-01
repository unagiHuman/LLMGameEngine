#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory,[switch]$Gpu)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if(-not $OutputDirectory){$OutputDirectory='artifacts/physics-controller-development/run-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a fresh directory inside this workspace.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new()
$taskResumes=[Collections.Generic.List[object]]::new();$taskBuilds=[Collections.Generic.List[object]]::new();$taskConsoleWindows=[Collections.Generic.List[object]]::new()
$taskCaptures=[Collections.Generic.List[object]]::new();$taskResourceOwners=[Collections.Generic.List[object]]::new();$taskSdkChecks=[Collections.Generic.List[object]]::new()
$taskFailure=$null;$taskShaders=$null;$taskProductsBefore=@();$taskPrograms=@{};$taskProjects=@{}
$taskCpuHandles=[Collections.Generic.List[object]]::new()
function Get-CDevHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Write-CDevJson([string]$Path,$Value){[IO.File]::WriteAllText($Path,(ConvertTo-Json -InputObject $Value -Depth 60)+"`n",$taskUtf8)}
function Get-CDevInventory([string[]]$Directories,[string[]]$Files=@()){
    $taskPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($taskPath in $Files){$null=$taskPaths.Add($taskPath)}
    foreach($taskDirectory in $Directories){foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Recurse){
        if($taskFile.FullName -notmatch '[\\/](bin|obj)[\\/]'-and($taskFile.Extension -in @('.cs','.csproj','.template','.slang')-or$taskFile.Name-ceq'sdk-template.json')){$null=$taskPaths.Add([IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/'))}
    }}
    foreach($taskPath in @($taskPaths|Sort-Object -CaseSensitive)){
        $taskFull=Join-Path $taskRoot $taskPath;$taskExists=Test-Path -LiteralPath $taskFull -PathType Leaf
        [ordered]@{path=$taskPath;exists=$taskExists;bytes=$(if($taskExists){(Get-Item -LiteralPath $taskFull).Length}else{$null});sha256=$(if($taskExists){Get-CDevHash $taskFull}else{$null})}
    }
}
function Compare-CDevInventory($Before,$After){
    $taskA=@($Before|ForEach-Object{$_.path+':'+$_.exists+':'+$_.bytes+':'+$_.sha256});$taskB=@($After|ForEach-Object{$_.path+':'+$_.exists+':'+$_.bytes+':'+$_.sha256})
    if($taskA.Count-eq0-and$taskB.Count-eq0){return};if($taskA.Count-eq0-or$taskB.Count-eq0){return [ordered]@{before=$taskA;after=$taskB}}
    Compare-Object $taskA $taskB -CaseSensitive
}
function Get-CDevDependencies([string[]]$Directories){
    $taskFound=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);$taskVisited=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);$taskQueue=[Collections.Generic.Queue[string]]::new()
    foreach($taskDirectory in $Directories){foreach($taskProject in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Filter '*.csproj'){$taskQueue.Enqueue($taskProject.FullName)}}
    while($taskQueue.Count-gt0){
        $taskProjectPath=[IO.Path]::GetFullPath($taskQueue.Dequeue());if(-not$taskVisited.Add($taskProjectPath)){continue}
        if(-not$taskProjectPath.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Declared dependency escapes the source checkout.'}
        $taskParent=Split-Path $taskProjectPath -Parent;$null=$taskFound.Add([IO.Path]::GetRelativePath($taskRoot,$taskParent).Replace('\','/'));[xml]$taskXml=[IO.File]::ReadAllText($taskProjectPath)
        foreach($taskReference in $taskXml.SelectNodes('//ProjectReference')){$taskReferenced=[IO.Path]::GetFullPath([string]$taskReference.Include,$taskParent);if(-not(Test-Path -LiteralPath $taskReferenced -PathType Leaf)){throw ('Missing dependency: '+$taskReferenced)};$taskQueue.Enqueue($taskReferenced)}
    }
    @($taskFound|Sort-Object -CaseSensitive)
}
function Get-CDevLocks{
    foreach($taskDirectory in @($taskSourceDirectories+$taskSharedDirectories|Sort-Object -Unique)){
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -Recurse -File -Filter 'packages*.lock.json'|Where-Object{$_.FullName-notmatch'[\\/](bin|obj)[\\/]'}|Sort-Object FullName){
            [ordered]@{path=[IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/');exists=$true;bytes=$taskFile.Length;sha256=Get-CDevHash $taskFile.FullName}
        }
    }
}
function Invoke-CDev([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name);$taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart;$taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskPid=$null;$taskExit=$null;$taskStartFailure=$null;$taskText=''
    try{if(-not$taskProcess.Start()){throw 'Process start failed.'};$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;$taskText=$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult()}
    catch{$taskStartFailure=$_.Exception.ToString();$taskText+="`n"+$taskStartFailure}finally{$taskProcess.Dispose();$taskWatch.Stop()}
    $taskLog=Join-Path $taskOutput ($Name+'.log');[IO.File]::WriteAllText($taskLog,$taskText,$taskUtf8)
    $taskRecord=[ordered]@{name=$Name;processId=$taskPid;executable=$Executable;executableSha256=$(if(Test-Path -LiteralPath $Executable){Get-CDevHash $Executable}else{$null});arguments=$Arguments;exitCode=$taskExit;failure=$taskStartFailure;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds;log=[IO.Path]::GetRelativePath($taskOutput,$taskLog).Replace('\','/');logSha256=Get-CDevHash $taskLog}
    $taskCommands.Add($taskRecord);if($taskExit-ne0-or$taskStartFailure){throw ($Name+' failed; see '+$taskLog)};return $taskRecord
}
function Run-CDev([string]$Name,[string]$Program,[string[]]$Arguments){
    if($Program.EndsWith('.dll',[StringComparison]::OrdinalIgnoreCase)){Invoke-CDev $Name $taskDotnet (@($Program)+$Arguments)}else{Invoke-CDev $Name $Program $Arguments}
}
function Start-CDev([string]$Name,[string]$Program,[string[]]$Arguments){
    # Only immutable CPU products use this helper. No worker mutates the report lists.
    $taskExecutable=$Program;$taskArguments=$Arguments
    if($Program.EndsWith('.dll',[StringComparison]::OrdinalIgnoreCase)){$taskExecutable=$taskDotnet;$taskArguments=@($Program)+$Arguments}
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskExecutable);$taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArgument in $taskArguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart
    $taskHandle=[pscustomobject]@{Name=$Name;Executable=$taskExecutable;Arguments=$taskArguments;Process=$taskProcess;Watch=[Diagnostics.Stopwatch]::StartNew();Pid=$null;Stdout=$null;Stderr=$null;Failure=$null;Finished=$false}
    try{if(-not$taskProcess.Start()){throw 'Process start failed.'};$taskHandle.Pid=$taskProcess.Id;$taskHandle.Stdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskHandle.Stderr=$taskProcess.StandardError.ReadToEndAsync()}
    catch{$taskHandle.Failure=$_.Exception.ToString();$null=Finish-CDev $taskHandle;throw}
    $taskCpuHandles.Add($taskHandle);Write-Host ('Started CPU '+$Name+' PID '+$taskHandle.Pid);return $taskHandle
}
function Finish-CDev($Handle,[switch]$AllowFailure){
    if($Handle.Finished){throw ('CPU process already collected: '+$Handle.Name)}
    $taskExit=$null;$taskText='';$taskFailure=$Handle.Failure
    try{
        if($null-ne$Handle.Pid){$Handle.Process.WaitForExit();$taskExit=$Handle.Process.ExitCode;$taskText=$Handle.Stdout.GetAwaiter().GetResult()+$Handle.Stderr.GetAwaiter().GetResult()}
    }catch{if(-not$taskFailure){$taskFailure=$_.Exception.ToString()}}
    finally{$Handle.Process.Dispose();$Handle.Watch.Stop();$Handle.Finished=$true;$null=$taskCpuHandles.Remove($Handle)}
    if($taskFailure){$taskText+="`n"+$taskFailure}
    $taskLog=Join-Path $taskOutput ($Handle.Name+'.log');[IO.File]::WriteAllText($taskLog,$taskText,$taskUtf8)
    $taskRecord=[ordered]@{name=$Handle.Name;processId=$Handle.Pid;executable=$Handle.Executable;executableSha256=$(if(Test-Path -LiteralPath $Handle.Executable){Get-CDevHash $Handle.Executable}else{$null});arguments=$Handle.Arguments;exitCode=$taskExit;failure=$taskFailure;wallMilliseconds=$Handle.Watch.Elapsed.TotalMilliseconds;concurrentCpu=$true;log=[IO.Path]::GetRelativePath($taskOutput,$taskLog).Replace('\','/');logSha256=Get-CDevHash $taskLog}
    $taskCommands.Add($taskRecord);Write-Host ('Finished CPU '+$Handle.Name+' exit '+$taskExit)
    if(($taskExit-ne0-or$taskFailure)-and-not$AllowFailure){throw ($Handle.Name+' failed; see '+$taskLog)};return $taskRecord
}
function Stop-CDevCpu{
    # Kill only explicitly started matrix processes when another case aborts the matrix.
    foreach($taskHandle in @($taskCpuHandles.ToArray())){
        try{if(-not$taskHandle.Process.HasExited){$taskHandle.Process.Kill($true);$taskHandle.Failure='CPU matrix terminated after another case failed.'};$null=Finish-CDev $taskHandle -AllowFailure}
        catch{Write-Warning ('Unable to collect CPU process '+$taskHandle.Name+': '+$_.Exception.Message)}
    }
}
function Build-CDev([string]$Name,[string]$Project,[string]$Runtime){
    $taskProducts=Join-Path $taskOutput ('products-'+$Name);$taskArtifacts=Join-Path $taskOutput ('obj-'+$Name);$taskNative=$Runtime-ceq'NativeAOT';$taskAot=$taskNative.ToString().ToLowerInvariant()
    $taskPrivate=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskArtifacts 'unused-private.lock.json')),'-p:NuGetAudit=false')
    $null=Invoke-CDev ('restore-'+$Name) $taskDotnet (@('restore',$Project,'-r','win-x64',('-p:PublishAot='+$taskAot),'-p:EnableGameDevelopment=true','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskArtifacts)+$taskPrivate)
    $null=Invoke-CDev ('build-'+$Name) $taskDotnet (@($(if($taskNative){'publish'}else{'build'}),$Project,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot),'-p:EnableGameDevelopment=true','--artifacts-path',$taskArtifacts,'-o',$taskProducts)+$taskPrivate)
    $taskBuilds.Add([ordered]@{name=$Name;runtime=$Runtime;directory=[IO.Path]::GetRelativePath($taskOutput,$taskProducts);artifactsDirectory=[IO.Path]::GetRelativePath($taskOutput,$taskArtifacts)})
    Join-Path $taskProducts ([IO.Path]::GetFileNameWithoutExtension($Project)+$(if($taskNative){'.exe'}else{'.dll'}))
}
function Get-CDevProducts{
    if($taskShaders-and(Test-Path -LiteralPath $taskShaders)){foreach($taskFile in Get-ChildItem -LiteralPath $taskShaders -File -Recurse|Sort-Object FullName){[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName).Replace('\','/');exists=$true;category='immutable-shader-product';bytes=$taskFile.Length;sha256=Get-CDevHash $taskFile.FullName}}}
    foreach($taskName in @('ControllerSdk','LegacySdk7')){$taskDirectory=Join-Path $taskOutput $taskName;if(Test-Path -LiteralPath $taskDirectory){foreach($taskFile in Get-ChildItem -LiteralPath $taskDirectory -File|Sort-Object FullName){[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName).Replace('\','/');exists=$true;category='generated-sdk-input';bytes=$taskFile.Length;sha256=Get-CDevHash $taskFile.FullName}}}}
    foreach($taskBuild in $taskBuilds){
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskOutput $taskBuild.directory) -File -Recurse|Sort-Object FullName){[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName).Replace('\','/');exists=$true;category='immutable-product';bytes=$taskFile.Length;sha256=Get-CDevHash $taskFile.FullName}}
        foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskOutput $taskBuild.artifactsDirectory) -File -Recurse|Sort-Object FullName){if($taskFile.Name-ceq'project.assets.json'-or$taskFile.Name.EndsWith('.nuget.dgspec.json',[StringComparison]::Ordinal)){[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFile.FullName).Replace('\','/');exists=$true;category='private-resolved-package-graph';bytes=$taskFile.Length;sha256=Get-CDevHash $taskFile.FullName}}}
    }
}
function Get-CDevPid($Report){if($null-ne$Report.processId){[int]$Report.processId}elseif($null-ne$Report.pid){[int]$Report.pid}else{throw 'Report has no actual process identity.'}}
function Read-CDevReport([string]$Name,[string]$Directory,[string]$Runtime,$Command){
    $taskPath=Join-Path $Directory 'report.json';$taskReport=Get-Content -LiteralPath $taskPath -Raw|ConvertFrom-Json -Depth 100;$taskPid=Get-CDevPid $taskReport
    $taskCount=$(if($taskReport.checks-is[array]){@($taskReport.checks).Count}else{[int]$taskReport.checks})
    $taskReports.Add([ordered]@{name=$Name;runtime=$taskReport.runtime;processId=$taskPid;status=$taskReport.status;checks=$taskCount;controls=$taskReport.controls;report=[IO.Path]::GetRelativePath($taskOutput,$taskPath).Replace('\','/');reportSha256=Get-CDevHash $taskPath})
    if($taskReport.status-cnotin@('passed','success')-or$taskReport.runtime-cne$Runtime-or$taskPid-ne$Command.processId-or$null-ne$taskReport.failure-or$taskCount-lt1){throw ('Report identity or status failed: '+$Name)}
    if($taskReport.checks-is[array]-and@($taskReport.checks|Where-Object{$_.passed-isnot[bool]-or-not$_.passed}).Count-gt0){throw ('Failed raw check: '+$Name)}
    if($null-ne$taskReport.results){
        if($taskReport.results-is[array]){$taskResults=@($taskReport.results);if($taskResults.Count-ne$taskCount-or@($taskResults|Where-Object{$_.passed-isnot[bool]-or-not$_.passed}).Count-gt0){throw ('Incomplete result array: '+$Name)}}
        else{$taskResults=@($taskReport.results.PSObject.Properties);if($taskResults.Count-ne$taskCount-or@($taskResults|Where-Object{$_.Value-isnot[bool]-or-not$_.Value}).Count-gt0){throw ('Incomplete result object: '+$Name)}}
    }
    return $taskReport
}
function Compare-CDevBytes([string]$Name,[string]$Expected,[string]$Actual){
    $taskA=[IO.File]::ReadAllBytes($Expected);$taskB=[IO.File]::ReadAllBytes($Actual);$taskSame=[Linq.Enumerable]::SequenceEqual[byte]($taskA,$taskB)
    $taskComparisons.Add([ordered]@{name=$Name;passed=$taskSame;bytes=$taskA.Length;expected=[IO.Path]::GetRelativePath($taskOutput,$Expected).Replace('\','/');actual=[IO.Path]::GetRelativePath($taskOutput,$Actual).Replace('\','/');expectedSha256=Get-CDevHash $Expected;actualSha256=Get-CDevHash $Actual})
    if(-not$taskSame){throw ('All bytes differ: '+$Name)}
}
function Confirm-CDevSdk([string]$Directory,[string]$Template,[int]$Version,[string]$Name){
    $taskManifest=Get-Content -LiteralPath (Join-Path $Directory 'game-sdk-manifest.json') -Raw|ConvertFrom-Json;$taskDescriptor=Get-Content -LiteralPath (Join-Path $Template 'sdk-template.json') -Raw|ConvertFrom-Json
    $taskTuple=$(if($Version-eq8){@('physics-mutable-controller-v1','DEVHOST1/MUTCGM01','PhysicsMutableControllerGame','Samples.PhysicsMutableController')}else{@('physics-mutable-v3','DEVHOST1/MUTGAME3/RIGSES14','PhysicsMutableGame','Samples.PhysicsMutable')})
    if($taskManifest.schemaVersion-ne$Version-or$taskManifest.templateId-cne$taskTuple[0]-or$taskManifest.serializer-cne$taskTuple[1]-or$taskManifest.factory-cne('Generated.'+$Name+'.'+$taskTuple[2])-or$taskManifest.templateSha256-cne(Get-CDevHash (Join-Path $Template 'sdk-template.json'))){throw 'SDK version/factory/serializer/descriptor hash differs.'}
    foreach($taskSource in $taskDescriptor.sourceFiles){$taskOriginal=Join-Path $Template $taskSource;$taskTarget=$taskSource.Replace('.template','');
        if($Version-eq8-and(Get-CDevHash $taskOriginal)-cne(Get-CDevHash (Join-Path $taskRoot ('src/Samples.PhysicsMutableController/'+$taskTarget)))){throw ('Stale SDK8 template: '+$taskSource)}
        if([IO.File]::ReadAllText($taskOriginal).Replace('namespace '+$taskTuple[3]+';','namespace Generated.'+$Name+';')-cne[IO.File]::ReadAllText((Join-Path $Directory $taskTarget))){throw ('Generated source differs: '+$taskSource)}
    }
    foreach($taskFile in $taskManifest.files){$taskFull=Join-Path $Directory $taskFile.path;if((Get-CDevHash $taskFull)-cne$taskFile.sha256-or(Get-Item -LiteralPath $taskFull).Length-ne$taskFile.bytes){throw 'SDK manifest file bytes/hash differs.'}}
    $taskSdkChecks.Add([ordered]@{version=$Version;name=$Name;sourceFiles=@($taskDescriptor.sourceFiles).Count;manifestSha256=Get-CDevHash (Join-Path $Directory 'game-sdk-manifest.json');passed=$true})
}
function Assert-CDevResources($Resources,[string]$Name){
    if($null-eq$Resources-or$Resources.live-ne0-or$Resources.allocationBytes-ne0-or$Resources.created-ne$Resources.destroyed-or$Resources.poisoned){throw ('Unrecovered or poisoned native resources: '+$Name)}
}
function Confirm-CDev128([string]$Directory){foreach($taskFile in @('states.tsv','events.tsv')){if([IO.File]::ReadAllLines((Join-Path $Directory $taskFile)).Length-ne128){throw ('Expected exactly128 full rows: '+$Directory+'/'+$taskFile)}}}
$taskSourceDirectories=@('src/Engine.Core','src/Engine.Contracts','src/Engine.Simulation','src/Engine.Physics','src/Engine.Physics.Session','src/Engine.Development','src/Engine.Reload.CoreClr','src/Engine.DebugConsole','src/Engine.Gameplay.SdkGenerator','src/Engine.Cli','src/Samples.PhysicsMutableController','src/Engine.Physics.Lab','assets/templates/physics-mutable-controller-development','assets/templates/physics-mutable-development')
$taskSharedDirectories=@('src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Gameplay','assets/shaders')
$taskSourceFiles=@('Directory.Build.props','global.json','NuGet.Config','eng/engine.ps1','eng/physics-console.ps1','eng/launch-physics-console.ps1','eng/physics-lab.ps1','eng/verify-physics-controller-development.ps1','eng/build-p6-shaders.ps1','eng/shader-toolchain.json','spec/physics-mutable-controller-development-v1.md')
$taskDependencies=@(Get-CDevDependencies $taskSourceDirectories);$taskSourceDirectories=@($taskSourceDirectories+@($taskDependencies|Where-Object{$_-cnotin$taskSharedDirectories})|Sort-Object -Unique)
$taskBefore=@(Get-CDevInventory $taskSourceDirectories $taskSourceFiles);$taskSharedBefore=@(Get-CDevInventory $taskSharedDirectories);$taskLocksBefore=@(Get-CDevLocks)
Write-CDevJson (Join-Path $taskOutput 'source-before.json') $taskBefore;Write-CDevJson (Join-Path $taskOutput 'shared-dependency-before.json') $taskSharedBefore;Write-CDevJson (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore;Write-CDevJson (Join-Path $taskOutput 'declared-project-dependencies.json') $taskDependencies
try{
    $taskCli=Build-CDev 'cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj') 'CoreCLR';$taskConsole=Build-CDev 'console' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') 'CoreCLR'
    $taskSdk=Join-Path $taskOutput 'ControllerSdk';$taskLegacy=Join-Path $taskOutput 'LegacySdk7'
    $null=Run-CDev 'create-sdk8' $taskCli @('project','create','--name','ControllerSdk','--path',$taskSdk,'--template','PhysicsMutableControllerDevelopment','--engine-root',$taskRoot)
    Confirm-CDevSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-controller-development') 8 'ControllerSdk'
    $taskGenerator=Join-Path (Split-Path $taskCli -Parent) 'Engine.Gameplay.SdkGenerator.dll'
    $null=Run-CDev 'create-sdk7' $taskGenerator @('--template',(Join-Path $taskRoot 'assets/templates/physics-mutable-development'),'--engineRoot',$taskRoot,'--name','LegacySdk7','--output',$taskLegacy)
    Confirm-CDevSdk $taskLegacy (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'LegacySdk7'
    $taskProjects.Sample=Join-Path $taskRoot 'src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj';$taskProjects.Sdk=Join-Path $taskSdk 'ControllerSdk.csproj'
    $taskGeneratedBefore=@(Get-CDevProducts|Where-Object category -ceq 'generated-sdk-input');Write-CDevJson (Join-Path $taskOutput 'generated-sdk-before-build.json') $taskGeneratedBefore
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        foreach($taskProfile in @('Sample','Sdk')){$taskPrograms[$taskProfile+'-'+$taskRuntime]=Build-CDev ($taskProfile+'-'+$taskRuntime) $taskProjects[$taskProfile] $taskRuntime}
        $taskPrograms['Lab-'+$taskRuntime]=Build-CDev ('Lab-'+$taskRuntime) (Join-Path $taskRoot 'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj') $taskRuntime
    }
    $taskGeneratedAfter=@(Get-CDevProducts|Where-Object category -ceq 'generated-sdk-input');Write-CDevJson (Join-Path $taskOutput 'generated-sdk-after-build.json') $taskGeneratedAfter
    if(@(Compare-CDevInventory $taskGeneratedBefore $taskGeneratedAfter).Count-ne0){throw 'Generated SDK inputs changed during Build.'}
    Confirm-CDevSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-controller-development') 8 'ControllerSdk';Confirm-CDevSdk $taskLegacy (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'LegacySdk7'
    if($Gpu){$taskShaders=Join-Path $taskOutput 'shaders';$null=Invoke-CDev 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    $taskProductsBefore=@(Get-CDevProducts);Write-CDevJson (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    $taskGameFiles=@('payload.tsv','pending.devhost','states.tsv','events.tsv','events.bin','final.devhost','stage/pending.devhost','stage/states.tsv','stage/events.tsv','stage/events.bin','stage/final.devhost')
    # The four immutable Game mains and both Lab CPU mains have disjoint output directories.
    # Continuations join this coordinator's queue only after their producer has completed and passed.
    $taskCpuCases=[Collections.Generic.List[object]]::new()
    foreach($taskProfile in @('Sample','Sdk')){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel=$taskProfile+'-'+$taskRuntime;$taskRun=Join-Path $taskOutput $taskLabel
        $taskHandle=Start-CDev $taskLabel $taskPrograms[$taskLabel] @('--verify','--output',$taskRun)
        $taskCpuCases.Add([pscustomobject]@{Kind='GameMain';Label=$taskLabel;Name=$taskLabel;Runtime=$taskRuntime;Run=$taskRun;Handle=$taskHandle})
    }}
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel='Lab-'+$taskRuntime;$taskRun=Join-Path $taskOutput $taskLabel
        $taskHandle=Start-CDev $taskLabel $taskPrograms[$taskLabel] @('--controller-only','--output',$taskRun)
        $taskCpuCases.Add([pscustomobject]@{Kind='LabMain';Label=$taskLabel;Name=$taskLabel;Runtime=$taskRuntime;Run=$taskRun;Handle=$taskHandle})
    }
    while($taskCpuCases.Count-gt0){
        $taskReady=@($taskCpuCases.ToArray()|Where-Object{$_.Handle.Process.HasExited})
        if($taskReady.Count-eq0){Start-Sleep -Milliseconds 250;continue}
        foreach($taskCase in $taskReady){
            $null=$taskCpuCases.Remove($taskCase);$taskCommand=Finish-CDev $taskCase.Handle
            $taskReport=Read-CDevReport $taskCase.Name $taskCase.Run $taskCase.Runtime $taskCommand;$taskCasePid=Get-CDevPid $taskReport
            if($taskCase.Kind-ceq'GameMain'){
                Confirm-CDev128 $taskCase.Run;Confirm-CDev128 (Join-Path $taskCase.Run 'stage')
                foreach($taskDomain in @('mixed','stage')){
                    $taskOrigin=$(if($taskDomain-ceq'mixed'){$taskCase.Run}else{Join-Path $taskCase.Run 'stage'});$taskResumeName=$taskCase.Label+'-resume-'+$taskDomain;$taskResume=Join-Path $taskOutput $taskResumeName
                    $taskHandle=Start-CDev $taskResumeName $taskPrograms[$taskCase.Label] @('--resume128',(Join-Path $taskOrigin 'pending.devhost'),'--output',$taskResume)
                    $taskCpuCases.Add([pscustomobject]@{Kind='GameResume';Label=$taskCase.Label;Name=$taskResumeName;Runtime=$taskCase.Runtime;Run=$taskResume;Handle=$taskHandle;Origin=$taskOrigin;MainPid=$taskCasePid;Domain=$taskDomain})
                }
            }elseif($taskCase.Kind-ceq'GameResume'){
                if($taskCasePid-eq$taskCase.MainPid){throw 'Game resume uses producer PID.'};Confirm-CDev128 $taskCase.Run
                $taskProducer=Get-Content -LiteralPath (Join-Path $taskCase.Origin 'producer.json') -Raw|ConvertFrom-Json;$taskConsumer=Get-Content -LiteralPath (Join-Path $taskCase.Run 'consumer.json') -Raw|ConvertFrom-Json
                if($taskProducer.pid-ne$taskCase.MainPid-or$taskConsumer.pid-ne$taskCasePid-or$taskConsumer.producerPid-ne$taskCase.MainPid-or$taskConsumer.endTick-$taskConsumer.startTick-ne128-or$taskConsumer.mode-cne$taskCase.Domain-or$taskConsumer.runtime-cne$taskCase.Runtime){throw 'Game resume receipt identity or128 ticks differs.'}
                foreach($taskFile in @('states.tsv','events.tsv','events.bin','final.devhost')){Compare-CDevBytes ($taskCase.Name+'-'+$taskFile) (Join-Path $taskCase.Origin $taskFile) (Join-Path $taskCase.Run $taskFile)}
                $taskResumes.Add([ordered]@{name=$taskCase.Label;domain=$taskCase.Domain;runtime=$taskCase.Runtime;mainPid=$taskCase.MainPid;resumePid=$taskCasePid;ticks=128})
            }elseif($taskCase.Kind-ceq'LabMain'){
                $taskResumeName=$taskCase.Label+'-resume';$taskResume=Join-Path $taskOutput $taskResumeName
                $taskHandle=Start-CDev $taskResumeName $taskPrograms[$taskCase.Label] @('--resume-controller',(Join-Path $taskCase.Run 'controller-resume.phylab'),'--output',$taskResume)
                $taskCpuCases.Add([pscustomobject]@{Kind='LabResume';Label=$taskCase.Label;Name=$taskResumeName;Runtime=$taskCase.Runtime;Run=$taskResume;Handle=$taskHandle;Origin=$taskCase.Run;MainPid=$taskCasePid})
            }elseif($taskCase.Kind-ceq'LabResume'){
                if($taskCase.MainPid-eq$taskCasePid){throw 'Lab resume uses producer PID.'}
                if([IO.File]::ReadAllLines((Join-Path $taskCase.Origin 'controller-resume-expected.tsv')).Length-ne128-or[IO.File]::ReadAllLines((Join-Path $taskCase.Run 'controller-resume-actual.tsv')).Length-ne128){throw 'Lab continuation does not contain128 complete saves.'}
                Compare-CDevBytes ($taskCase.Label+'-resume-states') (Join-Path $taskCase.Origin 'controller-resume-expected.tsv') (Join-Path $taskCase.Run 'controller-resume-actual.tsv')
                Compare-CDevBytes ($taskCase.Label+'-resume-events') (Join-Path $taskCase.Origin 'controller-resume-expected-events.bin') (Join-Path $taskCase.Run 'controller-resume-actual-events.bin')
                Compare-CDevBytes ($taskCase.Label+'-resume-final') (Join-Path $taskCase.Origin 'controller-resume-final.phylab') (Join-Path $taskCase.Run 'controller-resume-final.phylab')
                $taskResumes.Add([ordered]@{name=$taskCase.Label;domain='lab-stage';runtime=$taskCase.Runtime;mainPid=$taskCase.MainPid;resumePid=$taskCasePid;ticks=128})
            }else{throw ('Unknown immutable CPU matrix case: '+$taskCase.Kind)}
        }
    }
    # All canonical producer comparisons are deferred until every main has passed.
    foreach($taskProfile in @('Sample','Sdk')){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel=$taskProfile+'-'+$taskRuntime;$taskRun=Join-Path $taskOutput $taskLabel
        if($taskLabel-cne'Sample-CoreCLR'){foreach($taskFile in $taskGameFiles){Compare-CDevBytes ($taskLabel+'-'+$taskFile) (Join-Path $taskOutput ('Sample-CoreCLR/'+$taskFile)) (Join-Path $taskRun $taskFile)}}
    }}
    foreach($taskFile in @('states.tsv','controller-resume.phylab','controller-resume-expected.tsv','controller-resume-expected-events.bin','controller-resume-final.phylab','controller-final.phylab')){Compare-CDevBytes ('Lab-NativeAOT-'+$taskFile) (Join-Path $taskOutput ('Lab-CoreCLR/'+$taskFile)) (Join-Path $taskOutput ('Lab-NativeAOT/'+$taskFile))}
    # GPU resource owners remain strictly serial after all CPU processes were collected.
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel='Lab-'+$taskRuntime
        if($Gpu){
            $taskGpu=Join-Path $taskOutput ($taskLabel+'-gpu');$taskCommand=Run-CDev ($taskLabel+'-gpu') $taskPrograms[$taskLabel] @('--controller-gpu-smoke','--shaders',(Join-Path $taskShaders 'a'),'--output',$taskGpu);$taskGpuReport=Read-CDevReport ($taskLabel+'-gpu') $taskGpu $taskRuntime $taskCommand
            if($taskGpuReport.gpuStatus-cne'passed'-or-not$taskGpuReport.window.wasVisible-or@($taskGpuReport.window.captureObservations).Count-lt1){throw 'Lab GPU/display/candidate observations missing.'}
            Assert-CDevResources $taskGpuReport.window.resources $taskLabel;$taskResourceOwners.Add([ordered]@{name=$taskLabel;kind='Lab';resources=$taskGpuReport.window.resources})
            foreach($taskCapture in $taskGpuReport.window.captureObservations){Assert-CDevResources $taskCapture.resources ($taskLabel+' capture');$taskCaptures.Add([ordered]@{name=$taskLabel;observation=$taskCapture})}
            if($taskRuntime-ceq'NativeAOT'){foreach($taskFile in @('gpu-session.phylab','gpu-final.png')){Compare-CDevBytes ('Lab-gpu-'+$taskFile) (Join-Path $taskOutput ('Lab-CoreCLR-gpu/'+$taskFile)) (Join-Path $taskGpu $taskFile)}}
        }
    }
    foreach($taskProfile in @('Sample','Sdk')){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel=$taskProfile+'-'+$taskRuntime;$taskRun=Join-Path $taskOutput ('Console-'+$taskLabel);$taskArguments=@('--physics-development','--profile','controller','--root',$taskRoot,'--project',$taskProjects[$taskProfile],'--program',$taskPrograms[$taskLabel],'--runtime',$taskRuntime,'--verify','--output',$taskRun)
        if($Gpu){$taskArguments+=@('--shaders',(Join-Path $taskShaders 'a'))}
        $taskWindowBefore=@(Get-CDevInventory ($taskSourceDirectories+$taskSharedDirectories) $taskSourceFiles);Write-CDevJson (Join-Path $taskOutput ('Console-'+$taskLabel+'-source-before.json')) $taskWindowBefore
        $taskCommand=Run-CDev ('Console-'+$taskLabel) $taskConsole $taskArguments;$null=Read-CDevReport ('Console-'+$taskLabel) $taskRun $taskRuntime $taskCommand
        $taskWindowAfter=@(Get-CDevInventory ($taskSourceDirectories+$taskSharedDirectories) $taskSourceFiles);Write-CDevJson (Join-Path $taskOutput ('Console-'+$taskLabel+'-source-after.json')) $taskWindowAfter;$taskWindowChanges=@(Compare-CDevInventory $taskWindowBefore $taskWindowAfter)
        $taskConsoleWindows.Add([ordered]@{name=$taskLabel;sources=$taskWindowBefore.Count;changes=$taskWindowChanges;passed=($taskWindowChanges.Count-eq0)});if($taskWindowChanges.Count-ne0){throw ('Console inputs changed: '+$taskLabel)}
        $taskRunners=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'runner-*');if($taskRunners.Count-lt1){throw 'Console did not launch real Runner processes.'}
        foreach($taskRunner in $taskRunners){
            $taskExitPath=Join-Path $taskRunner.FullName 'exit.json';$taskExit=Get-Content -LiteralPath $taskExitPath -Raw|ConvertFrom-Json -Depth 100
            if($taskExit.status-cne'passed'-or$taskExit.runtime-cne$taskRuntime-or$null-ne$taskExit.failure-or$taskExit.processId-lt1){throw ('Runner exit failed: '+$taskRunner.Name)}
            if($Gpu){Assert-CDevResources $taskExit.resources $taskRunner.Name;$taskResourceOwners.Add([ordered]@{name=$taskLabel+'/'+$taskRunner.Name;kind='ConsoleRunner';processId=$taskExit.processId;resources=$taskExit.resources;exitSha256=Get-CDevHash $taskExitPath});
                if(@($taskExit.captures).Count-lt1){throw 'Runner has no capture teardown observations.'};foreach($taskCapture in $taskExit.captures){Assert-CDevResources $taskCapture.resources $taskRunner.Name;$taskCaptures.Add([ordered]@{name=$taskLabel+'/'+$taskRunner.Name;observation=$taskCapture})}}
            if($taskRuntime-ceq'CoreCLR'){$taskUnload=Get-Content -LiteralPath (Join-Path $taskRunner.FullName 'module-unload.json') -Raw|ConvertFrom-Json;if(-not$taskUnload.unloaded-or@($taskUnload.registrationsAfter).Count-ne0){throw 'Collectible Controller module remains registered.'}}
        }
        if($taskLabel-cne'Sample-CoreCLR'){Compare-CDevBytes ('Console-'+$taskLabel+'-final') (Join-Path $taskOutput 'Console-Sample-CoreCLR/final.devhost') (Join-Path $taskRun 'final.devhost');if($Gpu){Compare-CDevBytes ('Console-'+$taskLabel+'-image') (Join-Path $taskOutput 'Console-Sample-CoreCLR/console-game.png') (Join-Path $taskRun 'console-game.png')}}
    }}
    Confirm-CDevSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-controller-development') 8 'ControllerSdk';Confirm-CDevSdk $taskLegacy (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'LegacySdk7'
}catch{$taskFailure=$_.Exception.ToString()}finally{Stop-CDevCpu}
$taskAfter=@(Get-CDevInventory $taskSourceDirectories $taskSourceFiles);$taskSharedAfter=@(Get-CDevInventory $taskSharedDirectories);$taskLocksAfter=@(Get-CDevLocks);$taskProductsAfter=@(Get-CDevProducts)
$taskSourceChanges=@(Compare-CDevInventory $taskBefore $taskAfter);$taskSharedChanges=@(Compare-CDevInventory $taskSharedBefore $taskSharedAfter);$taskLockChanges=@(Compare-CDevInventory $taskLocksBefore $taskLocksAfter);$taskProductChanges=@()
if($taskProductsBefore.Count-gt0){$taskProductChanges=@(Compare-CDevInventory $taskProductsBefore $taskProductsAfter)}
Write-CDevJson (Join-Path $taskOutput 'source-after.json') $taskAfter;Write-CDevJson (Join-Path $taskOutput 'shared-dependency-after.json') $taskSharedAfter;Write-CDevJson (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter;Write-CDevJson (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
if(($taskSourceChanges.Count-ne0-or$taskSharedChanges.Count-ne0-or$taskLockChanges.Count-ne0)-and-not$taskFailure){$taskFailure='Declared source, shared dependencies or lock bytes changed during verification.'}
if($taskProductChanges.Count-ne0-and-not$taskFailure){$taskFailure='Private products or dependency graphs changed during execution.'}
[long]$taskComparedBytes=0;[long]$taskCheckTotal=0;foreach($taskComparison in $taskComparisons){if($taskComparison.passed){$taskComparedBytes+=[long]$taskComparison.bytes}};foreach($taskReport in $taskReports){$taskCheckTotal+=[long]$taskReport.checks}
Write-CDevJson (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$Gpu.IsPresent;checks=$taskCheckTotal;sourceCount=$taskBefore.Count;sourceChanges=$taskSourceChanges;sharedDependencySourceCount=$taskSharedBefore.Count;sharedDependencySourceChanges=$taskSharedChanges;sharedLockCount=$taskLocksBefore.Count;sharedLockChanges=$taskLockChanges;productCount=$taskProductsBefore.Count;productChanges=$taskProductChanges;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();sdkChecks=$taskSdkChecks.ToArray();resumes=$taskResumes.ToArray();consoleSourceWindows=$taskConsoleWindows.ToArray();comparisonCount=$taskComparisons.Count;comparedBytes=$taskComparedBytes;byteComparisons=$taskComparisons.ToArray();resourceOwners=$taskResourceOwners.ToArray();captures=$taskCaptures.ToArray();gpuScope=$(if($Gpu){'Actual Lab/Console Vulkan readback, asset candidate exchange and observed normal teardown; every reported owner/capture Created=Destroyed/live0/allocation0'}else{'GPU not executed; Console CPU wire and actual code reload only'});scope='Windows x64 MUTCTL15 Game/SDK8/PHYLAB15 and generic Console/Reload. Sample and generated SDK8 CoreCLR/NativeAOT mixed and staged128 complete state/all raw event/save resumes; Lab staged128 separatePID; SDK7 generator manifest/source compatibility only. Private offline restore/products, declared source/lock freeze and four real Console code-reload cases. No direct GPU Present, dynamic push, rotating platforms, performance/other Target/full old regression/G5/clone/CI/formal checkpoint certification.'})
if($taskFailure){Write-Error $taskFailure;exit 1};Write-Host ('Controller development verification passed: '+$taskOutput)
