#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuiltLiveProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$Legacy
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside this checkout.'}
$taskProducts=[IO.Path]::GetFullPath($BuiltLiveProductDirectory,$taskRoot)
$taskLive=Join-Path $taskProducts 'Engine.GraphicsShowcase.Live.dll'
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
foreach($taskPath in @($taskLive,$taskDotnet)){if(-not(Test-Path -LiteralPath $taskPath -PathType Leaf)){throw ('Missing fixed product: '+$taskPath)}}
if(-not(Test-Path -LiteralPath $taskShaders -PathType Container)){throw 'Missing fixed Shader directory.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskSource=Join-Path $taskOutput 'source';[IO.Directory]::CreateDirectory($taskSource)|Out-Null
foreach($taskName in @('Scene.cs','Pipeline.cs','Module.cs','live-source.json')){Copy-Item -LiteralPath (Join-Path $taskRoot ('assets/showcase/tidal-cove/'+$taskName)) -Destination (Join-Path $taskSource $taskName)}
$taskScene=Join-Path $taskSource 'Scene.cs';$taskOriginal=[IO.File]::ReadAllText($taskScene)
$taskRun=Join-Path $taskOutput 'live';$taskReportPath=Join-Path $taskRun 'live.json'
$taskChecks=[Collections.Generic.List[object]]::new()
$taskSummary=[ordered]@{
    status='running';failure=$null;mode=$(if($Legacy){'main-synchronous'}else{'resident-cpu-private-gpu'})
    scope='Focused same-product fixed-Time Live reload. GPU2, Present2, Material hash cache, completion pump and background source monitoring stay fixed. Only background candidate preparation changes. Invalid C# retains pixels; valid edit and forced same-source reload validate private candidates, then exact Close. Short interval observations do not certify stable FPS or physical scanout.'
    gapScope='All adjacent sequence pairs with both frames non-Capture, without warmup trimming; includes reload/reconnect boundaries. Pairs touching a Capture or a missing sequence are excluded. Ticks are producer-local, not cross-process differences.'
    sourceBounceRegression='Separate signal-based fixture; this helper does not claim B-C-B coverage from timed edits.'
    checks=$taskChecks
}
function Save-Residual{[IO.File]::WriteAllText((Join-Path $taskOutput 'summary.json'),($taskSummary|ConvertTo-Json -Depth 24)+"`n",[Text.UTF8Encoding]::new($false))}
function Check-Residual([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not$Passed){throw $Name}}
function Read-Residual{try{if(Test-Path -LiteralPath $taskReportPath){return Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json}}catch{};return $null}
function Wait-Residual([scriptblock]$Condition,[string]$Name){
    $taskWatch=[Diagnostics.Stopwatch]::StartNew()
    while($taskWatch.Elapsed.TotalSeconds-lt60){$taskData=Read-Residual;if($taskData-and$taskData.status-eq'failed'){throw $taskData.failure};if($taskData-and(& $Condition $taskData)){Check-Residual $Name $true;return $taskData};if($taskProcess.HasExited){throw ('Host exited: '+$Name)};Start-Sleep -Milliseconds 50}
    throw ('Timeout: '+$Name)
}
function Capture-Residual{
    $taskBefore=Read-Residual;[IO.File]::WriteAllText((Join-Path $taskRun 'capture.request'),'capture')
    $taskCaptured=Wait-Residual {param($r)$r.frames-gt$taskBefore.frames-and$r.capturePath-ne$taskBefore.capturePath} 'requested-capture'
    return (Get-FileHash -LiteralPath $taskCaptured.capturePath).Hash
}
function Stats-Residual($Values){
    $taskValues=@($Values|ForEach-Object{[double]$_}|Sort-Object);if($taskValues.Count-eq0){return $null};$taskCount=$taskValues.Count
    return [ordered]@{count=$taskCount;p50=$taskValues[[Math]::Max(0,[int][Math]::Ceiling($taskCount*.5)-1)];p95=$taskValues[[Math]::Max(0,[int][Math]::Ceiling($taskCount*.95)-1)];max=$taskValues[-1];over16_667=@($taskValues|Where-Object{$_-gt16.667}).Count}
}
function Gaps-Residual($Report){
    $taskFrequency=[long]$Report.frameTimingFrequency
    if($taskFrequency-le0){throw 'Missing producer frame timing frequency.'}
    $taskRows=@($Report.frameTimings|Sort-Object sequence)
    $taskLoop=[Collections.Generic.List[double]]::new();$taskReply=[Collections.Generic.List[double]]::new();$taskAck=[Collections.Generic.List[double]]::new()
    $taskLargest=[ordered]@{loop=$null;reply=$null;ack=$null}
    for($taskIndex=1;$taskIndex-lt$taskRows.Count;$taskIndex++){
        $taskPrevious=$taskRows[$taskIndex-1];$taskCurrent=$taskRows[$taskIndex]
        if($taskPrevious.capture-or$taskCurrent.capture-or$taskCurrent.sequence-ne$taskPrevious.sequence+1){continue}
        foreach($taskMetric in @(@('loop','loopStartTicks',$taskLoop),@('reply','presentReplyReadCompleteTicks',$taskReply),@('ack','presentAckTicks',$taskAck))){
            $taskField=$taskMetric[1];$taskFrom=[long]$taskPrevious.$taskField;$taskTo=[long]$taskCurrent.$taskField
            if($taskFrom-le0-or$taskTo-lt$taskFrom){continue};$taskGap=($taskTo-$taskFrom)*1000.0/$taskFrequency;$taskMetric[2].Add($taskGap)
            if($null-eq$taskLargest[$taskMetric[0]]-or$taskGap-gt$taskLargest[$taskMetric[0]].milliseconds){$taskLargest[$taskMetric[0]]=[ordered]@{milliseconds=$taskGap;previousSequence=$taskPrevious.sequence;sequence=$taskCurrent.sequence;previousRevision=$taskPrevious.revision;revision=$taskCurrent.revision;connectionChanged=$taskPrevious.connectionId-ne$taskCurrent.connectionId}}
        }
    }
    return [ordered]@{frames=$taskRows.Count;nonCaptureFrames=@($taskRows|Where-Object{-not$_.capture}).Count;loop=Stats-Residual $taskLoop;reply=Stats-Residual $taskReply;ack=Stats-Residual $taskAck;largest=$taskLargest}
}
$taskInputs=@(Get-ChildItem -LiteralPath $taskProducts -File|Where-Object{$_.Extension-in@('.dll','.exe','.json')}|Sort-Object Name|ForEach-Object{[ordered]@{name=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}})
$taskSummary.fixedProduct=$taskProducts;$taskSummary.fixedProductHashes=$taskInputs
$taskSummary.shaders=$taskShaders;$taskSummary.liveSourceManifest=Join-Path $taskSource 'live-source.json'
Check-Residual 'declared-background-module' ([IO.File]::ReadAllText((Join-Path $taskSource 'Module.cs')).Contains('IRenderLiveBackgroundModule'))
$taskStart=[Diagnostics.ProcessStartInfo]::new($taskDotnet);$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.WorkingDirectory=$taskRoot;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
foreach($taskArgument in @($taskLive,'graphics-showcase','--engine-root',$taskRoot,'--shaders',$taskShaders,'--watch','--live-source',(Join-Path $taskSource 'live-source.json'),'--output',$taskRun,'--fixed-time','0','--save-pipeline','false')){$taskStart.ArgumentList.Add($taskArgument)}
foreach($taskPair in @(@('ENGINE_SHOWCASE_LEGACY_BACKGROUND_RELOAD',$(if($Legacy){'1'}else{'0'})),@('ENGINE_RENDER_LEGACY_MATERIAL_HASHES','0'),@('ENGINE_SHOWCASE_LEGACY_COMPLETION_WAIT','0'),@('ENGINE_SHOWCASE_LEGACY_PRESENT_RETIREMENT','0'),@('ENGINE_SHOWCASE_RENDER_THREAD','1'),@('ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT','2'),@('ENGINE_SHOWCASE_PIPELINED_PRESENT','1'),@('ENGINE_SHOWCASE_FRAME_TIMINGS','1'),@('ENGINE_RENDER_FRAME_TIMINGS','1'),@('ENGINE_RENDER_CPU_JOBS','0'),@('ENGINE_RENDER_LEGACY_UNIFORM_PREPARATION','0'),@('ENGINE_SHOWCASE_LEGACY_SOURCE_POLL','0'),@('ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES','0'),@('ENGINE_RENDER_LEGACY_GPU_UPLOAD_SNAPSHOTS','0'),@('ENGINE_RENDER_LEGACY_FRAME_RELAY','0'),@('ENGINE_RENDER_LEGACY_OWNED_MESH_COPIES','0'))){$taskStart.Environment[$taskPair[0]]=$taskPair[1]}
foreach($taskVariable in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_SHOWCASE_LEGACY_SCENE_INPUT','ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION','ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS','ENGINE_RENDER_LEGACY_SHARED_COPY','ENGINE_RENDER_LEGACY_CPU_PREPARATION')){[void]$taskStart.Environment.Remove($taskVariable)}
$taskProcess=[Diagnostics.Process]::new();$taskProcess.StartInfo=$taskStart;$taskStarted=$false
try{
    Save-Residual;[void]$taskProcess.Start();$taskStarted=$true;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskError=$taskProcess.StandardError.ReadToEndAsync()
    $taskInitial=Wait-Residual {param($r)$r.revision-eq1-and$r.frames-ge8} 'initial-gpu-present'
    $taskBaseline=Capture-Residual
    [IO.File]::WriteAllText($taskScene,$taskOriginal+"`ninvalid C#")
    $taskRejected=Wait-Residual {param($r)$r.reloads.Count-ge2-and-not$r.reloads[-1].applied} 'invalid-edit-rejected'
    Check-Residual 'failed-edit-old-revision' ($taskRejected.revision-eq1-and@($taskRejected.reloads[-1].diagnostics|Where-Object{$_.line-gt0-and$_.file-eq$taskScene}).Count-gt0)
    Check-Residual 'failed-edit-old-pixels' ((Capture-Residual)-eq$taskBaseline)
    [IO.File]::WriteAllText($taskScene,$taskOriginal+"`n// residual reload accepted edit`n")
    $taskAccepted=Wait-Residual {param($r)$r.revision-eq2-and$r.reloads[-1].applied} 'valid-edit-applied'
    Check-Residual 'valid-edit-same-pixels' ((Capture-Residual)-eq$taskBaseline)
    [IO.File]::WriteAllText((Join-Path $taskRun 'reload.request'),'reload')
    $taskForced=Wait-Residual {param($r)$r.revision-eq3-and$r.reloads[-1].applied} 'forced-fresh-source-reload'
    Check-Residual 'same-source-forced' ($taskForced.reloads[-1].sourceSha256-eq$taskAccepted.reloads[-1].sourceSha256-and$taskForced.reloads[-1].emitReused)
    Check-Residual 'forced-same-pixels' ((Capture-Residual)-eq$taskBaseline)
    Check-Residual 'same-processes' ($taskForced.producerPid-eq$taskInitial.producerPid-and$taskForced.consumerPid-eq$taskInitial.consumerPid)
    [IO.File]::WriteAllText((Join-Path $taskRun 'close.request'),'close')
    if(-not$taskProcess.WaitForExit(60000)){throw 'Focused Close timeout.'}
    $taskFinal=Read-Residual
    Check-Residual 'closed' ($taskProcess.ExitCode-eq0-and$taskFinal.status-eq'closed'-and-not$taskFinal.failure-and-not$taskFinal.cleanupFailure)
    Check-Residual 'fixed-actual-policies' ($taskFinal.reloadPreparationMode-eq$taskSummary.mode-and$taskFinal.uniformPreparation.mode-eq'validated-packed'-and$taskFinal.materialHashes.mode-eq'exact-input-cache'-and$taskFinal.sourceMonitor.mode-eq'background-events'-and$taskFinal.completionWait.mode-eq'pump-render-while-reply-wait'-and-not$taskFinal.gpuProfilingEnabled-and$taskFinal.gpuInFlight.capacity-eq2-and$taskFinal.present.presentContextCount-eq2)
    Check-Residual 'timings-complete' ($taskFinal.frameTimingFrequency-gt0-and$taskFinal.frameTimings.Count-ge8-and$taskFinal.frameTimingDroppedFrames-eq0)
    $taskApplied=@($taskFinal.reloads|Where-Object{$_.applied-and$_.revision-ge2})
    Check-Residual 'two-new-revisions-finite16' ($taskApplied.Count-eq2-and@($taskApplied|Where-Object{$_.finiteReadbackBytes-ne16-or$_.historyCount-ne4-or$_.passIds.Count-le0}).Count-eq0)
    if(-not$Legacy){
        Check-Residual 'resident-cpu-worker-main-distinct' ($taskFinal.reloadPreparationAfterClose.workerThreadId-gt0-and$taskFinal.reloadPreparationAfterClose.workerThreadId-ne$taskFinal.mainThreadId-and@($taskApplied|Where-Object{$_.preparationMode-ne'resident-cpu-private-gpu'-or$_.preparationThreadId-ne$taskFinal.reloadPreparationAfterClose.workerThreadId-or$_.preparationReason}).Count-eq0)
        Check-Residual 'old-play-progress-valid-and-forced' (@($taskApplied|Where-Object{$_.oldPlayFramesDuringPreparation-le0}).Count-eq0)
        Check-Residual 'private-gpu-preparation-finished' ($taskFinal.reloadGpuPreparations.Count-eq2-and@($taskFinal.reloadGpuPreparations|Where-Object{-not$_.finished-or$_.code-or$_.setups.Count-ne1-or$_.setups[0].finiteReadbackBytes-ne16}).Count-eq0)
        $taskGpuRetirements=@($taskFinal.reloadGpuPreparations|ForEach-Object{$_.teardowns})
        Check-Residual 'private-gpu-retirement-zero' (@($taskGpuRetirements|Where-Object{$_.created-ne$_.destroyed-or$_.live-ne0-or$_.allocationBytes-ne0}).Count-eq0)
        $taskClosed=$taskFinal.reloadPreparationAfterClose
        Check-Residual 'resident-service-joined' ($taskClosed.closed-and$taskClosed.closing-and-not$taskClosed.active-and-not$taskClosed.pending-and-not$taskClosed.ready-and$taskClosed.droppedRetiredContexts-eq0)
    }else{
        Check-Residual 'legacy-main-only' ($null-eq$taskFinal.reloadPreparationAfterClose-and$taskFinal.reloadGpuPreparations.Count-eq0-and@($taskApplied|Where-Object{$_.preparationMode-ne'main-synchronous'}).Count-eq0)
    }
    Check-Residual 'forced-request-completed' ($taskFinal.sourceMonitorAfterClose.requestedVersion-ge1-and$taskFinal.sourceMonitorAfterClose.completedVersion-ge$taskFinal.sourceMonitorAfterClose.requestedVersion)
    Check-Residual 'monitor-retirement' ($taskFinal.sourceMonitorAfterClose.closed-and-not$taskFinal.sourceMonitorAfterClose.running-and-not$taskFinal.sourceMonitorAfterClose.pending)
    Check-Residual 'normal-transfer-zero' ($taskFinal.present.imageReadbackBytes-eq0-and$taskFinal.present.cpuImageTransferBytes-eq0-and$taskFinal.present.pendingPresentCount-eq0)
    $taskNative=@($taskFinal.discoveryTeardown)+@($taskFinal.producerTeardowns)
    Check-Residual 'native-retirement' (@($taskNative|Where-Object{$_.created-ne$_.destroyed-or$_.live-ne0-or$_.allocationBytes-ne0}).Count-eq0-and$taskFinal.consumerTeardown.created-eq$taskFinal.consumerTeardown.destroyed-and$taskFinal.consumerTeardown.live-eq0-and$taskFinal.consumerTeardown.allocationBytes-eq0)
    Check-Residual 'shared-retirement' (@($taskFinal.sharingTeardowns|Where-Object{$_.outstandingSlots-ne0-or$_.exportHandlesOpened-ne$_.exportHandlesClosed-or$_.processHandlesOpened-ne$_.processHandlesClosed-or$_.remoteHandlesDuplicated-ne$_.remoteHandlesAdopted-or$_.remoteHandlesRevoked-ne0}).Count-eq0-and$taskFinal.consumerTeardown.ntHandlesOpened-eq$taskFinal.consumerTeardown.ntHandlesClosed)
    Check-Residual 'owner-alc-retirement' ($taskFinal.renderThread.closed-and$taskFinal.liveRetiredContexts-eq0-and-not$taskFinal.producerRecoverySkipped)
    $taskSummary.frameGaps=Gaps-Residual $taskFinal
    Check-Residual 'noncapture-gap-observations' ($taskSummary.frameGaps.loop.count-gt0-and$taskSummary.frameGaps.reply.count-gt0-and$taskSummary.frameGaps.ack.count-gt0)
    $taskSummary.report=$taskReportPath;$taskSummary.baselineCaptureSha256=$taskBaseline
    $taskSummary.reloads=@($taskFinal.reloads|Select-Object revision,applied,preparationMode,preparationReason,preparationThreadId,oldPlayFramesDuringPreparation,compileMilliseconds,instantiationMilliseconds,authoringMilliseconds,rendererMilliseconds,gpuValidationMilliseconds,finiteReadbackBytes,mainSwitchMilliseconds,totalMilliseconds,firstNewPresentMilliseconds,emitReused,cookCount,compilerStarts,persistentCacheHits)
    $taskSummary.residentService=$taskFinal.reloadPreparationAfterClose;$taskSummary.gpuPreparations=$taskFinal.reloadGpuPreparations
    $taskSummary.sourceMonitor=$taskFinal.sourceMonitorAfterClose;$taskSummary.materialHashes=$taskFinal.materialHashes;$taskSummary.completionWait=$taskFinal.completionWait;$taskSummary.present=$taskFinal.present
    $taskSummary.status='passed';Save-Residual;Write-Output ('passed '+(Join-Path $taskOutput 'summary.json'))
}catch{$taskSummary.status='failed';$taskSummary.failure=$_.Exception.ToString();Save-Residual;throw}
finally{
    if($taskStarted){if(-not$taskProcess.HasExited){$taskProcess.Kill($true);[void]$taskProcess.WaitForExit(10000)};foreach($taskLog in @(@('stdout',$taskOut),@('stderr',$taskError))){[IO.File]::WriteAllText((Join-Path $taskOutput ($taskLog[0]+'.log')),$taskLog[1].GetAwaiter().GetResult(),[Text.UTF8Encoding]::new($false))}}
    $taskProcess.Dispose()
}
