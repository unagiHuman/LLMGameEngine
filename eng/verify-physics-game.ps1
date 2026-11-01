#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory,[switch]$Gpu)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if([string]::IsNullOrWhiteSpace($OutputDirectory)){$OutputDirectory='artifacts/physics-game/run-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)}
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskProducts=Join-Path $taskOutput 'products';$taskCliProject=Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskComparisons=[Collections.Generic.List[object]]::new();$taskResumes=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Invoke-Walk([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExit=0){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;expectedExit=$ExpectedExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne$ExpectedExit){throw ($Name+' failed. See '+$Name+'.log')}
}
function Compare-Walk([string]$Name,[string]$Expected,[string]$Actual){
    $taskExpected=[IO.File]::ReadAllBytes($Expected);$taskActual=[IO.File]::ReadAllBytes($Actual)
    if(-not[Linq.Enumerable]::SequenceEqual[byte]($taskExpected,$taskActual)){throw ('Full bytes differ: '+$Name)}
    $taskComparisons.Add([ordered]@{name=$Name;bytes=$taskExpected.Length;sha256=(Get-FileHash -LiteralPath $Expected).Hash.ToLowerInvariant();expected=[IO.Path]::GetRelativePath($taskOutput,$Expected);actual=[IO.Path]::GetRelativePath($taskOutput,$Actual)})
}
function Get-WalkSources {
    $taskPaths=@('Directory.Build.props','global.json','NuGet.Config','spec/physics-walk-game-v1.md','eng/engine.ps1','eng/physics-game.ps1','eng/launch-physics-game.ps1','eng/verify-physics-game.ps1','eng/build-p6-shaders.ps1','eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang')
    $taskSeen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);$taskQueue=[Collections.Generic.Queue[string]]::new();$taskQueue.Enqueue($taskCliProject);$taskQueue.Enqueue((Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'))
    while($taskQueue.Count-gt0){$taskCurrent=$taskQueue.Dequeue();if(-not$taskSeen.Add($taskCurrent)){continue};$taskDirectory=Split-Path $taskCurrent -Parent
        $taskPaths+=@(Get-ChildItem -LiteralPath $taskDirectory -File -Recurse|Where-Object{$_.FullName-notmatch'[\\/](bin|obj)[\\/]'-and($_.Extension-in@('.cs','.csproj')-or$_.Name-like'packages*.lock.json')}|ForEach-Object{[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
        $taskXml=[xml](Get-Content -LiteralPath $taskCurrent -Raw);foreach($taskReference in $taskXml.Project.ItemGroup.ProjectReference){if($taskReference.Include){$taskChild=[IO.Path]::GetFullPath((Join-Path $taskDirectory $taskReference.Include));if(Test-Path -LiteralPath $taskChild){$taskQueue.Enqueue($taskChild)}}}
    }
    $taskPaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/templates/physics-walk') -File|ForEach-Object{[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
    $taskPaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/templates/gravity-gate-development') -File -Recurse|ForEach-Object{[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
    @($taskPaths|Sort-Object -Unique|ForEach-Object{[ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash.ToLowerInvariant()}})
}
$taskBefore=Get-WalkSources;$taskBefore|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'source-before.json')
try{
    foreach($taskTemplateSource in (Get-Content -LiteralPath (Join-Path $taskRoot 'assets/templates/physics-walk/sdk-template.json') -Raw|ConvertFrom-Json).sourceFiles){
        if((Get-FileHash -LiteralPath (Join-Path $taskRoot ('assets/templates/physics-walk/'+$taskTemplateSource))).Hash-cne(Get-FileHash -LiteralPath (Join-Path $taskRoot ('src/Samples.PhysicsWalk/'+$taskTemplateSource.Replace('.template','')))).Hash){throw ('Stale template source: '+$taskTemplateSource)}
    }
    Invoke-Walk 'restore-cli' $taskDotnet @('restore',$taskCliProject,'-r','win-x64','-p:PublishAot=true','--locked-mode','--artifacts-path',$taskProducts)
    $taskCliBuild=Join-Path $taskOutput 'build-cli'
    Invoke-Walk 'build-cli' $taskDotnet @('build',$taskCliProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','--artifacts-path',$taskProducts,'-o',$taskCliBuild)
    $taskCli=Join-Path $taskCliBuild 'Engine.Cli.dll';$taskGenerated=Join-Path $taskOutput 'WalkSdk';$taskLegacy=Join-Path $taskOutput 'LegacySdk'
    Invoke-Walk 'create-sdk' $taskDotnet @($taskCli,'project','create','--name','WalkSdk','--path',$taskGenerated,'--template','PhysicsWalk','--engine-root',$taskRoot)
    Invoke-Walk 'create-legacy-default' $taskDotnet @($taskCli,'project','create','--name','LegacySdk','--path',$taskLegacy,'--engine-root',$taskRoot)
    $taskLegacyManifest=Get-Content -LiteralPath (Join-Path $taskLegacy 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($taskLegacyManifest.schemaVersion-ne2-or$taskLegacyManifest.serializer-cne'Engine.Gameplay.Development.DevelopmentJson.Default.DevRuntimeState'){throw 'Default legacy SDK identity changed.'}
    $taskManifest=Get-Content -LiteralPath (Join-Path $taskGenerated 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($taskManifest.schemaVersion-ne3-or$taskManifest.templateId-cne'physics-walk-v1'-or$taskManifest.serializer-cne'PHYWALK1'-or@($taskManifest.publicProjectReferences).Count-ne6){throw 'New SDK identity mismatch.'}
    foreach($taskFile in $taskManifest.files){if((Get-FileHash -LiteralPath (Join-Path $taskGenerated $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw ('Generated source identity mismatch: '+$taskFile.path)}}
    foreach($taskSource in (Get-Content -LiteralPath (Join-Path $taskRoot 'assets/templates/physics-walk/sdk-template.json') -Raw|ConvertFrom-Json).sourceFiles){$taskExpected=[IO.File]::ReadAllText((Join-Path $taskRoot ('assets/templates/physics-walk/'+$taskSource))).Replace('namespace Samples.PhysicsWalk;','namespace Generated.WalkSdk;');if($taskExpected-cne[IO.File]::ReadAllText((Join-Path $taskGenerated $taskSource.Replace('.template','')))){throw 'SDK must copy each public game source with only namespace replacement.'}}
    Invoke-Walk 'reject-template' $taskDotnet @($taskCli,'project','create','--name','BadSdk','--path',(Join-Path $taskOutput 'bad-sdk'),'--template','Unsupported','--engine-root',$taskRoot) 1
    if(Test-Path -LiteralPath (Join-Path $taskOutput 'bad-sdk')){throw 'Invalid template created destination.'}
    Invoke-Walk 'reject-physics-console-options' $taskDotnet @($taskCli,'project','open','--path',$taskGenerated,'--gpu-game-view','--engine-root',$taskRoot) 1
    $taskShaders=Join-Path $taskOutput 'shaders';if($Gpu){Invoke-Walk 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    foreach($taskProfile in @('Sample','Sdk')){
        $taskProject=if($taskProfile-ceq'Sample'){Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'}else{Join-Path $taskGenerated 'WalkSdk.csproj'}
        $taskRestore=@('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--artifacts-path',$taskProducts);if($taskProfile-ceq'Sample'){$taskRestore+='--locked-mode'}
        Invoke-Walk ('restore-'+$taskProfile) $taskDotnet $taskRestore
        if($taskProfile-ceq'Sdk'){Invoke-Walk 'restore-Sdk-locked' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode','--artifacts-path',$taskProducts)}
        foreach($taskMode in @('CoreCLR','NativeAOT')){
            $taskLabel=$taskProfile+'-'+$taskMode;$taskBuild=Join-Path $taskOutput ('build-'+$taskLabel);$taskName=[IO.Path]::GetFileNameWithoutExtension($taskProject)
            Invoke-Walk ('build-'+$taskLabel) $taskDotnet @($(if($taskMode-ceq'NativeAOT'){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+($taskMode-ceq'NativeAOT').ToString().ToLowerInvariant()),'--artifacts-path',$taskProducts,'-o',$taskBuild)
            $taskExecutable=if($taskMode-ceq'CoreCLR'){$taskDotnet}else{Join-Path $taskBuild ($taskName+'.exe')};[string[]]$taskPrefix=if($taskMode-ceq'CoreCLR'){@((Join-Path $taskBuild ($taskName+'.dll')))}else{@()}
            $taskRun=Join-Path $taskOutput $taskLabel;$taskArgs=@('--verify','--output',$taskRun);if($Gpu){$taskArgs+=@('--gpu','--shaders',(Join-Path $taskShaders 'a'))}
            Invoke-Walk ('run-'+$taskLabel) $taskExecutable ($taskPrefix+$taskArgs)
            $taskReportPath=Join-Path $taskRun 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
            if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks).Count-lt400-or@($taskReport.checks|Where-Object{-not$_.passed}).Count-ne0-or$taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Game report rejected: '+$taskLabel)}
            foreach($taskBuildFile in $taskReport.buildFiles){if((Get-FileHash -LiteralPath (Join-Path $taskBuild $taskBuildFile.path)).Hash.ToLowerInvariant()-cne$taskBuildFile.sha256){throw 'Build identity changed.'}}
            $taskReports.Add([ordered]@{profile=$taskProfile;runtime=$taskMode;checks=@($taskReport.checks).Count;processId=$taskReport.processId;report=[IO.Path]::GetRelativePath($taskOutput,$taskReportPath);sha256=(Get-FileHash -LiteralPath $taskReportPath).Hash.ToLowerInvariant();gpu=$taskReport.gpuStatus})
            foreach($taskDomain in @('normal','stage')){
                $taskResume=Join-Path $taskOutput ($taskLabel+'-'+$taskDomain+'-resume');$taskResumeArgs=@('--resume',(Join-Path $taskRun ($taskDomain+'-resume.phywalk')),'--domain',$taskDomain,'--output',$taskResume)
                Invoke-Walk ('resume-'+$taskLabel+'-'+$taskDomain) $taskExecutable ($taskPrefix+$taskResumeArgs)
                $taskResumeReport=Get-Content -LiteralPath (Join-Path $taskResume 'report.json') -Raw|ConvertFrom-Json
                if($taskResumeReport.status-cne'passed'-or$taskResumeReport.processId-eq$taskReport.processId-or$taskResumeReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or$taskResumeReport.buildHash-cne$taskReport.buildHash-or[IO.File]::ReadAllLines((Join-Path $taskResume 'states.tsv')).Length-ne128){throw 'Separate-process identity / continuation mismatch.'}
                Compare-Walk ($taskLabel+'-'+$taskDomain+'-suffix') (Join-Path $taskRun ($taskDomain+'-expected.tsv')) (Join-Path $taskResume 'states.tsv')
                Compare-Walk ($taskLabel+'-'+$taskDomain+'-final') (Join-Path $taskRun ($taskDomain+'-final.phywalk')) (Join-Path $taskResume 'final.phywalk')
                $taskResumes.Add([ordered]@{profile=$taskProfile;runtime=$taskMode;domain=$taskDomain;mainProcessId=$taskReport.processId;resumeProcessId=$taskResumeReport.processId;ticks=128})
            }
            if($taskLabel-cne'Sample-CoreCLR'){
                foreach($taskFile in @('states.tsv','normal-resume.phywalk','stage-resume.phywalk','normal-final.phywalk','stage-final.phywalk')){Compare-Walk ($taskLabel+'-'+$taskFile) (Join-Path $taskOutput ('Sample-CoreCLR/'+$taskFile)) (Join-Path $taskRun $taskFile)}
                if($Gpu){foreach($taskFile in @('gpu-pending.phywalk','gpu-final.phywalk','final.phywalk','gpu-final.png')){Compare-Walk ($taskLabel+'-'+$taskFile) (Join-Path $taskOutput ('Sample-CoreCLR/'+$taskFile)) (Join-Path $taskRun $taskFile)}}
            }
        }
    }
}catch{$taskFailure=$_.Exception.ToString()}
$taskAfter=Get-WalkSources;$taskAfter|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'source-after.json')
$taskChanges=@(Compare-Object @($taskBefore|ForEach-Object{$_.path+':'+$_.sha256}) @($taskAfter|ForEach-Object{$_.path+':'+$_.sha256}))
if($taskChanges.Count-ne0-and-not$taskFailure){$taskFailure='Source changed during game verification.'}
$taskSummary=[ordered]@{status=$(if($taskFailure){'failed'}else{'passed'});failure=$taskFailure;gpu=$(if($Gpu){'requested-visible'}else{'unverified'});sourceCount=$taskBefore.Count;sourceChanges=$taskChanges;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();resumes=$taskResumes.ToArray();byteComparisons=$taskComparisons.ToArray();scope='Sample and generated SDK v3 Windows CoreCLR/NativeAOT full input/state/save bytes, normal and staged pending separate-PID128Tick; optional actual GPU controls. Legacy default generator retained. Full old suite/fresh clone/CI/G5/other Targets/long-term performance not certified.'}
$taskSummary|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json')
if($taskFailure){Write-Error $taskFailure;exit 1}
Write-Host ('Physics game verification passed: '+$taskOutput)
