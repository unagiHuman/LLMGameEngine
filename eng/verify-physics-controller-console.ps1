#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$InputDirectory,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskInput=[IO.Path]::GetFullPath($InputDirectory,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskInput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or-not(Test-Path -LiteralPath $taskInput -PathType Container)){throw 'Use the inherited cdev-v1 directory inside this source workspace.'}
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a fresh output directory inside this source workspace.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskExpectedParentSha='18804de3313b39a831c876fa5cb9aec32992f21727757542dbfe9aa0bb237e31'
# This continuation accepts only the reviewed bounded-timeout patch, not arbitrary frontend changes.
$taskExpectedFrontend=[ordered]@{
 'src/Engine.DebugConsole/PhysicsDevelopmentClient.cs'='ff61faf4d09a48d5c4821d11cfca22bf0ae391b49a860621b801dcab5595be1b'
 'src/Engine.DebugConsole/PhysicsDevelopmentController.cs'='03b6785b7604ace46e9ee6376d7325b8347acf068d96db361dd6ce287758775d'
 'src/Engine.DebugConsole/PhysicsDevelopmentProgram.cs'='a3c1e971e0d5105b8f6463bf0275b4c924b8039c3bf572976ea1e8db8d69e438'
 'src/Engine.DebugConsole/PhysicsDevelopmentWindow.cs'='81981dd860a0d82051674eb6f88d5507ab02911907a0c7d30d967aece3c9044f'
}
$taskCommands=[Collections.Generic.List[object]]::new()
$taskReports=[Collections.Generic.List[object]]::new()
$taskComparisons=[Collections.Generic.List[object]]::new()
$taskBuilds=[Collections.Generic.List[object]]::new()
$taskConsoleWindows=[Collections.Generic.List[object]]::new()
$taskCaptures=[Collections.Generic.List[object]]::new()
$taskResourceOwners=[Collections.Generic.List[object]]::new()
$taskSdkChecks=[Collections.Generic.List[object]]::new()
$taskFailure=$null
$taskParent=$null
$taskParentVerified=$false
$taskPreviousFailure=$null
$taskParentRefs=[Collections.Generic.List[object]]::new()
$taskSourceVersions=[Collections.Generic.List[object]]::new()
$taskInheritedPathTools=[Collections.Generic.List[object]]::new()
$taskProductsBefore=@()
$taskSourceBefore=@()
$taskSharedBefore=@()
$taskLocksBefore=@()
$taskShaders=Join-Path $taskInput 'shaders'
$taskSdk=Join-Path $taskInput 'ControllerSdk'
$taskLegacy=Join-Path $taskInput 'LegacySdk7'
$taskProjects=@{Sample=(Join-Path $taskRoot 'src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj');Sdk=(Join-Path $taskSdk 'ControllerSdk.csproj')}
$taskPrograms=@{}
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

