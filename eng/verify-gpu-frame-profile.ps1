#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$RunDirectory,[switch]$DeviceLocalBuffers)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskRun=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($RunDirectory)){$RunDirectory}else{Join-Path $taskRoot $RunDirectory}))
$taskChecks=0;$taskWrap=[Numerics.BigInteger]::Pow(2,64)
function Confirm-ProfileEvidence([string]$Name,[bool]$Passed){if(-not$Passed){throw ('GPU profile evidence failed: '+$Name)};$script:taskChecks++}
function Read-ProfileEvidence([string]$Path){Confirm-ProfileEvidence ('file '+$Path) (Test-Path -LiteralPath $Path -PathType Leaf);Get-Content -LiteralPath $Path -Raw|ConvertFrom-Json}
function Test-ProfileNumber($Value){$null-ne$Value-and[double]::IsFinite([double]$Value)-and[double]$Value-ge0}
function Get-ProfileKey($Record){$taskId=[Guid]::Empty;Confirm-ProfileEvidence 'frame key' ([Guid]::TryParse([string]$Record.connectionId,[ref]$taskId)-and$taskId-ne[Guid]::Empty-and$Record.sequence-gt0);$taskId.ToString('D')+'/'+$Record.sequence}
function Read-ProfileRows([string]$Kind){
    $taskFiles=@(Get-ChildItem -LiteralPath (Join-Path $taskRun 'timing') -File -Filter ($Kind+'-*.ndjson'));Confirm-ProfileEvidence ($Kind+' timing files') ($taskFiles.Count-ge1)
    $taskRows=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach($taskFile in $taskFiles){foreach($taskLine in [IO.File]::ReadLines($taskFile.FullName)){Confirm-ProfileEvidence ($Kind+' nonempty row') (-not[string]::IsNullOrWhiteSpace($taskLine));$taskRecord=$taskLine|ConvertFrom-Json;$taskKey=Get-ProfileKey $taskRecord;Confirm-ProfileEvidence ($Kind+' unique '+$taskKey) (-not$taskRows.ContainsKey($taskKey));$taskRows.Add($taskKey,$taskRecord)}}
    return ,$taskRows
}
function Get-ProfileTicks($Value){
    $taskText=[string]$Value;Confirm-ProfileEvidence 'uint64 timestamp encoding' ($taskText-cmatch'^[0-9]+$');$taskTicks=[Numerics.BigInteger]::Parse($taskText,[Globalization.CultureInfo]::InvariantCulture);Confirm-ProfileEvidence 'uint64 timestamp range' ($taskTicks-ge0-and$taskTicks-lt$taskWrap);$taskTicks
}
function Get-ProfileDelta([Numerics.BigInteger]$End,[Numerics.BigInteger]$Start){$taskDelta=$End-$Start;if($taskDelta-lt0){$taskDelta+=$taskWrap};$taskDelta}
function Confirm-ProfilePhases($Record,[string[]]$Names){
    Confirm-ProfileEvidence 'finite inner total' (Test-ProfileNumber $Record.totalMilliseconds)
    Confirm-ProfileEvidence 'ordered CPU phases' ([string]::Join('|',@($Record.cpuPhases|ForEach-Object name))-ceq[string]::Join('|',$Names))
    $taskSum=0.0;foreach($taskPhase in $Record.cpuPhases){Confirm-ProfileEvidence ('CPU phase '+$taskPhase.name) (Test-ProfileNumber $taskPhase.milliseconds);$taskSum+=[double]$taskPhase.milliseconds}
    # Phases are consecutive durations, not absolute timestamps. Nonnegative durations
    # establish a monotonic cumulative timeline; the inner total excludes file output.
    Confirm-ProfileEvidence 'CPU phase sum within inner total' ($taskSum-le([double]$Record.totalMilliseconds+0.001))
}
function Confirm-ProfileGpu($Record,[string[]]$PassNames){
    Confirm-ProfileEvidence 'executed pass IDs' ([string]::Join('|',@($Record.passes|ForEach-Object passId))-ceq[string]::Join('|',$PassNames))
    Confirm-ProfileEvidence 'executed timestamp IDs' ([string]::Join('|',@($Record.timestamps|ForEach-Object passId))-ceq[string]::Join('|',$PassNames))
    $taskPrevious=$null;$taskFirst=$null;$taskLast=$null;$taskGpuSum=0.0;$taskPeriod=$null;$taskPool=$null
    for($taskIndex=0;$taskIndex-lt$PassNames.Count;$taskIndex++){
        $taskPass=$Record.passes[$taskIndex];$taskStamp=$Record.timestamps[$taskIndex]
        # This helper certifies only the captured 64-bit GPU. Smaller widths need a
        # separate wrap-period bound; rejecting them prevents a false success.
        Confirm-ProfileEvidence 'supported timestamp width and success' ($taskStamp.validBits-eq64-and$taskStamp.queryResult-eq0-and$taskStamp.queryPoolHandle-gt0-and$taskStamp.startQuery-eq($taskIndex*2)-and$taskStamp.endQuery-eq($taskIndex*2+1)-and(Test-ProfileNumber $taskStamp.periodNanoseconds)-and$taskStamp.periodNanoseconds-gt0)
        if($null-eq$taskPeriod){$taskPeriod=[double]$taskStamp.periodNanoseconds;$taskPool=$taskStamp.queryPoolHandle}
        Confirm-ProfileEvidence 'same query pool and timestamp period' ($taskStamp.queryPoolHandle-eq$taskPool-and[double]$taskStamp.periodNanoseconds-eq$taskPeriod)
        $taskStart=Get-ProfileTicks $taskStamp.startTicks;$taskEnd=Get-ProfileTicks $taskStamp.endTicks
        if($null-eq$taskFirst){$taskFirst=$taskStart};$taskLast=$taskEnd;$taskBase=$taskPrevious;if($null-eq$taskBase){$taskBase=$taskStart}
        $taskMilliseconds=[double](Get-ProfileDelta $taskEnd $taskBase)*$taskPeriod/1000000
        Confirm-ProfileEvidence ($taskPass.passId+' completion delta') ((Test-ProfileNumber $taskPass.cpuRecordMilliseconds)-and(Test-ProfileNumber $taskPass.gpuMilliseconds)-and$null-eq$taskPass.gpuUnavailableReason-and[Math]::Abs([double]$taskPass.gpuMilliseconds-$taskMilliseconds)-le0.000001)
        # TOP spans may overlap previous BOTTOM; do not demand non-overlap or add
        # those spans. A uint64 wrap is handled by exact BigInteger modulo arithmetic.
        $taskPairDuration=[double](Get-ProfileDelta $taskEnd $taskStart)*$taskPeriod/1000000
        Confirm-ProfileEvidence 'timestamp interval plausible within frame' ($taskMilliseconds-le([double]$Record.totalMilliseconds+1)-and$taskPairDuration-le([double]$Record.totalMilliseconds+1))
        $taskGpuSum+=[double]$taskPass.gpuMilliseconds;$taskPrevious=$taskEnd
    }
    $taskRaw=[double](Get-ProfileDelta $taskLast $taskFirst)*$taskPeriod/1000000
    Confirm-ProfileEvidence 'GPU completion partition equals raw interval' ([Math]::Abs($taskGpuSum-$taskRaw)-le0.000001)
}
function Confirm-ProfileMemory($Record){
    $taskNames=@('extracted','bloom','tone','fxaa','scaled','packed');$taskMemory=@($Record.memory)
    Confirm-ProfileEvidence 'pipeline memory closure' ($taskMemory.Count-eq7-and@($taskMemory|Group-Object resource|Where-Object Count -ne 1).Count-eq0-and[string]::Join('|',@($taskMemory.resource|Sort-Object))-ceq[string]::Join('|',@((@('dummy')+$taskNames)|Sort-Object)))
    foreach($taskName in $taskNames){
        $taskBuffer=@($taskMemory|Where-Object resource -CEQ $taskName)[0];$taskFlags=@([string]$taskBuffer.properties-split',\s*');$taskLocal=$taskFlags-ccontains'DeviceLocalBit'
        Confirm-ProfileEvidence ($taskName+' expected memory') ($taskBuffer.bytes-eq33177600-and$taskBuffer.allocationBytes-ge$taskBuffer.bytes-and$taskFlags-ccontains'HostVisibleBit'-and$taskFlags-ccontains'HostCoherentBit'-and$taskLocal-eq$DeviceLocalBuffers.IsPresent-and$taskBuffer.heapBytes-ge$taskBuffer.allocationBytes)
        if($DeviceLocalBuffers){Confirm-ProfileEvidence ($taskName+' device-local heap') (@([string]$taskBuffer.heapProperties-split',\s*')-ccontains'DeviceLocalBit')}
    }
}
Confirm-ProfileEvidence 'existing completed directory' (Test-Path -LiteralPath $taskRun -PathType Container)
$taskConsole=Read-ProfileEvidence (Join-Path $taskRun 'report.json');$taskReport=Read-ProfileEvidence (Join-Path $taskRun 'gpu-frame-profile.json')
Confirm-ProfileEvidence 'passed Console report' ($taskConsole.status-ceq'passed'-and$null-eq$taskConsole.failure-and$taskConsole.runtime-ceq'CoreCLR'-and$taskConsole.gpu-eq$true-and@($taskConsole.checks).Count-ge1-and@($taskConsole.checks|Where-Object passed -ne $true).Count-eq0)
Confirm-ProfileEvidence 'profile report identities' ($taskReport.schemaVersion-eq1-and$taskReport.consoleProcessId-eq$taskConsole.consoleProcessId-and$taskReport.runnerProcessId-gt0-and$taskReport.runnerProcessId-ne$taskReport.consoleProcessId-and@($taskReport.runs).Count-eq2)
$taskProducers=Read-ProfileRows 'producer';$taskConsumers=Read-ProfileRows 'consumer';$taskMeasured=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$taskProducerPhases=@('validate-assets-scene-uniforms','graph-command-record','draw-submit-and-fence','timestamp-results','draw-result-metadata','shared-copy-record-submit-and-fence')
$taskConsumerPhases=@('acquire-image','command-record','queue-submit','queue-present-call','draw-fence-wait','present-fence-wait','present-result')
$taskCaseNames=@('forward-1080p','pipeline-bloom-fxaa-1080p');$taskConnections=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
Confirm-ProfileEvidence 'exact measured case names' ([string]::Join('|',@($taskReport.runs|ForEach-Object case))-ceq[string]::Join('|',$taskCaseNames))
foreach($taskCase in $taskReport.runs){
    $taskSamples=@($taskReport.samples|Where-Object case -CEQ $taskCase.case)
    Confirm-ProfileEvidence ($taskCase.case+' measured window') ($taskCase.warmupSeconds-eq2-and$taskCase.measuredSeconds-eq6-and(Test-ProfileNumber $taskCase.actualSeconds)-and$taskCase.actualSeconds-ge6-and$taskCase.samples-eq$taskSamples.Count-and$taskSamples.Count-gt0-and$taskCase.imageReadbackBytes-eq0-and$taskCase.cpuImageTransferBytes-eq0-and$taskCase.diagnosticBytes-eq0)
    $taskPreviousSequence=0;$taskCaseConnection=$null
    foreach($taskSample in $taskSamples){
        $taskKey=Get-ProfileKey ([pscustomobject]@{connectionId=$taskSample.connectionId;sequence=$taskSample.frameSequence})
        Confirm-ProfileEvidence 'unique measured pair and timing records' ($taskMeasured.Add($taskKey)-and$taskProducers.ContainsKey($taskKey)-and$taskConsumers.ContainsKey($taskKey))
        if($null-eq$taskCaseConnection){$taskCaseConnection=$taskSample.connectionId};Confirm-ProfileEvidence 'measured sequence monotonic' ($taskSample.connectionId-ceq$taskCaseConnection-and$taskSample.frameSequence-gt$taskPreviousSequence-and$taskSample.tick-gt0);$taskPreviousSequence=$taskSample.frameSequence;$null=$taskConnections.Add($taskSample.connectionId)
        $taskProducer=$taskProducers[$taskKey];$taskConsumer=$taskConsumers[$taskKey]
        Confirm-ProfileEvidence 'measured process IDs and 1080p' ($taskProducer.processId-eq$taskReport.runnerProcessId-and$taskConsumer.processId-eq$taskReport.consoleProcessId-and$taskProducer.width-eq1920-and$taskProducer.height-eq1080)
        foreach($taskTiming in @($taskSample.roundTripMilliseconds,$taskSample.serverMilliseconds,$taskSample.publishMilliseconds,$taskSample.totalMilliseconds)){Confirm-ProfileEvidence 'finite outer CPU duration' (Test-ProfileNumber $taskTiming)}
        Confirm-ProfileEvidence 'outer CPU phase partition' ([Math]::Abs($taskSample.roundTripMilliseconds+$taskSample.publishMilliseconds-$taskSample.totalMilliseconds)-le0.000001-and$taskSample.serverMilliseconds-le($taskSample.roundTripMilliseconds+1))
        Confirm-ProfilePhases $taskProducer $taskProducerPhases;Confirm-ProfilePhases $taskConsumer $taskConsumerPhases
        foreach($taskWait in $taskProducer.fenceWaits){Confirm-ProfileEvidence 'nested fence wait duration' (Test-ProfileNumber $taskWait.milliseconds)}
        $taskPassNames=@('shadow-pass','forward-pass')
        if($taskCase.case-ceq'forward-1080p'){Confirm-ProfileEvidence 'forward identity' ($taskProducer.pipeline-ceq'forward'-and@($taskProducer.memory).Count-eq0)}
        else{Confirm-ProfileEvidence 'pipeline identity' ($taskProducer.pipeline-ceq'pipeline');$taskPassNames+=@('extract-pass','bloom-pass','tone-color-pass','fxaa-pass','scale-pass','ui-pack-pass','output-copy-pass');Confirm-ProfileMemory $taskProducer}
        Confirm-ProfileGpu $taskProducer $taskPassNames
    }
}
Confirm-ProfileEvidence 'all measured samples mapped' ($taskMeasured.Count-eq@($taskReport.samples).Count-and$taskConnections.Count-eq2)
$taskRetirements=@(Read-ProfileEvidence (Join-Path $taskRun 'gpu-consumer-retirements.json'));Confirm-ProfileEvidence 'consumer retirement count' ($taskRetirements.Count-eq2)
foreach($taskRetirement in $taskRetirements){
    $taskResource=$taskRetirement.resources;$taskObservation=$taskRetirement.observation
    Confirm-ProfileEvidence 'consumer reclaimed after Present' ($taskConnections.Contains($taskRetirement.connectionId)-and$taskRetirement.producerProcessId-eq$taskReport.runnerProcessId-and$taskResource.created-gt0-and$taskResource.created-eq$taskResource.destroyed-and$taskResource.live-eq0-and$taskResource.allocationBytes-eq0-and$taskResource.submitted-eq$taskResource.completed-and$taskResource.ntHandlesOpened-eq9-and$taskResource.ntHandlesClosed-eq9-and$taskResource.deviceDestroyed-eq$true-and$taskResource.idleResult-eq0-and$taskObservation.width-eq1920-and$taskObservation.height-eq1080-and$taskObservation.presentCount-gt0-and$taskObservation.presentFenceWaits-eq$taskObservation.presentCount-and$taskObservation.imageReadbackBytes-eq0-and$taskObservation.cpuImageTransferBytes-eq0)
}
$taskRunnerConnections=@(Get-ChildItem -LiteralPath $taskRun -Directory -Filter 'connection-*');Confirm-ProfileEvidence 'one normal Runner connection' ($taskRunnerConnections.Count-eq1)
$taskShutdown=Read-ProfileEvidence (Join-Path $taskRunnerConnections[0].FullName 'shutdown.json');Confirm-ProfileEvidence 'Runner graceful exit' ($taskShutdown.processId-eq$taskReport.runnerProcessId-and$taskShutdown.exited-eq$true-and$taskShutdown.exitCode-eq0-and$taskShutdown.operation-ceq'graceful exit')
$taskEvidence=Join-Path $taskRunnerConnections[0].FullName 'runner/renderer-evidence';$taskDispose=Read-ProfileEvidence (Join-Path $taskEvidence 'renderer-dispose.json')
Confirm-ProfileEvidence 'final renderer Dispose' ($taskDispose.resources.live-eq0-and$taskDispose.resources.allocationBytes-eq0-and-not$taskDispose.resources.poisoned-and$taskDispose.deviceDestroyed-eq$true-and$taskDispose.deviceWaitIdleResult-eq0)
$taskRenderers=@(Read-ProfileEvidence (Join-Path $taskEvidence 'renderer-retirements.json'));Confirm-ProfileEvidence 'all renderer retirements' ($taskRenderers.Count-ge4-and@($taskRenderers|Where-Object {$_.processId-ne$taskReport.runnerProcessId-or$_.resources.created-ne$_.resources.destroyed-or$_.resources.live-ne0-or$_.resources.allocationBytes-ne0-or$_.resources.poisoned-or$_.deviceDestroyed-ne$true-or$_.deviceWaitIdleResult-ne0}).Count-eq0)
$taskHandleFiles=@(Get-ChildItem -LiteralPath $taskEvidence -File -Filter 'gpu-producer-handles-*.json');Confirm-ProfileEvidence 'two producer handle retirements' ($taskHandleFiles.Count-eq2)
foreach($taskFile in $taskHandleFiles){$taskHandles=Read-ProfileEvidence $taskFile.FullName;Confirm-ProfileEvidence 'producer handles closed and adopted' ($null-eq$taskHandles.connectionId-and$taskHandles.slotCount-eq0-and$taskHandles.outstandingSlots-eq0-and$taskHandles.exportHandlesOpened-eq9-and$taskHandles.exportHandlesClosed-eq9-and$taskHandles.processHandlesOpened-eq1-and$taskHandles.processHandlesClosed-eq1-and$taskHandles.remoteHandlesDuplicated-eq9-and$taskHandles.remoteHandlesAdopted-eq9-and$taskHandles.remoteHandlesRevoked-eq0)}
Write-Output ('GPU profile evidence passed: '+$taskMeasured.Count+' measured frames, '+$taskChecks+' checks, device-local outputs='+$DeviceLocalBuffers.IsPresent+'. Existing run was read only.')
