#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Pipeline,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$DevelopmentShaderDirectory,
    [Parameter(Mandatory)][Alias('Input')][string]$InputFile,
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [string]$ConsoleDirectory,
    # Explicit reuse of this task's already-verified direct evidence, never an implicit cache hit.
    [string]$ExistingMemoryDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
function Resolve-DeferredPerformance([string]$Path){[IO.Path]::GetFullPath($Path,$taskRoot)}
$taskOutput=Resolve-DeferredPerformance $OutputDirectory
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskPipeline=Resolve-DeferredPerformance $Pipeline;$taskShaders=Resolve-DeferredPerformance $ShaderDirectory;$taskDevShaders=Resolve-DeferredPerformance $DevelopmentShaderDirectory;$taskInput=Resolve-DeferredPerformance $InputFile
foreach($taskFile in @($taskPipeline,$taskInput,(Join-Path $taskShaders 'effects.comp.spv'),(Join-Path $taskDevShaders 'forward-original.payload.json'))){if(-not(Test-Path -LiteralPath $taskFile -PathType Leaf)){throw ('Missing fixed input: '+$taskFile)}}
$taskPayload=[IO.File]::ReadAllBytes($taskPipeline)
if($taskPayload.Length-gt524288-or$taskPayload.Length-lt13-or[Text.Encoding]::ASCII.GetString($taskPayload,0,4)-cne'DPV5'){throw 'A bounded owned DPV5 is required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskOwned=Join-Path $taskOutput 'owned-input.dpv';[IO.File]::WriteAllBytes($taskOwned,$taskPayload)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe';$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:NuGetAudit='false'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new();$taskMeasurements=[Collections.Generic.List[object]]::new();$taskMemory=[Collections.Generic.List[object]]::new();$taskFailure=$null
$taskWrap=[Numerics.BigInteger]::Pow(2,64)
$taskRawValidation=$false;$taskRawConditions=0L
function Confirm-DeferredPerformance([string]$Name,[bool]$Good){
    if($script:taskRawValidation){$script:taskRawConditions++}
    if(-not$script:taskRawValidation-or-not$Good){$taskChecks.Add([ordered]@{name=$Name;passed=$Good})}
    if(-not$Good){throw ('Deferred performance evidence rejected: '+$Name)}
}
function Invoke-DeferredPerformance([string]$Name,[string]$Executable,[string[]]$Arguments,[bool]$Reference=$false){
    Write-Host ('Running '+$Name)
    $taskStart=[Diagnostics.ProcessStartInfo]::new();$taskStart.FileName=$Executable;$taskStart.WorkingDirectory=$taskRoot;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true;$taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskKey in @('ENGINE_GPU_PROFILE_DIRECTORY','ENGINE_GPU_PROFILE_LOCAL_BUFFERS','ENGINE_GPU_PROFILE_LEGACY_BUFFERS','ENGINE_DEFERRED_LEGACY_ALLOCATIONS','ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION','ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING')){$taskStart.Environment.Remove($taskKey)|Out-Null}
    if($Reference){$taskStart.Environment['ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION']='1';$taskStart.Environment['ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING']='1'}
    $taskStart.Environment['ENGINE_DEVELOPMENT_PREVIEW_TRANSPORT']='binary';$taskStart.Environment['ENGINE_DEVELOPMENT_PREVIEW_PREPARE']='prepared';$taskStart.Environment['ENGINE_DEVELOPMENT_PREVIEW_READBACK']='color'
    foreach($taskArgument in $Arguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart);$taskClock=[Diagnostics.Stopwatch]::StartNew();$taskTimeout=$false
    try{
        $taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not$taskProcess.WaitForExit(900000)){$taskTimeout=$true;$taskProcess.Kill($true);$taskProcess.WaitForExit()}
        $taskCode=$taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stdout.log')),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.stderr.log')),$taskErr.GetAwaiter().GetResult())
    }finally{$taskProcess.Dispose()}
    $taskCommands.Add([ordered]@{name=$Name;processId=$taskPid;arguments=$Arguments;exitCode=$taskCode;timedOut=$taskTimeout;seconds=$taskClock.Elapsed.TotalSeconds})
    Confirm-DeferredPerformance ($Name+' exit') (-not$taskTimeout-and$taskCode-eq0);$taskPid
}
function Read-DeferredPerformance([string]$Path){Confirm-DeferredPerformance ('file '+[IO.Path]::GetRelativePath($taskOutput,$Path)) (Test-Path -LiteralPath $Path -PathType Leaf);Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json -Depth 60}
function Test-DeferredNumber($Value){$null-ne$Value-and[double]::IsFinite([double]$Value)-and[double]$Value-ge0}
function Get-DeferredTicks($Value){$taskText=[string]$Value;Confirm-DeferredPerformance 'uint64 timestamp encoding' ($taskText-cmatch'^[0-9]+$');$taskTicks=[Numerics.BigInteger]::Parse($taskText,[Globalization.CultureInfo]::InvariantCulture);Confirm-DeferredPerformance 'timestamp range' ($taskTicks-ge0-and$taskTicks-lt$taskWrap);$taskTicks}
function Get-DeferredDelta($End,$Start){$taskDifference=$End-$Start;if($taskDifference-lt0){$taskDifference+=$taskWrap};$taskDifference}
function Get-DeferredStats($Values){$taskValues=@($Values|Sort-Object);if($taskValues.Count-eq0){throw 'Empty distribution.'};[ordered]@{count=$taskValues.Count;mean=($taskValues|Measure-Object -Average).Average;p50=$taskValues[[Math]::Ceiling($taskValues.Count*.5)-1];p95=$taskValues[[Math]::Ceiling($taskValues.Count*.95)-1];maximum=$taskValues[-1]}}
function Confirm-DeferredTimestamp($Stamp,[string]$PassId){
    Confirm-DeferredPerformance ('successful raw query '+$PassId) ($Stamp.passId-ceq$PassId-and$Stamp.queryResult-eq0-and$Stamp.validBits-eq64-and$Stamp.queryPoolHandle-gt0-and$Stamp.endQuery-eq$Stamp.startQuery+1-and(Test-DeferredNumber $Stamp.periodNanoseconds)-and$Stamp.periodNanoseconds-gt0)
}
function Confirm-DeferredHistoryInitialization($Initialization,[string]$Policy,[long]$Pixels){
    Confirm-DeferredPerformance 'actual History initialization receipt' ($null-ne$Initialization)
    $taskMode=$(if($Policy-ceq'baseline'){'full-upload-reference'}else{'seed-copy'})
    $taskNonzero=[long]$Initialization.nonzeroHistories;$taskUploads=[long]$Initialization.uploadBuffers
    Confirm-DeferredPerformance 'History targets and selected initialization mode' ($Initialization.mode-ceq$taskMode-and$Initialization.targetBuffers-eq8-and$Initialization.targetBytes-eq($Pixels*128)-and$taskNonzero-ge0-and$taskNonzero-le4-and$taskUploads-ge0-and$taskUploads-le$taskNonzero-and($taskNonzero-eq0-or$taskUploads-gt0)-and($Policy-cne'baseline'-or$taskUploads-eq$taskNonzero))
    $taskBytesPerUpload=$(if($Policy-ceq'baseline'){$Pixels*16}else{16})
    Confirm-DeferredPerformance 'actual transient History upload allocation and release' ($Initialization.uploadBytes-eq($taskUploads*$taskBytesPerUpload)-and$Initialization.uploadAllocationBytes-ge$Initialization.uploadBytes-and$Initialization.beforeAllocationBytes-ge0-and$Initialization.withUploadsAllocationBytes-$Initialization.beforeAllocationBytes-eq$Initialization.uploadAllocationBytes-and$Initialization.afterAllocationBytes-eq$Initialization.beforeAllocationBytes-and$Initialization.completedSubmission-gt0-and$Initialization.fillCommands-eq(2*(4-$taskNonzero))-and$Initialization.copyCommands-ge(2*$taskNonzero))
}
function Get-DeferredInitializationSummary($Initialization){
    [ordered]@{mode=$Initialization.mode;targetBuffers=$Initialization.targetBuffers;targetBytes=$Initialization.targetBytes;nonzeroHistories=$Initialization.nonzeroHistories;uploadBuffers=$Initialization.uploadBuffers;
        uploadBytes=$Initialization.uploadBytes;uploadAllocationBytes=$Initialization.uploadAllocationBytes;beforeAllocationBytes=$Initialization.beforeAllocationBytes;withUploadsAllocationBytes=$Initialization.withUploadsAllocationBytes;afterAllocationBytes=$Initialization.afterAllocationBytes;
        transientAllocationBytes=([long]$Initialization.withUploadsAllocationBytes-[long]$Initialization.beforeAllocationBytes);completedSubmission=$Initialization.completedSubmission;
        scope='Initialization-only interval; constructor observation is a prefix, not ordinary whole-Renderer allocation or run peak.'}
}
function Confirm-DeferredRaw($Record,$ExpectedIds,[string]$Policy,$ExpectedSourceStages){
    $taskStages=@($Record.deferredStages);$taskPasses=@($Record.passes);$taskStamps=@($Record.timestamps)
    Confirm-DeferredPerformance 'actual Deferred profile and preserved optimized allocation' ($Record.pipeline-ceq'pipeline'-and$Record.width-eq1920-and$Record.height-eq1080-and$Record.allocationMode-ceq'optimized'-and$Record.allocationBytes-gt0)
    Confirm-DeferredPerformance 'actual diagnostic staging policy' ($Record.diagnosticStagingMode-ceq$(if($Policy-ceq'baseline'){'private-reference'}else{'shared-renderer'}))
    Confirm-DeferredHistoryInitialization $Record.historyInitialization $Policy (1920L*1080)
    $taskExpected=@($ExpectedSourceStages)
    Confirm-DeferredPerformance 'exact owned source stage names and IDs' ($taskStages.Count-eq$taskExpected.Count-and[string]::Join('|',@($taskStages.name))-ceq[string]::Join('|',@($taskExpected.name))-and[string]::Join('|',@($taskStages.passId))-ceq[string]::Join('|',@($taskExpected.passId)))
    Confirm-DeferredPerformance 'same completed source draw revision' ($taskStages[0].sourceDrawRevision-gt0-and@($taskStages.sourceDrawRevision|Select-Object -Unique).Count-eq1)
    Confirm-DeferredPerformance 'exact owned Post execution closure' ($taskPasses.Count-eq$ExpectedIds.Count-and$taskStamps.Count-eq$taskPasses.Count-and[string]::Join('|',@($taskPasses.passId|Sort-Object))-ceq[string]::Join('|',@($ExpectedIds|Sort-Object))-and[string]::Join('|',@($taskPasses.passId))-ceq[string]::Join('|',@($taskStamps.passId)))
    $taskActive=0.0;$taskPeriod=$null;$taskFirst=$null;$taskLastSubmission=0;$taskSourcePool=$null;$taskSourceEnd=$null;$taskSourceQuery=0
    $taskSourcePools=[Collections.Generic.HashSet[ulong]]::new()
    foreach($taskStage in $taskStages){
        $taskStamp=$taskStage.timestamp;Confirm-DeferredTimestamp $taskStamp $taskStage.passId
        $taskStart=Get-DeferredTicks $taskStamp.startTicks;$taskEnd=Get-DeferredTicks $taskStamp.endTicks
        if($null-eq$taskPeriod){$taskPeriod=[double]$taskStamp.periodNanoseconds;$taskFirst=$taskStart}
        if($taskStage.completedSubmission-eq$taskLastSubmission){
            # Each Cascade map and Lighting share one submission/pool. Successive bottom
            # timestamps partition that submission; individual top/bottom spans can overlap.
            Confirm-DeferredPerformance 'same source submission pool and query order' ($taskLastSubmission-gt0-and$taskStamp.queryPoolHandle-eq$taskSourcePool-and$taskStamp.startQuery-eq$taskSourceQuery-and$null-ne$taskSourceEnd)
            $taskBase=$taskSourceEnd
        }else{
            Confirm-DeferredPerformance 'next source submission starts a new query pool' ($taskStage.completedSubmission-gt$taskLastSubmission-and$taskStamp.startQuery-eq0-and$taskSourcePools.Add([ulong]$taskStamp.queryPoolHandle))
            $taskSourcePool=$taskStamp.queryPoolHandle;$taskBase=$taskStart
        }
        $taskMilliseconds=[double](Get-DeferredDelta $taskEnd $taskBase)*$taskPeriod/1000000
        Confirm-DeferredPerformance ($taskStage.passId+' completion partition') ((Test-DeferredNumber $taskStage.milliseconds)-and$null-eq$taskStage.unavailableReason-and[Math]::Abs([double]$taskStage.milliseconds-$taskMilliseconds)-le.000001-and[double]$taskStamp.periodNanoseconds-eq$taskPeriod-and$taskMilliseconds-le([double]$Record.totalMilliseconds+1))
        $taskLastSubmission=$taskStage.completedSubmission;$taskSourceEnd=$taskEnd;$taskSourceQuery=[long]$taskStamp.endQuery+1;$taskActive+=[double]$taskStage.milliseconds
    }
    $taskPrevious=$null;$taskPool=$null;$taskPost=0.0
    for($taskIndex=0;$taskIndex-lt$taskPasses.Count;$taskIndex++){
        $taskPass=$taskPasses[$taskIndex];$taskStamp=$taskStamps[$taskIndex];Confirm-DeferredTimestamp $taskStamp $taskPass.passId
        if($null-eq$taskPool){$taskPool=$taskStamp.queryPoolHandle}
        Confirm-DeferredPerformance 'same Post pool/order/period' ($taskStamp.queryPoolHandle-eq$taskPool-and$taskStamp.startQuery-eq$taskIndex*2-and[double]$taskStamp.periodNanoseconds-eq$taskPeriod)
        $taskStart=Get-DeferredTicks $taskStamp.startTicks;$taskEnd=Get-DeferredTicks $taskStamp.endTicks;$taskBase=$(if($null-eq$taskPrevious){$taskStart}else{$taskPrevious})
        $taskMilliseconds=[double](Get-DeferredDelta $taskEnd $taskBase)*$taskPeriod/1000000
        Confirm-DeferredPerformance ($taskPass.passId+' completion partition') ((Test-DeferredNumber $taskPass.gpuMilliseconds)-and(Test-DeferredNumber $taskPass.cpuRecordMilliseconds)-and$null-eq$taskPass.gpuUnavailableReason-and[Math]::Abs([double]$taskPass.gpuMilliseconds-$taskMilliseconds)-le.000001-and$taskMilliseconds-le([double]$Record.totalMilliseconds+1))
        $taskPost+=[double]$taskPass.gpuMilliseconds;$taskPrevious=$taskEnd
    }
    $taskActive+=$taskPost;$taskSpan=[double](Get-DeferredDelta $taskPrevious $taskFirst)*$taskPeriod/1000000
    Confirm-DeferredPerformance 'full active and elapsed GPU intervals' ((Test-DeferredNumber $Record.gpuStageMilliseconds)-and(Test-DeferredNumber $Record.gpuFrameSpanMilliseconds)-and[Math]::Abs([double]$Record.gpuStageMilliseconds-$taskActive)-le.000001-and[Math]::Abs([double]$Record.gpuFrameSpanMilliseconds-$taskSpan)-le.000001-and$taskActive-le($taskSpan+.000001)-and$taskSpan-le([double]$Record.totalMilliseconds+1))
    $taskCpuSum=0.0;foreach($taskPhase in $Record.cpuPhases){Confirm-DeferredPerformance 'finite CPU phase' (Test-DeferredNumber $taskPhase.milliseconds);$taskCpuSum+=[double]$taskPhase.milliseconds}
    Confirm-DeferredPerformance 'consecutive CPU partition' ($taskCpuSum-le([double]$Record.totalMilliseconds+.001))
    foreach($taskWait in $Record.fenceWaits){Confirm-DeferredPerformance 'nested wait finite' (Test-DeferredNumber $taskWait.milliseconds)}
    return $taskPost
}
function Get-DeferredSourceStats($Rows,[string]$Name){
    $taskValues=@(foreach($taskRow in $Rows){
        $taskNamed=@($taskRow.deferredStages|Where-Object name -CEQ $Name)
        if($taskNamed.Count-gt0){($taskNamed|Measure-Object -Property milliseconds -Sum).Sum}
    })
    if($taskValues.Count-eq0){return $null}
    Get-DeferredStats $taskValues
}
function Get-DeferredSourcePassStats($Rows,$ExpectedSourceStages){
    foreach($taskExpected in $ExpectedSourceStages){
        $taskValues=@(foreach($taskRow in $Rows){($taskRow.deferredStages|Where-Object passId -CEQ $taskExpected.passId).milliseconds})
        [ordered]@{name=$taskExpected.name;passId=$taskExpected.passId;milliseconds=Get-DeferredStats $taskValues}
    }
}
function Get-DeferredPostPassStats($Rows,$ExpectedPassIds){
    foreach($taskPassId in $ExpectedPassIds){
        $taskTimings=@(foreach($taskRow in $Rows){$taskRow.passes|Where-Object passId -CEQ $taskPassId})
        [ordered]@{passId=$taskPassId;gpuMilliseconds=Get-DeferredStats @($taskTimings.gpuMilliseconds);cpuRecordMilliseconds=Get-DeferredStats @($taskTimings.cpuRecordMilliseconds)}
    }
}
function Get-DeferredMemorySignals($Session){
    # Compare stable content/coverage fields only; native handles, allocation policy and
    # submission serials legitimately differ between Renderers and Runtime processes.
    [ordered]@{
        colors=@($Session.colorHashes)
        diagnostics=@($Session.diagnosticHashes|ForEach-Object{[ordered]@{frame=$_.frame;depth=$_.depthSha256;objectIds=$_.objectIdsSha256;legacyShadow=$_.legacyShadowSha256}})
        tensors=@($Session.tensors|ForEach-Object{[ordered]@{frame=$_.frame;id=$_.id;floats=$_.floats;sha256=$_.sha256}})
        histories=@($Session.historyHashes|ForEach-Object{[ordered]@{frame=$_.frame;id=$_.id;sha256=$_.sha256}})
        rois=@($Session.rois|ForEach-Object{[ordered]@{frame=$_.frame;resource=$_.resource;x=$_.x;y=$_.y;width=$_.width;height=$_.height;bytes=$_.bytes;sha256=$_.sha256}})
        warm=@($Session.warmHistoryHashes|ForEach-Object{[ordered]@{frame=$_.frame;id=$_.id;sha256=$_.sha256}})
        reset=@($Session.resetHistoryHashes|ForEach-Object{[ordered]@{frame=$_.frame;id=$_.id;sha256=$_.sha256}})
    }|ConvertTo-Json -Depth 12 -Compress
}
function Confirm-DeferredMemoryPair($Sessions,[bool]$Presentation){
    $taskPair=@($Sessions);$taskSuffix=$(if($Presentation){'-1080p'}else{''})
    Confirm-DeferredPerformance 'new comparison pair and normal native recovery' ($taskPair.Count-eq2-and$taskPair[0].allocation-ceq('baseline'+$taskSuffix)-and$taskPair[1].allocation-ceq('optimized'+$taskSuffix)-and@($taskPair|Where-Object{-not$_.completed-or$_.resources.created-ne$_.resources.destroyed-or$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.poisoned-or-not$_.deviceDestroyed-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
    foreach($taskIndex in 0..1){
        $taskSession=$taskPair[$taskIndex];$taskPolicy=$(if($taskIndex-eq0){'baseline'}else{'optimized'})
        Confirm-DeferredPerformance 'Direct diagnostic staging receipt' ($taskSession.diagnosticStagingMode-ceq$(if($taskIndex-eq0){'private-reference'}else{'shared-renderer'}))
        Confirm-DeferredPerformance 'ordinary and diagnostic capacities are separate' ($taskSession.afterDrawAllocationBytes-gt0-and$taskSession.afterDiagnosticAllocationBytes-ge$taskSession.afterDrawAllocationBytes-and$taskSession.resetPixelCount-gt0-and@($taskSession.warmHistoryHashes).Count-eq4-and@($taskSession.resetHistoryHashes).Count-eq4)
        Confirm-DeferredHistoryInitialization $taskSession.createdHistoryInitialization $taskPolicy $taskSession.resetPixelCount
        Confirm-DeferredHistoryInitialization $taskSession.warmReset $taskPolicy $taskSession.resetPixelCount
        if($Presentation){
            Confirm-DeferredPerformance '1080p retained ROI Tensor History and staging observations' ($taskSession.resetPixelCount-eq2073600-and$taskSession.resetNonPowerOfTwo-and@($taskSession.rois).Count-eq3-and@($taskSession.rois|Where-Object{$_.width-ne256-or$_.height-ne256-or$_.bytes-ne1048576}).Count-eq0-and@($taskSession.tensors).Count-eq1-and@($taskSession.tensorIds).Count-eq1-and$taskSession.afterRoiAllocationBytes-ge$taskSession.afterDrawAllocationBytes-and$taskSession.afterTensorAllocationBytes-ge$taskSession.afterRoiAllocationBytes-and$taskSession.afterDiagnosticAllocationBytes-eq$taskSession.afterTensorAllocationBytes)
        }
    }
    Confirm-DeferredPerformance 'new ordinary diagnostic and warm-reset capacities improve independently' ($taskPair[1].afterDrawAllocationBytes-lt$taskPair[0].afterDrawAllocationBytes-and$taskPair[1].afterDiagnosticAllocationBytes-lt$taskPair[0].afterDiagnosticAllocationBytes-and$taskPair[1].warmReset.uploadBytes-lt$taskPair[0].warmReset.uploadBytes-and$taskPair[1].warmReset.uploadAllocationBytes-lt$taskPair[0].warmReset.uploadAllocationBytes)
    Confirm-DeferredPerformance 'new policy exact retained and reset content' ((Get-DeferredMemorySignals $taskPair[0])-ceq(Get-DeferredMemorySignals $taskPair[1]))
}
function Get-DeferredCapacitySummary($Sessions){
    foreach($taskSession in $Sessions){
        [ordered]@{allocation=$taskSession.allocation;pixels=$taskSession.resetPixelCount;ordinaryAllocationBytes=$taskSession.afterDrawAllocationBytes;
            afterRoiAllocationBytes=$taskSession.afterRoiAllocationBytes;afterTensorAllocationBytes=$taskSession.afterTensorAllocationBytes;diagnosticAllocationBytes=$taskSession.afterDiagnosticAllocationBytes;
            diagnosticIncreaseBytes=([long]$taskSession.afterDiagnosticAllocationBytes-[long]$taskSession.afterDrawAllocationBytes);runPeakAllocationBytes=$taskSession.resources.peakAllocationBytes;
            createdHistoryInitialization=Get-DeferredInitializationSummary $taskSession.createdHistoryInitialization;warmReset=Get-DeferredInitializationSummary $taskSession.warmReset;
            recovered=($taskSession.resources.live-eq0-and$taskSession.resources.allocationBytes-eq0-and$taskSession.resources.created-eq$taskSession.resources.destroyed)}
    }
}
function Read-DeferredRows([string]$Directory,[string]$Kind){
    $taskRows=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    $taskFiles=@(Get-ChildItem -LiteralPath (Join-Path $Directory 'timing') -File -Filter ($Kind+'-*.ndjson'));Confirm-DeferredPerformance ($Kind+' raw timing files') ($taskFiles.Count-ge1)
    $script:taskRawValidation=$true
    try{foreach($taskFile in $taskFiles){foreach($taskLine in [IO.File]::ReadLines($taskFile.FullName)){$taskRow=$taskLine|ConvertFrom-Json -Depth 40;$taskKey=$taskRow.connectionId+'/'+$taskRow.sequence;Confirm-DeferredPerformance 'unique profile frame' (-not$taskRows.ContainsKey($taskKey));$taskRows.Add($taskKey,$taskRow)}}}finally{$script:taskRawValidation=$false}
    Confirm-DeferredPerformance ($Kind+' unique raw frame index') ($taskRows.Count-gt0)
    return ,$taskRows
}
function Verify-DeferredConsole([string]$Directory,[string]$Mode,[string]$Policy){
    $taskReport=Read-DeferredPerformance (Join-Path $Directory 'report.json');$taskProfile=Read-DeferredPerformance (Join-Path $Directory 'deferred-performance.json')
    Confirm-DeferredPerformance 'passed real Console profile' ($taskReport.status-ceq'passed'-and$taskReport.runtime-ceq$Mode-and$taskReport.gpu-and$null-eq$taskReport.failure-and@($taskReport.checks|Where-Object passed -ne $true).Count-eq0-and$taskProfile.consoleProcessId-eq$taskReport.consoleProcessId-and$taskProfile.runnerProcessId-ne$taskProfile.consoleProcessId-and$taskProfile.historyCount-eq4-and$taskProfile.payloadBytes-eq$taskPayload.Length-and$taskProfile.fixedComparisonTick-eq4-and$taskProfile.allocation-ceq$Policy)
    $taskExpectedSource=@($taskProfile.expectedSourceStages)
    $taskExpectedNames=@($taskExpectedSource.name);$taskShadowCount=@($taskExpectedSource|Where-Object name -CEQ 'shadow').Count
    $taskSourceShape=[string]::Join('|',@('geometry')+(@('shadow')*$taskShadowCount)+@('lighting'))
    Confirm-DeferredPerformance 'owned source stage receipt is bounded and unique' ($taskExpectedSource.Count-ge2-and$taskExpectedSource.Count-le7-and@($taskExpectedSource|Where-Object{$_.name-notin@('geometry','shadow','lighting','guides')-or[string]::IsNullOrWhiteSpace($_.passId)}).Count-eq0-and@($taskExpectedSource.passId|Select-Object -Unique).Count-eq$taskExpectedSource.Count-and$taskShadowCount-le4-and([string]::Join('|',$taskExpectedNames)-ceq$taskSourceShape-or[string]::Join('|',$taskExpectedNames)-ceq($taskSourceShape+'|guides')))
    $taskRun=$taskProfile.measurement;$taskSamples=@($taskProfile.samples)
    Confirm-DeferredPerformance 'representative window and zero normal images' ($taskRun.warmupSeconds-eq2-and$taskRun.measuredSeconds-eq6-and$taskRun.actualSeconds-ge6-and$taskRun.samples-eq$taskSamples.Count-and$taskSamples.Count-gt0-and$taskRun.imageReadbackBytes-eq0-and$taskRun.cpuImageTransferBytes-eq0-and$taskRun.diagnosticBytes-eq0)
    $taskProducer=Read-DeferredRows $Directory 'producer';$taskConsumer=Read-DeferredRows $Directory 'consumer';$taskUsed=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);$taskSelected=[Collections.Generic.List[object]]::new();$taskPostValues=[Collections.Generic.List[double]]::new();$taskPreviousSequence=0
    $script:taskRawValidation=$true
    try{foreach($taskSample in $taskSamples){
        $taskKey=$taskSample.connectionId+'/'+$taskSample.frameSequence;Confirm-DeferredPerformance 'sample maps to raw producer/consumer' ($taskUsed.Add($taskKey)-and$taskProducer.ContainsKey($taskKey)-and$taskConsumer.ContainsKey($taskKey)-and$taskSample.frameSequence-gt$taskPreviousSequence);$taskPreviousSequence=$taskSample.frameSequence
        $taskRaw=$taskProducer[$taskKey];$taskPresent=$taskConsumer[$taskKey]
        Confirm-DeferredPerformance 'actual process mapping and outer partition' ($taskRaw.processId-eq$taskProfile.runnerProcessId-and$taskPresent.processId-eq$taskProfile.consoleProcessId-and[Math]::Abs([double]$taskSample.roundTripMilliseconds+[double]$taskSample.publishMilliseconds-[double]$taskSample.totalMilliseconds)-le.000001-and$taskSample.serverMilliseconds-le($taskSample.roundTripMilliseconds+1))
        $taskPostValues.Add((Confirm-DeferredRaw $taskRaw $taskProfile.expectedPostPassIds $Policy $taskExpectedSource));$taskSelected.Add($taskRaw)
        foreach($taskPhase in $taskPresent.cpuPhases){Confirm-DeferredPerformance 'finite Present CPU phase' (Test-DeferredNumber $taskPhase.milliseconds)}
    }}finally{$script:taskRawValidation=$false}
    Confirm-DeferredPerformance 'all measured raw stages/passes validated' ($taskSelected.Count-eq$taskSamples.Count)
    $taskRendererCount=0;$taskShared=0;$taskPeak=0L
    foreach($taskConnection in @(Get-ChildItem -LiteralPath $Directory -Directory -Filter 'connection-*')){
        $taskShutdown=Read-DeferredPerformance (Join-Path $taskConnection.FullName 'shutdown.json');Confirm-DeferredPerformance 'normal Runner shutdown' ($taskShutdown.exited-and$taskShutdown.exitCode-eq0-and$taskShutdown.operation-ceq'graceful exit')
        $taskEvidence=Join-Path $taskConnection.FullName 'runner/renderer-evidence'
        $taskRetired=@(Read-DeferredPerformance (Join-Path $taskEvidence 'renderer-retirements.json'));$taskFinal=Read-DeferredPerformance (Join-Path $taskEvidence 'renderer-dispose.json')
        foreach($taskRenderer in @($taskRetired)+@($taskFinal)){
            $taskResources=$taskRenderer.resources;$taskRendererCount++;Confirm-DeferredPerformance 'normal Renderer recovery' ($taskResources.created-eq$taskResources.destroyed-and$taskResources.live-eq0-and$taskResources.allocationBytes-eq0-and-not$taskResources.poisoned-and$taskRenderer.deviceDestroyed-and$taskRenderer.deviceWaitIdleResult-eq0)
            $taskPeak=[Math]::Max($taskPeak,[long]$taskResources.peakAllocationBytes)
        }
        foreach($taskHandleFile in @(Get-ChildItem -LiteralPath $taskEvidence -File -Filter 'gpu-producer-handles-*.json')){
            $taskHandles=Read-DeferredPerformance $taskHandleFile.FullName;$taskShared++;Confirm-DeferredPerformance 'producer NT/process handle recovery' ($taskHandles.exportHandlesOpened-eq9-and$taskHandles.exportHandlesClosed-eq9-and$taskHandles.processHandlesOpened-eq1-and$taskHandles.processHandlesClosed-eq1-and$taskHandles.outstandingSlots-eq0-and$taskHandles.slotCount-eq0)
        }
    }
    $taskRetiredConsumers=@(Read-DeferredPerformance (Join-Path $Directory 'gpu-consumer-retirements.json'))
    Confirm-DeferredPerformance 'all shared connections and actual Present recovery' ($taskShared-eq$taskRetiredConsumers.Count-and$taskShared-ge1-and@($taskRetiredConsumers|Where-Object{$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.created-ne$_.resources.destroyed-or$_.resources.ntHandlesOpened-ne$_.resources.ntHandlesClosed-or-not$_.resources.deviceDestroyed-or$_.resources.idleResult-ne0-or$_.observation.imageReadbackBytes-ne0-or$_.observation.cpuImageTransferBytes-ne0-or$_.observation.presentFenceWaits-ne$_.observation.presentCount}).Count-eq0)
    $taskStats=[ordered]@{runtime=$Mode;allocation=$Policy;presentPerSecond=$taskRun.framesPerSecond;frameMeanMilliseconds=$taskRun.meanTotalMilliseconds;frameP95Milliseconds=$taskRun.p95TotalMilliseconds;frames=$taskSamples.Count;
        gpuActive=Get-DeferredStats @($taskSelected|ForEach-Object gpuStageMilliseconds);gpuFrameSpan=Get-DeferredStats @($taskSelected|ForEach-Object gpuFrameSpanMilliseconds);post=Get-DeferredStats $taskPostValues;
        postPasses=@(Get-DeferredPostPassStats $taskSelected $taskProfile.expectedPostPassIds);
        geometry=Get-DeferredSourceStats $taskSelected 'geometry';shadow=Get-DeferredSourceStats $taskSelected 'shadow';lighting=Get-DeferredSourceStats $taskSelected 'lighting';guides=Get-DeferredSourceStats $taskSelected 'guides';
        sourceStages=@(Get-DeferredSourcePassStats $taskSelected $taskExpectedSource);
        allocationMode='optimized';diagnosticStagingMode=$taskSelected[0].diagnosticStagingMode;constructorHistoryInitialization=Get-DeferredInitializationSummary $taskSelected[0].historyInitialization;
        ordinaryAllocationBytes=Get-DeferredStats @($taskSelected|ForEach-Object allocationBytes);allObservedRendererPeakBytes=$taskPeak;rendererRecoveryRecords=$taskRendererCount;sharedConnections=$taskShared;fixedColorSha256=$taskProfile.fixedComparisonColorSha256;payloadSha256=$taskProfile.payloadSha256;directory=[IO.Path]::GetRelativePath($taskOutput,$Directory)}
    $taskMeasurements.Add($taskStats)
}
try{
    $taskRevision=@(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD 2>$null);Confirm-DeferredPerformance 'source revision' ($LASTEXITCODE-eq0-and$taskRevision.Count-eq1)
    if($ConsoleDirectory){$taskConsole=Resolve-DeferredPerformance $ConsoleDirectory;Confirm-DeferredPerformance 'existing Console product' (Test-Path -LiteralPath (Join-Path $taskConsole 'Engine.DebugConsole.dll') -PathType Leaf)}
    else{
        $taskConsoleProject=Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj';$taskConsole=Join-Path $taskOutput 'build-console'
        $null=Invoke-DeferredPerformance 'console-restore' $taskDotnet @('restore',$taskConsoleProject,'-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','--locked-mode')
        $null=Invoke-DeferredPerformance 'console-build' $taskDotnet @('build',$taskConsoleProject,'-c','Release','-r','win-x64','-p:EnableGameDevelopment=true','-p:PublishAot=false','--no-restore','-o',$taskConsole)
    }
    $taskProbeProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj'
    if(-not$ExistingMemoryDirectory){$null=Invoke-DeferredPerformance 'probe-restore' $taskDotnet @('restore',$taskProbeProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')}
    foreach($taskMode in $(if($Runtime-ceq'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)})){
        $taskAot=$taskMode-ceq'NativeAOT';$taskBuild=Join-Path $taskOutput ('build-probe-'+$taskMode)
        if(-not$ExistingMemoryDirectory){$null=Invoke-DeferredPerformance ('probe-build-'+$taskMode) $taskDotnet @($(if($taskAot){'publish'}else{'build'}),$taskProbeProject,'-c','Release','-r','win-x64',('-p:PublishAot='+$taskAot.ToString().ToLowerInvariant()),'--no-restore','-o',$taskBuild)}
        $taskHost=$(if($taskAot){Join-Path $taskBuild 'Engine.Rendering.PipelineProbe.exe'}else{$taskDotnet});$taskPrefix=@();if(-not$taskAot){$taskPrefix+=Join-Path $taskBuild 'Engine.Rendering.PipelineProbe.dll'}
        $taskMemoryDirectory=$(if($ExistingMemoryDirectory){Join-Path (Resolve-DeferredPerformance $ExistingMemoryDirectory) ('memory-'+$taskMode)}else{Join-Path $taskOutput ('memory-'+$taskMode)})
        if(-not$ExistingMemoryDirectory){$null=Invoke-DeferredPerformance ('memory-'+$taskMode) $taskHost ($taskPrefix+@('deferred-memory-probe','--payload',$taskOwned,'--output',$taskMemoryDirectory))}
        $taskMemoryReport=Read-DeferredPerformance (Join-Path $taskMemoryDirectory 'report.json')
        Confirm-DeferredPerformance ($taskMode+' identical owned input') ($taskMemoryReport.payloadBytes-eq$taskPayload.Length-and$taskMemoryReport.payloadSha256-ceq(Get-FileHash -LiteralPath $taskOwned).Hash.ToLowerInvariant())
        Confirm-DeferredPerformance ($taskMode+' exact diagnostic comparison') ($taskMemoryReport.status-ceq'passed'-and$taskMemoryReport.runtime-ceq$taskMode-and@($taskMemoryReport.checks|Where-Object passed -ne $true).Count-eq0)
        Confirm-DeferredMemoryPair $taskMemoryReport.sessions $false
        Confirm-DeferredMemoryPair $taskMemoryReport.presentationSessions $true
        $taskMemory.Add([ordered]@{runtime=$taskMode;checks=$taskMemoryReport.checks.Count;sessions=$taskMemoryReport.sessions;presentationSessions=$taskMemoryReport.presentationSessions;
            capacity=@(Get-DeferredCapacitySummary $taskMemoryReport.sessions);presentationCapacity=@(Get-DeferredCapacitySummary $taskMemoryReport.presentationSessions);
            report=[IO.Path]::GetRelativePath($taskOutput,(Join-Path $taskMemoryDirectory 'report.json'))})
        # CoreCLR compares the new History-initialization/diagnostic-staging policies.
        # Both retain the previous optimized persistent allocation path. NativeAOT runs
        # the production path; its Direct probe compares both new policies as well.
        foreach($taskPolicy in $(if($taskMode-ceq'CoreCLR'){@('baseline','optimized')}else{@('optimized')})){
            $taskName='console-'+$taskMode+'-'+$taskPolicy;$taskRunDirectory=Join-Path $taskOutput $taskName
            $null=Invoke-DeferredPerformance $taskName $taskDotnet @((Join-Path $taskConsole 'Engine.DebugConsole.dll'),'--game-development','--deferred-performance-probe','--pipeline',$taskOwned,'--root',$taskRoot,'--dotnet',$taskDotnet,'--project',(Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj'),'--runtime',$taskMode,'--input',$taskInput,'--shaders',$taskShaders,'--development-shaders',$taskDevShaders,'--output',$taskRunDirectory,'--source-revision',$taskRevision[0].Trim()) ($taskPolicy-ceq'baseline')
            Verify-DeferredConsole $taskRunDirectory $taskMode $taskPolicy
        }
    }
    $taskCore=@($taskMeasurements|Where-Object runtime -CEQ 'CoreCLR')
    if($taskCore.Count-eq2){Confirm-DeferredPerformance 'same cold GPU display before/after' ($taskCore[0].fixedColorSha256-ceq$taskCore[1].fixedColorSha256-and$taskCore[0].payloadSha256-ceq$taskCore[1].payloadSha256)
        Confirm-DeferredPerformance 'ordinary actual memory reduced without restoring old persistent capacity' ($taskCore[1].ordinaryAllocationBytes.mean-lt$taskCore[0].ordinaryAllocationBytes.mean)}
    if($taskMemory.Count-eq2){
        foreach($taskIndex in 0..1){
            Confirm-DeferredPerformance ('both Runtime exact bounded retained/reset outputs '+$taskIndex) ((Get-DeferredMemorySignals $taskMemory[0].sessions[$taskIndex])-ceq(Get-DeferredMemorySignals $taskMemory[1].sessions[$taskIndex]))
            Confirm-DeferredPerformance ('both Runtime exact 1080p ROI Tensor and warm-reset outputs '+$taskIndex) ((Get-DeferredMemorySignals $taskMemory[0].presentationSessions[$taskIndex])-ceq(Get-DeferredMemorySignals $taskMemory[1].presentationSessions[$taskIndex]))
        }
    }
}catch{$taskFailure=$_.Exception.Message}
[ordered]@{status=$(if($null-eq$taskFailure){'passed'}else{'failed'});failure=$taskFailure;pipelineFileSha256=(Get-FileHash -LiteralPath $taskOwned).Hash.ToLowerInvariant();payloadBytes=$taskPayload.Length;
    runtime=$Runtime;checks=$taskChecks.ToArray();rawValidationConditions=$taskRawConditions;commands=$taskCommands.ToArray();measurements=$taskMeasurements.ToArray();memoryComparisons=$taskMemory.ToArray();
    scope='Same owned DPV5 without Cook; bounded all-Tensor/full-plane/4History and 1080p ROI/max-Tensor/warm-reset exact comparison. Both policies retain the prior optimized persistent capacity; baseline selects only full History uploads/private diagnostic staging, optimized selects seed-copy/shared staging. Actual Console 1080p Present, 2s warmup+6s representative manual idle Tick observation. Raw Geometry/each Shadow map/Lighting/Guide and Post completion partitions, named/Pass-ID distributions, active interval sum versus elapsed submission span. Ordinary allocation, diagnostic current capacity, History reset transient uploads and whole-run peak are separate; constructor initialization is a prefix observation. Normal CPU image transfer zero and graceful GPU/NT cleanup. No long-term/scanout/SDK/otherTarget/whole-regression certification.'}|ConvertTo-Json -Depth 60|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
if($null-ne$taskFailure){throw $taskFailure}
Write-Host ('Deferred GPU time/memory passed: '+$taskOutput)
