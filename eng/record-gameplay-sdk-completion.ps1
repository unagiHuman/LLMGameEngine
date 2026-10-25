[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-gameplay-sdk-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function G3-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function G3-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function G3-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function G3-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "G3_LOG: $Path"}}
$taskSdk=Join-Path $ArtifactDirectory 'EngineSdk-v3';$taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
# Reuse only the strict, read-only PNG type declaration from the prior Flow evidence tool.
$taskPixelTool=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'record-flow-completion.ps1'))
$taskPixelStart=$taskPixelTool.IndexOf("if(-not('FlowPngAudit'");$taskPixelEnd=$taskPixelTool.IndexOf('function Flow-Hash')
if($taskPixelStart-lt0-or$taskPixelEnd-le$taskPixelStart){throw 'G3_CAPTURE_READER'}
. ([ScriptBlock]::Create($taskPixelTool.Substring($taskPixelStart,$taskPixelEnd-$taskPixelStart)))
$taskSources=Get-Content -LiteralPath (Join-Path $taskSdk 'sources/source-manifest.json') -Raw|ConvertFrom-Json
$taskConsumer=G3-Json 'consumer-v4/report.json';$taskReference=G3-Json 'reference-proof-v3.json';$taskGenerator=G3-Json 'generator-compat-v4/report.json'
if($taskManifest.profiles.Count-ne15-or$taskManifest.files.Count-ne520-or$taskSources.files.Count-ne2154-or$taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne6-or
    $taskConsumer.commands.Count-ne21-or-not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty-or
    $taskGenerator.status-cne'passed'-or$taskGenerator.comparisons.Count-ne125-or$taskGenerator.rejected.Count-ne12){throw 'G3_SDK_RESULTS'}
