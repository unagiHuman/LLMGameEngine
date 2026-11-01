#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceRoot,
    [Parameter(Mandatory)][string]$BaselineRunDirectory,
    [Parameter(Mandatory)][string]$ProjectOpenReport,
    [Parameter(Mandatory)][string]$FixedSave,
    [Parameter(Mandatory)][string]$DraftSourceRoot,
    [Parameter(Mandatory)][string]$OperationsProject,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$taskSource=[IO.Path]::GetFullPath($SourceRoot)
$taskBaseline=[IO.Path]::GetFullPath($BaselineRunDirectory,$taskSource)
$taskOpenPath=[IO.Path]::GetFullPath($ProjectOpenReport,$taskSource)
$taskSave=[IO.Path]::GetFullPath($FixedSave,$taskSource)
$taskDraft=[IO.Path]::GetFullPath($DraftSourceRoot,$taskSource)
$taskOperations=[IO.Path]::GetFullPath($OperationsProject,$taskSource)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskSource)
$taskAllowedOutput=Join-Path $taskSource 'artifacts'
if(-not$taskOutput.StartsWith($taskAllowedOutput+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use an absolute fresh output below SourceRoot/artifacts.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$taskDotnet=Join-Path $taskSource '.tools/dotnet/dotnet.exe'
$taskProps=Join-Path $taskSource 'Directory.Build.props'
$taskTargets=Join-Path $taskSource 'Directory.Build.targets'
$taskNugetConfig=Join-Path $taskSource 'NuGet.Config'
$taskGlobalJson=Join-Path $taskSource 'global.json'
$taskMatrixSourceDirectories=@('src/Engine.Core','src/Engine.Contracts','src/Engine.Simulation','src/Engine.Physics','src/Engine.Physics.Session','src/Engine.Development','src/Engine.Reload.CoreClr','src/Engine.DebugConsole','src/Engine.Gameplay.SdkGenerator','src/Engine.Cli','src/Samples.PhysicsMutableController','src/Engine.Physics.Lab','assets/templates/physics-mutable-controller-development','assets/templates/physics-mutable-development')
$taskMatrixSharedDirectories=@('src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Gameplay','assets/shaders')
$taskMatrixExplicitFiles=@('Directory.Build.props','global.json','NuGet.Config','eng/engine.ps1','eng/physics-console.ps1','eng/launch-physics-console.ps1','eng/physics-lab.ps1','eng/verify-physics-controller-development.ps1','eng/build-p6-shaders.ps1','eng/shader-toolchain.json','spec/physics-mutable-controller-development-v1.md')
$taskDeclaredDirectories=@();$taskInheritedProductRows=@();$taskVerificationExplicitPaths=@()
$taskProductionPaths=@('src/Engine.Physics/CapsuleControllerTopology.cs','src/Engine.Physics/CapsuleControllerWorld.cs')
$taskTestPath='tests/Engine.Physics.ControllerLoad.Probe/ControllerOwnershipChecks.cs'
$taskProbeProject=Join-Path $taskSource 'tests/Engine.Physics.ControllerLoad.Probe/Engine.Physics.ControllerLoad.Probe.csproj'
$taskSampleProject=Join-Path $taskSource 'src/Samples.PhysicsMutableController/Samples.PhysicsMutableController.csproj'
$taskSdk=Join-Path $taskBaseline 'ControllerSdk'
$taskSdkProject=Join-Path $taskSdk 'ControllerSdk.csproj'
$taskFrontend=Join-Path $taskBaseline 'products-console/Engine.DebugConsole.dll'
$taskShaders=Join-Path $taskBaseline 'shaders/a'
$taskFixedHash='50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskReports=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new()
$taskMutations=[Collections.Generic.List[object]]::new();$taskBuilds=[Collections.Generic.List[object]]::new()
$taskResumes=[Collections.Generic.List[object]]::new();$taskResourceOwners=[Collections.Generic.List[object]]::new()
$taskFailure=$null;$taskStage='preflight';$taskBaselineRows=@();$taskBeforeRows=@();$taskAfterRows=@();$taskExpectedRows=@()
$taskVerificationRows=@();$taskInheritedRows=@();$taskBeforeProducts=@();$taskAfterProducts=@()
$taskBeforeTimes=@{};$taskAfterTimes=@{};$taskTimings=@()
$taskBeforePrograms=@{};$taskAfterPrograms=@{}
function Hash-Proof([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Json-Proof([string]$Path,$Value){[IO.File]::WriteAllText($Path,(ConvertTo-Json -InputObject $Value -Depth 100)+"`n",$taskUtf8)}
function Check-Proof([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw $Name}}
function Rows-Proof($Declared,[string]$Root){
    foreach($row in $Declared){$path=$(if([IO.Path]::IsPathFullyQualified([string]$row.path)){[IO.Path]::GetFullPath([string]$row.path)}else{[IO.Path]::GetFullPath([string]$row.path,$Root)});$exists=Test-Path -LiteralPath $path -PathType Leaf
        [ordered]@{path=[string]$row.path;exists=$exists;bytes=$(if($exists){(Get-Item -LiteralPath $path).Length}else{$null});sha256=$(if($exists){Hash-Proof $path}else{$null})}
    }
}
function Same-Proof($A,$B){
    $left=@($A|ForEach-Object{$_.path+':'+$_.exists+':'+$_.bytes+':'+$_.sha256}|Sort-Object -CaseSensitive)
    $right=@($B|ForEach-Object{$_.path+':'+$_.exists+':'+$_.bytes+':'+$_.sha256}|Sort-Object -CaseSensitive)
    if($left.Count-ne$right.Count){return $false};if($left.Count-eq0){return $true}
    return @(Compare-Object $left $right -CaseSensitive).Count-eq0
}
function Enumerate-Source-Proof{
    # Same declared matrix directories/extension filter/explicit files and lock discovery.
    # Enumerate current paths on every guard so additions are visible, unlike Rows-Proof.
    $paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($path in $taskMatrixExplicitFiles){$null=$paths.Add($path)}
    foreach($directory in $taskDeclaredDirectories){
        $full=[IO.Path]::GetFullPath($directory,$taskSource)
        if(-not$full.StartsWith($taskSource+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Declared inventory directory escapes source root.'}
        foreach($file in Get-ChildItem -LiteralPath $full -Recurse -File){
            if($file.FullName-notmatch'[\\/](bin|obj)[\\/]'-and($file.Extension-in@('.cs','.csproj','.template','.slang')-or$file.Name-ceq'sdk-template.json'-or$file.Name-like'packages*.lock.json')){
                $null=$paths.Add([IO.Path]::GetRelativePath($taskSource,$file.FullName).Replace('\','/'))
            }
        }
    }
    Rows-Proof @($paths|Sort-Object -CaseSensitive|ForEach-Object{[ordered]@{path=$_}}) $taskSource
}
function Enumerate-InheritedProducts-Proof{
    foreach($directory in @('products-console','products-Sample-CoreCLR','products-Sample-NativeAOT','products-Sdk-CoreCLR','products-Sdk-NativeAOT','shaders/a','ControllerSdk')){
        # Exactly Get-CDevProducts scope: generated SDK root files only, immutable product
        # and shader roots recursively. SDK .engine/bin/obj build outputs are outside this ledger.
        $files=$(if($directory-ceq'ControllerSdk'){Get-ChildItem -LiteralPath (Join-Path $taskBaseline $directory) -File}else{Get-ChildItem -LiteralPath (Join-Path $taskBaseline $directory) -File -Recurse})
        foreach($file in $files|Sort-Object FullName){
            [ordered]@{path=[IO.Path]::GetRelativePath($taskBaseline,$file.FullName).Replace('\','/');exists=$true;bytes=$file.Length;sha256=Hash-Proof $file.FullName}
        }
    }
}
function Enumerate-Verification-Proof{
    $paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($path in $taskVerificationExplicitPaths){$null=$paths.Add([IO.Path]::GetFullPath($path))}
    foreach($directory in @((Split-Path $taskProbeProject -Parent),(Split-Path $taskOperations -Parent))){
        foreach($file in Get-ChildItem -LiteralPath $directory -File -Recurse){
            if($file.FullName-notmatch'[\\/](bin|obj|\.engine)[\\/]'-and($file.Extension-in@('.cs','.csproj','.props','.targets','.md','.json','.template','.slang'))){$null=$paths.Add($file.FullName)}
        }
    }
    Rows-Proof @($paths|Sort-Object -CaseSensitive|ForEach-Object{[ordered]@{path=$_}}) ''
}
function Equal-Proof([string]$Name,[string]$First,[string]$Second){
    $a=[IO.File]::ReadAllBytes($First);$b=[IO.File]::ReadAllBytes($Second);$same=[Linq.Enumerable]::SequenceEqual[byte]($a,$b)
    $taskComparisons.Add([ordered]@{name=$Name;passed=$same;bytes=$a.Length;first=$First;second=$Second;firstSha256=Hash-Proof $First;secondSha256=Hash-Proof $Second})
    Check-Proof $Name $same
}
function Invoke-Proof([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $info=[Diagnostics.ProcessStartInfo]::new($Executable);$info.WorkingDirectory=$taskSource;$info.UseShellExecute=$false;$info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true;foreach($argument in $Arguments){$info.ArgumentList.Add($argument)}
    $process=[Diagnostics.Process]::new();$process.StartInfo=$info;$watch=[Diagnostics.Stopwatch]::StartNew();$taskProcessId=$null;$code=$null;$failure=$null;$contents=''
    try{if(-not$process.Start()){throw 'Process start failed'};$taskProcessId=$process.Id;$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync();$process.WaitForExit();$code=$process.ExitCode;$contents=$stdout.GetAwaiter().GetResult()+$stderr.GetAwaiter().GetResult()}
    catch{$failure=$_.Exception.ToString();$contents+="`n"+$failure}finally{$watch.Stop();$process.Dispose()}
    $log=Join-Path $taskOutput ($Name+'.log');[IO.File]::WriteAllText($log,$contents,$taskUtf8)
    $entry=[ordered]@{name=$Name;processId=$taskProcessId;program=$Executable;programSha256=$(if(Test-Path -LiteralPath $Executable){Hash-Proof $Executable}else{$null});arguments=$Arguments;exitCode=$code;failure=$failure;elapsedMilliseconds=$watch.Elapsed.TotalMilliseconds;log=$log;logSha256=Hash-Proof $log}
    $taskCommands.Add($entry);if($code-ne0-or$failure){throw ($Name+' failed; '+$log)};return $entry
}
function Run-Proof([string]$Name,[string]$Program,[string[]]$Arguments){
    if($Program.EndsWith('.dll',[StringComparison]::OrdinalIgnoreCase)){Invoke-Proof $Name $taskDotnet (@($Program)+$Arguments)}else{Invoke-Proof $Name $Program $Arguments}
}
function Build-Proof([string]$Phase,[string]$Name,[string]$Project,[string]$Runtime){
    $label=$Phase+'-'+$Name+'-'+$Runtime;$native=$Runtime-ceq'NativeAOT';$aot=$native.ToString().ToLowerInvariant()
    $artifacts=Join-Path $taskOutput ('obj-'+$label);$products=Join-Path $taskOutput ('products-'+$label)
    $private=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $artifacts 'unused-private.lock.json')),
        '-p:EnableGameDevelopment=true','-p:NuGetAudit=false',('-p:PublishAot='+$aot),('-p:EngineSourceRoot='+$taskSource),
        ('-p:DirectoryBuildPropsPath='+$taskProps),('-p:DirectoryBuildTargetsPath='+$taskTargets),('-p:RestoreConfigFile='+$taskNugetConfig))
    $common=@($Project,'-r','win-x64','--artifacts-path',$artifacts)+$private
    $null=Invoke-Proof ('restore-'+$label) $taskDotnet (@('restore')+$common+@('--source',(Join-Path $taskSource '.cache/nuget/packages')))
    $null=Invoke-Proof ('build-'+$label) $taskDotnet (@($(if($native){'publish'}else{'build'}))+$common+@('-c','Release','--no-restore','-o',$products))
    $program=Join-Path $products ([IO.Path]::GetFileNameWithoutExtension($Project)+$(if($native){'.exe'}else{'.dll'}))
    Check-Proof ($label+'-product-exists') (Test-Path -LiteralPath $program -PathType Leaf)
    $taskBuilds.Add([ordered]@{phase=$Phase;name=$Name;runtime=$Runtime;project=$Project;artifacts=$artifacts;products=$products;program=$program})
    return $program
}
function Products-Proof([string]$Phase){
    foreach($build in @($taskBuilds|Where-Object phase -ceq $Phase)){
        foreach($file in Get-ChildItem -LiteralPath $build.products -File -Recurse|Sort-Object FullName){[ordered]@{path=$file.FullName;exists=$true;bytes=$file.Length;sha256=Hash-Proof $file.FullName}}
        foreach($file in Get-ChildItem -LiteralPath $build.artifacts -File -Recurse|Where-Object{$_.Name-ceq'project.assets.json'-or$_.Name.EndsWith('.nuget.dgspec.json',[StringComparison]::Ordinal)}|Sort-Object FullName){[ordered]@{path=$file.FullName;exists=$true;bytes=$file.Length;sha256=Hash-Proof $file.FullName}}
    }
}
function Report-Proof([string]$Name,[string]$Directory,[string]$Runtime,$Command){
    $path=Join-Path $Directory 'report.json';$report=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json -Depth 100
    $taskProcessId=$(if($report.processId){[int]$report.processId}else{[int]$report.pid})
    $count=$(if($report.checks-is[array]){@($report.checks).Count}elseif($null-ne$report.checks){[int]$report.checks}else{0})
    Check-Proof ($Name+'-raw-success-identity') ($report.status-ceq'passed'-and$null-eq$report.failure-and$report.runtime-ceq$Runtime-and$taskProcessId-eq$Command.processId)
    if($report.checks-is[array]){Check-Proof ($Name+'-all-raw-checks-passed') ($count-gt0-and@($report.checks|Where-Object{$_.passed-isnot[bool]-or-not$_.passed}).Count-eq0)}
    if($null-ne$report.results){
        if($report.results-is[array]){Check-Proof ($Name+'-complete-result-array') (@($report.results).Count-eq$count-and@($report.results|Where-Object{$_.passed-isnot[bool]-or-not$_.passed}).Count-eq0)}
        else{$results=@($report.results.PSObject.Properties);Check-Proof ($Name+'-complete-result-object') ($results.Count-eq$count-and@($results|Where-Object{$_.Value-isnot[bool]-or-not$_.Value}).Count-eq0)}
    }
    $taskReports.Add([ordered]@{name=$Name;runtime=$Runtime;processId=$taskProcessId;checks=$count;report=$path;reportSha256=Hash-Proof $path})
    return $report
}
function Resources-Proof($Resources,[string]$Name){
    Check-Proof ($Name+'-native-recovered') ($null-ne$Resources-and$Resources.created-gt0-and$Resources.created-eq$Resources.destroyed-and$Resources.live-eq0-and$Resources.allocationBytes-eq0-and-not$Resources.poisoned)
}
function Console-Proof([string]$Phase,[string]$taskProfile,[string]$Runtime,[string]$Program,[string]$Project,[int]$Iterations){
    $name=$Phase+'-console-'+$taskProfile+'-'+$Runtime;$directory=Join-Path $taskOutput $name
    # The exact immutable Console frontend and shaders are used in both phases.
    $command=Run-Proof $name $taskFrontend @('--physics-development','--root',$taskSource,'--project',$Project,'--profile','controller','--runtime',$Runtime,
        '--output',$directory,'--program',$Program,'--shaders',$taskShaders,'--measure-controller-load',$taskSave,'--measure-controller-load-iterations',$Iterations.ToString())
    $null=Report-Proof $name $directory $Runtime $command
    $timings=Get-Content -LiteralPath (Join-Path $directory 'load-timings.json') -Raw|ConvertFrom-Json -Depth 100
    Check-Proof ($name+'-timing-input-count') ($timings.runtime-ceq$Runtime-and$timings.consoleProcessId-eq$command.processId-and$timings.inputBytes-eq109820-and$timings.inputSha256-ceq$taskFixedHash-and@($timings.samples).Count-eq$Iterations)
    $imageHash=Hash-Proof (Join-Path $directory 'restore.rgba')
    foreach($sample in $timings.samples){Check-Proof ($name+'-raw-timing-'+$sample.iteration) ($sample.milliseconds-gt0-and$sample.saveSha256-ceq$taskFixedHash-and$sample.imageSha256-ceq$imageHash)}
    Equal-Proof ($name+'-fixed-full-save') $taskSave (Join-Path $directory 'loaded.devhost')
    $exitPath=Join-Path $directory 'runner-0001/exit.json';$exit=Get-Content -LiteralPath $exitPath -Raw|ConvertFrom-Json -Depth 100
    Check-Proof ($name+'-runner-exit') ($exit.status-ceq'passed'-and$null-eq$exit.failure-and$exit.runtime-ceq$Runtime-and$exit.processId-eq$timings.runnerProcessId-and$exit.processId-gt0)
    Resources-Proof $exit.resources $name
    $taskResourceOwners.Add([ordered]@{name=$name;runtime=$Runtime;processId=$exit.processId;resources=$exit.resources;exitReport=$exitPath;exitReportSha256=Hash-Proof $exitPath})
    if($Runtime-ceq'CoreCLR'){$unloadPath=Join-Path $directory 'runner-0001/module-unload.json';$unload=Get-Content -LiteralPath $unloadPath -Raw|ConvertFrom-Json -Depth 100;Check-Proof ($name+'-coreclr-alc-recovered') ($unload.unloaded-and@($unload.registrationsAfter).Count-eq0-and@($unload.retainedOwners).Count-eq0)}
    return $timings
}
function Probe-Proof([string]$Phase,[string]$Runtime,[string]$Program,[int]$Iterations){
    $name=$Phase+'-probe-'+$Runtime;$directory=Join-Path $taskOutput $name
    $command=Run-Proof $name $Program @('--save',$taskSave,'--output',$directory,'--iterations',$Iterations.ToString(),'--verify')
    $report=Report-Proof $name $directory $Runtime $command
    Check-Proof ($name+'-fixed-input') ($report.inputBytes-eq109820-and$report.inputSha256-ceq$taskFixedHash)
    Check-Proof ($name+'-focused-test-count') (@($report.checks).Count-eq$(if($Iterations-eq1){142}else{146}))
    foreach($operation in @('strict-game-load','strict-host-load')){Check-Proof ($name+'-'+$operation+'-samples') (@($report.measurements|Where-Object operation -ceq $operation).Count-eq$Iterations)}
}
function Operations-Proof([string]$Phase,[string]$Runtime,[string]$Program){
    $name=$Phase+'-operations-'+$Runtime;$directory=Join-Path $taskOutput $name
    $command=Run-Proof $name $Program @('--save',$taskSave,'--output',$directory,'--case','both')
    $report=Report-Proof $name $directory $Runtime $command
    Check-Proof ($name+'-cases-samples') ($report.inputBytes-eq109820-and$report.inputSha256-ceq$taskFixedHash-and@($report.cases).Count-eq2-and@($report.samples).Count-eq512)
    foreach($caseName in @('ground','stage')){
        $case=@($report.cases|Where-Object case -ceq $caseName);Check-Proof ($name+'-'+$caseName+'-64ticks') ($case.Count-eq1-and$case[0].ticks-eq64-and$case[0].endTick-$case[0].startTick-eq64-and@($case[0].operations).Count-eq4)
        foreach($operation in $case[0].operations){Check-Proof ($name+'-'+$caseName+'-'+$operation.operation+'-raw64') ($operation.samples-eq64-and@($report.samples|Where-Object{$_.case-ceq$caseName-and$_.operation-ceq$operation.operation}).Count-eq64)}
        $caseDir=Join-Path $directory $caseName
        foreach($mapping in @(@('initial.devhost','initialSaveSha256'),@('final.devhost','finalSaveSha256'),@('commands.tsv','commandsSha256'),@('states.tsv','statesSha256'),@('events.bin','eventsSha256'))){Check-Proof ($name+'-'+$caseName+'-'+$mapping[0]+'-hash') ((Hash-Proof (Join-Path $caseDir $mapping[0]))-ceq$case[0].($mapping[1]))}
        Check-Proof ($name+'-'+$caseName+'-full64rows') ([IO.File]::ReadAllLines((Join-Path $caseDir 'states.tsv')).Length-eq65)
    }
}
function Guard-Proof([string]$Name,$Expected){
    $actual=@(Enumerate-Source-Proof);Json-Proof (Join-Path $taskOutput ($Name+'-source.json')) $actual
    Check-Proof ($Name+'-source-shared-lock-fixed') (Same-Proof $Expected $actual)
    $verification=@(Enumerate-Verification-Proof);Json-Proof (Join-Path $taskOutput ($Name+'-verification.json')) $verification
    Check-Proof ($Name+'-verification-inputs-and-shape-fixed') (Same-Proof $taskVerificationRows $verification)
    Check-Proof ($Name+'-inherited-selected-products-fixed') (Same-Proof $taskInheritedRows @(Rows-Proof $taskInheritedRows $taskBaseline))
    Check-Proof ($Name+'-inherited-selected-product-shape-fixed') (Same-Proof $taskInheritedProductRows @(Enumerate-InheritedProducts-Proof))
}
try{
    # All acceptance and source checks precede every mutation. Failure leaves a receipt and stops.
    foreach($path in @($taskSource,$taskBaseline,$taskDraft)){Check-Proof ('preflight-directory-'+$path) (Test-Path -LiteralPath $path -PathType Container)}
    foreach($path in @($taskDotnet,$taskOpenPath,$taskSave,$taskOperations,$taskProbeProject,$taskSampleProject,$taskSdkProject,$taskFrontend,$taskProps,$taskNugetConfig,$taskGlobalJson)){Check-Proof ('preflight-file-'+$path) (Test-Path -LiteralPath $path -PathType Leaf)}
    $baselinePath=Join-Path $taskBaseline 'report.json';$baseline=Get-Content -LiteralPath $baselinePath -Raw|ConvertFrom-Json -Depth 100
    Check-Proof 'baseline-matrix-passed-gpu' ($baseline.status-ceq'passed'-and$baseline.gpu-and$null-eq$baseline.failure-and@($baseline.reports).Count-eq22-and@($baseline.resumes).Count-eq10)
    foreach($property in @('sourceChanges','sharedDependencySourceChanges','sharedLockChanges','productChanges')){Check-Proof ('baseline-no-'+$property) (@($baseline.$property).Count-eq0)}
    $open=Get-Content -LiteralPath $taskOpenPath -Raw|ConvertFrom-Json -Depth 100
    Check-Proof 'public-sdk8-open-passed' ($open.status-ceq'passed'-and$null-eq$open.failure-and@($open.checks).Count-ge21-and@($open.checks|Where-Object{-not$_.passed}).Count-eq0-and@($open.runs).Count-eq2-and@($open.runs|Where-Object runtime -ceq 'CoreCLR').Count-eq1-and@($open.runs|Where-Object runtime -ceq 'NativeAOT').Count-eq1)
    Check-Proof 'fixed-original-input' ((Get-Item -LiteralPath $taskSave).Length-eq109820-and(Hash-Proof $taskSave)-ceq$taskFixedHash)
    $baselineMeta=[ordered]@{matrix=$baselinePath;matrixSha256=Hash-Proof $baselinePath;projectOpen=$taskOpenPath;projectOpenSha256=Hash-Proof $taskOpenPath;fixedSave=$taskSave;fixedSaveSha256=$taskFixedHash;sourceRoot=$taskSource;scope='Already passed same-source matrix and SDK8 public-open are antecedents, never re-counted as new measurements.'}
    Json-Proof (Join-Path $taskOutput 'baseline-acceptance.json') $baselineMeta
    $rows=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach($name in @('source','shared-dependency','locks')){
        $before=@(Get-Content -LiteralPath (Join-Path $taskBaseline ($name+'-before.json')) -Raw|ConvertFrom-Json -Depth 100)
        $after=@(Get-Content -LiteralPath (Join-Path $taskBaseline ($name+'-after.json')) -Raw|ConvertFrom-Json -Depth 100)
        Check-Proof ('baseline-'+$name+'-ledgers-equal') (Same-Proof $before $after)
        foreach($row in $after){if($rows.ContainsKey($row.path)){Check-Proof ('baseline-duplicate-row-'+$row.path) (Same-Proof @($rows[$row.path]) @($row))}else{$rows.Add($row.path,$row)}}
    }
    $dependencyPath=Join-Path $taskBaseline 'declared-project-dependencies.json'
    $dependencies=@(Get-Content -LiteralPath $dependencyPath -Raw|ConvertFrom-Json -Depth 100)
    Check-Proof 'baseline-declared-dependencies-nonempty' ($dependencies.Count-gt0)
    $taskDeclaredDirectories=@($taskMatrixSourceDirectories+$taskMatrixSharedDirectories+$dependencies|Sort-Object -Unique)
    $taskBaselineRows=@($rows.Values|Sort-Object path -CaseSensitive);$taskBeforeRows=@(Enumerate-Source-Proof)
    Json-Proof (Join-Path $taskOutput 'baseline-source.json') $taskBaselineRows;Json-Proof (Join-Path $taskOutput 'preflight-source.json') $taskBeforeRows
    Check-Proof 'actual-source-matches-accepted-baseline' (Same-Proof $taskBaselineRows $taskBeforeRows)
    foreach($path in $taskProductionPaths){Check-Proof ('baseline-inventories-production-'+$path) ($rows.ContainsKey($path))}
    $productsBefore=@(Get-Content -LiteralPath (Join-Path $taskBaseline 'products-before.json') -Raw|ConvertFrom-Json -Depth 100)
    $productsAfter=@(Get-Content -LiteralPath (Join-Path $taskBaseline 'products-after.json') -Raw|ConvertFrom-Json -Depth 100)
    Check-Proof 'baseline-products-ledgers-equal' (Same-Proof $productsBefore $productsAfter)
    $selectedPrefixes=@('products-console/','products-Sample-CoreCLR/','products-Sample-NativeAOT/','products-Sdk-CoreCLR/','products-Sdk-NativeAOT/','shaders/a/','ControllerSdk/')
    $taskInheritedRows=@($productsAfter|Where-Object{$path=$_.path;$selected=$false;foreach($prefix in $selectedPrefixes){if($path.StartsWith($prefix,[StringComparison]::Ordinal)){$selected=$true;break}};$selected})
    Check-Proof 'selected-baseline-products-exist-fixed' ($taskInheritedRows.Count-gt0-and(Same-Proof $taskInheritedRows @(Rows-Proof $taskInheritedRows $taskBaseline)))
    $taskInheritedProductRows=$taskInheritedRows
    Check-Proof 'selected-baseline-product-shape-fixed' (Same-Proof $taskInheritedProductRows @(Enumerate-InheritedProducts-Proof))
    # Pin only the four accepted resume fixtures and their raw references, not the whole old run.
    foreach($runtime in @('CoreCLR','NativeAOT')){foreach($mode in @('mixed','stage')){
        $prefix='Sample-'+$runtime+'/';if($mode-ceq'stage'){$prefix+='stage/'}
        foreach($file in @('pending.devhost','states.tsv','events.tsv','events.bin','final.devhost')){
            $relative=$prefix+$file;$bound=@()
            foreach($comparison in $baseline.byteComparisons){
                if($comparison.expected-ceq$relative){$bound+=([ordered]@{bytes=$comparison.bytes;sha256=$comparison.expectedSha256;passed=$comparison.passed})}
                if($comparison.actual-ceq$relative){$bound+=([ordered]@{bytes=$comparison.bytes;sha256=$comparison.actualSha256;passed=$comparison.passed})}
            }
            Check-Proof ('accepted-resume-raw-binding-'+$relative) ($bound.Count-gt0-and@($bound|Where-Object{-not$_.passed-or$_.sha256-cne$bound[0].sha256-or$_.bytes-ne$bound[0].bytes}).Count-eq0)
            $taskInheritedRows+=([ordered]@{path=$relative;exists=$true;bytes=$bound[0].bytes;sha256=$bound[0].sha256})
        }
        $producerRelative=$prefix+'producer.json';$producerPath=Join-Path $taskBaseline $producerRelative
        $producer=Get-Content -LiteralPath $producerPath -Raw|ConvertFrom-Json -Depth 100
        $acceptedMain=@($baseline.reports|Where-Object name -ceq ('Sample-'+$runtime))
        Check-Proof ('accepted-producer-identity-'+$runtime+'-'+$mode) ($acceptedMain.Count-eq1-and$acceptedMain[0].status-ceq'passed'-and$producer.pid-eq$acceptedMain[0].processId-and$producer.mode-ceq$mode-and$producer.runtime-ceq$runtime-and$producer.endTick-$producer.startTick-eq128-and$producer.inputSha256-ceq(Hash-Proof (Join-Path $taskBaseline ($prefix+'pending.devhost'))))
        $taskInheritedRows+=([ordered]@{path=$producerRelative;exists=$true;bytes=(Get-Item -LiteralPath $producerPath).Length;sha256=Hash-Proof $producerPath})
    }}
    Check-Proof 'selected-baseline-resume-raw-fixed' (Same-Proof $taskInheritedRows @(Rows-Proof $taskInheritedRows $taskBaseline))
    Json-Proof (Join-Path $taskOutput 'inherited-selected-products.json') $taskInheritedRows
    foreach($taskProfile in @('Sample','Sdk')){foreach($runtime in @('CoreCLR','NativeAOT')){
        $file=$(if($taskProfile-ceq'Sample'){'Samples.PhysicsMutableController'}else{'ControllerSdk'})+$(if($runtime-ceq'CoreCLR'){'.dll'}else{'.exe'})
        $taskBeforePrograms[$taskProfile+'-'+$runtime]=Join-Path $taskBaseline ('products-'+$taskProfile+'-'+$runtime+'/'+$file)
        Check-Proof ('baseline-program-'+$taskProfile+'-'+$runtime) (Test-Path -LiteralPath $taskBeforePrograms[$taskProfile+'-'+$runtime] -PathType Leaf)
    }}
    $draftRows=@(foreach($path in @($taskProductionPaths+$taskTestPath)){[ordered]@{path=$path;exists=$true;bytes=(Get-Item -LiteralPath (Join-Path $taskDraft $path)).Length;sha256=Hash-Proof (Join-Path $taskDraft $path)}})
    Check-Proof 'candidate-draft-files-fixed' (Same-Proof $draftRows @(Rows-Proof $draftRows $taskDraft));Json-Proof (Join-Path $taskOutput 'candidate-inputs.json') $draftRows
    $fixedTest=@($draftRows|Where-Object path -ceq $taskTestPath)[0]
    $taskVerificationExplicitPaths=@($PSCommandPath,$taskSave,$taskProps,$taskTargets,$taskNugetConfig,$taskGlobalJson,$taskDotnet,$dependencyPath)
    $verificationBefore=@(Enumerate-Verification-Proof)
    Json-Proof (Join-Path $taskOutput 'common-verification-before.json') $verificationBefore
    $taskVerificationRows=@($verificationBefore|ForEach-Object{if($_.path-ceq(Join-Path $taskSource $taskTestPath)){[ordered]@{path=$_.path;exists=$true;bytes=$fixedTest.bytes;sha256=$fixedTest.sha256}}else{$_}})
    Json-Proof (Join-Path $taskOutput 'common-verification-inputs.json') $taskVerificationRows
    $backup=Join-Path $taskOutput 'original-source';$null=New-Item -ItemType Directory -Path $backup
    foreach($path in @($taskProductionPaths+$taskTestPath)){$destination=Join-Path $backup $path;$null=New-Item -ItemType Directory -Path (Split-Path $destination -Parent) -Force;Copy-Item -LiteralPath (Join-Path $taskSource $path) -Destination $destination}
    $taskStage='apply-common-verification-only'
    Check-Proof 'common-verification-fixed-before-test-copy' (Same-Proof $verificationBefore @(Enumerate-Verification-Proof))
    $oldTest=Hash-Proof (Join-Path $taskSource $taskTestPath);Copy-Item -LiteralPath (Join-Path $taskDraft $taskTestPath) -Destination (Join-Path $taskSource $taskTestPath)
    $taskMutations.Add([ordered]@{phase='before-both-measurements';kind='verification-only-focused-tests';path=$taskTestPath;beforeSha256=$oldTest;afterSha256=Hash-Proof (Join-Path $taskSource $taskTestPath)})
    Check-Proof 'copied-common-test-matches-pinned-draft' ((Get-Item -LiteralPath (Join-Path $taskSource $taskTestPath)).Length-eq$fixedTest.bytes-and(Hash-Proof (Join-Path $taskSource $taskTestPath))-ceq$fixedTest.sha256)
    Json-Proof (Join-Path $taskOutput 'explicit-build-imports.json') ([ordered]@{directoryBuildPropsPath=$taskProps;directoryBuildTargetsPath=$taskTargets;directoryBuildTargetsExists=Test-Path -LiteralPath $taskTargets;restoreConfigFile=$taskNugetConfig;globalJson=$taskGlobalJson;sdkSelectionWorkingDirectory=$taskSource;dotnet=$taskDotnet;scope='Both restore and build receive the same source-root DirectoryBuildPropsPath/DirectoryBuildTargetsPath/RestoreConfigFile. Missing source-root targets are explicitly disabled and absence is pinned, so the outside Operations project cannot silently search its parent targets. Source-root global.json governs the working-directory SDK selection; tool bytes are pinned.'})
    $taskExpectedRows=$taskBeforeRows
    # The focused test is normally outside the matrix source inventory. Record it explicitly if included.
    if($rows.ContainsKey($taskTestPath)){$taskExpectedRows=@($taskBeforeRows|ForEach-Object{if($_.path-ceq$taskTestPath){[ordered]@{path=$taskTestPath;exists=$true;bytes=$fixedTest.bytes;sha256=$fixedTest.sha256}}else{$_}})}
    Guard-Proof 'before-start' $taskExpectedRows
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME=Join-Path $taskSource '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskSource '.cache/nuget/packages'
    $env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_MODIFIABLE_ASSEMBLIES='debug'
    $taskStage='before-build'
    foreach($runtime in @('CoreCLR','NativeAOT')){$taskBeforePrograms['Probe-'+$runtime]=Build-Proof 'before' 'probe' $taskProbeProject $runtime;$taskBeforePrograms['Operations-'+$runtime]=Build-Proof 'before' 'operations' $taskOperations $runtime}
    $taskBeforeProducts=@(Products-Proof 'before');Json-Proof (Join-Path $taskOutput 'before-products.json') $taskBeforeProducts
    $taskStage='before-cpu-and-console'
    foreach($runtime in @('CoreCLR','NativeAOT')){Probe-Proof 'before' $runtime $taskBeforePrograms['Probe-'+$runtime] 1;Operations-Proof 'before' $runtime $taskBeforePrograms['Operations-'+$runtime]}
    foreach($runtime in @('CoreCLR','NativeAOT')){$taskBeforeTimes['Sample-'+$runtime]=Console-Proof 'before' 'Sample' $runtime $taskBeforePrograms['Sample-'+$runtime] $taskSampleProject 1}
    $taskBeforeTimes['Sdk-CoreCLR']=Console-Proof 'before' 'Sdk' 'CoreCLR' $taskBeforePrograms['Sdk-CoreCLR'] $taskSdkProject 1
    Guard-Proof 'before-complete' $taskExpectedRows
    Check-Proof 'before-private-products-fixed' (Same-Proof $taskBeforeProducts @(Rows-Proof $taskBeforeProducts ''))
    Check-Proof 'draft-fixed-before-production-copy' (Same-Proof $draftRows @(Rows-Proof $draftRows $taskDraft))
    $taskStage='apply-two-production-files'
    foreach($path in $taskProductionPaths){$original=Hash-Proof (Join-Path $taskSource $path);Copy-Item -LiteralPath (Join-Path $taskDraft $path) -Destination (Join-Path $taskSource $path);$taskMutations.Add([ordered]@{phase='after-all-before-passed';kind='private-capsule-proof-change';path=$path;beforeSha256=$original;afterSha256=Hash-Proof (Join-Path $taskSource $path)})}
    $taskAfterRows=@($taskExpectedRows|ForEach-Object{if($_.path-cin$taskProductionPaths){$selectedPath=$_.path;$fixed=@($draftRows|Where-Object path -ceq $selectedPath)[0];[ordered]@{path=$selectedPath;exists=$true;bytes=$fixed.bytes;sha256=$fixed.sha256}}else{$_}})
    Json-Proof (Join-Path $taskOutput 'after-expected-source.json') $taskAfterRows;Guard-Proof 'after-start' $taskAfterRows
    $taskStage='after-build'
    foreach($runtime in @('CoreCLR','NativeAOT')){
        $taskAfterPrograms['Sample-'+$runtime]=Build-Proof 'after' 'Sample' $taskSampleProject $runtime
        $taskAfterPrograms['Sdk-'+$runtime]=Build-Proof 'after' 'Sdk' $taskSdkProject $runtime
        $taskAfterPrograms['Probe-'+$runtime]=Build-Proof 'after' 'probe' $taskProbeProject $runtime
        $taskAfterPrograms['Operations-'+$runtime]=Build-Proof 'after' 'operations' $taskOperations $runtime
    }
    $taskAfterProducts=@(Products-Proof 'after');Json-Proof (Join-Path $taskOutput 'after-products.json') $taskAfterProducts
    $taskStage='after-cpu-and-console'
    foreach($runtime in @('CoreCLR','NativeAOT')){Probe-Proof 'after' $runtime $taskAfterPrograms['Probe-'+$runtime] 3;Operations-Proof 'after' $runtime $taskAfterPrograms['Operations-'+$runtime]}
    foreach($runtime in @('CoreCLR','NativeAOT')){$taskAfterTimes['Sample-'+$runtime]=Console-Proof 'after' 'Sample' $runtime $taskAfterPrograms['Sample-'+$runtime] $taskSampleProject 3}
    $taskAfterTimes['Sdk-CoreCLR']=Console-Proof 'after' 'Sdk' 'CoreCLR' $taskAfterPrograms['Sdk-CoreCLR'] $taskSdkProject 3
    $taskStage='after-four-separate-pid-resumes'
    foreach($runtime in @('CoreCLR','NativeAOT')){foreach($mode in @('mixed','stage')){
        $producerDir=Join-Path $taskBaseline ('Sample-'+$runtime);if($mode-ceq'stage'){$producerDir=Join-Path $producerDir 'stage'}
        $taskResumeInput=Join-Path $producerDir 'pending.devhost';$producer=Get-Content -LiteralPath (Join-Path $producerDir 'producer.json') -Raw|ConvertFrom-Json -Depth 100
        $name='after-resume-'+$runtime+'-'+$mode;$directory=Join-Path $taskOutput $name
        $command=Run-Proof $name $taskAfterPrograms['Sample-'+$runtime] @('--resume128',$taskResumeInput,'--output',$directory)
        $null=Report-Proof $name $directory $runtime $command
        $consumer=Get-Content -LiteralPath (Join-Path $directory 'consumer.json') -Raw|ConvertFrom-Json -Depth 100
        Check-Proof ($name+'-separatepid128') ($producer.pid-ne$consumer.pid-and$consumer.pid-eq$command.processId-and$consumer.producerPid-eq$producer.pid-and$consumer.endTick-$consumer.startTick-eq128-and$consumer.runtime-ceq$runtime-and$consumer.mode-ceq$mode)
        foreach($file in @('states.tsv','events.tsv','events.bin','final.devhost')){Equal-Proof ($name+'-'+$file) (Join-Path $producerDir $file) (Join-Path $directory $file)}
        Check-Proof ($name+'-full128rows') ([IO.File]::ReadAllLines((Join-Path $directory 'states.tsv')).Length-eq128)
        $taskResumes.Add([ordered]@{runtime=$runtime;mode=$mode;producerPid=$producer.pid;consumerPid=$consumer.pid;ticks=128;inputSha256=Hash-Proof $taskResumeInput;consumerReportSha256=Hash-Proof (Join-Path $directory 'consumer.json')})
    }}
    $taskStage='canonical-before-after-comparisons'
    foreach($runtime in @('CoreCLR','NativeAOT')){
        foreach($file in @('game.bin','session.bin')){Equal-Proof ($runtime+'-probe-before-after-'+$file) (Join-Path $taskOutput ('before-probe-'+$runtime+'/'+$file)) (Join-Path $taskOutput ('after-probe-'+$runtime+'/'+$file))}
        foreach($case in @('ground','stage')){foreach($file in @('initial.devhost','commands.tsv','states.tsv','events.bin','final.devhost')){Equal-Proof ($runtime+'-operations-'+$case+'-before-after-'+$file) (Join-Path $taskOutput ('before-operations-'+$runtime+'/'+$case+'/'+$file)) (Join-Path $taskOutput ('after-operations-'+$runtime+'/'+$case+'/'+$file))}}
    }
    foreach($phase in @('before','after')){
        foreach($file in @('game.bin','session.bin')){Equal-Proof ($phase+'-probe-crossruntime-'+$file) (Join-Path $taskOutput ($phase+'-probe-CoreCLR/'+$file)) (Join-Path $taskOutput ($phase+'-probe-NativeAOT/'+$file))}
        foreach($case in @('ground','stage')){foreach($file in @('initial.devhost','commands.tsv','states.tsv','events.bin','final.devhost')){Equal-Proof ($phase+'-operations-'+$case+'-crossruntime-'+$file) (Join-Path $taskOutput ($phase+'-operations-CoreCLR/'+$case+'/'+$file)) (Join-Path $taskOutput ($phase+'-operations-NativeAOT/'+$case+'/'+$file))}}
        Equal-Proof ($phase+'-Sample-Sdk-CoreCLR-image') (Join-Path $taskOutput ($phase+'-console-Sample-CoreCLR/restore.rgba')) (Join-Path $taskOutput ($phase+'-console-Sdk-CoreCLR/restore.rgba'))
        Equal-Proof ($phase+'-Sample-crossruntime-image') (Join-Path $taskOutput ($phase+'-console-Sample-CoreCLR/restore.rgba')) (Join-Path $taskOutput ($phase+'-console-Sample-NativeAOT/restore.rgba'))
    }
    foreach($key in @('Sample-CoreCLR','Sample-NativeAOT','Sdk-CoreCLR')){
        Equal-Proof ($key+'-visible-before-after-image') (Join-Path $taskOutput ('before-console-'+$key+'/restore.rgba')) (Join-Path $taskOutput ('after-console-'+$key+'/restore.rgba'))
        $before=[double]$taskBeforeTimes[$key].samples[0].milliseconds;$values=@($taskAfterTimes[$key].samples|ForEach-Object{[double]$_.milliseconds}|Sort-Object)
        $taskTimings+=([ordered]@{case=$key;beforeCount=1;beforeMilliseconds=$before;afterCount=3;afterRawMilliseconds=@($taskAfterTimes[$key].samples|ForEach-Object{[double]$_.milliseconds});afterMedianMilliseconds=$values[1];ratio=$before/$values[1];scope='One initial before load and three after loads of identical fixed save, immutable Console frontend/shaders and same runtime. Limited samples with different JIT/warm conditions; not general p95 or long-time guarantee.'})
    }
    $taskStage='final-input-and-product-guards'
    Guard-Proof 'after-complete' $taskAfterRows
    Check-Proof 'before-products-still-fixed' (Same-Proof $taskBeforeProducts @(Rows-Proof $taskBeforeProducts ''))
    Check-Proof 'after-products-fixed' (Same-Proof $taskAfterProducts @(Rows-Proof $taskAfterProducts ''))
    Check-Proof 'candidate-draft-still-fixed' (Same-Proof $draftRows @(Rows-Proof $draftRows $taskDraft))
    Check-Proof 'baseline-acceptance-reports-still-fixed' ((Hash-Proof $baselinePath)-ceq$baselineMeta.matrixSha256-and(Hash-Proof $taskOpenPath)-ceq$baselineMeta.projectOpenSha256)
    $taskStage='complete'
}catch{$taskFailure=$_.Exception.ToString()}
# Preserve completed and failed receipts. Do not restore, re-run, edit tests, or inherit partial outputs automatically.
$finalSource=@();if($taskBaselineRows.Count-gt0){try{$finalSource=@(Enumerate-Source-Proof);Json-Proof (Join-Path $taskOutput 'final-source.json') $finalSource}catch{if(-not$taskFailure){$taskFailure=$_.Exception.ToString()}}}
[long]$taskComparedBytes=0;foreach($comparison in $taskComparisons){if($comparison.passed){$taskComparedBytes+=[long]$comparison.bytes}}
$report=[ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;stage=$taskStage;sourceRoot=$taskSource;baselineRunDirectory=$taskBaseline;projectOpenReport=$taskOpenPath;fixedSave=$taskSave;draftSourceRoot=$taskDraft;operationsProject=$taskOperations;mutations=$taskMutations.ToArray();checks=$taskChecks.ToArray();commands=$taskCommands.ToArray();reports=$taskReports.ToArray();builds=$taskBuilds.ToArray();resumes=$taskResumes.ToArray();resourceOwners=$taskResourceOwners.ToArray();comparisonCount=$taskComparisons.Count;comparedBytes=$taskComparedBytes;comparisons=$taskComparisons.ToArray();consoleTimings=$taskTimings;commonVerificationInputs=$taskVerificationRows;inheritedSelectedProducts=$taskInheritedRows;beforeExpectedSource=$taskExpectedRows;afterExpectedSource=$taskAfterRows;finalSource=$finalSource;scope='Windows x64 two private Capsule proof changes after an accepted same-source Controller development matrix and public SDK8 open. Identical focused verification test before both phases. Before/after strict CPU Load, owned isolation/forced proof/rollback, serial normal operation CPU samples, six actual visible Load owners using the same immutable Console frontend and shaders, four new separatePID128Tick resumes against fixed accepted producer raw files. No repeated full matrix, new targets/ARM64/G5/CI, GPU performance/Present, long-time or general latency certification. Missing acceptance or any failure stops; originals and partial results remain, no automatic retries or partial-success inheritance.'}
Json-Proof (Join-Path $taskOutput 'report.json') $report
if($taskFailure){Write-Error $taskFailure;exit 1}
Write-Host ('Controller proof comparison passed: '+$taskOutput)
