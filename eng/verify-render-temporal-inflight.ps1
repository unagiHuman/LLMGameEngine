#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltLiveProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$LiveSourceManifest,
    [ValidateRange(16,240)][int]$Frames=48
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new output directory inside this isolated workspace.'
}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskLiveDll=Join-Path ([IO.Path]::GetFullPath($BuiltLiveProductDirectory,$taskRoot)) 'Engine.GraphicsShowcase.Live.dll'
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if(-not$LiveSourceManifest){$LiveSourceManifest=Join-Path $taskRoot 'assets/showcase/tidal-cove/live-source.json'}
$taskManifest=[IO.Path]::GetFullPath($LiveSourceManifest,$taskRoot)
foreach($taskFile in @($taskDotnet,$taskLiveDll,$taskManifest)){
    if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Required existing file is missing: '+$taskFile)}
}
if(-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'Fixed ShaderDirectory is missing.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskChecks=[Collections.Generic.List[object]]::new()
$taskSummary=[ordered]@{status='running';failure=$null;
    scope='Windows CoreCLR built Live product only, dedicated owner GPU1 versus GPU2 using the same C# source and fixed animationStep 1/60. Four-History sea normal shared display, consumer seq8/final PNG comparison and normal recovery. No extra producer Draw for Capture. This short ordered comparison is not proof of scheduled/completed intermediate state, failed GPU guard recovery, Reset, Reload, Console asynchronous IPC, parallel GPU shading, physical scanout, stable60, NativeAOT, SDK or other Target support. Profiling is disabled; host receipts are not GPU-only time.';
    liveProduct=$taskLiveDll;liveSha256=(Get-FileHash -LiteralPath $taskLiveDll).Hash.ToLowerInvariant();
    liveSourceManifest=$taskManifest;shaderDirectory=$taskShaders;frames=$Frames;runs=@();captures=@();checks=$taskChecks}
function Save-TemporalSummary{
    [IO.File]::WriteAllText((Join-Path $taskOutput 'summary.json'),($taskSummary|ConvertTo-Json -Depth 18)+"`n",[Text.UTF8Encoding]::new($false))
}
function Assert-Temporal([string]$Name,[bool]$Passed,[string]$Detail){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;detail=$Detail})
    if(-not$Passed){throw ('Temporal in-flight verification failed: '+$Name+'; '+$Detail)}
}
function Invoke-TemporalLive([string]$Mode,[int]$Capacity){
    $taskRunDirectory=Join-Path $taskOutput $Mode
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskDotnet)
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskRoot
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskArguments=@($taskLiveDll,'graphics-showcase','--engine-root',$taskRoot,'--shaders',$taskShaders,
        '--watch','--live-source',$taskManifest,'--output',$taskRunDirectory,'--frames',[string]$Frames,
        '--animation-step','0.016666666666666666','--save-pipeline','false')
    foreach($taskArgument in $taskArguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskStart.Environment['ENGINE_SHOWCASE_RENDER_THREAD']='1'
    $taskStart.Environment['ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT']=[string]$Capacity
    $taskStart.Environment['ENGINE_SHOWCASE_PIPELINED_PRESENT']='1'
    $taskStart.Environment['ENGINE_SHOWCASE_FRAME_TIMINGS']='1'
    foreach($taskVariable in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_SHOWCASE_LEGACY_SCENE_INPUT',
        'ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION','ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS',
        'ENGINE_RENDER_LEGACY_SHARED_COPY','ENGINE_RENDER_LEGACY_CPU_PREPARATION')){[void]$taskStart.Environment.Remove($taskVariable)}
    $taskStart.Environment['DOTNET_CLI_HOME']=Join-Path $taskRoot '.cache/dotnet-home'
    $taskStart.Environment['NUGET_PACKAGES']=Join-Path $taskRoot '.cache/nuget/packages'
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart;$taskCreatedProcessId=0
    try{
        if(-not$taskProcess.Start()){throw 'Built Live product did not start.'}
        $taskCreatedProcessId=$taskProcess.Id
        $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        $taskTimedOut=-not$taskProcess.WaitForExit(600000)
        if($taskTimedOut){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)}
        $taskStem=Join-Path $taskOutput $Mode
        [IO.File]::WriteAllText($taskStem+'.stdout.log',$taskStdout.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($taskStem+'.stderr.log',$taskStderr.GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))
        $taskLaunch=[ordered]@{processId=$taskCreatedProcessId;exitCode=$taskProcess.ExitCode;timedOut=$taskTimedOut;arguments=$taskArguments}
        [IO.File]::WriteAllText($taskStem+'.process.json',($taskLaunch|ConvertTo-Json -Depth 5)+"`n",[Text.UTF8Encoding]::new($false))
        if($taskTimedOut-or$taskProcess.ExitCode-ne0){throw ('Built Live failed; original output is retained: '+$taskStem)}
        return $taskLaunch
    }finally{
        if($taskCreatedProcessId-gt0-and-not$taskProcess.HasExited){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)}
        $taskProcess.Dispose()
    }
}
function Read-TemporalLive([string]$Mode,[int]$Capacity){
    $taskRunDirectory=Join-Path $taskOutput $Mode;$taskLivePath=Join-Path $taskRunDirectory 'live.json'
    $taskLive=Get-Content -LiteralPath $taskLivePath -Raw|ConvertFrom-Json
    Assert-Temporal ($Mode+'-closed') ($taskLive.status-eq'closed'-and-not$taskLive.failure-and-not$taskLive.cleanupFailure) 'Clean bounded Live close without execution or cleanup errors.'
    Assert-Temporal ($Mode+'-all-frames') ($taskLive.frames-eq$Frames-and$taskLive.completedGpuFrames-eq$Frames-and$taskLive.present.presentCount-eq$Frames-and$taskLive.present.lastSequence-eq$Frames) 'Every requested frame has completed and reached its shared Present receipt.'
    Assert-Temporal ($Mode+'-fixed-four-history-source') (@($taskLive.reloads).Count-eq1-and$taskLive.reloads[0].applied-and$taskLive.reloads[0].historyCount-eq4-and$taskLive.revision-eq1-and[Math]::Abs($taskLive.animationStepSeconds-(1.0/60))-lt1e-7-and$taskLive.captureEveryFrames-eq0) 'One unchanged C# declaration, four History resources, fixed Time and only two diagnostic consumer captures.'
    Assert-Temporal ($Mode+'-camera-and-time-updates') ($taskLive.cameraChangedFrames-eq($Frames-1)-and$taskLive.parameterUpdates-ge$Frames) 'Moving Camera and per-frame public numeric updates exercise the animated declaration.'
    Assert-Temporal ($Mode+'-history-final-state') (@($taskLive.finalHistoryGenerations).Count-eq4-and@($taskLive.finalHistoryFrames).Count-eq4-and@($taskLive.finalHistoryFrames|Where-Object{$_-le0}).Count-eq0) 'All four completed histories have final generations and nonempty accepted frame state.'
    Assert-Temporal ($Mode+'-normal-image-transfer-zero') ($taskLive.present.imageReadbackBytes-eq0-and$taskLive.present.cpuImageTransferBytes-eq0) 'Normal shared display transfers no image; explicit diagnostics are separate.'
    Assert-Temporal ($Mode+'-actual-no-profile') (-not$taskLive.gpuProfilingEnabled) 'Actual renderer flag is false; profiling environment was removed from the child.'
    Assert-Temporal ($Mode+'-dedicated-closed-owner') ($null-ne$taskLive.renderThread-and$taskLive.renderThread.ownerThreadId-gt0-and$taskLive.renderThread.ownerThreadId-ne$taskLive.mainThreadId-and$taskLive.renderThread.closed-and-not$taskLive.renderThread.terminalFailure-and$taskLive.renderThread.queuedFrames-eq0-and$taskLive.renderThread.activeFrames-eq0-and$taskLive.renderThread.queuedControls-eq0-and$taskLive.renderThread.activeControls-eq0) 'Owner differs from caller and all commands have drained before termination.'
    Assert-Temporal ($Mode+'-cpu-bound') ($taskLive.maximumPendingFrames-eq2-and$taskLive.peakPendingFrames-ge1-and$taskLive.peakPendingFrames-le2) 'Accepted producer/presentation work remains bounded by two.'
    Assert-Temporal ($Mode+'-gpu-capacity') ($null-ne$taskLive.gpuInFlight-and$taskLive.gpuInFlight.capacity-eq$Capacity-and$taskLive.gpuInFlight.pending-eq0) 'The requested native capacity is observed after completion.'
    Assert-Temporal ($Mode+'-final-temporal-completed') ($null-ne$taskLive.gpuTemporal-and$taskLive.gpuTemporal.pending-eq0-and$taskLive.gpuTemporal.scheduledHistoryFrames-eq$taskLive.gpuTemporal.completedHistoryFrames-and$taskLive.gpuTemporal.scheduledMotionFrames-eq$taskLive.gpuTemporal.completedMotionFrames-and$taskLive.gpuTemporal.completedHistoryFrames-gt0) 'Final non-draining observation has no pending frame and scheduled/completed temporal work agrees.'
    if($Capacity-eq2){Assert-Temporal ($Mode+'-two-native-submissions') ($taskLive.gpuInFlight.peakPending-eq2-and$taskLive.gpuInFlight.submissionsBeforeFirstCompletion-ge2-and$taskLive.gpuInFlight.submittedFrames-eq$Frames-and$taskLive.gpuInFlight.completedFrames-eq$Frames) 'Two native submissions precede first CPU completion adoption; this does not prove physically unfinished Fence or parallel shading.'}
    Assert-Temporal ($Mode+'-bounded-frame-observations') ($taskLive.frameTimingFrequency-gt0-and@($taskLive.frameTimings).Count-eq$Frames-and@($taskLive.frameTimings.sequence|Sort-Object -Unique).Count-eq$Frames) 'One bounded scalar timing observation exists for each completed frame.'
    if($Capacity-eq2){
        $taskTemporalReceipts=@($taskLive.frameTimings.temporal)
        Assert-Temporal ($Mode+'-successful-temporal-receipts') ($taskTemporalReceipts.Count-eq$Frames-and@($taskTemporalReceipts|Where-Object{$null-eq$_-or$_.pending-lt0-or$_.pending-gt2-or$_.completedHistoryFrames-gt$_.scheduledHistoryFrames-or$_.completedMotionFrames-gt$_.scheduledMotionFrames}).Count-eq0) 'Every successful GPU2 ticket carries an owned temporal receipt; scheduled values are never less than completed values.'
        Assert-Temporal ($Mode+'-scheduled-not-completed-receipt') (@($taskTemporalReceipts|Where-Object{$_.pending-gt0-and$_.scheduledHistoryFrames-gt$_.completedHistoryFrames}).Count-gt0) 'A successful receipt observes a later scheduled history frame still pending CPU adoption. This is not proof that its physical GPU Fence was unfinished.'
    }
    $taskNative=@($taskLive.discoveryTeardown)+@($taskLive.producerTeardowns)
    Assert-Temporal ($Mode+'-native-recovery') ($null-ne$taskLive.discoveryTeardown-and@($taskLive.producerTeardowns).Count-ge1-and@($taskNative|Where-Object{$null-eq$_-or$_.live-ne0-or$_.allocationBytes-ne0-or$_.created-ne$_.destroyed-or$_.submittedSerial-ne$_.completedSerial}).Count-eq0-and-not$taskLive.producerRecoverySkipped-and$null-eq$taskLive.unrecoveredProducerResources-and@($taskLive.unrecoveredCandidateResources).Count-eq0) 'Every recorded producer/discovery owner is recovered; observations are not summed as independent lifetimes.'
    Assert-Temporal ($Mode+'-sharing-recovery') (@($taskLive.sharingTeardowns).Count-ge1-and@($taskLive.sharingTeardowns|Where-Object{$_.outstandingSlots-ne0-or$_.exportHandlesOpened-ne$_.exportHandlesClosed-or$_.processHandlesOpened-ne$_.processHandlesClosed-or$_.remoteHandlesDuplicated-ne($_.remoteHandlesAdopted+$_.remoteHandlesRevoked)}).Count-eq0-and$null-eq$taskLive.unrecoveredSharing-and@($taskLive.unrecoveredCandidateSharing).Count-eq0) 'Exact sharing slots and all observed NT/export handles are reclaimed.'
    Assert-Temporal ($Mode+'-consumer-recovery') ($taskLive.consumerExitConfirmed-and$null-ne$taskLive.consumerTeardown-and$taskLive.consumerTeardown.live-eq0-and$taskLive.consumerTeardown.allocationBytes-eq0-and$taskLive.consumerTeardown.created-eq$taskLive.consumerTeardown.destroyed-and$taskLive.consumerTeardown.ntHandlesOpened-eq$taskLive.consumerTeardown.ntHandlesClosed-and$taskLive.consumerTeardown.deviceDestroyed) 'Consumer exits and releases its native resources and imported handles.'
    Assert-Temporal ($Mode+'-alc-recovery') ($taskLive.retiredContexts-ge1-and$taskLive.liveRetiredContexts-eq0) 'Retired C# authoring context has no remaining live ALC.'
    $taskFirst=Join-Path $taskRunDirectory 'consumer/aureole-8.png';$taskLast=[IO.Path]::GetFullPath([string]$taskLive.capturePath)
    Assert-Temporal ($Mode+'-capture-files') ((Test-Path -LiteralPath $taskFirst -PathType Leaf)-and(Test-Path -LiteralPath $taskLast -PathType Leaf)-and$taskLast.StartsWith($taskRunDirectory+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-and[IO.Path]::GetFileName($taskLast)-eq('aureole-'+$Frames+'.png')) 'Seq8 and final captures come from the shared consumer without producer redraw.'
    $taskMemory=[ordered]@{scope='Raw teardown receipts; per-owner native peak is not process-simultaneous allocation or public logical budget.';discovery=$taskLive.discoveryTeardown;producers=$taskLive.producerTeardowns;sharing=$taskLive.sharingTeardowns;consumer=$taskLive.consumerTeardown}
    $taskMemoryPath=Join-Path $taskRunDirectory 'memory-observations.json'
    [IO.File]::WriteAllText($taskMemoryPath,($taskMemory|ConvertTo-Json -Depth 10)+"`n",[Text.UTF8Encoding]::new($false))
    return [ordered]@{mode=$Mode;report=$taskLivePath;sourceSha256=$taskLive.reloads[0].sourceSha256;frames=$taskLive.frames;
        historyGenerations=$taskLive.finalHistoryGenerations;historyFrames=$taskLive.finalHistoryFrames;
        gpuInFlight=$taskLive.gpuInFlight;gpuTemporal=$taskLive.gpuTemporal;renderThread=$taskLive.renderThread;firstCapture=$taskFirst;lastCapture=$taskLast;rawMemory=$taskMemoryPath}
}
try{
    Save-TemporalSummary
    foreach($taskCapacity in @(1,2)){
        $taskMode='gpu'+$taskCapacity
        $taskLaunch=Invoke-TemporalLive $taskMode $taskCapacity
        $taskRun=Read-TemporalLive $taskMode $taskCapacity;$taskRun.launch=$taskLaunch
        $taskSummary.runs+=@($taskRun);Save-TemporalSummary
    }
    Assert-Temporal 'same-source' (@($taskSummary.runs.sourceSha256|Sort-Object -Unique).Count-eq1) 'Both modes compiled the same C# source fingerprint.'
    $taskBaseline=$taskSummary.runs[0];$taskCompared=$taskSummary.runs[1]
    foreach($taskState in @('historyGenerations','historyFrames')){
        Assert-Temporal ('same-final-'+$taskState) ([Collections.StructuralComparisons]::StructuralEqualityComparer.Equals([long[]]$taskBaseline[$taskState],[long[]]$taskCompared[$taskState])) 'GPU1 and GPU2 completed History generations and frame counts agree.'
    }
    foreach($taskState in @('completedHistoryFrames','historyGeneration','completedTick','completedMotionFrames')){
        Assert-Temporal ('same-final-temporal-'+$taskState) ($taskBaseline.gpuTemporal.$taskState-eq$taskCompared.gpuTemporal.$taskState) 'GPU1 and GPU2 final completed temporal state agrees. Tick is the declared scene binding value, not the live sequence.'
    }
    foreach($taskCapture in @('firstCapture','lastCapture')){
        $taskBaselineBytes=[IO.File]::ReadAllBytes($taskBaseline[$taskCapture]);$taskComparedBytes=[IO.File]::ReadAllBytes($taskCompared[$taskCapture])
        $taskEqual=[Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($taskBaselineBytes,$taskComparedBytes)
        Assert-Temporal ('same-png-bytes-'+$taskCapture) $taskEqual 'Identical fixed-input published PNG bytes with single versus two GPU frame capacity.'
        $taskSummary.captures+=@([ordered]@{capture=$taskCapture;baseline=$taskBaseline[$taskCapture];compared=$taskCompared[$taskCapture];bytes=$taskBaselineBytes.Length;equal=$taskEqual;sha256=(Get-FileHash -LiteralPath $taskBaseline[$taskCapture]).Hash.ToLowerInvariant()})
    }
    $taskSummary.status='passed';Save-TemporalSummary
    Write-Output ('passed '+(Join-Path $taskOutput 'summary.json'))
}catch{
    $taskSummary.status='failed';$taskSummary.failure=$_.Exception.ToString();Save-TemporalSummary;throw
}