function Read-CConParentJson([string]$Name){
    $taskPath=Join-Path $taskInput $Name
    $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskPath).Replace('\','/');sha256=Get-CDevHash $taskPath})
    Get-Content -LiteralPath $taskPath -Raw|ConvertFrom-Json -Depth 100
}
function Assert-CConEqualLedger([string]$Name){
    $taskBeforePath=Join-Path $taskInput ($Name+'-before.json')
    $taskAfterPath=Join-Path $taskInput ($Name+'-after.json')
    $taskBeforeLedger=@(Read-CConParentJson ($Name+'-before.json'))
    $taskAfterLedger=@(Read-CConParentJson ($Name+'-after.json'))
    if(-not[Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($taskBeforePath),[IO.File]::ReadAllBytes($taskAfterPath))){throw ('Inherited ledger changed during phase1: '+$Name)}
    return $taskBeforeLedger
}
function Get-CConParentProducts{
    # Dynamic local scope supplies the original full verifier's inventory helper without executing it.
    $taskOutput=$taskInput
    $taskShaders=Join-Path $taskInput 'shaders'
    $taskBuilds=@('cli','console','Sample-CoreCLR','Sample-NativeAOT','Sdk-CoreCLR','Sdk-NativeAOT','Lab-CoreCLR','Lab-NativeAOT')|ForEach-Object{[ordered]@{directory=('products-'+$_);artifactsDirectory=('obj-'+$_)}}
    Get-CDevProducts
}
function Get-CConProducts{
    foreach($taskProduct in @(Get-CConParentProducts)){
        $taskFull=Join-Path $taskInput $taskProduct.path
        [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskFull).Replace('\','/');exists=$true;category=$taskProduct.category;phase='inherited';bytes=$taskProduct.bytes;sha256=$taskProduct.sha256}
    }
    $taskShaders=$null
    foreach($taskProduct in @(Get-CDevProducts)){
        [ordered]@{path=$taskProduct.path;exists=$true;category=$taskProduct.category;phase='console-continuation';bytes=$taskProduct.bytes;sha256=$taskProduct.sha256}
    }
}
function Assert-CConParentReferences{
    foreach($taskReference in $taskParentRefs){
        if((Get-CDevHash ([IO.Path]::GetFullPath($taskReference.path,$taskOutput)))-cne$taskReference.sha256){throw ('Inherited evidence changed: '+$taskReference.path)}
    }
}
$taskSourceDirectories=@('src/Engine.Core','src/Engine.Contracts','src/Engine.Simulation','src/Engine.Physics','src/Engine.Physics.Session','src/Engine.Development','src/Engine.Reload.CoreClr','src/Engine.DebugConsole','src/Engine.Gameplay.SdkGenerator','src/Engine.Cli','src/Samples.PhysicsMutableController','src/Engine.Physics.Lab','assets/templates/physics-mutable-controller-development','assets/templates/physics-mutable-development')
$taskSharedDirectories=@('src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Gameplay','assets/shaders')
$taskSourceFiles=@('Directory.Build.props','global.json','NuGet.Config','eng/engine.ps1','eng/physics-console.ps1','eng/launch-physics-console.ps1','eng/physics-lab.ps1','eng/verify-physics-controller-development.ps1','eng/build-p6-shaders.ps1','eng/shader-toolchain.json','spec/physics-mutable-controller-development-v1.md','eng/verify-physics-controller-console.ps1')
$taskDependencies=@(Get-CDevDependencies $taskSourceDirectories)
$taskSourceDirectories=@($taskSourceDirectories+@($taskDependencies|Where-Object{$_-cnotin$taskSharedDirectories})|Sort-Object -Unique)
try{
    if((Get-CDevHash (Join-Path $taskInput 'report.json'))-cne$taskExpectedParentSha){throw 'Only the pinned cdev-v1 first-Console failure can be continued.'}
    $taskParent=Read-CConParentJson 'report.json'
    $taskFailedCommands=@($taskParent.commands|Where-Object{$_.exitCode-ne0-or$null-ne$_.failure})
    if($taskParent.status-cne'failed'-or-not$taskParent.gpu-or$taskParent.failure-notmatch'^System\.Management\.Automation\.RuntimeException: Console-Sample-CoreCLR failed;'-or$taskFailedCommands.Count-ne1-or$taskFailedCommands[0].name-cne'Console-Sample-CoreCLR'-or$taskFailedCommands[0].exitCode-ne1){throw 'Parent is not the reviewed completed CPU/Lab matrix followed by first Console failure.'}
    if(@($taskParent.reports).Count-ne18-or$taskParent.checks-ne10144-or$taskParent.comparisonCount-ne79-or$taskParent.comparedBytes-ne446002520-or@($taskParent.resumes).Count-ne10){throw 'Inherited accepted phase counts differ.'}
    $taskOldConsolePath=Join-Path $taskInput 'Console-Sample-CoreCLR/report.json'
    if((Get-CDevHash $taskOldConsolePath)-cne'bb8a7f31da885d9b2c007710622fe12167cefe21024def2515ba261ea30526d1'){throw 'Original failed Console report changed.'}
    $taskOldConsole=Read-CConParentJson 'Console-Sample-CoreCLR/report.json'
    if($taskOldConsole.status-cne'failed'-or$taskOldConsole.processId-ne$taskFailedCommands[0].processId-or$taskOldConsole.runtime-cne'CoreCLR'){throw 'Original failed Console identity differs.'}
    $taskOldSave=Join-Path $taskInput 'Console-Sample-CoreCLR/user.devhost'
    if((Get-CDevHash $taskOldSave)-cne'50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3'-or(Get-Item -LiteralPath $taskOldSave).Length-ne109820){throw 'Original pre-timeout stage save changed.'}
    $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskOldSave).Replace('\','/');sha256=Get-CDevHash $taskOldSave})
    $taskPreviousFailure=[ordered]@{report=[IO.Path]::GetRelativePath($taskOutput,$taskOldConsolePath).Replace('\','/');reportSha256=Get-CDevHash $taskOldConsolePath;status='failed';processId=$taskOldConsole.processId;partialChecks=@($taskOldConsole.checks).Count;passedChecksInherited=0;stageSave=[IO.Path]::GetRelativePath($taskOutput,$taskOldSave).Replace('\','/');stageSaveSha256=Get-CDevHash $taskOldSave;stageSaveBytes=109820}
    $taskOldStepPacket=Join-Path $taskInput 'Console-Sample-CoreCLR/runner-0001/operations/000461.packet'
    $taskOldStepSha=Get-CDevHash $taskOldStepPacket
    $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskOldStepPacket).Replace('\','/');sha256=$taskOldStepSha})
    $taskPreviousFailure['lastSuccessfulStepPacket']=[IO.Path]::GetRelativePath($taskOutput,$taskOldStepPacket).Replace('\','/')
    $taskPreviousFailure['lastSuccessfulStepPacketSha256']=$taskOldStepSha
    foreach($taskChangeProperty in @('sourceChanges','sharedDependencySourceChanges','sharedLockChanges','productChanges')){
        if(@($taskParent.$taskChangeProperty).Count-ne0){throw ('Parent has unresolved input/product changes: '+$taskChangeProperty)}
    }
    $taskInheritedSource=@(Assert-CConEqualLedger 'source')
    $taskInheritedShared=@(Assert-CConEqualLedger 'shared-dependency')
    $taskInheritedLocks=@(Assert-CConEqualLedger 'locks')
    $taskInheritedProducts=@(Assert-CConEqualLedger 'products')
    $taskSourceBefore=@(Get-CDevInventory $taskSourceDirectories $taskSourceFiles)
    $taskSharedBefore=@(Get-CDevInventory $taskSharedDirectories)
    $taskLocksBefore=@(Get-CDevLocks)
    $taskExpectedSource=[Collections.Generic.List[object]]::new()
    foreach($taskSource in $taskInheritedSource){
        if($taskExpectedFrontend.Contains($taskSource.path)){
            $taskFull=Join-Path $taskRoot $taskSource.path
            $taskNewSha=Get-CDevHash $taskFull
            if($taskNewSha-cne$taskExpectedFrontend[$taskSource.path]){throw ('Unexpected timeout-patch bytes: '+$taskSource.path)}
            $taskSourceVersions.Add([ordered]@{path=$taskSource.path;inheritedSha256=$taskSource.sha256;continuationSha256=$taskNewSha;kind='reviewed-controller-bounded-timeout-and-input-hint-patch'})
            $taskExpectedSource.Add([ordered]@{path=$taskSource.path;exists=$true;bytes=(Get-Item -LiteralPath $taskFull).Length;sha256=$taskNewSha})
        }else{$taskExpectedSource.Add($taskSource)}
    }
    if($taskSourceVersions.Count-ne4){throw 'Parent ledger does not contain all four reviewed frontend inputs.'}
    $taskHelperPath='eng/verify-physics-controller-console.ps1'
    $taskHelperFull=Join-Path $taskRoot $taskHelperPath
    $taskExpectedSource.Add([ordered]@{path=$taskHelperPath;exists=$true;bytes=(Get-Item -LiteralPath $taskHelperFull).Length;sha256=Get-CDevHash $taskHelperFull})
    if(@(Compare-CDevInventory $taskExpectedSource.ToArray() $taskSourceBefore).Count-ne0){throw 'Unapproved source changes outside four pinned frontend files and the continuation helper.'}
    if(@(Compare-CDevInventory $taskInheritedShared $taskSharedBefore).Count-ne0-or@(Compare-CDevInventory $taskInheritedLocks $taskLocksBefore).Count-ne0){throw 'Inherited shared source or lock inputs are no longer frozen.'}
    if(@(Compare-CDevInventory $taskInheritedProducts @(Get-CConParentProducts)).Count-ne0){throw 'Inherited immutable products, generated SDK inputs or private graphs changed.'}
    foreach($taskCommand in $taskParent.commands){
        if((Get-CDevHash (Join-Path $taskInput $taskCommand.log))-cne$taskCommand.logSha256){throw ('Parent command log changed: '+$taskCommand.name)}
        $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskInput $taskCommand.log)).Replace('\','/');sha256=$taskCommand.logSha256})
        if($null-ne$taskCommand.executableSha256){
            if((Get-CDevHash $taskCommand.executable)-cne$taskCommand.executableSha256){throw ('Parent toolchain or immutable executable changed: '+$taskCommand.name)}
            $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskCommand.executable).Replace('\','/');sha256=$taskCommand.executableSha256})
        }else{
            if($taskCommand.name-cne'shaders'-or$taskCommand.executable-cne'pwsh'){throw 'Unexpected inherited executable without an original file hash.'}
            $taskResolvedTool=(Get-Command 'pwsh' -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
            $taskObservedToolSha=Get-CDevHash $taskResolvedTool
            $taskInheritedPathTools.Add([ordered]@{name=$taskCommand.name;originalExecutable='pwsh';originalExecutableSha256=$null;currentlyResolvedExecutable=$taskResolvedTool;currentlyObservedSha256=$taskObservedToolSha;scope='Current observation only; original PATH resolution/hash was not recorded. Inherited shader bytes and original shader command log remain pinned.'})
            $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskResolvedTool).Replace('\','/');sha256=$taskObservedToolSha})
        }
    }
    foreach($taskRow in $taskParent.reports){
        if($taskRow.name.StartsWith('Console-',[StringComparison]::Ordinal)){throw 'A previous Console report cannot be counted as inherited acceptance.'}
        $taskPath=Join-Path $taskInput $taskRow.report
        if((Get-CDevHash $taskPath)-cne$taskRow.reportSha256){throw ('Parent raw report changed: '+$taskRow.name)}
        $taskCommand=@($taskParent.commands|Where-Object name -ceq $taskRow.name)
        if($taskCommand.Count-ne1-or$taskCommand[0].exitCode-ne0){throw 'Parent raw report has no matching successful process.'}
        $taskRaw=Read-CDevReport $taskRow.name (Split-Path $taskPath -Parent) $taskRow.runtime $taskCommand[0]
        $taskAccepted=$taskReports[$taskReports.Count-1]
        if($taskAccepted.checks-ne$taskRow.checks-or$taskAccepted.processId-ne$taskRow.processId){throw ('Inherited raw checks/PID differ: '+$taskRow.name)}
        $taskAccepted['phase']='inherited-cpu-lab'
        $taskParentRefs.Add([ordered]@{path=$taskAccepted.report;sha256=$taskAccepted.reportSha256})
        if($taskRow.name.EndsWith('-gpu',[StringComparison]::Ordinal)){
            if($taskRaw.gpuStatus-cne'passed'-or-not$taskRaw.window.wasVisible-or@($taskRaw.window.captureObservations).Count-lt1){throw 'Inherited Lab GPU observations missing.'}
            Assert-CDevResources $taskRaw.window.resources $taskRow.name
            $taskResourceOwners.Add([ordered]@{phase='inherited-cpu-lab';name=$taskRow.name;kind='Lab';processId=$taskRow.processId;resources=$taskRaw.window.resources})
            foreach($taskCapture in $taskRaw.window.captureObservations){Assert-CDevResources $taskCapture.resources $taskRow.name;$taskCaptures.Add([ordered]@{phase='inherited-cpu-lab';name=$taskRow.name;observation=$taskCapture})}
        }
    }
    foreach($taskResume in $taskParent.resumes){
        if($taskResume.ticks-ne128-or$taskResume.mainPid-eq$taskResume.resumePid-or@($taskReports|Where-Object processId -eq $taskResume.mainPid).Count-ne1-or@($taskReports|Where-Object processId -eq $taskResume.resumePid).Count-ne1){throw 'Inherited separate-process128Tick receipt differs.'}
    }
    foreach($taskComparison in $taskParent.byteComparisons){
        if(-not$taskComparison.passed){throw 'Failed inherited byte comparison.'}
        $taskA=Join-Path $taskInput $taskComparison.expected
        $taskB=Join-Path $taskInput $taskComparison.actual
        if((Get-CDevHash $taskA)-cne$taskComparison.expectedSha256-or(Get-CDevHash $taskB)-cne$taskComparison.actualSha256-or(Get-Item -LiteralPath $taskA).Length-ne$taskComparison.bytes-or(Get-Item -LiteralPath $taskB).Length-ne$taskComparison.bytes){throw ('Inherited comparison files changed: '+$taskComparison.name)}
        Compare-CDevBytes $taskComparison.name $taskA $taskB
        $taskComparisons[$taskComparisons.Count-1]['phase']='inherited-cpu-lab'
        $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskA).Replace('\','/');sha256=$taskComparison.expectedSha256})
        $taskParentRefs.Add([ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$taskB).Replace('\','/');sha256=$taskComparison.actualSha256})
    }
    [long]$taskInheritedCheckTotal=0
    [long]$taskInheritedByteTotal=0
    foreach($taskRow in $taskReports){$taskInheritedCheckTotal+=[long]$taskRow.checks}
    foreach($taskRow in $taskComparisons){$taskInheritedByteTotal+=[long]$taskRow.bytes}
    if($taskInheritedCheckTotal-ne10144-or$taskInheritedByteTotal-ne446002520-or$taskResourceOwners.Count-ne2-or$taskCaptures.Count-ne10){throw 'Inherited phase reconciliation failed.'}
    Confirm-CDevSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-controller-development') 8 'ControllerSdk'
    Confirm-CDevSdk $taskLegacy (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'LegacySdk7'
    $taskParentVerified=$true
    Write-CDevJson (Join-Path $taskOutput 'source-before.json') $taskSourceBefore
    Write-CDevJson (Join-Path $taskOutput 'shared-dependency-before.json') $taskSharedBefore
    Write-CDevJson (Join-Path $taskOutput 'locks-before.json') $taskLocksBefore
    Write-CDevJson (Join-Path $taskOutput 'declared-project-dependencies.json') $taskDependencies
    Write-CDevJson (Join-Path $taskOutput 'parent-evidence.json') ([ordered]@{reportSha256=$taskExpectedParentSha;originalStatus='failed';acceptedPhase='CPU/Lab only';failedConsoleExcluded=$taskFailedCommands[0];references=$taskParentRefs.ToArray();sourceVersions=$taskSourceVersions.ToArray();newHelperSha256=Get-CDevHash $taskHelperFull})
    $taskCli=Build-CDev 'cli' (Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj') 'CoreCLR'
    $taskConsole=Build-CDev 'console' (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') 'CoreCLR'
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){foreach($taskProfile in @('Sample','Sdk')){
        $taskName=$taskProfile+'-'+$taskRuntime
        $taskProgramFile=$(if($taskProfile-ceq'Sample'){'Samples.PhysicsMutableController'}else{'ControllerSdk'})+$(if($taskRuntime-ceq'NativeAOT'){'.exe'}else{'.dll'})
        $taskPrograms[$taskName]=Join-Path $taskInput ('products-'+$taskName+'/'+$taskProgramFile)
    }}
    $taskProductsBefore=@(Get-CConProducts)
    Write-CDevJson (Join-Path $taskOutput 'products-before.json') $taskProductsBefore
    foreach($taskProfile in @('Sample','Sdk')){foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskLabel=$taskProfile+'-'+$taskRuntime
        $taskRun=Join-Path $taskOutput ('Console-'+$taskLabel)
        $taskArguments=@('--physics-development','--profile','controller','--root',$taskRoot,'--project',$taskProjects[$taskProfile],'--program',$taskPrograms[$taskLabel],'--runtime',$taskRuntime,'--verify','--output',$taskRun,'--shaders',(Join-Path $taskShaders 'a'))
        $taskWindowBefore=@(Get-CDevInventory ($taskSourceDirectories+$taskSharedDirectories) $taskSourceFiles)
        Write-CDevJson (Join-Path $taskOutput ('Console-'+$taskLabel+'-source-before.json')) $taskWindowBefore
        $taskCommand=Run-CDev ('Console-'+$taskLabel) $taskConsole $taskArguments
        $null=Read-CDevReport ('Console-'+$taskLabel) $taskRun $taskRuntime $taskCommand
        $taskReports[$taskReports.Count-1]['phase']='console-continuation'
        $taskWindowAfter=@(Get-CDevInventory ($taskSourceDirectories+$taskSharedDirectories) $taskSourceFiles)
        Write-CDevJson (Join-Path $taskOutput ('Console-'+$taskLabel+'-source-after.json')) $taskWindowAfter
        $taskWindowChanges=@(Compare-CDevInventory $taskWindowBefore $taskWindowAfter)
        $taskConsoleWindows.Add([ordered]@{name=$taskLabel;sources=$taskWindowBefore.Count;changes=$taskWindowChanges;passed=($taskWindowChanges.Count-eq0)})
        if($taskWindowChanges.Count-ne0){throw ('Console inputs changed: '+$taskLabel)}
        $taskRunners=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'runner-*')
        if($taskRunners.Count-lt1){throw 'Console did not launch real Runner processes.'}
        foreach($taskRunner in $taskRunners){
            $taskExitPath=Join-Path $taskRunner.FullName 'exit.json'
            $taskExit=Get-Content -LiteralPath $taskExitPath -Raw|ConvertFrom-Json -Depth 100
            if($taskExit.status-cne'passed'-or$taskExit.runtime-cne$taskRuntime-or$null-ne$taskExit.failure-or$taskExit.processId-lt1){throw ('Runner exit failed: '+$taskRunner.Name)}
            Assert-CDevResources $taskExit.resources $taskRunner.Name
            $taskOwner=[ordered]@{phase='console-continuation';name=$taskLabel+'/'+$taskRunner.Name;kind='ConsoleRunner';processId=$taskExit.processId;resources=$taskExit.resources;exitSha256=Get-CDevHash $taskExitPath}
            if($taskRuntime-ceq'CoreCLR'){
                $taskUnloadPath=Join-Path $taskRunner.FullName 'module-unload.json'
                $taskUnload=Get-Content -LiteralPath $taskUnloadPath -Raw|ConvertFrom-Json
                if(-not$taskUnload.unloaded-or@($taskUnload.registrationsAfter).Count-ne0){throw 'Collectible Controller module remains registered.'}
                $taskOwner['moduleUnloadSha256']=Get-CDevHash $taskUnloadPath
                $taskOwner['unloaded']=$true
            }
            $taskResourceOwners.Add($taskOwner)
            if(@($taskExit.captures).Count-lt1){throw 'Runner has no capture teardown observations.'}
            foreach($taskCapture in $taskExit.captures){Assert-CDevResources $taskCapture.resources $taskRunner.Name;$taskCaptures.Add([ordered]@{phase='console-continuation';name=$taskLabel+'/'+$taskRunner.Name;observation=$taskCapture})}
        }
        if($taskLabel-cne'Sample-CoreCLR'){
            Compare-CDevBytes ('Console-'+$taskLabel+'-final') (Join-Path $taskOutput 'Console-Sample-CoreCLR/final.devhost') (Join-Path $taskRun 'final.devhost')
            $taskComparisons[$taskComparisons.Count-1]['phase']='console-continuation'
            Compare-CDevBytes ('Console-'+$taskLabel+'-image') (Join-Path $taskOutput 'Console-Sample-CoreCLR/console-game.png') (Join-Path $taskRun 'console-game.png')
            $taskComparisons[$taskComparisons.Count-1]['phase']='console-continuation'
        }
    }}
    Confirm-CDevSdk $taskSdk (Join-Path $taskRoot 'assets/templates/physics-mutable-controller-development') 8 'ControllerSdk'
    Confirm-CDevSdk $taskLegacy (Join-Path $taskRoot 'assets/templates/physics-mutable-development') 7 'LegacySdk7'
}catch{$taskFailure=$_.Exception.ToString()}
$taskSourceAfter=@(Get-CDevInventory $taskSourceDirectories $taskSourceFiles)
$taskSharedAfter=@(Get-CDevInventory $taskSharedDirectories)
$taskLocksAfter=@(Get-CDevLocks)
$taskProductsAfter=@(Get-CConProducts)
$taskSourceChanges=@()
$taskSharedChanges=@()
$taskLockChanges=@()
$taskProductChanges=@()
if($taskSourceBefore.Count-gt0){$taskSourceChanges=@(Compare-CDevInventory $taskSourceBefore $taskSourceAfter)}
if($taskSharedBefore.Count-gt0){$taskSharedChanges=@(Compare-CDevInventory $taskSharedBefore $taskSharedAfter)}
if($taskLocksBefore.Count-gt0){$taskLockChanges=@(Compare-CDevInventory $taskLocksBefore $taskLocksAfter)}
if($taskProductsBefore.Count-gt0){$taskProductChanges=@(Compare-CDevInventory $taskProductsBefore $taskProductsAfter)}
Write-CDevJson (Join-Path $taskOutput 'source-after.json') $taskSourceAfter
Write-CDevJson (Join-Path $taskOutput 'shared-dependency-after.json') $taskSharedAfter
Write-CDevJson (Join-Path $taskOutput 'locks-after.json') $taskLocksAfter
Write-CDevJson (Join-Path $taskOutput 'products-after.json') $taskProductsAfter
try{Assert-CConParentReferences}catch{if(-not$taskFailure){$taskFailure=$_.Exception.ToString()}}
if(($taskSourceChanges.Count-ne0-or$taskSharedChanges.Count-ne0-or$taskLockChanges.Count-ne0)-and-not$taskFailure){$taskFailure='Continuation source, shared dependencies or lock bytes changed.'}
if($taskProductChanges.Count-ne0-and-not$taskFailure){$taskFailure='Inherited or rebuilt immutable products or private dependency graphs changed.'}
[long]$taskChecks=0
[long]$taskComparedBytes=0
[long]$taskConsoleChecks=0
[long]$taskConsoleComparedBytes=0
foreach($taskRow in $taskReports){$taskChecks+=[long]$taskRow.checks;if($taskRow.phase-ceq'console-continuation'){$taskConsoleChecks+=[long]$taskRow.checks}}
foreach($taskRow in $taskComparisons){if($taskRow.passed){$taskComparedBytes+=[long]$taskRow.bytes;if($taskRow.phase-ceq'console-continuation'){$taskConsoleComparedBytes+=[long]$taskRow.bytes}}}
$taskConsoleReportCount=@($taskReports|Where-Object phase -ceq 'console-continuation').Count
if(-not$taskFailure-and(-not$taskParentVerified-or$taskConsoleReportCount-ne4)){$taskFailure='Both inherited CPU/Lab and all four new Console cases must pass.'}
Write-CDevJson (Join-Path $taskOutput 'report.json') ([ordered]@{
 schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$true;checks=$taskChecks
 parentInputDirectory=$taskInput;sdkDirectory=$taskSdk;gamePrograms=$taskPrograms;shadersDirectory=(Join-Path $taskShaders 'a');snapshotRoot=$taskRoot
 parentReport=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskInput 'report.json')).Replace('\','/');parentReportSha256=$taskExpectedParentSha;parentOriginalStatus='failed';previousConsoleFailure=$taskPreviousFailure
 phases=@([ordered]@{name='inherited-cpu-lab';status=$(if($taskParentVerified){'verified'}else{'unverified'});checks=$(if($taskParentVerified){10144}else{$null});reports=18;resumes=10;comparisonCount=79;comparedBytes=446002520;execution='Previously executed immutable products; original first Console failure excluded; no CPU/Lab rerun'},[ordered]@{name='console-continuation';status=$(if(-not$taskFailure-and$taskConsoleReportCount-eq4){'passed'}else{'incomplete'});checks=$taskConsoleChecks;reports=$taskConsoleReportCount;comparisonCount=@($taskComparisons|Where-Object phase -ceq 'console-continuation').Count;comparedBytes=$taskConsoleComparedBytes;execution='Private rebuilt CoreCLR CLI/Console and inherited four immutable Game products; GPU/Console strictly serial'})
 sourceVersions=$taskSourceVersions.ToArray();sourceCount=$taskSourceBefore.Count;sourceChanges=$taskSourceChanges
 sharedDependencySourceCount=$taskSharedBefore.Count;sharedDependencySourceChanges=$taskSharedChanges;sharedLockCount=$taskLocksBefore.Count;sharedLockChanges=$taskLockChanges
 productCount=$taskProductsBefore.Count;productChanges=$taskProductChanges;commands=$taskCommands.ToArray();reports=$taskReports.ToArray()
 sdkChecks=$taskSdkChecks.ToArray();resumes=$(if($taskParentVerified){@($taskParent.resumes)}else{@()});consoleSourceWindows=$taskConsoleWindows.ToArray()
 comparisonCount=$taskComparisons.Count;comparedBytes=$taskComparedBytes;byteComparisons=$taskComparisons.ToArray()
 resourceOwners=$taskResourceOwners.ToArray();captures=$taskCaptures.ToArray();parentEvidence=$taskParentRefs.ToArray();inheritedPathTools=$taskInheritedPathTools.ToArray()
 publicCliInputs=[ordered]@{cliProgram=Join-Path $taskOutput 'products-cli/Engine.Cli.dll';sdkDirectory=$taskSdk;gamePrograms=$taskPrograms;shadersDirectory=Join-Path $taskShaders 'a';save=Join-Path $taskInput 'Sample-CoreCLR/pending.devhost'}
 gpuScope='Inherited Lab and new Console GPU readback/asset exchange/normal teardown. Capture generations are owner constituents, never added again to owner resource totals.'
 scope='Two source phases on Windows x64: inherited MUTCTL15 CPU/Lab with ten separatePID128Tick resumes, then four real Controller Console/Reload cases under four exact reviewed timeout frontend changes and the new continuation helper. Original failed integration/Console retained. SDK7 is manifest/source compatibility only. No same-source full-matrix rerun, direct GPU Present, dynamic push, rotating platform, performance/otherTarget/full old regression/G5/clone/CI/formal checkpoint certification.'
})
if($taskFailure){Write-Error $taskFailure;exit 1}
Write-Host ('Controller Console continuation passed: '+$taskOutput)

