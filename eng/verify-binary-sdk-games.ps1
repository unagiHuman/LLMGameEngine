#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SdkRoot,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development')]
    [string[]]$Template=@('gravity-gate','gravity-gate-development','physics-walk','physics-walk-development','physics-mutable-development-legacy-v1','physics-mutable-development-legacy-v2','physics-mutable-development','physics-mutable-controller-development'),
    [ValidateSet('CoreCLR','NativeAOT')][string[]]$Runtime=@('CoreCLR','NativeAOT'),
    [switch]$BuildOnly
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($SdkRoot,$taskRoot))
$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskRoot)
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskArtifacts=Join-Path $taskRoot 'artifacts'
if(-not $OutputDirectory.StartsWith($taskArtifacts+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Use a new verification directory under artifacts.'}
Assert-EngineBuildDirectory $OutputDirectory $taskArtifacts -SkipSubtree
if(Test-Path -LiteralPath $OutputDirectory){throw 'Verification output must be a fresh directory.'}
if($OutputDirectory -ieq $SdkRoot -or $OutputDirectory.StartsWith($SdkRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Verification output must be outside the original SDK.'}
if(-not $Template.Count -or -not $Runtime.Count -or @($Template | Select-Object -Unique).Count -ne $Template.Count -or @($Runtime | Select-Object -Unique).Count -ne $Runtime.Count){throw 'Select at least one unique template and runtime.'}
Assert-EngineBuildDirectory $SdkRoot $SdkRoot -SkipSubtree
foreach($taskFile in @($Dotnet,(Join-Path $SdkRoot 'new-game.ps1'),(Join-Path $SdkRoot 'build-game.ps1'),(Join-Path $SdkRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'),(Join-Path $SdkRoot 'NuGet.Config'))){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw 'Dotnet and a complete exported binary SDK are required.'}}
$taskPwsh=(Get-Command pwsh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskPackages=Join-Path $OutputDirectory 'consumer/nuget-packages'
$taskCliHome=Join-Path $OutputDirectory 'consumer/dotnet-home'
$taskHttpCache=Join-Path $OutputDirectory 'consumer/http-cache'
foreach($taskDirectory in @($taskPackages,$taskCliHome,$taskHttpCache)){$null=[IO.Directory]::CreateDirectory($taskDirectory)}
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new()
$taskCases=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new()
$taskResumes=[Collections.Generic.List[object]]::new();$taskGraphChecks=[Collections.Generic.List[object]]::new()
$taskPrograms=@{};$taskRuns=@{};$taskMainReports=@{};$taskFailure=$null;$taskCpuExecuted=$false;$taskCompleted=$false;$taskTape=$null
$taskUtf8=[Text.UTF8Encoding]::new($false)
# The SDK uses the default 50 Hz contract. States include tick zero (or the save tick on restore).
$taskGravityGoalTick=103
$taskGravitySaveTick=64
function Hash-BinaryGame([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Write-BinaryGameJson([string]$Path,$Value){[IO.File]::WriteAllText($Path,(($Value | ConvertTo-Json -Depth 60)+"`n"),$taskUtf8)}
function Assert-BinaryGame([bool]$Condition,[string]$Message){if(-not $Condition){throw $Message}}
function Relative-BinaryGame([string]$Path){[IO.Path]::GetRelativePath($OutputDirectory,$Path).Replace('\','/')}
function Inside-BinaryGame([string]$Path,[string]$Boundary){$taskPath=[IO.Path]::GetFullPath($Path);$taskBoundary=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Boundary));$taskPath -ieq $taskBoundary -or $taskPath.StartsWith($taskBoundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)}
function Invoke-BinaryGame {
    param([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$WorkingDirectory=$OutputDirectory,[int]$TimeoutMilliseconds=600000)
    Write-Host ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Executable);$taskStart.WorkingDirectory=$WorkingDirectory
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    # Every child, including exported build-game and its dotnet children, gets this
    # fresh consumer cache. No engine checkout/global NuGet cache is supplied.
    $taskStart.Environment['NUGET_PACKAGES']=$taskPackages;$taskStart.Environment['NUGET_HTTP_CACHE_PATH']=$taskHttpCache
    $taskStart.Environment['DOTNET_CLI_HOME']=$taskCliHome;$taskStart.Environment['DOTNET_CLI_TELEMETRY_OPTOUT']='1';$taskStart.Environment['DOTNET_NOLOGO']='1'
    $null=$taskStart.Environment.Remove('NUGET_FALLBACK_PACKAGES')
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=$null;$taskExit=$null;$taskPid=$null;$taskOut='';$taskError='';$taskStartFailure=$null
    $taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{
        $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskPid=$taskProcess.Id
        $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not $taskProcess.WaitForExit($TimeoutMilliseconds)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw ($Name+' timed out.')}
        $taskExit=$taskProcess.ExitCode;$taskOut=$taskStdout.GetAwaiter().GetResult();$taskError=$taskStderr.GetAwaiter().GetResult()
    }catch{$taskStartFailure=$_.Exception.ToString()}
    finally{if($taskProcess){$taskProcess.Dispose()};$taskWatch.Stop()}
    $taskOutPath=Join-Path $OutputDirectory ($Name+'.stdout.log');$taskErrorPath=Join-Path $OutputDirectory ($Name+'.stderr.log')
    [IO.File]::WriteAllText($taskOutPath,$taskOut,$taskUtf8);[IO.File]::WriteAllText($taskErrorPath,$taskError,$taskUtf8)
    $taskRecord=[ordered]@{name=$Name;processId=$taskPid;executable=$Executable;executableSha256=Hash-BinaryGame $Executable;arguments=$Arguments;workingDirectory=$WorkingDirectory;exitCode=$taskExit;failure=$taskStartFailure;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;nugetPackages=$taskPackages;stdout=Relative-BinaryGame $taskOutPath;stdoutSha256=Hash-BinaryGame $taskOutPath;stderr=Relative-BinaryGame $taskErrorPath;stderrSha256=Hash-BinaryGame $taskErrorPath}
    $taskCommands.Add($taskRecord)
    if($taskExit -ne 0 -or $taskStartFailure){throw ($Name+' failed; see '+$taskOutPath+' and '+$taskErrorPath)}
    return $taskRecord
}
function Run-BinaryGame([string]$Name,[string]$Program,[string[]]$Arguments,[int]$TimeoutMilliseconds=600000){
    if($Program.EndsWith('.dll',[StringComparison]::OrdinalIgnoreCase)){Invoke-BinaryGame $Name $Dotnet (@($Program)+$Arguments) ([IO.Path]::GetDirectoryName($Program)) $TimeoutMilliseconds}
    else{Invoke-BinaryGame $Name $Program $Arguments ([IO.Path]::GetDirectoryName($Program)) $TimeoutMilliseconds}
}
function Read-BinaryGameReport([string]$Name,[string]$Directory,[string]$ExpectedRuntime,$Command){
    $taskPath=Join-Path $Directory 'report.json';$taskReport=Get-Content -LiteralPath $taskPath -Raw | ConvertFrom-Json -Depth 100
    $taskPid=if($null -ne $taskReport.processId){[int]$taskReport.processId}elseif($null -ne $taskReport.pid){[int]$taskReport.pid}else{throw 'Game report is missing a process identity.'}
    $taskReportedRuntime=if($taskReport.runtime){$taskReport.runtime}else{$taskReport.buildIdentity.runtime}
    $taskCount=if($taskReport.checks -is [array]){@($taskReport.checks).Count}else{[int]$taskReport.checks}
    $taskReports.Add([ordered]@{name=$Name;processId=$taskPid;runtime=$taskReportedRuntime;status=$taskReport.status;checks=$taskCount;report=Relative-BinaryGame $taskPath;reportSha256=Hash-BinaryGame $taskPath})
    Assert-BinaryGame ($taskReport.status -ceq 'passed' -and $taskReportedRuntime -ceq $ExpectedRuntime -and $taskPid -eq $Command.processId -and $taskPid -gt 0 -and $null -eq $taskReport.failure -and $taskCount -gt 0) ('Game report identity/status/check count failed: '+$Name)
    if($taskReport.checks -is [array]){Assert-BinaryGame (@($taskReport.checks | Where-Object {$_.passed -isnot [bool] -or -not $_.passed}).Count -eq 0) ('Failed game check: '+$Name)}
    if($null -ne $taskReport.results){
        if($taskReport.results -is [array]){Assert-BinaryGame (@($taskReport.results).Count -eq $taskCount -and @($taskReport.results | Where-Object {$_.passed -isnot [bool] -or -not $_.passed}).Count -eq 0) ('Incomplete game results: '+$Name)}
        else{$taskResults=@($taskReport.results.PSObject.Properties);Assert-BinaryGame ($taskResults.Count -eq $taskCount -and @($taskResults | Where-Object {$_.Value -isnot [bool] -or -not $_.Value}).Count -eq 0) ('Failed game result: '+$Name)}
    }
    # Numeric-only legacy reports throw on failed checks; status/failure and the
    # complete accepted payload/state/save bytes are their published CPU proof.
    return $taskReport
}
function Compare-BinaryGameBytes([string]$Name,[string]$Expected,[string]$Actual){
    $taskA=[IO.File]::ReadAllBytes($Expected);$taskB=[IO.File]::ReadAllBytes($Actual)
    $taskEqual=[Linq.Enumerable]::SequenceEqual[byte]($taskA,$taskB)
    $taskComparisons.Add([ordered]@{name=$Name;passed=$taskEqual;bytes=$taskA.Length;expected=Relative-BinaryGame $Expected;actual=Relative-BinaryGame $Actual;expectedSha256=Hash-BinaryGame $Expected;actualSha256=Hash-BinaryGame $Actual})
    Assert-BinaryGame $taskEqual ('Complete file bytes differ: '+$Name)
}
function Confirm-BinaryGame128([string]$Path){Assert-BinaryGame ([IO.File]::ReadAllLines($Path).Length -eq 128) ('Expected 128 complete continuation rows: '+$Path)}
function Get-BinaryGameProducts([string]$Directory){
    $taskItems=[Collections.Generic.List[object]]::new();$taskPending=[Collections.Generic.Stack[string]]::new();$taskPending.Push($Directory)
    while($taskPending.Count){foreach($taskEntry in [IO.Directory]::EnumerateFileSystemEntries($taskPending.Pop())){
        $taskAttributes=[IO.File]::GetAttributes($taskEntry);if($taskAttributes -band [IO.FileAttributes]::ReparsePoint){throw 'Game products must not contain redirected entries.'}
        if($taskAttributes -band [IO.FileAttributes]::Directory){$taskPending.Push($taskEntry)}else{$taskItems.Add([ordered]@{path=[IO.Path]::GetRelativePath($Directory,$taskEntry).Replace('\','/');sha256=Hash-BinaryGame $taskEntry;bytes=([IO.FileInfo]::new($taskEntry)).Length})}
    }}
    @($taskItems.ToArray() | Sort-Object path -CaseSensitive)
}
function Confirm-BinaryGameGraph([string]$Name,[string]$Project,[string]$ExpectedRuntime){
    $taskGameRoot=[IO.Path]::GetDirectoryName($Project);$taskAot=($ExpectedRuntime -ceq 'NativeAOT').ToString().ToLowerInvariant()
    $taskCommand=Invoke-BinaryGame ($Name+'-evaluate') $Dotnet @('msbuild',$Project,'-nologo','-p:Configuration=Release','-p:RuntimeIdentifier=win-x64',('-p:PublishAot='+$taskAot),'-getItem:ProjectReference,Reference,Compile','-getProperty:MSBuildAllProjects,NuGetPackageRoot,RestoreSources') $taskGameRoot
    $taskEvaluation=Get-Content -LiteralPath (Join-Path $OutputDirectory $taskCommand.stdout) -Raw | ConvertFrom-Json -Depth 100
    Assert-BinaryGame (@($taskEvaluation.Items.ProjectReference).Count -eq 0) ('Engine ProjectReference entered MSBuild: '+$Name)
    foreach($taskItem in @($taskEvaluation.Items.Compile)){
        Assert-BinaryGame (Inside-BinaryGame $taskItem.FullPath $taskGameRoot) ('Compile input escapes the generated game: '+$taskItem.FullPath)
        Assert-BinaryGame (-not(Inside-BinaryGame $taskItem.FullPath $SdkRoot)) ('SDK sources entered Compile: '+$taskItem.FullPath)
    }
    foreach($taskItem in @($taskEvaluation.Items.Reference | Where-Object {$_.Identity.StartsWith('Engine.',[StringComparison]::Ordinal)})){
        Assert-BinaryGame ($taskItem.HintPath -and (Inside-BinaryGame $taskItem.HintPath (Join-Path $SdkRoot 'lib'))) ('Engine Reference does not point to SDK DLLs: '+$taskItem.Identity)
    }
    foreach($taskImport in ([string]$taskEvaluation.Properties.MSBuildAllProjects).Split(';',[StringSplitOptions]::RemoveEmptyEntries)){
        Assert-BinaryGame (-not(Inside-BinaryGame $taskImport (Join-Path $taskRoot 'src')) -and $taskImport -ine (Join-Path $taskRoot 'Directory.Build.props') -and $taskImport -ine (Join-Path $taskRoot 'Directory.Build.targets')) ('Source checkout MSBuild import entered the game: '+$taskImport)
    }
    $taskAssetsPath=Join-Path $taskGameRoot 'obj/project.assets.json';$taskAssets=Get-Content -LiteralPath $taskAssetsPath -Raw | ConvertFrom-Json -AsHashtable -Depth 100
    Assert-BinaryGame (@($taskAssets.libraries.Values | Where-Object type -CEQ 'project').Count -eq 0) ('Restore resolved engine source projects: '+$Name)
    $taskFeed=[IO.Path]::GetFullPath((Join-Path $SdkRoot 'packages'))
    $expectedFeeds=@($taskFeed)
    if ($ExpectedRuntime -ceq 'NativeAOT' -and $sdkLayout.components) {
        . (Join-Path $PSScriptRoot 'binary-sdk/sdk-components.ps1')
        $component=Get-VerifiedSdkComponent $SdkRoot windows-native $taskSdkHash.ToLowerInvariant()
        $expectedFeeds+=Join-Path $component 'packages'
    }
    $taskSources=@($taskAssets.project.restore.sources.Keys | ForEach-Object {
        [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($_))
    })
    Assert-BinaryGame ($taskSources.Count -eq $expectedFeeds.Count -and !(Compare-Object $expectedFeeds $taskSources)) ('Restore used an unexpected package feed: '+$Name)
    foreach($taskFolder in $taskAssets.packageFolders.Keys){Assert-BinaryGame ([IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($taskFolder)) -ieq $taskPackages) ('Restore used an external package cache: '+$taskFolder)}
    $taskDgspecs=@(Get-ChildItem -LiteralPath (Join-Path $taskGameRoot 'obj') -Filter '*.nuget.dgspec.json' -File)
    Assert-BinaryGame ($taskDgspecs.Count -eq 1) ('Expected one private Restore graph: '+$Name)
    $taskDgspec=Get-Content -LiteralPath $taskDgspecs[0].FullName -Raw | ConvertFrom-Json -AsHashtable -Depth 100
    Assert-BinaryGame ($taskDgspec.projects.Count -eq 1 -and @($taskDgspec.projects.Keys)[0] -ieq $Project) ('Restore evaluated additional source projects: '+$Name)
    $taskGraphChecks.Add([ordered]@{name=$Name;passed=$true;engineProjectReferences=0;restoreProjects=1;packageFeed=$taskFeed;packageFeeds=$expectedFeeds;packageRoot=$taskPackages;compileItems=@($taskEvaluation.Items.Compile).Count;evaluation=$taskCommand.stdout;assets=Relative-BinaryGame $taskAssetsPath;assetsSha256=Hash-BinaryGame $taskAssetsPath;restoreGraph=Relative-BinaryGame $taskDgspecs[0].FullName;restoreGraphSha256=Hash-BinaryGame $taskDgspecs[0].FullName})
}
function Write-BinaryGameGravityTape {
    # Exact public GravityGateModule.Tape("open",160) keyboard fixture. GameInput
    # validates the fixed profile SHA and re-routes every raw packet at runtime.
    $taskProfile='{"schemaVersion":1,"quantizer":"signed-integer-deadzone-rne-q32.32-v1","bindings":[{"source":"keyboard","control":"right","action":"drive","deadzone":0,"minimum":-1,"maximum":1},{"source":"keyboard","control":"gate","action":"gate","deadzone":0,"minimum":0,"maximum":1},{"source":"controller","control":"leftX","action":"drive","deadzone":4096,"minimum":-32768,"maximum":32767},{"source":"controller","control":"a","action":"gate","deadzone":0,"minimum":0,"maximum":1},{"source":"touch","control":"drive","action":"drive","deadzone":0,"minimum":-32768,"maximum":32767},{"source":"touch","control":"gate","action":"gate","deadzone":0,"minimum":0,"maximum":1}]}'
    $taskBindingHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskProfile)))
    $taskRaw=[Collections.Generic.List[object]]::new();$taskFrames=[Collections.Generic.List[object]]::new();$taskSequence=0
    foreach($taskTick in 1..160){
        $taskEvents=@();$taskControl=$null;$taskValue=1;$taskEdge='down';$taskAction='drive'
        if($taskTick -eq 1){$taskControl='right'}elseif($taskTick -eq 48){$taskControl='gate';$taskAction='gate'}elseif($taskTick -eq 113){$taskControl='right';$taskValue=0;$taskEdge='up'}
        if($taskControl){$taskSequence++;$taskRaw.Add([ordered]@{sequence=$taskSequence;tick=$taskTick;source='keyboard';device='recorded-synthetic-fixture';control=$taskControl;value=$taskValue;edge=$taskEdge;nativeFlags=0;repeatCount=1;pointerId=0;x=0;y=0;nativeCode=0;nativeValue=0});$taskEvents=@([ordered]@{sequence=$taskSequence;action=$taskAction;valueRaw=$(if($taskValue){'4294967296'}else{'0'});edge=$taskEdge})}
        $taskFrames.Add([ordered]@{tick=$taskTick;events=$taskEvents})
    }
    $taskPath=Join-Path $OutputDirectory 'input-open.json'
    Write-BinaryGameJson $taskPath ([ordered]@{schemaVersion=1;profile=($taskProfile | ConvertFrom-Json -AsHashtable);bindingSha256=$taskBindingHash;rawPackets=$taskRaw.ToArray();frames=$taskFrames.ToArray()})
    return $taskPath
}
function Confirm-BinaryGameGravitySuffix([string]$Name,[string]$Main,[string]$Resume,$MainReport,$ResumeReport){
    $taskRows=@(Get-Content -LiteralPath (Join-Path $Main 'states.json') -Raw | ConvertFrom-Json)
    $taskResumed=@(Get-Content -LiteralPath (Join-Path $Resume 'states.json') -Raw | ConvertFrom-Json)
    $taskSaveRows=@($taskRows | Where-Object simulationTick -EQ $taskGravitySaveTick)
    Assert-BinaryGame ($taskRows.Count -eq ($taskGravityGoalTick+1) -and $taskResumed.Count -eq ($taskGravityGoalTick-$taskGravitySaveTick+1) -and $taskSaveRows.Count -eq 1 -and $taskRows[-1].simulationTick -eq $taskGravityGoalTick -and $taskResumed[-1].simulationTick -eq $taskGravityGoalTick) ('Gravity complete row counts or goal tick differ: '+$Name)
    Assert-BinaryGame ($ResumeReport.restoreReadyCanonicalState -ceq $taskSaveRows[0].canonicalState -and $taskResumed[0].canonicalState -ceq $taskSaveRows[0].canonicalState -and $ResumeReport.finalCanonicalState -ceq $MainReport.finalCanonicalState) ('Gravity restore-ready/final state differs: '+$Name)
    foreach($taskRow in $taskResumed){
        $taskOriginal=@($taskRows | Where-Object simulationTick -EQ $taskRow.simulationTick)
        $taskHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskRow.canonicalState)))
        Assert-BinaryGame ($taskOriginal.Count -eq 1 -and $taskOriginal[0].canonicalState -ceq $taskRow.canonicalState -and $taskOriginal[0].stateSha256 -ceq $taskHash -and $taskRow.stateSha256 -ceq $taskHash) ('Gravity complete suffix differs at tick '+$taskRow.simulationTick)
    }
    Compare-BinaryGameBytes ($Name+'-final-save') (Join-Path $Main 'final-save.json') (Join-Path $Resume 'final-save.json')
}
function Invoke-BinaryGameCpu([string]$Name,[string]$Directory,[int]$Schema,[string]$ExpectedRuntime,[string]$Program,[string]$Tape){
    $taskMain=Join-Path $Directory 'cpu';$taskArguments=@('--output',$taskMain)
    if($Schema -le 2){$taskArguments=@('--headless','--input',$Tape,'--ticks','112','--saveAt',[string]$taskGravitySaveTick)+$taskArguments}
    elseif($Schema -in @(3,8)){$taskArguments=@('--verify')+$taskArguments}else{$taskArguments=@('--development-verify')+$taskArguments}
    # Schema 4 replays full development snapshots for both walk domains.
    # The producer took 2,321s on CoreCLR; historical NativeAOT was about 18% slower.
    $taskProducerTimeout=if($Schema -eq 4){3300000}else{600000}
    $taskCommand=Run-BinaryGame ($Name+'-cpu') $Program $taskArguments $taskProducerTimeout
    $taskMainReport=Read-BinaryGameReport ($Name+'-cpu') $taskMain $ExpectedRuntime $taskCommand
    $taskMainPid=$taskCommand.processId
    $taskRuns[$Name]=$taskMain;$taskMainReports[$Name]=$taskMainReport
    $taskDomains=if($Schema -le 2){@('gravity')}elseif($Schema -in @(3,4)){@('normal','stage')}elseif($Schema -eq 8){@('mixed','stage')}else{@('normal')}
    foreach($taskDomain in $taskDomains){
        $taskResume=Join-Path $Directory ('resume-'+$taskDomain);$taskOrigin=$taskMain
        if($Schema -le 2){$taskResumeArgs=@('--headless','--input',$Tape,'--resume',(Join-Path $taskMain "save-tick$taskGravitySaveTick.json"),'--ticks','112','--output',$taskResume)}
        elseif($Schema -eq 3){$taskResumeArgs=@('--resume',(Join-Path $taskMain ($taskDomain+'-resume.phywalk')),'--domain',$taskDomain,'--output',$taskResume)}
        elseif($Schema -eq 4){$taskResumeArgs=@('--development-resume',(Join-Path $taskMain ($taskDomain+'-resume.devhost')),'--domain',$taskDomain,'--output',$taskResume)}
        elseif($Schema -eq 8){if($taskDomain -ceq 'stage'){$taskOrigin=Join-Path $taskMain 'stage'};$taskResumeArgs=@('--resume128',(Join-Path $taskOrigin 'pending.devhost'),'--output',$taskResume)}
        else{$taskResumeArgs=@('--development-resume',(Join-Path $taskMain 'pending.devhost'),'--domain','normal','--output',$taskResume)}
        # Schema 4 normal replay exceeded 600s and stage completed in 1,228s.
        $taskResumeTimeout=600000
        if($Schema -eq 4){
            $taskResumeTimeout=if($taskDomain -ceq 'stage'){1800000}else{900000}
        }
        $taskResumeCommand=Run-BinaryGame ($Name+'-resume-'+$taskDomain) $Program $taskResumeArgs $taskResumeTimeout
        $taskResumeReport=Read-BinaryGameReport ($Name+'-resume-'+$taskDomain) $taskResume $ExpectedRuntime $taskResumeCommand
        Assert-BinaryGame ($taskResumeCommand.processId -ne $taskMainPid) ('Resume reused the producer PID: '+$Name)
        if($Schema -le 2){Confirm-BinaryGameGravitySuffix $Name $taskMain $taskResume $taskMainReport $taskResumeReport}
        else{
            Confirm-BinaryGame128 (Join-Path $taskResume 'states.tsv')
            if($Schema -eq 3){
                Assert-BinaryGame ($taskMainReport.buildHash -ceq $taskResumeReport.buildHash) ('Walk resume build identity differs: '+$Name)
                Compare-BinaryGameBytes ($Name+'-'+$taskDomain+'-states') (Join-Path $taskMain ($taskDomain+'-expected.tsv')) (Join-Path $taskResume 'states.tsv')
                Compare-BinaryGameBytes ($Name+'-'+$taskDomain+'-final') (Join-Path $taskMain ($taskDomain+'-final.phywalk')) (Join-Path $taskResume 'final.phywalk')
            }elseif($Schema -eq 4){
                Compare-BinaryGameBytes ($Name+'-'+$taskDomain+'-states') (Join-Path $taskMain ($taskDomain+'-expected.tsv')) (Join-Path $taskResume 'states.tsv')
                Compare-BinaryGameBytes ($Name+'-'+$taskDomain+'-events') (Join-Path $taskMain ($taskDomain+'-events-expected.bin')) (Join-Path $taskResume 'events.bin')
                Compare-BinaryGameBytes ($Name+'-'+$taskDomain+'-final') (Join-Path $taskMain ($taskDomain+'-final.devhost')) (Join-Path $taskResume 'final.devhost')
            }elseif($Schema -eq 8){
                Confirm-BinaryGame128 (Join-Path $taskOrigin 'states.tsv');Confirm-BinaryGame128 (Join-Path $taskResume 'events.tsv')
                $taskProducer=Get-Content -LiteralPath (Join-Path $taskOrigin 'producer.json') -Raw | ConvertFrom-Json
                $taskConsumer=Get-Content -LiteralPath (Join-Path $taskResume 'consumer.json') -Raw | ConvertFrom-Json
                Assert-BinaryGame ($taskProducer.pid -eq $taskMainPid -and $taskConsumer.pid -eq $taskResumeCommand.processId -and $taskConsumer.producerPid -eq $taskMainPid -and $taskConsumer.endTick-$taskConsumer.startTick -eq 128 -and $taskConsumer.mode -ceq $taskDomain -and $taskConsumer.runtime -ceq $ExpectedRuntime) ('Controller 128-Tick receipt identity differs: '+$Name)
                foreach($taskFile in @('states.tsv','events.tsv','events.bin','final.devhost')){Compare-BinaryGameBytes ($Name+'-'+$taskDomain+'-'+$taskFile) (Join-Path $taskOrigin $taskFile) (Join-Path $taskResume $taskFile)}
            }else{
                Confirm-BinaryGame128 (Join-Path $taskResume 'events.tsv')
                Compare-BinaryGameBytes ($Name+'-states') (Join-Path $taskMain 'continuation.tsv') (Join-Path $taskResume 'states.tsv')
                foreach($taskFile in @('events.tsv','final.devhost')){Compare-BinaryGameBytes ($Name+'-'+$taskFile) (Join-Path $taskMain $taskFile) (Join-Path $taskResume $taskFile)}
            }
        }
        $taskResumes.Add([ordered]@{name=$Name;domain=$taskDomain;runtime=$ExpectedRuntime;mainProcessId=$taskMainPid;resumeProcessId=$taskResumeCommand.processId;ticks=$(if($Schema -le 2){$taskGravityGoalTick-$taskGravitySaveTick}else{128});passed=$true;directory=Relative-BinaryGame $taskResume})
    }
}
try{
    [xml]$taskNuget=[IO.File]::ReadAllText((Join-Path $SdkRoot 'NuGet.Config'))
    $taskFeeds=@($taskNuget.SelectNodes('/configuration/packageSources/add'))
    Assert-BinaryGame ($taskNuget.SelectNodes('/configuration/packageSources/clear').Count -eq 1 -and $taskFeeds.Count -eq 1 -and [IO.Path]::GetFullPath([string]$taskFeeds[0].value,$SdkRoot) -ieq (Join-Path $SdkRoot 'packages')) 'SDK NuGet.Config must clear inherited feeds and select only SDK packages.'
    $taskSdkHash=Hash-BinaryGame (Join-Path $SdkRoot 'binary-sdk.json')
    $sdkLayout=Get-Content -LiteralPath (Join-Path $SdkRoot 'binary-sdk.json') -Raw | ConvertFrom-Json
    $null=Invoke-BinaryGame 'sdk-verify-before' $Dotnet @((Join-Path $SdkRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'),'--verify-binary-sdk',$SdkRoot,'--manifest-sha256',$taskSdkHash)
    if(-not $BuildOnly){$taskTape=Write-BinaryGameGravityTape}
    foreach($taskTemplate in $Template){
        $taskGameRoot=Join-Path $OutputDirectory ('games/'+$taskTemplate);$taskGameName='BinaryAcceptanceGame'
        $null=Invoke-BinaryGame ($taskTemplate+'-generate') $taskPwsh @('-NoProfile','-File',(Join-Path $SdkRoot 'new-game.ps1'),'-Template',$taskTemplate,'-Name',$taskGameName,'-OutputDirectory',$taskGameRoot,'-Dotnet',$Dotnet)
        $taskProject=Join-Path $taskGameRoot ($taskGameName+'.csproj')
        $taskManifest=Get-Content -LiteralPath (Join-Path $taskGameRoot 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
        [xml]$taskProjectXml=[IO.File]::ReadAllText($taskProject)
        Assert-BinaryGame ($taskManifest.binarySdk -and $taskManifest.binarySdk.manifestSha256 -ceq $taskSdkHash -and [string]::IsNullOrEmpty($taskManifest.engineRoot) -and @($taskManifest.publicProjectReferences).Count -eq 0 -and $taskProjectXml.SelectNodes('//ProjectReference').Count -eq 0) ('Binary game retained source engine bindings: '+$taskTemplate)
        foreach($taskRuntime in $Runtime){
            $taskName=$taskTemplate+'-'+$taskRuntime;$taskCaseRoot=Join-Path $OutputDirectory ('cases/'+$taskName)
            $null=[IO.Directory]::CreateDirectory($taskCaseRoot)
            $taskProduct=Join-Path $taskCaseRoot 'products';$taskBinlog=Join-Path $taskCaseRoot 'build.binlog'
            $taskBuildCommand=Invoke-BinaryGame ($taskName+'-build') $taskPwsh @('-NoProfile','-File',(Join-Path $SdkRoot 'build-game.ps1'),'-Project',$taskProject,'-Runtime',$taskRuntime,'-OutputDirectory',$taskProduct,'-Dotnet',$Dotnet,'-BinaryLog',$taskBinlog) $taskGameRoot
            Assert-BinaryGame (Test-Path -LiteralPath $taskBinlog -PathType Leaf) ('Build binlog missing: '+$taskName)
            Confirm-BinaryGameGraph $taskName $taskProject $taskRuntime
            $taskProgram=Join-Path $taskProduct ($taskGameName+$(if($taskRuntime -ceq 'NativeAOT'){'.exe'}else{'.dll'}))
            Assert-BinaryGame (Test-Path -LiteralPath $taskProgram -PathType Leaf) ('Standalone game product missing: '+$taskName)
            $taskProductsBefore=@(Get-BinaryGameProducts $taskProduct)
            $taskPrograms[$taskName]=$taskProgram
            if(-not $BuildOnly){$taskCpuExecuted=$true;Invoke-BinaryGameCpu $taskName $taskCaseRoot $taskManifest.schemaVersion $taskRuntime $taskProgram $taskTape}
            $taskProductsAfter=@(Get-BinaryGameProducts $taskProduct)
            Assert-BinaryGame (($taskProductsBefore | ConvertTo-Json -Depth 5 -Compress) -ceq ($taskProductsAfter | ConvertTo-Json -Depth 5 -Compress)) ('Standalone products changed during verification: '+$taskName)
            $taskCases.Add([ordered]@{name=$taskName;template=$taskTemplate;schemaVersion=$taskManifest.schemaVersion;runtime=$taskRuntime;passed=$true;project=Relative-BinaryGame $taskProject;gameManifestSha256=Hash-BinaryGame (Join-Path $taskGameRoot 'game-sdk-manifest.json');buildProcessId=$taskBuildCommand.processId;binlog=Relative-BinaryGame $taskBinlog;binlogSha256=Hash-BinaryGame $taskBinlog;program=Relative-BinaryGame $taskProgram;products=$taskProductsBefore;cpu=$(if(-not $BuildOnly){Relative-BinaryGame $taskRuns[$taskName]}else{$null})})
        }
    }
    if(-not $BuildOnly){
    # Published SDK5 accepts normal for its own continuation; SDK6/7 explicitly
    # accept legacy when restoring SDK5's complete pending owner checkpoint.
    foreach($taskRuntime in $Runtime){foreach($taskTarget in @('physics-mutable-development-legacy-v2','physics-mutable-development')){
        $taskOriginName='physics-mutable-development-legacy-v1-'+$taskRuntime;$taskTargetName=$taskTarget+'-'+$taskRuntime
        if($taskRuns.ContainsKey($taskOriginName) -and $taskPrograms.ContainsKey($taskTargetName)){
            $taskOrigin=$taskRuns[$taskOriginName];$taskResume=Join-Path $OutputDirectory ('legacy-resume/'+$taskTargetName)
            $taskCommand=Run-BinaryGame ($taskTargetName+'-legacy5-resume') $taskPrograms[$taskTargetName] @('--development-resume',(Join-Path $taskOrigin 'pending.devhost'),'--domain','legacy','--output',$taskResume)
            $null=Read-BinaryGameReport ($taskTargetName+'-legacy5-resume') $taskResume $taskRuntime $taskCommand
            $taskOriginPid=$taskMainReports[$taskOriginName].processId
            Assert-BinaryGame ($taskCommand.processId -ne $taskOriginPid) 'Legacy resume reused its producer PID.'
            Confirm-BinaryGame128 (Join-Path $taskResume 'states.tsv');Confirm-BinaryGame128 (Join-Path $taskResume 'events.tsv')
            Compare-BinaryGameBytes ($taskTargetName+'-legacy5-states') (Join-Path $taskOrigin 'continuation.tsv') (Join-Path $taskResume 'states.tsv')
            foreach($taskFile in @('events.tsv','final.devhost')){Compare-BinaryGameBytes ($taskTargetName+'-legacy5-'+$taskFile) (Join-Path $taskOrigin $taskFile) (Join-Path $taskResume $taskFile)}
            $taskResumes.Add([ordered]@{name=$taskTargetName;domain='legacy-sdk5';runtime=$taskRuntime;mainProcessId=$taskOriginPid;resumeProcessId=$taskCommand.processId;ticks=128;passed=$true;directory=Relative-BinaryGame $taskResume})
        }
    }}
    if($Runtime -ccontains 'CoreCLR' -and $Runtime -ccontains 'NativeAOT'){
        foreach($taskTemplate in $Template){
            $taskSchema=($taskCases.ToArray() | Where-Object { $_.template -ceq $taskTemplate } | Select-Object -First 1).schemaVersion
            $taskFiles=switch($taskSchema){
                {$_ -le 2}{@('states.json','save-tick64.json','final-save.json');break}
                3{@('states.tsv','normal-resume.phywalk','stage-resume.phywalk','normal-expected.tsv','stage-expected.tsv','normal-final.phywalk','stage-final.phywalk');break}
                4{@('payload.tsv','states.tsv','normal-resume.devhost','stage-resume.devhost','normal-expected.tsv','stage-expected.tsv','normal-events-expected.bin','stage-events-expected.bin','normal-final.devhost','stage-final.devhost');break}
                8{@('payload.tsv','pending.devhost','states.tsv','events.tsv','events.bin','final.devhost','stage/pending.devhost','stage/states.tsv','stage/events.tsv','stage/events.bin','stage/final.devhost');break}
                default{@('payload.tsv','states.tsv','pending.devhost','continuation.tsv','events.tsv','final.devhost')}
            }
            foreach($taskFile in $taskFiles){Compare-BinaryGameBytes ($taskTemplate+'-cross-runtime-'+$taskFile) (Join-Path $taskRuns[$taskTemplate+'-CoreCLR'] $taskFile) (Join-Path $taskRuns[$taskTemplate+'-NativeAOT'] $taskFile)}
        }
    }
    }
    Assert-BinaryGame ($taskCases.Count -eq $Template.Count*$Runtime.Count) 'Selected binary SDK game matrix is incomplete.'
    $null=Invoke-BinaryGame 'sdk-verify-after' $Dotnet @((Join-Path $SdkRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'),'--verify-binary-sdk',$SdkRoot,'--manifest-sha256',$taskSdkHash)
    $taskCompleted=$true
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    $taskExpectedCases=$Template.Count*$Runtime.Count
    if(($taskCases.Count -ne $taskExpectedCases -or -not $taskCompleted) -and -not $taskFailure){$taskFailure='Selected binary SDK game verification did not complete; partial cases cannot be accepted.'}
    [long]$taskComparedBytes=0;foreach($taskComparison in $taskComparisons){if($taskComparison.passed){$taskComparedBytes+=[long]$taskComparison.bytes}}
    [long]$taskCheckCount=0;foreach($taskReport in $taskReports){$taskCheckCount+=[long]$taskReport.checks}
    $taskScope='Windows x64 standalone binary SDK game compilation and NativeAOT publish for the selected templates and runtimes. Fresh private consumer NuGet cache and local SDK feed, zero engine ProjectReference/Restore project dependencies, evaluated DLL references and game Compile inputs, immutable product hashes. Binlogs retained for separate compiler-graph audit. '
    if(-not $BuildOnly){$taskScope+='CPU complete save/state/event continuations in separate processes and selected Runtime byte comparisons. '}
    else{$taskScope+='BuildOnly covers compilation; standalone CPU acceptance is performed separately. '}
    $taskScope+='Console, GPU, performance, relocation, other Targets and full engine regression acceptance are separate.'
    Write-BinaryGameJson (Join-Path $OutputDirectory 'report.json') ([ordered]@{schemaVersion=1;status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;buildOnly=$BuildOnly.IsPresent;cpuExecuted=$taskCpuExecuted;sdkRoot=$SdkRoot;sdkManifestSha256=$taskSdkHash;templates=$Template;runtimes=$Runtime;expectedCases=$taskExpectedCases;passedCases=$taskCases.Count;fullMatrix=($Template.Count -eq 8 -and $Runtime.Count -eq 2);fullCompileMatrix=($Template.Count -eq 8 -and $Runtime.Count -eq 2 -and $taskCases.Count -eq $taskExpectedCases);consumerNugetPackages=$taskPackages;packageSources='SDK packages only';checks=$taskCheckCount;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();cases=$taskCases.ToArray();graphs=$taskGraphChecks.ToArray();resumes=$taskResumes.ToArray();byteComparisons=$taskComparisons.ToArray();comparisonCount=$taskComparisons.Count;comparedBytes=$taskComparedBytes;gravityTapeSha256=$(if($taskTape -and (Test-Path -LiteralPath $taskTape)){Hash-BinaryGame $taskTape}else{$null});scope=$taskScope})
}
if($taskFailure){throw $taskFailure}
Write-Output ('Standalone binary SDK '+$(if($BuildOnly){'compile'}else{'CPU'})+' acceptance passed: '+$taskCases.Count+' cases; report '+(Join-Path $OutputDirectory 'report.json'))
