#Requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory,[switch]$Gpu,[switch]$GpuOnly)
$ErrorActionPreference='Stop'
if($GpuOnly-and-not$Gpu){throw '-GpuOnly requires -Gpu.'}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if([string]::IsNullOrWhiteSpace($OutputDirectory)){$OutputDirectory='artifacts/physics-lab/run-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)}
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Verification requires a new output directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskProject=Join-Path $taskRoot 'src/Engine.Physics.Lab/Engine.Physics.Lab.csproj'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http';$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch';$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
$taskCommands=[Collections.Generic.List[object]]::new();$taskReports=[Collections.Generic.List[object]]::new();$taskFailure=$null
$taskComparisons=[Collections.Generic.List[object]]::new();$taskResumes=[Collections.Generic.List[object]]::new()
function Get-LabSources {
    $taskPaths=@('Directory.Build.props','global.json','NuGet.Config','eng/physics-lab.ps1','eng/verify-physics-lab.ps1','eng/build-p6-shaders.ps1','eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang','spec/physics-activity-lab-v3.md','spec/physics-joint-ccd-v4.md','spec/physics-static-mesh-v5.md','spec/physics-mesh-ccd-v6.md','spec/physics-query-filter-v7.md','spec/physics-kinematic-v8.md','spec/physics-controller-v9.md')
    $taskPaths+=@('spec/physics-session-v10.md','spec/physics-session-lab-v10.md','spec/physics-mutable-session-v12.md','spec/physics-mutable-development-v1.md','src/Samples.PhysicsMutable/MutableGame.cs','src/Samples.PhysicsMutable/MutableScene.cs','eng/WindowsSdk/WindowsSdk.csproj','eng/WindowsSdk/packages.lock.json')
    foreach($taskDirectory in @('src/Engine.Core','src/Engine.Contracts','src/Engine.Physics','src/Engine.Physics.Session','src/Engine.Physics.Lab','src/Engine.Simulation','src/Engine.Development','src/Engine.Rendering','src/Engine.Rendering.Vulkan')) {
        $taskPaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot $taskDirectory) -File -Recurse | Where-Object {$_.FullName-notmatch'[\\/](bin|obj)[\\/]'-and($_.Extension-in@('.cs','.csproj')-or$_.Name-eq'packages.lock.json')} | ForEach-Object {[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
    }
    @($taskPaths|Sort-Object -Unique|ForEach-Object {[ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash.ToLowerInvariant()}})
}
function Compare-LabBytes([string]$Name,[string]$Expected,[string]$Actual){
    $taskExpected=[IO.File]::ReadAllBytes($Expected);$taskActual=[IO.File]::ReadAllBytes($Actual)
    if(-not[Linq.Enumerable]::SequenceEqual[byte]($taskExpected,$taskActual)){throw ('Full bytes differ: '+$Name)}
    $taskComparisons.Add([ordered]@{name=$Name;bytes=$taskExpected.Length;sha256=(Get-FileHash -LiteralPath $Expected).Hash.ToLowerInvariant();expected=[IO.Path]::GetRelativePath($taskOutput,$Expected);actual=[IO.Path]::GetRelativePath($taskOutput,$Actual)})
}
$taskBefore=Get-LabSources;$taskBefore|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'source-before.json')
function Invoke-Lab([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{$taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode;[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),$taskStdout.GetAwaiter().GetResult()+$taskStderr.GetAwaiter().GetResult())}finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;processId=$taskPid;exitCode=$taskExit;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ($Name+' failed; see '+(Join-Path $taskOutput ($Name+'.log')))}
}
try{
    $taskShaders=Join-Path $taskOutput 'shaders'
    if($Gpu){Invoke-Lab 'shaders' 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-p6-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    foreach($taskMode in @('CoreCLR','NativeAOT')){
        $taskProduct=Join-Path $taskOutput ('build-'+$taskMode)
        $taskArtifacts=Join-Path $taskOutput ('obj-'+$taskMode)
        $taskNative=$taskMode-ceq'NativeAOT';$taskAot=$taskNative.ToString().ToLowerInvariant()
        $taskPrivate=@('-p:RestorePackagesWithLockFile=false','-p:RestoreLockedMode=false',('-p:NuGetLockFilePath='+(Join-Path $taskArtifacts 'unused-private.lock.json')))
        Invoke-Lab ('restore-'+$taskMode) $taskDotnet (@('restore',$taskProject,'-r','win-x64',('-p:PublishAot='+$taskAot),'-p:NuGetAudit=false','--source',$env:NUGET_PACKAGES,'--artifacts-path',$taskArtifacts)+$taskPrivate)
        $taskArgs=@($(if($taskNative){'publish'}else{'build'}),$taskProject,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$taskAot),'--artifacts-path',$taskArtifacts,'-o',$taskProduct)+$taskPrivate
        Invoke-Lab ('build-'+$taskMode) $taskDotnet $taskArgs
        $taskRun=Join-Path $taskOutput $taskMode;$taskRunArgs=@($(if($GpuOnly){'--gpu-smoke'}else{'--verify'}),'--output',$taskRun)
        if($Gpu){$taskRunArgs+=@('--gpu','--shaders',(Join-Path $taskShaders 'a'))}
        if($taskMode-ceq'CoreCLR'){Invoke-Lab ('run-'+$taskMode) $taskDotnet (@((Join-Path $taskProduct 'Engine.Physics.Lab.dll'))+$taskRunArgs)}else{Invoke-Lab ('run-'+$taskMode) (Join-Path $taskProduct 'Engine.Physics.Lab.exe') $taskRunArgs}
        $taskReportPath=Join-Path $taskRun 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
        if($taskReport.status-cne'passed'-or$taskReport.runtime-cne$taskMode-or@($taskReport.checks).Count-eq0-or@($taskReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$Gpu-and$taskReport.gpuStatus-cne'passed'){throw ('Lab report rejected: '+$taskMode)}
        if($GpuOnly-and@($taskReport.checks).Count-ne4){throw 'GPU-only smoke must report exactly its four actual GPU checks.'}
        if($taskReport.processId-ne$taskCommands[$taskCommands.Count-1].processId){throw 'Lab child identity mismatch.'}
        foreach($taskFile in $taskReport.buildFiles){if((Get-FileHash -LiteralPath (Join-Path $taskProduct $taskFile.path)).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw ('Build identity differs: '+$taskFile.path)}}
        $taskReports.Add([ordered]@{runtime=$taskMode;checks=@($taskReport.checks).Count;report=[IO.Path]::GetRelativePath($taskOutput,$taskReportPath);sha256=(Get-FileHash -LiteralPath $taskReportPath).Hash.ToLowerInvariant();gpu=$taskReport.gpuStatus})
        if($GpuOnly){continue}
        $taskMainPid=$taskReport.processId
        foreach($taskDomain in @('entity','entity-stage')){
            $taskResume=Join-Path $taskOutput ($taskMode+'-'+$taskDomain+'-resume')
            $taskResumeArgs=@('--resume-entity',(Join-Path $taskRun ($taskDomain+'-resume.phylab')),'--output',$taskResume)
            if($taskMode-ceq'CoreCLR'){Invoke-Lab ('resume-'+$taskMode+'-'+$taskDomain) $taskDotnet (@((Join-Path $taskProduct 'Engine.Physics.Lab.dll'))+$taskResumeArgs)}else{Invoke-Lab ('resume-'+$taskMode+'-'+$taskDomain) (Join-Path $taskProduct 'Engine.Physics.Lab.exe') $taskResumeArgs}
            $taskResumeReportPath=Join-Path $taskResume 'report.json';$taskResumeReport=Get-Content -LiteralPath $taskResumeReportPath -Raw|ConvertFrom-Json
            if($taskResumeReport.status-cne'passed'-or$taskResumeReport.runtime-cne$taskMode-or$taskResumeReport.processId-eq$taskMainPid-or$taskResumeReport.processId-ne$taskCommands[$taskCommands.Count-1].processId-or$taskResumeReport.buildHash-cne$taskReport.buildHash-or@($taskResumeReport.checks).Count-ne1-or@($taskResumeReport.checks|Where-Object{-not $_.passed}).Count-ne0-or$taskResumeReport.gpuStatus-cne'unverified'){throw ('Entity resume report rejected: '+$taskMode+'/'+$taskDomain)}
            if([IO.File]::ReadAllLines((Join-Path $taskResume 'states.tsv')).Length-ne128){throw 'Entity resume must contain 128 complete State/event rows.'}
            Compare-LabBytes ($taskMode+'-'+$taskDomain+'-suffix') (Join-Path $taskRun ($taskDomain+'-resume-expected.tsv')) (Join-Path $taskResume 'states.tsv')
            Compare-LabBytes ($taskMode+'-'+$taskDomain+'-final') (Join-Path $taskRun ($taskDomain+'-resume-final.phylab')) (Join-Path $taskResume 'final.phylab')
            $taskResumes.Add([ordered]@{runtime=$taskMode;domain=$taskDomain;mainProcessId=$taskMainPid;resumeProcessId=$taskResumeReport.processId;ticks=128;report=[IO.Path]::GetRelativePath($taskOutput,$taskResumeReportPath);sha256=(Get-FileHash -LiteralPath $taskResumeReportPath).Hash.ToLowerInvariant()})
        }
    }
    if($GpuOnly){
        Compare-LabBytes 'CoreCLR-NativeAOT-GUI-pending-save' (Join-Path $taskOutput 'CoreCLR/session.phylab') (Join-Path $taskOutput 'NativeAOT/session.phylab')
        Compare-LabBytes 'CoreCLR-NativeAOT-GUI-final-full-save' (Join-Path $taskOutput 'CoreCLR/gpu-session.phylab') (Join-Path $taskOutput 'NativeAOT/gpu-session.phylab')
    }else{
        Compare-LabBytes 'CoreCLR-NativeAOT-full-state-events' (Join-Path $taskOutput 'CoreCLR/states.tsv') (Join-Path $taskOutput 'NativeAOT/states.tsv')
        foreach($taskDomain in @('entity','entity-stage')){foreach($taskSuffix in @('resume.phylab','resume-final.phylab')){Compare-LabBytes ('CoreCLR-NativeAOT-'+$taskDomain+'-'+$taskSuffix) (Join-Path $taskOutput ('CoreCLR/'+$taskDomain+'-'+$taskSuffix)) (Join-Path $taskOutput ('NativeAOT/'+$taskDomain+'-'+$taskSuffix))}}
    }
}catch{$taskFailure=$_.Exception.Message}
$taskAfter=Get-LabSources;$taskAfter|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskOutput 'source-after.json')
$taskChanged=@(Compare-Object ($taskBefore|ForEach-Object {$_.path+':'+$_.sha256}) ($taskAfter|ForEach-Object {$_.path+':'+$_.sha256}))
if($taskChanged.Count-ne0-and$null-eq$taskFailure){$taskFailure='Source changed during Lab verification.'}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;gpu=$(if($Gpu){'requested-visible'}else{'unverified'});gpuOnly=$GpuOnly.IsPresent;sourceCount=$taskBefore.Count;sourceChanges=$taskChanged;commands=$taskCommands.ToArray();reports=$taskReports.ToArray();resumes=$taskResumes.ToArray();comparisons=$taskComparisons.ToArray();scope=$(if($GpuOnly){'Windows x64 actual visible Vulkan/Win32 GPU-only smoke and GUI pending/final full-save parity. No CPU fixture/resume rerun, direct Present/frame-rate/G5, other Targets, whole old regressions, clone/CI certification.'}else{'Windows x64 CPU Entity Session pending/staged 128Tick separate-PID Replay and optional actual visible Vulkan/Win32 smoke; fixed old ten-scenario raw prefix. No physical Present/frame-rate/G5, other Targets, whole old regressions, fresh clone or CI certification.'})}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Physics Lab verification passed: '+$taskOutput)
