[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-audio-sdk-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory));$taskSdk=Join-Path $ArtifactDirectory 'EngineSdk-v1'
function AudioSdk-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function AudioSdk-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function AudioSdk-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function AudioSdk-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "AUDIO_SDK_LOG: $Path"}}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
$taskSource=Get-Content -LiteralPath (Join-Path $taskSdk 'sources/source-manifest.json') -Raw|ConvertFrom-Json
$taskConsumer=AudioSdk-Json 'consumer-v1/report.json';$taskReferences=AudioSdk-Json 'reference-proof-v1.json'
if($taskManifest.profiles.Count-ne12-or$taskManifest.files.Count-ne497-or$taskSource.files.Count-ne2136-or
    $taskConsumer.status-cne'passed'-or$taskConsumer.template-cne'scene-audio'-or$taskConsumer.runs.Count-ne2-or$taskConsumer.commands.Count-ne7-or
    -not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty-or
    $taskReferences.status-cne'passed'-or$taskReferences.runs.Count-ne2){throw 'AUDIO_SDK_INCOMPLETE'}
foreach($taskFile in $taskManifest.files){
    $taskPath=Join-Path $taskSdk $taskFile.path
    if((Get-Item -LiteralPath $taskPath).Length-ne$taskFile.bytes-or(AudioSdk-Hash $taskPath)-cne$taskFile.sha256){throw "AUDIO_SDK_PAYLOAD_CHANGED: $($taskFile.path)"}
}
foreach($taskCommand in $taskConsumer.commands){if($taskCommand.exitCode-ne0){throw 'AUDIO_SDK_COMMAND_FAILED'}}
if((Test-Path -LiteralPath (Join-Path $taskConsumer.sdk 'src'))-or(Test-Path -LiteralPath (Join-Path $taskConsumer.sdk 'sources'))){throw 'AUDIO_SDK_SOURCE_PRESENT'}
$taskGameManifest=Get-Content -LiteralPath (Join-Path $taskConsumer.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if($taskGameManifest.schemaVersion-ne13-or$taskGameManifest.templateId-cne'scene-audio-v1'-or$taskGameManifest.binarySdk.profileId-cne'scene-audio-v1'-or
    $taskGameManifest.binarySdk.manifestSha256-cne(AudioSdk-Hash (Join-Path $taskSdk 'binary-sdk.json'))-or$taskGameManifest.publicProjectReferences.Count-ne0){throw 'AUDIO_SDK_BINDING'}
foreach($taskRun in $taskConsumer.runs){
    $taskGpu=$taskRun.gpu;$taskAudio=$taskRun.audio
    if($taskRun.compileItems-ne4-or$taskRun.engineProjectReferences-ne0-or$taskRun.referenceSourcesPresent-or$taskGpu.frames-ne40-or$taskGpu.score-ne3-or
        $taskGpu.uiActivations-ne5-or$taskGpu.worldClicks-ne1-or$taskGpu.cancelledPresses-ne1-or$taskGpu.blockedDown-ne4-or-not$taskGpu.resized-or
        -not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or$taskGpu.diagnosticCaptures-ne7-or$taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or
        $taskGpu.rendererCreated-ne230-or$taskGpu.rendererDestroyed-ne230-or$taskGpu.presenterCreated-ne24-or$taskGpu.presenterDestroyed-ne24-or
        $taskGpu.handlesOpened-ne9-or$taskGpu.handlesClosed-ne9-or$taskGpu.nativeTextAcquired-ne85-or$taskGpu.nativeTextReleased-ne85-or
        $taskAudio.deviceStatus-cne'closed'-or$taskAudio.effects-ne3-or$taskAudio.pauseToggles-ne2-or$taskAudio.cacheImports-ne2-or$taskAudio.playedFrames-le0-or
        $taskAudio.submitted-le0-or$taskAudio.submitted-ne$taskAudio.completed+$taskAudio.cancelled-or$taskAudio.allocations-ne8-or$taskAudio.frees-ne8-or
        $taskAudio.prepared-ne4-or$taskAudio.unprepared-ne4-or$taskAudio.handlesOpened-ne1-or$taskAudio.handlesClosed-ne1){throw 'AUDIO_SDK_GAME_RESULT'}
}
foreach($taskRun in $taskReferences.runs){
    if($taskRun.compileItems-ne4-or$taskRun.projectReferences-ne0-or$taskRun.engineReferences.Count-ne11){throw 'AUDIO_SDK_REFERENCE_GRAPH'}
    foreach($taskReference in $taskRun.engineReferences){
        $taskDll=Join-Path $taskSdk ('lib/scene-window/'+$taskRun.runtime+'/'+$taskReference.assembly+'.dll')
        if($taskReference.sha256-cne(AudioSdk-Hash $taskDll)-or$taskReference.sha256-cne(AudioSdk-Hash $taskReference.hintPath)){throw 'AUDIO_SDK_REFERENCE_CHANGED'}
    }
}
$taskEqual=@(foreach($taskName in @('session.bin','logic.bin','events.txt','music.audio','effect.audio','assets/music.wav','assets/effect.wav','preview.wav')){
    $taskA=Join-Path $ArtifactDirectory "consumer-v1/coreclr-window/$taskName";$taskB=Join-Path $ArtifactDirectory "consumer-v1/nativeaot-window/$taskName"
    $taskPrior=Join-Path $taskRoot "artifacts/instant-game-audio-20261019/scene-coreclr-v1/gpu/$taskName"
    if(-not(AudioSdk-Same $taskA $taskB)-or-not(AudioSdk-Same $taskA $taskPrior)){throw "AUDIO_SDK_STATE_BYTES: $taskName"}
    [ordered]@{path=$taskName;byteEqual=$true;previousGameEqual=$true;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(AudioSdk-Hash $taskA)}
})
foreach($taskCase in @('cpu-coreclr-v1','cpu-native-v1')){
    AudioSdk-Log "$taskCase/tests.log" 'Audio CPU: 56 checks passed;'
    if((AudioSdk-Json "$taskCase/report.json").status-cne'passed'){throw 'AUDIO_SDK_CPU'}
}
if(-not(AudioSdk-Same (Join-Path $ArtifactDirectory 'cpu-coreclr-v1/state/mixed.pcm') (Join-Path $ArtifactDirectory 'cpu-native-v1/state/mixed.pcm'))){throw 'AUDIO_SDK_PCM'}
$taskCompatibility=AudioSdk-Json 'generator-current-v1/report.json';$taskReject=AudioSdk-Json 'template-rejection-v1/report.json'
if($taskCompatibility.status-cne'passed'-or$taskCompatibility.templates-ne11-or$taskCompatibility.files-ne118-or-not$taskCompatibility.allByteEqual-or
    $taskReject.status-cne'passed'-or$taskReject.checks.Count-ne3){throw 'AUDIO_SDK_GENERATOR_RESULT'}
foreach($taskDirectory in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'generator-baseline-v1') -Directory){
    foreach($taskFile in Get-ChildItem -LiteralPath $taskDirectory.FullName -File){
        if(-not(AudioSdk-Same $taskFile.FullName (Join-Path $ArtifactDirectory ('generator-current-v1/'+$taskDirectory.Name+'/'+$taskFile.Name)))){throw 'AUDIO_SDK_OLD_TEMPLATE_CHANGED'}
    }
}
foreach($taskCase in @(@('PointerPicking.Tests','Pointer picking: 53 checks passed.'),@('InputActions.Tests','Input actions/camera: 36 checks passed.'),
    @('InputReplay.Tests','InputReplay passed: 71;'),@('UiWidgets.Tests','UI widgets: 60 checks passed;'),@('TextAssets.Tests','Text assets: 33 checks passed;'),@('TextCache.Tests','Text cache: 39 checks passed;'))){
    AudioSdk-Log "legacy-cpu-v1/$($taskCase[0]).log" $taskCase[1]
}
AudioSdk-Log 'legacy-cpu-v1/TextCache.Tests-old-manifest.log' 'PASS old-DLL manifest is accepted without recook by new default cache'
if((Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'legacy-cpu-v1/cache-old-manifest-state/legacy-key.txt') -Raw).Trim()-cne'8baa752327227fa9a4f5c02364bed8acdf96d362a270385e8fa0909e788dff7c'){throw 'AUDIO_SDK_LEGACY_CACHE_KEY'}
$taskCode=@(foreach($taskName in @('src/Engine.Gameplay/AudioClip.cs','src/Engine.Gameplay/AudioMixer.cs','src/Engine.Assets/WaveAudioImport.cs',
    'src/Engine.Platform.Windows/WindowsAudioOutput.cs','src/Engine.Gameplay.SdkGenerator/Program.cs','src/Engine.Gameplay.SdkGenerator/SceneWindowTemplate.cs')){
    $taskPath=Join-Path $taskRoot $taskName
    if(-not(AudioSdk-Same $taskPath (Join-Path $taskSdk ('sources/'+$taskName)))){throw "AUDIO_SDK_CODE_CHANGED: $taskName"}
    [ordered]@{path=$taskName;byteEqual=$true;sha256=(AudioSdk-Hash $taskPath)}
})
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/templates/scene-audio') -File){
    if(-not(AudioSdk-Same $taskFile.FullName (Join-Path $taskSdk ('templates/scene-audio/'+$taskFile.Name)))){throw 'AUDIO_SDK_RAW_TEMPLATE_CHANGED'}
}
[ordered]@{status='passed';scope='Windows source-free scene-audio SDK';sdk=$taskSdk;profiles=12;payloadFiles=497;payloadBytes=($taskManifest.files|Measure-Object bytes -Sum).Sum;
    referenceSourceFiles=2136;sourceFingerprint=$taskSource.sourceFingerprint;manifestSha256=(AudioSdk-Hash (Join-Path $taskSdk 'binary-sdk.json'));
    consumer=$taskConsumer;referenceProof=$taskReferences;cpuChecksPerRuntime=56;cpuPcmSha256=(AudioSdk-Hash (Join-Path $ArtifactDirectory 'cpu-coreclr-v1/state/mixed.pcm'));
    gameByteComparisons=$taskEqual;codeSnapshotMatches=$taskCode;oldTemplates=$taskCompatibility;descriptorRejections=$taskReject;legacyCpuChecks=@(53,36,71,60,33,39);
    imageComparison=(AudioSdk-Json 'image-comparison-v1.json');speakerAudibilityCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 15|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
