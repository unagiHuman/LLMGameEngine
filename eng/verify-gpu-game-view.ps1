#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[switch]$Gpu,[switch]$SdkV2,[switch]$Performance,[string]$Pipeline)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'A new workspace output directory is required.'}
if($Performance-and-not$Gpu){throw '-Performance requires -Gpu.'}
$taskPipeline=$null
if($Pipeline){$taskPipeline=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Pipeline)){$Pipeline}else{Join-Path $taskRoot $Pipeline}));if(-not(Test-Path -LiteralPath $taskPipeline -PathType Leaf)){throw 'The optional Pipeline must be an existing DPV1 file.'}}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$taskPwsh=(Get-Command pwsh).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new();$taskFailure=$null;$taskRevision=$null;$taskPipelineHash=$null
function Confirm-GpuView([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw ('GPU Game View check failed: '+$Name)}}
function Read-GpuViewJson([string]$Path){Confirm-GpuView ('evidence-'+[IO.Path]::GetRelativePath($taskOutput,$Path)) (Test-Path -LiteralPath $Path -PathType Leaf);Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json}
function Invoke-GpuView([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Running '+$Name)
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    $taskInfo.Environment['NuGetAudit']='false';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskInfo.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
    foreach($taskArgument in $Arguments){$taskInfo.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskWatch=[Diagnostics.Stopwatch]::StartNew();$taskTimeout=$false
    try{
        $taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not$taskProcess.WaitForExit(900000)){$taskTimeout=$true;$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskExit=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskStdout.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;timedOut=$taskTimeout;wallMilliseconds=$taskWatch.Elapsed.TotalMilliseconds})
    Confirm-GpuView ($Name+'-exit') (-not$taskTimeout-and$taskExit-eq0);$taskPid
}
function Build-GpuView([string]$Name,[string]$Project,[string]$Runtime,[switch]$Development){
    $taskAot=($Runtime-ceq'NativeAOT').ToString().ToLowerInvariant();$taskProperties=@('-r','win-x64',('-p:PublishAot='+$taskAot))
    if($Development){$taskProperties+=@('-p:EnableGameDevelopment=true')}
    # Non-development locks include the AOT toolchain even for CoreCLR builds.
    $taskRestoreProperties=@('-r','win-x64','-p:PublishAot=true');if($Development){$taskRestoreProperties=$taskProperties}
    $null=Invoke-GpuView ($Name+'-restore') $taskDotnet (@('restore',$Project)+$taskRestoreProperties+@('--locked-mode','-p:NuGetAudit=false'))
    $taskProducts=Join-Path $taskOutput ('build-'+$Name);$taskVerb='build';if($Runtime-ceq'NativeAOT'){$taskVerb='publish'}
    $null=Invoke-GpuView ($Name+'-build') $taskDotnet (@($taskVerb,$Project,'-c','Release','--no-restore')+$taskProperties+@('-o',$taskProducts));$taskProducts
}
function Confirm-GpuViewProducer([string]$Name,[string]$Directory,[int]$ProducerPid){
    $taskDispose=Read-GpuViewJson (Join-Path $Directory 'renderer-dispose.json')
    Confirm-GpuView ($Name+'-normal-dispose') ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-eq$true-and$taskDispose.deviceWaitIdleResult-eq0)
    $taskRetirements=@(Read-GpuViewJson (Join-Path $Directory 'renderer-retirements.json'))
    Confirm-GpuView ($Name+'-all-renderer-retirements') ($taskRetirements.Count-ge2-and@($taskRetirements|Where-Object{$_.processId-ne$ProducerPid-or$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.poisoned-or$_.resources.created-ne$_.resources.destroyed-or$_.deviceDestroyed-ne$true-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
    Confirm-GpuView ($Name+'-gpu-display-retired') (@($taskRetirements|Where-Object{$_.reason-ceq'gpu-display-disconnect'}).Count-ge1)
    $taskHandleFiles=@(Get-ChildItem -LiteralPath $Directory -File -Filter 'gpu-producer-handles-*.json')
    Confirm-GpuView ($Name+'-native-handle-evidence') ($taskHandleFiles.Count-ge1)
    foreach($taskHandleFile in $taskHandleFiles){
        $taskHandles=Read-GpuViewJson $taskHandleFile.FullName
        Confirm-GpuView ($Name+'-'+$taskHandleFile.BaseName+'-closed') ($null-eq$taskHandles.connectionId-and$taskHandles.slotCount-eq0-and$taskHandles.outstandingSlots-eq0-and$taskHandles.exportHandlesOpened-ge9-and$taskHandles.exportHandlesOpened-eq$taskHandles.exportHandlesClosed-and$taskHandles.processHandlesOpened-ge1-and$taskHandles.processHandlesOpened-eq$taskHandles.processHandlesClosed-and$taskHandles.remoteHandlesDuplicated-ge9-and$taskHandles.remoteHandlesDuplicated-eq($taskHandles.remoteHandlesAdopted+$taskHandles.remoteHandlesRevoked))
    }
    [ordered]@{renderers=$taskRetirements.Count;handleReports=$taskHandleFiles.Count}
}
try{
    if($taskPipeline){
        $taskBytes=[IO.File]::ReadAllBytes($taskPipeline);Confirm-GpuView 'optional-pipeline-dpv1-bounded' ($taskBytes.Length-ge4-and$taskBytes.Length-le524288-and[Text.Encoding]::ASCII.GetString($taskBytes,0,4)-ceq'DPV1')
        $taskPipelineHash=(Get-FileHash -LiteralPath $taskPipeline).Hash.ToLowerInvariant()
    }
    $taskHead=@(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    Confirm-GpuView 'actual-source-revision' ($LASTEXITCODE-eq0-and$taskHead.Count-eq1-and$taskHead[0]-match'^[0-9a-f]{40}$');$taskRevision=$taskHead[0].Trim()
    $taskShaders=Join-Path $taskOutput 'shaders';$taskDevShaders=Join-Path $taskOutput 'development-shaders'
    $null=Invoke-GpuView 'fixed-pipeline-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)
    $null=Invoke-GpuView 'fixed-development-shaders' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-development-shaders.ps1'),'-OutputDirectory',$taskDevShaders)
    $taskProbe=Build-GpuView 'gameplay-probe' (Join-Path $taskRoot 'src/Engine.Gameplay.Probe/Engine.Gameplay.Probe.csproj') 'CoreCLR'
    $taskInputs=Join-Path $taskOutput 'input-fixtures'
    $null=Invoke-GpuView 'input-fixtures' $taskDotnet @((Join-Path $taskProbe 'Engine.Gameplay.Probe.dll'),'--suite',(Join-Path $taskRoot 'tests/p6/fixtures-v1.json'),'--details',(Join-Path $taskRoot 'tests/p6/contract-details-v1.json'),'--output',$taskInputs)
    $taskInput=Join-Path $taskInputs 'input-open.json';Confirm-GpuView 'input-fixture-exists' (Test-Path -LiteralPath $taskInput -PathType Leaf)
    $taskConsole=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj';$taskSample=Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj';$taskProducts=@{}
    $taskProducts['CoreCLR']=Build-GpuView 'console-CoreCLR' $taskConsole 'CoreCLR' -Development
    $null=Invoke-GpuView 'locked-windows-sdk' $taskDotnet @('restore',(Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'),'--locked-mode','-p:NuGetAudit=false')
    $taskProducts['NativeAOT']=Build-GpuView 'console-NativeAOT' $taskConsole 'NativeAOT' -Development
    $taskGames=[Collections.Generic.List[object]]::new();$taskGames.Add(@{name='sample-CoreCLR';runtime='CoreCLR';project=$taskSample});$taskGames.Add(@{name='sample-NativeAOT';runtime='NativeAOT';project=$taskSample})
    if($SdkV2){
        $taskGenerator=Build-GpuView 'sdk-generator' (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj') 'CoreCLR';$taskGenerated=Join-Path $taskOutput 'sdk-v2-project'
        $null=Invoke-GpuView 'generate-sdk-v2' $taskDotnet @((Join-Path $taskGenerator 'Engine.Gameplay.SdkGenerator.dll'),'--template',(Join-Path $taskRoot 'assets/templates/gravity-gate-development'),'--engineRoot',$taskRoot,'--name','GpuViewGate','--output',$taskGenerated)
        $taskGeneratedProject=Join-Path $taskGenerated 'GpuViewGate.csproj';$taskSdkProperties=@('-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:NuGetAudit=false')
        $null=Invoke-GpuView 'sdk-first-lock' $taskDotnet (@('restore',$taskGeneratedProject)+$taskSdkProperties+@('--force-evaluate'))
        $null=Invoke-GpuView 'sdk-locked-restore' $taskDotnet (@('restore',$taskGeneratedProject)+$taskSdkProperties+@('--locked-mode'))
        Confirm-GpuView 'sdk-v2-gpu-template-propagated' ((Get-Content -LiteralPath (Join-Path $taskGenerated 'DevelopmentGpuPresentation.cs') -Raw).Contains('IDevGpuPresentationProvider',[StringComparison]::Ordinal))
        $taskGames.Add(@{name='sdk-v2-CoreCLR';runtime='CoreCLR';project=$taskGeneratedProject})
    }
    if($Gpu){
        # GPU and shared obj/build work remain sequential across runtimes and generated games.
        foreach($taskGame in $taskGames){
            $taskDriver=$taskProducts[$taskGame.runtime];$taskHost=$taskDotnet;$taskPrefix=@((Join-Path $taskDriver 'Engine.DebugConsole.dll'))
            if($taskGame.runtime-ceq'NativeAOT'){$taskHost=Join-Path $taskDriver 'Engine.DebugConsole.exe';$taskPrefix=@()}
            $taskRun=Join-Path $taskOutput ('gpu-'+$taskGame.name);$taskProbeFlag='--gpu-game-view-probe';$taskMeasure=$Performance-and$taskGame.name-ceq'sample-CoreCLR'
            if($taskMeasure){$taskProbeFlag='--gpu-game-view-performance'}
            $taskArguments=$taskPrefix+@('--game-development',$taskProbeFlag,'--root',$taskRoot,'--dotnet',$taskDotnet,'--project',$taskGame.project,'--runtime',$taskGame.runtime,'--input',$taskInput,'--shaders',(Join-Path $taskShaders 'a'),'--development-shaders',(Join-Path $taskDevShaders 'a'),'--output',$taskRun,'--source-revision',$taskRevision)
            if($taskPipeline){$taskArguments+=@('--pipeline',$taskPipeline)}
            $taskPid=Invoke-GpuView ('gpu-'+$taskGame.name) $taskHost $taskArguments
            $taskReport=Read-GpuViewJson (Join-Path $taskRun 'report.json')
            Confirm-GpuView ($taskGame.name+'-console-report') ($taskReport.status-ceq'passed'-and$taskReport.consoleProcessId-eq$taskPid-and$taskReport.runtime-ceq$taskGame.runtime-and$taskReport.gpu-eq$true-and@($taskReport.checks).Count-gt0-and@($taskReport.checks|Where-Object{$_.passed-ne$true}).Count-eq0)
            $taskConsumers=@(Read-GpuViewJson (Join-Path $taskRun 'gpu-consumer-retirements.json'));Confirm-GpuView ($taskGame.name+'-consumer-reconnections') ($taskConsumers.Count-ge4)
            $taskUuid=$taskConsumers[0].observation.deviceUuid;$taskDriverUuid=$taskConsumers[0].observation.driverUuid
            foreach($taskConsumer in $taskConsumers){
                $taskResource=$taskConsumer.resources;$taskObservation=$taskConsumer.observation
                Confirm-GpuView ($taskGame.name+'-consumer-'+$taskConsumer.connectionId) ($taskConsumer.producerProcessId-gt0-and$taskConsumer.producerProcessId-ne$taskPid-and$taskResource.live-eq0-and$taskResource.allocationBytes-eq0-and$taskResource.created-gt0-and$taskResource.created-eq$taskResource.destroyed-and$taskResource.deviceDestroyed-eq$true-and$taskResource.idleResult-eq0-and$taskResource.ntHandlesOpened-ge9-and$taskResource.ntHandlesOpened-eq$taskResource.ntHandlesClosed-and$taskObservation.presentCount-gt0-and$taskObservation.presentFenceWaits-eq$taskObservation.presentCount-and$taskObservation.imageReadbackBytes-eq0-and$taskObservation.cpuImageTransferBytes-eq0-and$taskObservation.deviceUuid-ceq$taskUuid-and$taskObservation.driverUuid-ceq$taskDriverUuid-and$taskUuid-match'^[0-9a-f]{32}$'-and$taskDriverUuid-match'^[0-9a-f]{32}$'-and-not[string]::IsNullOrEmpty($taskObservation.presentFenceExtension))
            }
            $taskConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');$taskNormal=0;$taskKilled=0;$taskRendererCount=0;$taskHandleCount=0;$taskShutdowns=[Collections.Generic.List[object]]::new()
            foreach($taskConnection in $taskConnections){
                $taskShutdown=Read-GpuViewJson (Join-Path $taskConnection.FullName 'shutdown.json')
                Confirm-GpuView ($taskGame.name+'-'+$taskConnection.Name+'-process-exited') ($taskShutdown.exited-eq$true-and$taskShutdown.processId-gt0-and$taskShutdown.processId-ne$taskPid-and$taskShutdown.completed-ge$taskShutdown.started)
                if($taskShutdown.operation-ceq'kill or disconnected'){
                    $taskKilled++;$taskShutdowns.Add([ordered]@{connection=$taskConnection.Name;processId=$taskShutdown.processId;cleanup='OS process termination; native Dispose of killed Runner is unverified';exitCode=$taskShutdown.exitCode})
                }else{
                    Confirm-GpuView ($taskGame.name+'-'+$taskConnection.Name+'-graceful-exit') ($taskShutdown.operation-ceq'graceful exit'-and$taskShutdown.exitCode-eq0)
                    $taskNormal++;$taskCounts=Confirm-GpuViewProducer ($taskGame.name+'-'+$taskConnection.Name) (Join-Path $taskConnection.FullName 'runner/renderer-evidence') $taskShutdown.processId;$taskRendererCount+=$taskCounts.renderers;$taskHandleCount+=$taskCounts.handleReports
                    $taskShutdowns.Add([ordered]@{connection=$taskConnection.Name;processId=$taskShutdown.processId;cleanup='native resources and NT handles reclaimed';exitCode=$taskShutdown.exitCode})
                }
            }
            Confirm-GpuView ($taskGame.name+'-normal-and-killed-runners') ($taskNormal-ge2-and$taskKilled-eq1)
            $taskPerformance=$null
            if($taskMeasure){
                $taskPerformance=Read-GpuViewJson (Join-Path $taskRun 'gpu-performance.json')
                Confirm-GpuView ($taskGame.name+'-continuous-present-no-image-transfer') ($taskPerformance.runtime-ceq'CoreCLR'-and$taskPerformance.warmupSeconds-eq5-and$taskPerformance.measuredSeconds-eq55-and$taskPerformance.actualSeconds-ge54-and$taskPerformance.presents-gt0-and$taskPerformance.ticks-gt0-and$taskPerformance.imageReadbackBytes-eq0-and$taskPerformance.cpuImageTransferBytes-eq0-and$taskPerformance.diagnosticBytes-eq0)
                Write-Host ('Actual Present/s: '+$taskPerformance.presentsPerSecond+'; 60 target met: '+$taskPerformance.target60Met)
            }
            $taskCases.Add([ordered]@{name=('gpu-'+$taskGame.name);runtime=$taskGame.runtime;gpu=$true;checks=@($taskReport.checks).Count;consumerRetirements=$taskConsumers.Count;normalProducerRenderers=$taskRendererCount;normalProducerHandleReports=$taskHandleCount;shutdowns=$taskShutdowns.ToArray();performance=$taskPerformance;report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskRun 'report.json'))})
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;sourceRevision=$taskRevision;gpu=$(if($Gpu){'requested'}else{'unverified'});sdkV2=$SdkV2.IsPresent;performance=$Performance.IsPresent;pipeline=$taskPipeline;pipelineSha256=$taskPipelineHash;nugetAudit='offline/unverified (disabled for this run; dependency locks preserved)';commands=$taskCommands.ToArray();checks=$taskChecks.ToArray();cases=$taskCases.ToArray();scope='Windows x64 same-GPU cross-process Game View; actual swapchain Present, 1920x1080, zero normal image readback/CPU image transfer, resize/reload/restart and explicit diagnostic capture. Intentional killed Runner uses OS process termination, not native Dispose certification. 60 Present/s is measured only with -Performance; target failure remains backlog. No physical scanout, other targets/GPUs, SDK NativeAOT, full legacy regression, fresh clone, hosted CI or formal acceptance.'}|ConvertTo-Json -Depth 30|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('GPU Game View verification passed: '+$taskOutput)
