#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltLiveProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$LiveSourceManifest,
    [ValidateRange(120,15000)][int]$Frames=6000,
    [ValidateRange(8,1000)][int]$Warmup=120
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside the isolated workspace.'}
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProducts=[IO.Path]::GetFullPath($BuiltLiveProductDirectory,$taskRoot)
$taskLive=Join-Path $taskProducts 'Engine.GraphicsShowcase.Live.dll'
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
if(-not$LiveSourceManifest){$LiveSourceManifest=Join-Path $taskRoot 'assets/showcase/tidal-cove/live-source.json'}
$taskManifest=[IO.Path]::GetFullPath($LiveSourceManifest,$taskRoot)
foreach($taskFile in @($taskDotnet,$taskLive,$taskManifest)){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing fixed input: '+$taskFile)}}
if(-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'Missing fixed shader directory.'}
$taskTotal=$Warmup+$Frames+1
if($taskTotal-gt16384){throw 'The full run must fit the explicit bounded 16384 scalar observations.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskProductHashes=@(Get-ChildItem -LiteralPath $taskProducts -File|Where-Object Extension -In @('.dll','.json')|Sort-Object Name|ForEach-Object{[ordered]@{name=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})
$taskChecks=[Collections.Generic.List[object]]::new()
$taskSummary=[ordered]@{status='running';failure=$null;scope='Windows CoreCLR fixed Live product, GPU2, CPU Jobs0, owned immutable Mesh reuse enabled in both modes, true NoProfile, fixed animationStep 1/60, 1080p producer / existing synchronous1440x810 scaled consumer. Legacy frame relay then direct publication, same source/product. Bounded CPU scalar timestamps; no GPU query, extra readback or per-frame file writes. Notification/admission/publication/Main-adoption intervals are host observations, not GPU stage time or physical scanout. Publication timestamp precedes TrySetResult and does not certify its return. Capture and adjacent intervals excluded. Percentiles use nearest rank.';frames=$Frames;warmup=$Warmup;totalFrames=$taskTotal;measuredFirst=$Warmup+1;measuredLast=$Warmup+$Frames;products=$taskProductHashes;sourceManifest=$taskManifest;shaderDirectory=$taskShaders;runs=@();captures=@();checks=$taskChecks}
function Save-TailSummary{[IO.File]::WriteAllText((Join-Path $taskOutput 'summary.json'),($taskSummary|ConvertTo-Json -Depth 24)+"`n",[Text.UTF8Encoding]::new($false))}
function Assert-Tail([string]$Name,[bool]$Passed,[string]$Detail){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed;detail=$Detail});if(-not$Passed){throw ($Name+': '+$Detail)}}
function Stat-Tail($Values){
    $taskValues=@($Values|ForEach-Object{[double]$_}|Sort-Object)
    if($taskValues.Count-eq0){return $null}
    $taskCount=$taskValues.Count
    $taskSum=($taskValues|Measure-Object -Sum).Sum
    return [ordered]@{count=$taskCount;mean=$taskSum/$taskCount;p50=$taskValues[[Math]::Max(0,[int][Math]::Ceiling($taskCount*.5)-1)];p95=$taskValues[[Math]::Max(0,[int][Math]::Ceiling($taskCount*.95)-1)];p99=$taskValues[[Math]::Max(0,[int][Math]::Ceiling($taskCount*.99)-1)];max=$taskValues[-1];over16_667=@($taskValues|Where-Object{$_-gt16.667}).Count}
}
function Ms-Tail([long]$Ticks,[long]$Frequency){return $Ticks*1000.0/$Frequency}
function Invoke-TailRun([bool]$Legacy){
    $taskMode=if($Legacy){'legacy-relay'}else{'direct-publication'};$taskRunDirectory=Join-Path $taskOutput $taskMode
    $taskStart=[Diagnostics.ProcessStartInfo]::new($taskDotnet)
    $taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskRoot
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    $taskArguments=@($taskLive,'graphics-showcase','--engine-root',$taskRoot,'--shaders',$taskShaders,'--watch','--live-source',$taskManifest,'--output',$taskRunDirectory,'--frames',[string]$taskTotal,'--animation-step','0.016666666666666666','--save-pipeline','false')
    foreach($taskArgument in $taskArguments){$taskStart.ArgumentList.Add($taskArgument)}
    foreach($taskPair in @(@('ENGINE_SHOWCASE_RENDER_THREAD','1'),@('ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT','2'),@('ENGINE_SHOWCASE_PIPELINED_PRESENT','1'),@('ENGINE_SHOWCASE_FRAME_TIMINGS','1'),@('ENGINE_RENDER_FRAME_TIMINGS','1'),@('ENGINE_RENDER_CPU_JOBS','0'),@('ENGINE_RENDER_LEGACY_OWNED_MESH_COPIES','0'),@('ENGINE_RENDER_LEGACY_FRAME_RELAY',$(if($Legacy){'1'}else{'0'})))){$taskStart.Environment[$taskPair[0]]=$taskPair[1]}
    foreach($taskVariable in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_SHOWCASE_LEGACY_SCENE_INPUT','ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION','ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS','ENGINE_RENDER_LEGACY_SHARED_COPY','ENGINE_RENDER_LEGACY_CPU_PREPARATION')){[void]$taskStart.Environment.Remove($taskVariable)}
    $taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart;$taskPid=0
    try{
        if(-not$taskProcess.Start()){throw 'Fixed Live product failed to start.'};$taskPid=$taskProcess.Id
        $taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync()
        $taskTimedOut=-not$taskProcess.WaitForExit(900000)
        if($taskTimedOut){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)}
        foreach($taskLog in @(@('stdout',$taskOut),@('stderr',$taskError))){[IO.File]::WriteAllText((Join-Path $taskOutput ($taskMode+'.'+$taskLog[0]+'.log')),$taskLog[1].GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))}
        $taskLaunch=[ordered]@{processId=$taskPid;exitCode=$taskProcess.ExitCode;timedOut=$taskTimedOut;arguments=$taskArguments;legacyRelayRequested=$Legacy;cpuWorkersRequested=0}
        [IO.File]::WriteAllText((Join-Path $taskOutput ($taskMode+'.process.json')),($taskLaunch|ConvertTo-Json -Depth 6)+"`n",[Text.UTF8Encoding]::new($false))
        Assert-Tail ($taskMode+'-exit') (-not$taskTimedOut-and$taskProcess.ExitCode-eq0) 'Only this generated process tree is terminated on timeout; original logs are retained.'
        return $taskLaunch
    }finally{if($taskPid-gt0-and-not$taskProcess.HasExited){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)};$taskProcess.Dispose()}
}
function Read-TailRun([bool]$Legacy,$Launch){
    $taskMode=if($Legacy){'legacy-relay'}else{'direct-publication'};$taskDirectory=Join-Path $taskOutput $taskMode
    $taskReportPath=Join-Path $taskDirectory 'live.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
    Assert-Tail ($taskMode+'-closed') ($taskReport.status-eq'closed'-and-not$taskReport.failure-and-not$taskReport.cleanupFailure) 'All work and ownership retire normally.'
    Assert-Tail ($taskMode+'-frame-count') ($taskReport.frames-eq$taskTotal-and$taskReport.completedGpuFrames-eq$taskTotal-and$taskReport.present.presentCount-eq$taskTotal) 'All requested shared frames completed and reached Present receipt.'
    Assert-Tail ($taskMode+'-bounded-complete-timings') ($taskReport.frameTimingCapacity-ge$taskTotal-and$taskReport.frameTimingCapacity-le16384-and$taskReport.frameTimingDroppedFrames-eq0-and@($taskReport.frameTimings).Count-eq$taskTotal) 'The entire measurement, warmup and diagnostic tail fit bounded scalar storage.'
    Assert-Tail ($taskMode+'-conditions') (-not$taskReport.gpuProfilingEnabled-and$taskReport.gpuInFlight.capacity-eq2-and$taskReport.gpuInFlight.peakPending-eq2-and$taskReport.gpuInFlight.pending-eq0-and$taskReport.gpuInFlight.submittedFrames-eq$taskTotal-and$taskReport.gpuInFlight.completedFrames-eq$taskTotal-and$taskReport.present.width-eq1440-and$taskReport.present.height-eq810-and$taskReport.present.presentationMode-eq'synchronous'-and$taskReport.present.presentContextCount-eq1-and$taskReport.present.pendingPresentCount-eq0-and[Math]::Abs($taskReport.animationStepSeconds-1.0/60)-lt1e-7) 'Actual profile state, capacity and existing synchronous consumer extent/context are verified.'
    Assert-Tail ($taskMode+'-source-and-history') (@($taskReport.reloads).Count-eq1-and$taskReport.reloads[0].applied-and$taskReport.reloads[0].historyCount-eq4-and$taskReport.revision-eq1-and@($taskReport.finalHistoryFrames).Count-eq4-and@($taskReport.finalHistoryGenerations).Count-eq4-and@($taskReport.finalHistoryFrames|Where-Object{$_-ne($taskTotal+1)}).Count-eq0-and@($taskReport.finalHistoryGenerations|Where-Object{$_-ne1}).Count-eq0-and$taskReport.cameraChangedFrames-eq($taskTotal-1)-and$taskReport.gpuTemporal.pending-eq0-and$taskReport.gpuTemporal.scheduledHistoryFrames-eq($taskTotal+1)-and$taskReport.gpuTemporal.completedHistoryFrames-eq($taskTotal+1)-and$taskReport.gpuTemporal.scheduledMotionFrames-eq($taskTotal+1)-and$taskReport.gpuTemporal.completedMotionFrames-eq($taskTotal+1)-and$taskReport.gpuTemporal.historyParity) 'Same moving-Camera four-History declaration remains generation1; scheduled/completed receipts agree after drain. Setup cold frame is separate from publications.'
    $taskCpu=$taskReport.cpuJobs
    Assert-Tail ($taskMode+'-cpu-job-policy') ($null-ne$taskCpu-and$taskCpu.closed-and$taskCpu.workerCount-eq0-and$taskCpu.ownerThreadId-eq$taskReport.renderThread.ownerThreadId-and$taskCpu.failedRuns-eq0-and$taskCpu.clockFrequency-gt0) 'Actual worker0 policy is fixed across both relay modes.'
    Assert-Tail ($taskMode+'-cpu-job-inline') ($taskCpu.parallelRuns-eq0-and$taskCpu.jobBatches-eq0-and@($taskCpu.workerThreadIds).Count-eq0-and$taskCpu.inlineRuns-gt0) 'No CPU Job work is dispatched in either mode.'
    $taskExpectedMode=if($Legacy){'threadpool-relay'}else{'owner-publication'}
    Assert-Tail ($taskMode+'-actual-publication-mode') ($taskReport.frameCompletionMode-eq$taskExpectedMode) 'Engine constructor-fixed mode agrees with the requested comparison path.'
    $taskMesh=$taskReport.ownedMeshCopies;$taskRetiredMesh=$taskReport.ownedMeshCopiesAfterClose
    Assert-Tail ($taskMode+'-owned-mesh-reuse') ($null-ne$taskMesh-and$taskMesh.ownerThreadId-eq$taskReport.renderThread.ownerThreadId-and$taskMesh.count-eq4-and$taskMesh.hits-gt0-and$taskMesh.misses-ge4-and$taskMesh.commits-eq$taskTotal-and$taskMesh.copiedPayloadBytes-gt0) 'Both modes use the same owned immutable Mesh cache; GPU2 successful publications commit, while setup cold Draw is separate.'
    Assert-Tail ($taskMode+'-owned-mesh-retirement') ($null-ne$taskRetiredMesh-and$taskRetiredMesh.ownerThreadId-eq$taskMesh.ownerThreadId-and$taskRetiredMesh.count-eq0-and$taskRetiredMesh.hits-eq$taskMesh.hits-and$taskRetiredMesh.misses-eq$taskMesh.misses-and$taskRetiredMesh.commits-eq$taskMesh.commits-and$taskRetiredMesh.copiedPayloadBytes-eq$taskMesh.copiedPayloadBytes) 'Retirement clears owned cache references while preserving its exact preparation/copy/commit counters.'
    Assert-Tail ($taskMode+'-normal-transfer-zero') ($taskReport.present.imageReadbackBytes-eq0-and$taskReport.present.cpuImageTransferBytes-eq0) 'Only diagnostic captures transfer images.'
    Assert-Tail ($taskMode+'-capture-separation') ($taskReport.captureEveryFrames-eq0-and@($taskReport.frameTimings|Where-Object capture).Count-eq2-and@($taskReport.frameTimings|Where-Object{$_.capture-and$_.sequence-ge($Warmup+1)-and$_.sequence-le($Warmup+$Frames)}).Count-eq0) 'Seq8 and final extra-frame captures lie outside the normal measurement region.'
    $taskNative=@($taskReport.discoveryTeardown)+@($taskReport.producerTeardowns)
    Assert-Tail ($taskMode+'-recovery') (@($taskNative|Where-Object{$null-eq$_-or$_.live-ne0-or$_.allocationBytes-ne0-or$_.created-ne$_.destroyed-or$_.submittedSerial-ne$_.completedSerial}).Count-eq0-and-not$taskReport.producerRecoverySkipped-and$null-eq$taskReport.unrecoveredProducerResources-and$taskReport.consumerExitConfirmed-and$taskReport.consumerTeardown.live-eq0-and$taskReport.consumerTeardown.allocationBytes-eq0-and$taskReport.consumerTeardown.created-eq$taskReport.consumerTeardown.destroyed-and$taskReport.liveRetiredContexts-eq0-and$taskReport.renderThread.closed) 'Normal native/consumer/ALC/owner receipts are retained separately, without summing peaks.'
    Assert-Tail ($taskMode+'-sharing-recovery') (@($taskReport.sharingTeardowns).Count-ge1-and@($taskReport.sharingTeardowns|Where-Object{$_.outstandingSlots-ne0-or$_.exportHandlesOpened-ne$_.exportHandlesClosed-or$_.processHandlesOpened-ne$_.processHandlesClosed-or$_.remoteHandlesDuplicated-ne($_.remoteHandlesAdopted+$_.remoteHandlesRevoked)}).Count-eq0-and$taskReport.consumerTeardown.ntHandlesOpened-eq$taskReport.consumerTeardown.ntHandlesClosed) 'Exact releases and all recorded NT/export handles retire.'
    $taskRows=[Collections.Generic.List[object]]::new();$taskPrevious=$null;$taskFrequency=[long]$taskReport.frameTimingFrequency
    foreach($f in $taskReport.frameTimings){
        if($f.sequence-le$Warmup-or$f.sequence-gt($Warmup+$Frames)-or$f.capture){$taskPrevious=$f;continue}
        $e=$f.execution;$c=$f.consumer;$p=$c.native;$w=$f.hostWork;$q=$f.publication
        if($null-eq$e-or$null-eq$c-or$null-eq$p-or$null-eq$w-or$null-eq$q-or$c.sequence-ne$f.sequence-or$p.sequence-ne$f.sequence-or$q.frequency-ne$taskFrequency-or$f.mainAdoptStartedTicks-le0-or$f.mainAdoptedTicks-lt$f.mainAdoptStartedTicks-or$q.notificationStartedTicks-lt$f.drawCompleteTicks-or$q.admissionReleasedTicks-lt$q.notificationStartedTicks-or$q.publicationStartedTicks-lt$q.admissionReleasedTicks-or$f.mainAdoptedTicks-lt$q.publicationStartedTicks){throw ('Missing or unordered exact scalar publication receipt for '+$f.sequence)}
        $taskRow=[ordered]@{sequence=$f.sequence;replyMs=$null;inputMs=(Ms-Tail ($f.inputReadyTicks-$w.inputBuildStartedTicks) $taskFrequency);readyPumpMs=(Ms-Tail $w.readyPresentationPumpTicks $taskFrequency);capacityWaitMs=(Ms-Tail $w.capacityBackpressureTicks $taskFrequency);watcherMs=(Ms-Tail $w.watcherTicks $taskFrequency);callerSubmitMs=(Ms-Tail ($w.submitReturnedTicks-$w.submitStartedTicks) $taskFrequency);
            ownerQueueMs=(Ms-Tail ($e.ownerStartedTicks-$f.enqueuedTicks) $e.frequency);ownerAssetsMs=(Ms-Tail ($e.assetsReadyTicks-$e.ownerStartedTicks) $e.frequency);ownerPrepareMs=(Ms-Tail ($e.preparedTicks-$e.assetsReadyTicks) $e.frequency);ownerRecordSubmitMs=(Ms-Tail ($e.submittedTicks-$e.preparedTicks) $e.frequency);nativePendingMs=(Ms-Tail ($e.fenceObservedTicks-$e.submittedTicks) $e.frequency);ownerFinalizeMs=(Ms-Tail ($e.completedTicks-$e.fenceObservedTicks) $e.frequency);
            nativeToNotificationMs=(Ms-Tail ($q.notificationStartedTicks-$f.drawCompleteTicks) $taskFrequency);notificationToAdmissionMs=(Ms-Tail ($q.admissionReleasedTicks-$q.notificationStartedTicks) $taskFrequency);admissionToPublicationMs=(Ms-Tail ($q.publicationStartedTicks-$q.admissionReleasedTicks) $taskFrequency);publicationToMainAdoptMs=(Ms-Tail ($f.mainAdoptedTicks-$q.publicationStartedTicks) $taskFrequency);mainAdoptWaitMs=(Ms-Tail ($f.mainAdoptedTicks-$f.mainAdoptStartedTicks) $taskFrequency);mainAdoptToSendMs=(Ms-Tail ($f.frameSendStartedTicks-$f.mainAdoptedTicks) $taskFrequency);
            completedToSendMs=(Ms-Tail ($f.frameSendStartedTicks-$f.drawCompleteTicks) $taskFrequency);writeMs=(Ms-Tail ($f.frameSentTicks-$f.frameSendStartedTicks) $taskFrequency);roundTripMs=(Ms-Tail ($f.presentReplyReadCompleteTicks-$f.frameSendStartedTicks) $taskFrequency);decodeMs=(Ms-Tail ($f.presentReplyReadCompleteTicks-$f.replyLineReadCompleteTicks) $taskFrequency);replyToAckRequestMs=(Ms-Tail ($f.acknowledgementRequestedTicks-$f.presentReplyReadCompleteTicks) $taskFrequency);ackMs=(Ms-Tail ($f.presentAckTicks-$f.acknowledgementRequestedTicks) $taskFrequency);
            consumerFrameMs=(Ms-Tail ($c.replyReadyTicks-$c.receivedTicks) $c.frequency);consumerPresentMs=(Ms-Tail ($c.presentReturnedTicks-$c.presentStartedTicks) $c.frequency);consumerUiMs=(Ms-Tail ($c.uiCompletedTicks-$c.diagnosticCompletedTicks) $c.frequency);
            presentContextMs=(Ms-Tail ($p.contextReadyTicks-$p.startedTicks) $p.frequency);acquireMs=(Ms-Tail ($p.acquiredTicks-$p.contextReadyTicks) $p.frequency);presentRecordMs=(Ms-Tail ($p.recordedTicks-$p.acquiredTicks) $p.frequency);presentSubmitMs=(Ms-Tail ($p.submittedTicks-$p.recordedTicks) $p.frequency);queuePresentCallMs=(Ms-Tail ($p.queuePresentReturnedTicks-$p.submittedTicks) $p.frequency);copyFenceMs=(Ms-Tail ($p.copyFenceObservedTicks-$p.queuePresentReturnedTicks) $p.frequency);presentRetirementMs=(Ms-Tail ($p.presentRetirementCheckedTicks-$p.copyFenceObservedTicks) $p.frequency);gen0=$w.gen0Collections;gen1=$w.gen1Collections;gen2=$w.gen2Collections}
        if($null-ne$taskPrevious-and-not$taskPrevious.capture-and$taskPrevious.sequence-ge($Warmup+1)){$taskRow.replyMs=Ms-Tail ($f.presentReplyReadCompleteTicks-$taskPrevious.presentReplyReadCompleteTicks) $taskFrequency}
        $taskRows.Add($taskRow);$taskPrevious=$f
    }
    Assert-Tail ($taskMode+'-normal-window') ($taskRows.Count-eq$Frames-and@($taskRows|Where-Object{$null-ne$_.replyMs}).Count-eq($Frames-1)) 'Only normal contiguous reply intervals within the explicit post-warmup region are aggregated.'
    $taskStats=[ordered]@{};foreach($taskMetric in @($taskRows[0].Keys|Where-Object{$_-like'*Ms'})){$taskStats[$taskMetric]=Stat-Tail @($taskRows|ForEach-Object{if($null-ne$_[$taskMetric]){$_[$taskMetric]}})}
    $taskOutliers=@($taskRows|Where-Object{$null-ne$_.replyMs}|Sort-Object {[double]$_.replyMs} -Descending|Select-Object -First 30)
    $taskNotificationOutliers=@($taskRows|Sort-Object {[double]$_.nativeToNotificationMs} -Descending|Select-Object -First 30)
    $taskAdoptionOutliers=@($taskRows|Sort-Object {[double]$_.publicationToMainAdoptMs} -Descending|Select-Object -First 30)
    $taskWindows=@();for($offset=0;$offset-lt$Frames;$offset+=600){$taskWindow=@($taskRows|Select-Object -Skip $offset -First 600);$taskWindows+=@([ordered]@{first=$taskWindow[0].sequence;last=$taskWindow[-1].sequence;reply=Stat-Tail @($taskWindow|ForEach-Object{if($null-ne$_.replyMs){$_.replyMs}});nativeToNotification=Stat-Tail @($taskWindow.nativeToNotificationMs);publicationToMainAdopt=Stat-Tail @($taskWindow.publicationToMainAdoptMs);completedToSend=Stat-Tail @($taskWindow.completedToSendMs);input=Stat-Tail @($taskWindow.inputMs);nativePending=Stat-Tail @($taskWindow.nativePendingMs);queuePresentCall=Stat-Tail @($taskWindow.queuePresentCallMs)})}
    $taskIntervals=@($taskRows|Where-Object{$null-ne$_.replyMs}|ForEach-Object{[double]$_.replyMs});$taskReplySeconds=($taskIntervals|Measure-Object -Sum).Sum/1000.0
    $taskAnalysis=[ordered]@{mode=$taskMode;frameCompletionMode=$taskReport.frameCompletionMode;scope='Same product/source, actual CPU workers0 and owned immutable Mesh reuse in both relay modes. Phase durations overlap across pipeline frames. NativePending includes queue/execution and host completion observation, not GPU shader time. Publication timestamp is captured before TrySetResult. MainAdoptWait overlaps publication-to-Main duration and is not an independent stage to add to it. Consumer frequencies stay local; no cross-process absolute timestamp subtraction. GC per-loop windows can coincide with work on other threads and do not identify an allocation source. CPU service counters include setup/discovery as well as measured frames; owned Mesh cache commits count GPU2 successful publications only.';stats=$taskStats;replyThroughputFps=$taskIntervals.Count/$taskReplySeconds;windows=$taskWindows;topReplyOutliers=$taskOutliers;topNotificationOutliers=$taskNotificationOutliers;topMainAdoptionOutliers=$taskAdoptionOutliers;cpuJobs=$taskCpu;ownedMeshCopies=$taskMesh;ownedMeshCopiesAfterClose=$taskRetiredMesh;gc=[ordered]@{start=$taskReport.gcStart;end=$taskReport.gcEnd;allocatedBytes=$taskReport.gcEnd.totalAllocatedBytes-$taskReport.gcStart.totalAllocatedBytes;gen0=$taskReport.gcEnd.gen0-$taskReport.gcStart.gen0;gen1=$taskReport.gcEnd.gen1-$taskReport.gcStart.gen1;gen2=$taskReport.gcEnd.gen2-$taskReport.gcStart.gen2};native=$taskNative;sharing=$taskReport.sharingTeardowns;consumer=$taskReport.consumerTeardown}
    [IO.File]::WriteAllText((Join-Path $taskDirectory 'analysis.json'),($taskAnalysis|ConvertTo-Json -Depth 24)+"`n",[Text.UTF8Encoding]::new($false))
    return [ordered]@{mode=$taskMode;frameCompletionMode=$taskReport.frameCompletionMode;launch=$Launch;report=$taskReportPath;sourceSha256=$taskReport.reloads[0].sourceSha256;analysis=(Join-Path $taskDirectory 'analysis.json');historyGenerations=$taskReport.finalHistoryGenerations;historyFrames=$taskReport.finalHistoryFrames;gpu=$taskReport.gpuInFlight;gpuTemporal=$taskReport.gpuTemporal;cpuJobs=$taskCpu;ownedMeshCopies=$taskMesh;ownedMeshCopiesAfterClose=$taskRetiredMesh;firstCapture=(Join-Path $taskDirectory 'consumer/aureole-8.png');lastCapture=$taskReport.capturePath;replyThroughputFps=$taskAnalysis.replyThroughputFps;reply=$taskStats.replyMs}
}
try{
    Save-TailSummary
    foreach($taskLegacy in @($true,$false)){$taskLaunch=Invoke-TailRun $taskLegacy;$taskSummary.runs+=@(Read-TailRun $taskLegacy $taskLaunch);Save-TailSummary}
    Assert-Tail 'same-source' (@($taskSummary.runs.sourceSha256|Sort-Object -Unique).Count-eq1) 'Both ordered modes use the same declaration and fixed time schedule.'
    foreach($taskCapture in @('firstCapture','lastCapture')){$a=[IO.File]::ReadAllBytes($taskSummary.runs[0][$taskCapture]);$b=[IO.File]::ReadAllBytes($taskSummary.runs[1][$taskCapture]);Assert-Tail ('same-'+$taskCapture) ([Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($a,$b)) 'Relay and admission notification change no declared pixels; captures must match byte for byte.';$taskSummary.captures+=@([ordered]@{capture=$taskCapture;sha256=(Get-FileHash $taskSummary.runs[0][$taskCapture]).Hash.ToLowerInvariant();bytes=$a.Length})}
    $taskAfter=@(Get-ChildItem -LiteralPath $taskProducts -File|Where-Object Extension -In @('.dll','.json')|Sort-Object Name|ForEach-Object{[ordered]@{name=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})
    Assert-Tail 'fixed-products-unchanged' (($taskProductHashes|ConvertTo-Json -Compress)-eq($taskAfter|ConvertTo-Json -Compress)) 'No build, restore or DLL replacement occurs inside the run helper.'
    $taskSummary.status='passed';Save-TailSummary;Write-Output ('passed '+(Join-Path $taskOutput 'summary.json'))
}catch{$taskSummary.status='failed';$taskSummary.failure=$_.Exception.ToString();Save-TailSummary;throw}