foreach($taskFile in $taskManifest.files){
    $taskPath=Join-Path $taskSdk $taskFile.path
    if((Get-Item -LiteralPath $taskPath).Length-ne$taskFile.bytes-or(G3-Hash $taskPath)-cne$taskFile.sha256){throw 'G3_SDK_PAYLOAD_CHANGED'}
}
if($taskReference.status-cne'passed'-or$taskReference.manifestSha256-cne(G3-Hash (Join-Path $taskSdk 'binary-sdk.json'))-or$taskReference.engineReferenceSources.Count-ne10-or$taskReference.rawTemplateFiles.Count-ne20){throw 'G3_REFERENCE_PROOF'}
foreach($taskEntry in $taskReference.engineReferenceSources){
    if((G3-Hash (Join-Path $taskRoot $taskEntry.path))-cne$taskEntry.sha256-or(G3-Hash (Join-Path $taskSdk ('sources/'+$taskEntry.path)))-cne$taskEntry.sha256){throw 'G3_ENGINE_SOURCE_CHANGED'}
}
foreach($taskEntry in $taskReference.rawTemplateFiles){
    if((G3-Hash (Join-Path $taskSdk $taskEntry.path))-cne$taskEntry.sha256-or(G3-Hash (Join-Path $taskRoot ('assets/'+$taskEntry.path)))-cne$taskEntry.sha256){throw 'G3_TEMPLATE_CHANGED'}
}
$taskLibraryProof=@(foreach($taskRuntime in @('coreclr','nativeaot')){foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskSdk ('lib/scene-window/'+$taskRuntime)) -Filter '*.dll'){
    $taskBaseline=Join-Path $taskRoot ('artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/lib/scene-window/'+$taskRuntime+'/'+$taskFile.Name)
    [ordered]@{runtime=$taskRuntime;name=$taskFile.Name;sha256=(G3-Hash $taskFile.FullName);baselineEqual=(G3-Same $taskFile.FullName $taskBaseline)}
}})
foreach($taskRuntime in @('coreclr','nativeaot')){
    if(@($taskLibraryProof|Where-Object runtime -CEQ $taskRuntime).Count-ne15){throw 'G3_LIBRARY_COUNT'}
    $taskChanged=@($taskLibraryProof|Where-Object{$_.runtime-ceq$taskRuntime-and-not$_.baselineEqual})
    if($taskChanged.Count-ne1-or$taskChanged[0].name-cne'Engine.Gameplay.Scene.dll'){throw 'G3_LIBRARY_BOUNDARY'}
}
$taskCpuCases=@(@('events',67,'Event triggers: 67 checks passed;'),@('kit',65,'Gameplay kit: 65 checks passed;'),@('flow',53,'Scene flow: 53 checks passed;'))
foreach($taskCase in $taskCpuCases){foreach($taskRuntime in @('coreclr','native')){
    $taskKey=$taskCase[0]+'-cpu-'+$taskRuntime+'-v1';$taskReport=G3-Json ($taskKey+'/report.json');G3-Log ($taskKey+'/tests.log') $taskCase[2]
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'G3_CPU_RESULT'}
    $taskFamily=if($taskRuntime-ceq'coreclr'){'coreclr'}else{'nativeaot'}
    foreach($taskProduct in $taskReport.inputProducts){if((G3-Hash (Join-Path $taskSdk ('lib/scene-window/'+$taskFamily+'/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'G3_CPU_PRODUCT_CHANGED'}}
}}
$taskCompared=[Collections.Generic.List[object]]::new()
$taskCpuCompared=@(foreach($taskKey in @('events','kit','flow')){
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory ($taskKey+'-cpu-coreclr-v1/state')) -File){
        $taskOther=Join-Path $ArtifactDirectory ($taskKey+'-cpu-native-v1/state/'+$taskFile.Name)
        if(-not(G3-Same $taskFile.FullName $taskOther)){throw 'G3_CPU_BYTES_DIFFER'}
        [ordered]@{template=$taskKey;file=$taskFile.Name;bytes=$taskFile.Length;sha256=(G3-Hash $taskOther);equal=$true}
    }
})
foreach($taskKey in @('events','kit','flow')){
    $taskFiles=if($taskKey-ceq'flow'){@('checkpoint.bin','final.bin','result.txt','trace.txt')}elseif($taskKey-ceq'kit'){@('session.bin','logic.bin','kit-result.txt')}else{@('session.bin','logic.bin','event-result.txt')}
    foreach($taskFile in $taskFiles){
        $taskA=Join-Path $ArtifactDirectory ('consumer-v4/'+$taskKey+'-coreclr-window/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ('consumer-v4/'+$taskKey+'-nativeaot-window/'+$taskFile)
        if(-not(G3-Same $taskA $taskB)){throw 'G3_AUTHORITATIVE_BYTES_DIFFER'}
        $taskCompared.Add([ordered]@{template=$taskKey;file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(G3-Hash $taskA);equal=$true})
    }
}
foreach($taskRun in $taskConsumer.runs){
    $taskCount=if($taskRun.template-ceq'scene-flow'){3}else{4};$taskFrames=if($taskCount-eq3){60}else{40};$taskGpu=$taskRun.gpu
    if($taskRun.compileItems-ne$taskCount-or$taskRun.engineProjectReferences-ne0-or$taskGpu.frames-ne$taskFrames-or$taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or
        $taskGpu.rendererCreated-ne$taskGpu.rendererDestroyed-or$taskGpu.presenterCreated-ne$taskGpu.presenterDestroyed-or$taskGpu.handlesOpened-ne$taskGpu.handlesClosed){throw 'G3_WINDOW_RESULT'}
    if($taskRun.template-ceq'scene-flow'){
        if($taskGpu.sceneCreated-ne7-or$taskGpu.sceneDisposed-ne7-or$taskGpu.rendererCreated-ne666-or$taskGpu.presenterCreated-ne23-or$taskGpu.fontAcquired-ne619-or$taskGpu.fontReleased-ne619){throw 'G3_FLOW_RESOURCE_RESULT'}
    }elseif($taskRun.template-ceq'scene-kit'){
        if($taskGpu.score-ne13-or$taskGpu.rendererCreated-ne238-or$taskGpu.nativeTextAcquired-ne136-or$taskGpu.nativeTextReleased-ne136){throw 'G3_KIT_RESOURCE_RESULT'}
    }else{
        if($taskGpu.score-ne113-or$taskGpu.rendererCreated-ne230-or$taskGpu.nativeTextAcquired-ne117-or$taskGpu.nativeTextReleased-ne117){throw 'G3_EVENTS_RESOURCE_RESULT'}
    }
    $taskProfile=if($taskRun.runtime-ceq'CoreCLR'){'coreclr'}else{'nativeaot'}
    $taskProject=Get-Content -LiteralPath (Join-Path $taskRun.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($taskProject.binarySdk.manifestSha256-cne(G3-Hash (Join-Path $taskSdk 'binary-sdk.json'))-or$taskProject.binarySdk.profileId-cne($taskRun.template+'-v1')){throw 'G3_GAME_PIN_CHANGED'}
    foreach($taskFile in $taskProject.files){
        $taskActual=Join-Path $taskRun.game $taskFile.path
        if((Get-Item -LiteralPath $taskActual).Length-ne$taskFile.bytes-or(G3-Hash $taskActual)-cne$taskFile.sha256){throw 'G3_GENERATED_GAME_CHANGED'}
    }
    foreach($taskLibrary in $taskLibraryProof|Where-Object runtime -CEQ $taskProfile){
        # Native products are self-contained executables; CoreCLR products copy the accepted IL closure.
        if($taskProfile-ceq'coreclr'-and(G3-Hash (Join-Path $taskRun.product $taskLibrary.name))-cne$taskLibrary.sha256){throw 'G3_GAME_LIBRARY_CHANGED'}
    }
}
G3-Log 'history-audit-v1/audit-final.log' 'Events: 354 / 354'
G3-Log 'history-audit-v1/audit-final.log' 'Only CoreCLR: 13|event-demo|3|score|exit|'
G3-Log 'history-audit-v1/audit-final.log' 'Only NativeAOT: 15|event-demo|3|score|exit|'
foreach($taskEntry in $taskConsumer.inputComparisons){
    $taskKey=$taskEntry.template.Substring(6)
    $taskA=Join-Path $ArtifactDirectory ('consumer-v4/'+$taskKey+'-coreclr-window/'+$taskEntry.file);$taskB=Join-Path $ArtifactDirectory ('consumer-v4/'+$taskKey+'-nativeaot-window/'+$taskEntry.file)
    if((G3-Hash $taskA)-cne$taskEntry.coreclrSha256-or(G3-Hash $taskB)-cne$taskEntry.nativeaotSha256-or(G3-Same $taskA $taskB)-ne$taskEntry.equal){throw 'G3_INPUT_RECORD_CHANGED'}
}
$taskImages=@(foreach($taskKey in @('events','kit','flow')){
    $taskCaptures=if($taskKey-ceq'flow'){@('title','pause','near','travel','failed-candidate','game-over','retry','far')}else{@('hover','pressed','near','keyboard-focus','resized','travel','far')}
    foreach($taskCapture in $taskCaptures){
        $taskA=Join-Path $ArtifactDirectory ('consumer-v4/'+$taskKey+'-coreclr-window/'+$taskCapture+'.png');$taskB=Join-Path $ArtifactDirectory ('consumer-v4/'+$taskKey+'-nativeaot-window/'+$taskCapture+'.png')
        $taskDelta=[FlowPngAudit]::Compare($taskA,$taskB)
        [ordered]@{template=$taskKey;capture=$taskCapture;width=1920;height=1080;differentPixels=$taskDelta[0];maximumChannelDifference=$taskDelta[1];bounds=@($taskDelta[2..5]);coreclrSha256=(G3-Hash $taskA);nativeaotSha256=(G3-Hash $taskB)}
    }
})
[ordered]@{status='passed';scope='Windows Source-free events / Gameplay Kit / Scene Flow SDK';sdk=$taskSdk;manifestSha256=(G3-Hash (Join-Path $taskSdk 'binary-sdk.json'));
    sourceFingerprint=$taskManifest.sourceFingerprint;profiles=15;payloadFiles=520;payloadBytes=($taskManifest.files|Measure-Object bytes -Sum).Sum;referenceSourceFiles=2154;libraryProof=$taskLibraryProof;
    consumer=$taskConsumer;cpuChecksPerRuntime=@(67,65,53);cpuByteComparisons=$taskCpuCompared;authoritativeByteComparisons=$taskCompared.ToArray();inputTraceComparison=$taskConsumer.inputComparisons;
    generatorCompatibility=[ordered]@{unchangedFiles=125;rejectedDescriptors=12};referenceProof=$taskReference;images=$taskImages;
    f10ExitActionVerified=$true;completeGameCheckpoint=$false;crossOwnerSimulationStepAtomic=$false;webVerified=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 16|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
