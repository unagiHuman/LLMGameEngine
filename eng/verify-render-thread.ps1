#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltProbeProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$BuiltLiveProductDirectory,
    [string]$ShaderDirectory,
    [string]$LiveSourceManifest,
    [ValidateRange(16,600)][int]$Frames=96,
    [switch]$Gpu,
    [switch]$GpuInFlight
)
$ErrorActionPreference='Stop'
if($GpuInFlight-and-not$Gpu){throw 'GpuInFlight requires Gpu.'}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new output directory inside this workspace.'
}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProbeProduct=[IO.Path]::GetFullPath($BuiltProbeProductDirectory,$taskRoot)
$taskProbeDll=Join-Path $taskProbeProduct 'Engine.Rendering.PipelineProbe.dll'
if(-not(Test-Path -LiteralPath $taskDotnet -PathType Leaf)-or-not(Test-Path -LiteralPath $taskProbeDll -PathType Leaf)){
    throw 'A built CoreCLR PipelineProbe product and the workspace dotnet runtime are required. This helper never builds.'
}
if($Gpu){
    if([string]::IsNullOrWhiteSpace($BuiltLiveProductDirectory)-or[string]::IsNullOrWhiteSpace($ShaderDirectory)){throw 'Gpu requires BuiltLiveProductDirectory and fixed ShaderDirectory.'}
    $taskLiveProduct=[IO.Path]::GetFullPath($BuiltLiveProductDirectory,$taskRoot)
    $taskLiveDll=Join-Path $taskLiveProduct 'Engine.GraphicsShowcase.Live.dll'
    $taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
    if(-not(Test-Path -LiteralPath $taskLiveDll -PathType Leaf)-or-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'Built Live product or ShaderDirectory is missing.'}
    $taskGenerateStateless=$GpuInFlight-and[string]::IsNullOrWhiteSpace($LiveSourceManifest)
    if($taskGenerateStateless){
        $taskManifest=Join-Path $taskOutput 'stateless/live-source.json'
        $taskTemplate=Join-Path $PSScriptRoot 'fixtures/render-thread-stateless-live.cs.txt'
        if(-not(Test-Path -LiteralPath $taskTemplate -PathType Leaf)){throw 'Stateless fixture source template is missing.'}
    }else{
        if(-not $LiveSourceManifest){$LiveSourceManifest=Join-Path $taskRoot 'assets/showcase/tidal-cove/live-source.json'}
        $taskManifest=[IO.Path]::GetFullPath($LiveSourceManifest,$taskRoot)
        if(-not(Test-Path -LiteralPath $taskManifest -PathType Leaf)){throw 'LiveSourceManifest is missing.'}
    }
    foreach($taskContractDll in @('Engine.Rendering.dll','Engine.Rendering.Vulkan.dll')){
        $taskProbeContract=Join-Path $taskProbeProduct $taskContractDll;$taskLiveContract=Join-Path $taskLiveProduct $taskContractDll
        if(-not(Test-Path -LiteralPath $taskProbeContract -PathType Leaf)-or-not(Test-Path -LiteralPath $taskLiveContract -PathType Leaf)){
            throw ('Probe and Live products must contain identical '+$taskContractDll+'.')
        }
        if((Get-FileHash -LiteralPath $taskProbeContract).Hash -ne (Get-FileHash -LiteralPath $taskLiveContract).Hash){
            throw ('Probe and Live products must contain identical '+$taskContractDll+'.')
        }
    }
}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
if($Gpu-and$taskGenerateStateless){
    $taskPrivateSource=Split-Path $taskManifest -Parent;[IO.Directory]::CreateDirectory($taskPrivateSource)|Out-Null
    [IO.File]::Copy($taskTemplate,(Join-Path $taskPrivateSource 'Scene.cs'))
    [IO.File]::WriteAllText($taskManifest,([ordered]@{type='RenderThread.Fixtures.StatelessLiveModule';files=@('Scene.cs')}|ConvertTo-Json)+"`n",[Text.UTF8Encoding]::new($false))
}
$taskChecks=[Collections.Generic.List[object]]::new()
$taskSummary=[ordered]@{
    status='running';failure=$null
    scope='Built CoreCLR products only. CPU uses the production lane with fake resources. Optional GPU compares the same live C# scene at fixed animationStep 1/60, producer 1920x1080 and scaled shared Present. Normal display transfer excludes the two explicit diagnostic captures. Optional two-GPU-frame mode is stateless fused Deferred+Post only; History, Motion, generated Geometry, retained cache and profiling remain explicit rejections. Native Submit count before first CPU completion adoption does not establish parallel GPU shading or physically unfinished first Fence. Host timings include CPU work and Fence wait; GPU query profiling is disabled. This short ordered comparison is not stable 60 FPS, physical scanout, GPU-only timing, Reload, NativeAOT or other Target certification. Run order and driver/cook cache warming can affect differences.'
    probeProduct=$taskProbeProduct;probeSha256=(Get-FileHash -LiteralPath $taskProbeDll).Hash.ToLowerInvariant()
    cpuReport=(Join-Path $taskOutput 'cpu.json');frames=$Frames;gpuRequested=[bool]$Gpu;gpuInFlightRequested=[bool]$GpuInFlight
    liveProduct=$(if($Gpu){$taskLiveProduct}else{$null});liveSha256=$(if($Gpu){(Get-FileHash -LiteralPath $taskLiveDll).Hash.ToLowerInvariant()}else{$null})
    liveSourceManifest=$(if($Gpu){$taskManifest}else{$null});shaderDirectory=$(if($Gpu){$taskShaders}else{$null})
    runs=@();captures=@();checks=$taskChecks
}
function Save-RenderThreadSummary {
    [IO.File]::WriteAllText((Join-Path $taskOutput 'summary.json'),($taskSummary|ConvertTo-Json -Depth 24)+"`n",[Text.UTF8Encoding]::new($false))
}
function Assert-RenderThread([string]$Name,[bool]$Passed,[string]$Detail){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;detail=$Detail})
    if(-not $Passed){throw ('Render thread verification failed: '+$Name+'; '+$Detail)}
}
function Invoke-RenderThreadProduct([string[]]$Arguments,[string]$LogStem,[hashtable]$EnvironmentValues){
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskDotnet)
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskRoot
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskStart.Environment['DOTNET_CLI_HOME']=Join-Path $taskRoot '.cache/dotnet-home'
    $taskStart.Environment['NUGET_PACKAGES']=Join-Path $taskRoot '.cache/nuget/packages'
    foreach($taskVariable in $EnvironmentValues.Keys){
        if($null-eq$EnvironmentValues[$taskVariable]){[void]$taskStart.Environment.Remove($taskVariable)}
        else{$taskStart.Environment[$taskVariable]=[string]$EnvironmentValues[$taskVariable]}
    }
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart
    $taskTimedOut=$false;$taskCreatedProcessId=0
    try{
        if(-not$taskProcess.Start()){throw 'Product process did not start.'}
        $taskCreatedProcessId=$taskProcess.Id
        $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not$taskProcess.WaitForExit(600000)){
            $taskTimedOut=$true
            # This Process object is the product launched by this helper; only its own child tree is stopped.
            $taskProcess.Kill($true)
            if(-not$taskProcess.WaitForExit(10000)){throw ('Created product did not terminate: '+$taskCreatedProcessId)}
        }
        [IO.File]::WriteAllText($LogStem+'.stdout.log',$taskStdout.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($LogStem+'.stderr.log',$taskStderr.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
        $taskLaunch=[ordered]@{processId=$taskCreatedProcessId;exitCode=$taskProcess.ExitCode;timedOut=$taskTimedOut;arguments=$Arguments}
        [IO.File]::WriteAllText($LogStem+'.process.json',($taskLaunch|ConvertTo-Json -Depth 5)+"`n",[Text.UTF8Encoding]::new($false))
        if($taskTimedOut){throw ('Created product timed out; original logs retained: '+$LogStem)}
        if($taskProcess.ExitCode-ne0){throw ('Built product failed; original logs retained: '+$LogStem)}
        return $taskLaunch
    }finally{
        if($taskCreatedProcessId-gt0-and-not$taskProcess.HasExited){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)}
        $taskProcess.Dispose()
    }
}
function Get-RenderThreadStats([object[]]$Values){
    $taskSorted=@($Values|Sort-Object)
    if($taskSorted.Count-eq0){return [ordered]@{count=0;mean=$null;p50=$null;p95=$null;maximum=$null}}
    return [ordered]@{count=$taskSorted.Count;mean=($taskSorted|Measure-Object -Average).Average;p50=$taskSorted[[Math]::Ceiling($taskSorted.Count*.5)-1];p95=$taskSorted[[Math]::Ceiling($taskSorted.Count*.95)-1];maximum=$taskSorted[-1]}
}
function Get-RenderThreadHostMetrics($Report){
    $taskFrequency=[double]$Report.frameTimingFrequency
    $taskWarm=@($Report.frameTimings|Where-Object{-not$_.capture-and$_.sequence-ge16})
    $taskIntervals=[Collections.Generic.List[double]]::new()
    $taskOverlaps=0;$taskPrevious=$null
    foreach($taskFrame in $Report.frameTimings){
        if($null-ne$taskPrevious-and-not$taskFrame.capture-and-not$taskPrevious.capture-and$taskPrevious.sequence-ge16){
            $taskIntervals.Add(($taskFrame.presentReplyReadCompleteTicks-$taskPrevious.presentReplyReadCompleteTicks)*1000/$taskFrequency)
            if($taskFrame.inputReadyTicks-lt$taskPrevious.drawCompleteTicks){$taskOverlaps++}
        }
        $taskPrevious=$taskFrame
    }
    $taskTotalMilliseconds=($taskIntervals|Measure-Object -Sum).Sum
    return [ordered]@{
        scope='Warm sequence >=16 and explicit Capture frames excluded. Caller loop-to-input-ready includes queue/Present backpressure and polling before authoring; it is not isolated Scene preparation time. Owner execution includes CPU validation/upload and GPU Fence wait. Adjacent reply intervals are host protocol receipts, not scanout. Count may be zero at the minimum 16 frames.'
        callerLoopToInputReadyMilliseconds=(Get-RenderThreadStats @($taskWarm|ForEach-Object{($_.inputReadyTicks-$_.loopStartTicks)*1000/$taskFrequency}))
        ownerQueueMilliseconds=(Get-RenderThreadStats @($taskWarm|ForEach-Object{($_.renderStartedTicks-$_.enqueuedTicks)*1000/$taskFrequency}))
        ownerExecutionMilliseconds=(Get-RenderThreadStats @($taskWarm|ForEach-Object{($_.drawCompleteTicks-$_.renderStartedTicks)*1000/$taskFrequency}))
        inputToFenceMilliseconds=(Get-RenderThreadStats @($taskWarm|ForEach-Object{($_.drawCompleteTicks-$_.inputReadyTicks)*1000/$taskFrequency}))
        hostReplyIntervalsMilliseconds=(Get-RenderThreadStats @($taskIntervals))
        hostReplyThroughputPerSecond=$(if($taskTotalMilliseconds-gt0){$taskIntervals.Count*1000/$taskTotalMilliseconds}else{$null})
        hostReplyIntervalsOver16Point667Milliseconds=@($taskIntervals|Where-Object{$_-gt(1000/60)}).Count
        callerInputCompletedBeforePreviousFenceCount=$taskOverlaps
    }
}
function Read-RenderThreadLiveResult([string]$RunDirectory,[string]$Mode){
    $taskLivePath=Join-Path $RunDirectory 'live.json'
    if(-not(Test-Path -LiteralPath $taskLivePath -PathType Leaf)){throw ('Missing Live report: '+$taskLivePath)}
    $taskLive=Get-Content -LiteralPath $taskLivePath -Raw|ConvertFrom-Json
    $taskMode=$Mode;$taskThreadMode=$Mode-ne'inline'
    Assert-RenderThread ($taskMode+'-closed') ($taskLive.status-eq'closed'-and-not$taskLive.failure-and-not$taskLive.cleanupFailure) 'Clean bounded Live close, without execution or cleanup errors.'
    Assert-RenderThread ($taskMode+'-frames') ($taskLive.frames-eq$Frames-and$taskLive.completedGpuFrames-eq$Frames-and$taskLive.present.presentCount-eq$Frames-and$taskLive.present.lastSequence-eq$Frames) 'Every requested frame reached its GPU completion and successful/suboptimal shared Present receipt.'
    Assert-RenderThread ($taskMode+'-fixed-inputs') (@($taskLive.reloads).Count-eq1-and$taskLive.reloads[0].applied-and$taskLive.revision-eq1-and[Math]::Abs($taskLive.animationStepSeconds-(1.0/60))-lt1e-7-and$taskLive.captureEveryFrames-eq0) 'One unchanged C# scene and fixed animation step; only seq8 and final diagnostic captures.'
    Assert-RenderThread ($taskMode+'-no-profile') (-not$taskLive.gpuProfilingEnabled) 'Actual renderer profiling flag is false; ENGINE_GPU_PROFILE_DIRECTORY was removed from child environment.'
    Assert-RenderThread ($taskMode+'-normal-display-transfer-zero') ($taskLive.present.imageReadbackBytes-eq0-and$taskLive.present.cpuImageTransferBytes-eq0) 'Normal Present image transfer is zero. Each successful producer frame also enforces LIVE_NORMAL_READBACK internally; explicit captures are separate.'
    Assert-RenderThread ($taskMode+'-two-pending-bound') ($taskLive.maximumPendingFrames-eq2-and$taskLive.peakPendingFrames-ge1-and$taskLive.peakPendingFrames-le2) 'Active draw and pending presentation pressure remain bounded by two frames.'
    Assert-RenderThread ($taskMode+'-frame-observation') ($taskLive.frameTimingFrequency-gt0-and@($taskLive.frameTimings).Count-eq$Frames-and(@($taskLive.frameTimings.sequence|Sort-Object -Unique).Count-eq$Frames)) 'Each completed frame has one bounded scalar host timing observation.'
    if($taskThreadMode){
        Assert-RenderThread ($taskMode+'-distinct-owner-closed') ($null-ne$taskLive.renderThread-and$taskLive.renderThread.ownerThreadId-gt0-and$taskLive.renderThread.ownerThreadId-ne$taskLive.mainThreadId-and$taskLive.renderThread.closed-and-not$taskLive.renderThread.terminalFailure-and$taskLive.renderThread.queuedFrames-eq0-and$taskLive.renderThread.activeFrames-eq0-and$taskLive.renderThread.queuedControls-eq0-and$taskLive.renderThread.activeControls-eq0) 'Render owner differs from caller and has drained frames/control and terminated.'
    }else{
        Assert-RenderThread 'inline-comparison-mode' ($null-eq$taskLive.renderThread-and$taskLive.presentationSchedulingMode-eq'fifo-two-synchronous-gpu-draw') 'Comparison uses identical FIFO presentation while executing GPU work on the caller.'
    }
    if($Mode-eq'gpu-inflight'){
        $taskGpuFlight=$taskLive.gpuInFlight
        Assert-RenderThread 'gpu-inflight-native-two-submissions' ($null-ne$taskGpuFlight-and$taskGpuFlight.capacity-eq2-and$taskGpuFlight.peakPending-eq2-and$taskGpuFlight.pending-eq0-and$taskGpuFlight.submissionsBeforeFirstCompletion-ge2-and$taskGpuFlight.submittedFrames-eq$Frames-and$taskGpuFlight.completedFrames-eq$Frames) 'Two native queue submissions precede the first CPU completion adoption, distinct per-frame resources are bounded, and all frames complete before recovery. No parallel shading or physical Fence timing claim.'
        Assert-RenderThread 'gpu-inflight-stateless-fixture' ($taskLive.reloads[0].historyCount-eq0-and$taskLive.parameterUpdates-ge$Frames-and$taskLive.cameraChangedFrames-eq($Frames-1)) 'The representative pipeline has no History and changes Camera/World/UI plus two Color Uniforms every frame.'
    }
    Assert-RenderThread ($taskMode+'-alc-recovery') ($taskLive.liveRetiredContexts-eq0-and$taskLive.retiredContexts-ge1) 'Retired C# module contexts have no remaining live ALC.'
    $taskNative=@($taskLive.discoveryTeardown)+@($taskLive.producerTeardowns)
    Assert-RenderThread ($taskMode+'-native-recovery') ($null-ne$taskLive.discoveryTeardown-and@($taskLive.producerTeardowns).Count-ge1-and@($taskNative|Where-Object{$null-eq$_-or$_.live-ne0-or$_.allocationBytes-ne0-or$_.created-ne$_.destroyed-or$_.submittedSerial-ne$_.completedSerial}).Count-eq0-and-not$taskLive.producerRecoverySkipped-and$null-eq$taskLive.unrecoveredProducerResources-and@($taskLive.unrecoveredCandidateResources).Count-eq0) 'All observed producer/discovery owners are recovered; receipts are not summed as independent lifetimes.'
    Assert-RenderThread ($taskMode+'-sharing-recovery') (@($taskLive.sharingTeardowns).Count-ge1-and@($taskLive.sharingTeardowns|Where-Object{$_.outstandingSlots-ne0-or$_.exportHandlesOpened-ne$_.exportHandlesClosed-or$_.processHandlesOpened-ne$_.processHandlesClosed-or$_.remoteHandlesDuplicated-ne($_.remoteHandlesAdopted+$_.remoteHandlesRevoked)}).Count-eq0-and$null-eq$taskLive.unrecoveredSharing-and@($taskLive.unrecoveredCandidateSharing).Count-eq0) 'Exact sharing handles and all frame slots have been released.'
    Assert-RenderThread ($taskMode+'-consumer-recovery') ($taskLive.consumerExitConfirmed-and$null-ne$taskLive.consumerTeardown-and$taskLive.consumerTeardown.live-eq0-and$taskLive.consumerTeardown.allocationBytes-eq0-and$taskLive.consumerTeardown.created-eq$taskLive.consumerTeardown.destroyed-and$taskLive.consumerTeardown.ntHandlesOpened-eq$taskLive.consumerTeardown.ntHandlesClosed-and$taskLive.consumerTeardown.deviceDestroyed) 'Consumer exited and released its recorded native allocation and imported NT handles.'
    $taskFirstCapture=Join-Path $RunDirectory 'consumer/aureole-8.png'
    $taskLastCapture=[IO.Path]::GetFullPath([string]$taskLive.capturePath)
    Assert-RenderThread ($taskMode+'-capture-files') ((Test-Path -LiteralPath $taskFirstCapture -PathType Leaf)-and(Test-Path -LiteralPath $taskLastCapture -PathType Leaf)-and$taskLastCapture.StartsWith($RunDirectory+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and[IO.Path]::GetFileName($taskLastCapture)-eq('aureole-'+$Frames+'.png')) 'Seq8 and final CapturePath are explicit producer-resolution PNG artifacts inside this run.'
    $taskMemory=[ordered]@{scope='Raw renderer accounting at teardown; producer peak is per owner, not simultaneous process or driver GPU allocation.';discovery=$taskLive.discoveryTeardown;producers=$taskLive.producerTeardowns;sharing=$taskLive.sharingTeardowns;consumer=$taskLive.consumerTeardown}
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'memory-observations.json'),($taskMemory|ConvertTo-Json -Depth 12)+"`n",[Text.UTF8Encoding]::new($false))
    return [ordered]@{mode=$taskMode;report=$taskLivePath;sourceSha256=$taskLive.reloads[0].sourceSha256;renderThread=$taskLive.renderThread;gpuInFlight=$taskLive.gpuInFlight;mainThreadId=$taskLive.mainThreadId;frames=$taskLive.frames;peakPendingFrames=$taskLive.peakPendingFrames;hostMetrics=(Get-RenderThreadHostMetrics $taskLive);rawMemory=(Join-Path $RunDirectory 'memory-observations.json');firstCapture=$taskFirstCapture;lastCapture=$taskLastCapture}
}
try{
    Save-RenderThreadSummary
    try{
        $taskCpuLaunch=Invoke-RenderThreadProduct @($taskProbeDll,'render-thread-api-probe') (Join-Path $taskOutput 'cpu') @{'ENGINE_GPU_PROFILE_DIRECTORY'=$null}
    }finally{
        if(Test-Path -LiteralPath (Join-Path $taskOutput 'cpu.stdout.log') -PathType Leaf){
            [IO.File]::Copy((Join-Path $taskOutput 'cpu.stdout.log'),$taskSummary.cpuReport)
        }
    }
    $taskCpu=Get-Content -LiteralPath $taskSummary.cpuReport -Raw|ConvertFrom-Json
    Assert-RenderThread 'cpu-production-lane' ($taskCpu.status-eq'passed'-and$taskCpu.gpuStatus-eq'not-requested'-and@($taskCpu.checks).Count-ge23-and@($taskCpu.checks|Where-Object{-not$_.passed}).Count-eq0) 'Production lane ownership, pressure, FIFO, terminal tickets, recovery and immutable inputs verified without GPU.'
    if($Gpu){
        $taskModes=@('inline','threaded');if($GpuInFlight){$taskModes+=@('gpu-inflight')}
        foreach($taskMode in $taskModes){
            $taskRunDirectory=Join-Path $taskOutput $taskMode
            $taskArguments=@($taskLiveDll,'graphics-showcase','--engine-root',$taskRoot,'--shaders',$taskShaders,'--watch','--live-source',$taskManifest,'--output',$taskRunDirectory,'--frames',[string]$Frames,'--animation-step','0.016666666666666666','--save-pipeline','false')
            $taskRunEnvironment=@{'ENGINE_GPU_PROFILE_DIRECTORY'=$null;'ENGINE_SHOWCASE_FRAME_TIMINGS'='1';'ENGINE_SHOWCASE_PIPELINED_PRESENT'='1';'ENGINE_SHOWCASE_RENDER_THREAD'=$(if($taskMode-ne'inline'){'1'}else{'0'});'ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT'=$(if($taskMode-eq'gpu-inflight'){'2'}else{'1'});'ENGINE_SHOWCASE_LEGACY_SCENE_INPUT'=$null;'ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION'=$null;'ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS'=$null}
            $taskLaunch=Invoke-RenderThreadProduct $taskArguments (Join-Path $taskOutput $taskMode) $taskRunEnvironment
            $taskRun=Read-RenderThreadLiveResult $taskRunDirectory $taskMode;$taskRun.launch=$taskLaunch
            $taskSummary.runs+=@($taskRun);Save-RenderThreadSummary
        }
        Assert-RenderThread 'same-source-comparison' (@($taskSummary.runs.sourceSha256|Sort-Object -Unique).Count-eq1) 'All modes compiled the same source fingerprint.'
        foreach($taskComparedRun in $taskSummary.runs|Select-Object -Skip 1){
            foreach($taskCapture in @('firstCapture','lastCapture')){
                $taskInlinePath=$taskSummary.runs[0][$taskCapture];$taskComparedPath=$taskComparedRun[$taskCapture]
                $taskInlineBytes=[IO.File]::ReadAllBytes($taskInlinePath);$taskComparedBytes=[IO.File]::ReadAllBytes($taskComparedPath)
                $taskEqual=[Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($taskInlineBytes,$taskComparedBytes)
                Assert-RenderThread ('same-png-bytes-'+$taskComparedRun.mode+'-'+$taskCapture) $taskEqual 'Identical fixed-animation seq8/final output with synchronous and dedicated-owner execution.'
                $taskSummary.captures+=@([ordered]@{capture=$taskCapture;mode=$taskComparedRun.mode;inline=$taskInlinePath;compared=$taskComparedPath;bytes=$taskInlineBytes.Length;equal=$taskEqual;sha256=(Get-FileHash -LiteralPath $taskInlinePath).Hash.ToLowerInvariant()})
            }
        }
    }
    $taskSummary.status='passed';Save-RenderThreadSummary
    Write-Output ('Render thread verification passed: '+(Join-Path $taskOutput 'summary.json'))
}catch{
    $taskSummary.status='failed';$taskSummary.failure=$_.Exception.ToString();Save-RenderThreadSummary;throw
}
