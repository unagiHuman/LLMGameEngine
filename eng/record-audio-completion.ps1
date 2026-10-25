[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-audio-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
$taskRuntime=Join-Path $ArtifactDirectory 'runtime-v1';$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-text-sdk-20261019/EngineSdk-v1/lib/scene-window/coreclr'
function Read-AudioJson([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Require-AudioLog([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "RESULT_MISSING: $Path"}}
function Audio-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Audio-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath $taskRuntime -Filter '*.dll'){
    $taskOld=Join-Path $taskBaseline $taskFile.Name
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Audio-Hash $taskFile.FullName);baselineEqual=(Audio-Same $taskFile.FullName $taskOld)}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)
if($taskProducts.Count-ne15-or($taskChanged-join',')-cne'Engine.Assets.dll,Engine.Gameplay.dll,Engine.Platform.Windows.dll'){throw 'AUDIO_PRODUCT_BOUNDARY'}
foreach($taskAssembly in @('Engine.Gameplay','Engine.Assets','Engine.Platform.Windows')){
    Require-AudioLog "runtime-v1/$taskAssembly-build.log" '0 エラー'
    Require-AudioLog "runtime-v1/$taskAssembly-build.log" '0 個の警告'
}
$taskDevices=@(foreach($taskCase in @('device-coreclr-v1','native-v1')){
    Require-AudioLog "$taskCase/tests.log" 'Audio CPU: 56 checks passed;'
    Require-AudioLog "$taskCase/tests.log" 'PASS device handle / prepared headers / native buffers fully recovered'
    $taskDevice=Read-AudioJson "$taskCase/state/device.json"
    if($taskDevice.status-cne'closed'-or$taskDevice.playedFrames-le0-or$taskDevice.submitted-le0-or$taskDevice.submitted-ne$taskDevice.completed+$taskDevice.cancelled-or
        $taskDevice.allocations-ne8-or$taskDevice.frees-ne8-or$taskDevice.prepared-ne4-or$taskDevice.unprepared-ne4-or$taskDevice.handlesOpened-ne1-or$taskDevice.handlesClosed-ne1){throw 'AUDIO_DEVICE_RECOVERY'}
    [ordered]@{run=$taskCase;cpuChecks=56;deviceChecks=6;device=$taskDevice}
})
$taskGames=@(foreach($taskCase in @('scene-coreclr-v1','scene-native-v1')){
    $taskReport=Read-AudioJson "$taskCase/report.json";$taskGpu=$taskReport.gpu;$taskSound=$taskReport.audio
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0-or$taskReport.gameCompileItems-ne4-or$taskGpu.frames-ne40-or
        $taskGpu.score-ne3-or$taskGpu.uiActivations-ne5-or$taskGpu.worldClicks-ne1-or$taskGpu.cancelledPresses-ne1-or$taskGpu.blockedDown-ne4-or
        -not$taskGpu.resized-or-not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or$taskGpu.diagnosticCaptures-ne7-or
        $taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or$taskGpu.rendererCreated-ne230-or$taskGpu.rendererDestroyed-ne230-or
        $taskGpu.presenterCreated-ne24-or$taskGpu.presenterDestroyed-ne24-or$taskGpu.handlesOpened-ne9-or$taskGpu.handlesClosed-ne9-or
        $taskGpu.nativeTextAcquired-ne85-or$taskGpu.nativeTextReleased-ne85-or$taskSound.deviceStatus-cne'closed'-or$taskSound.effects-ne3-or
        $taskSound.pauseToggles-ne2-or$taskSound.cacheImports-ne2-or$taskSound.playedFrames-le0-or$taskSound.submitted-le0-or
        $taskSound.submitted-ne$taskSound.completed+$taskSound.cancelled-or$taskSound.allocations-ne8-or$taskSound.frees-ne8-or
        $taskSound.prepared-ne4-or$taskSound.unprepared-ne4-or$taskSound.handlesOpened-ne1-or$taskSound.handlesClosed-ne1){throw "AUDIO_GAME_RESULT: $taskCase"}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{(Split-Path -Leaf $_.path)-ceq$taskProduct.name})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'AUDIO_GAME_PRODUCT_CHANGED'}
    }
    [ordered]@{run=$taskCase;runtime=$taskReport.runtime;gameCompileItems=4;engineProjectReferences=0;gpu=$taskGpu;audio=$taskSound}
})
$taskEqual=@(foreach($taskName in @('session.bin','logic.bin','events.txt','preview.wav','music.audio','effect.audio','assets/music.wav','assets/effect.wav')){
    $taskA=Join-Path $ArtifactDirectory "scene-coreclr-v1/gpu/$taskName";$taskB=Join-Path $ArtifactDirectory "scene-native-v1/gpu/$taskName"
    if(-not(Audio-Same $taskA $taskB)){throw "AUDIO_GAME_BYTES: $taskName"}
    [ordered]@{name=$taskName;bytes=(Get-Item -LiteralPath $taskA).Length;byteEqual=$true;sha256=(Audio-Hash $taskA)}
})
foreach($taskName in @('mixed.pcm','roundtrip.audio')){
    if(-not(Audio-Same (Join-Path $ArtifactDirectory "device-coreclr-v1/state/$taskName") (Join-Path $ArtifactDirectory "native-v1/state/$taskName"))){throw "AUDIO_CPU_BYTES: $taskName"}
}
foreach($taskCase in @(@('PointerPicking.Tests','Pointer picking: 53 checks passed.'),@('InputActions.Tests','Input actions/camera: 36 checks passed.'),
    @('InputReplay.Tests','InputReplay passed: 71;'),@('UiWidgets.Tests','UI widgets: 60 checks passed;'),@('TextAssets.Tests','Text assets: 33 checks passed;'),@('TextCache.Tests','Text cache: 39 checks passed;'))){
    Require-AudioLog "legacy-cpu-v1/$($taskCase[0]).log" $taskCase[1]
}
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay/AudioClip.cs','src/Engine.Gameplay/AudioMixer.cs','src/Engine.Assets/WaveAudioImport.cs',
    'src/Engine.Platform.Windows/WindowsAudioOutput.cs','tests/AudioAssets/Program.cs','tests/AudioAssets/WaveFixture.cs','tests/AudioAssets/AudioAssets.Tests.csproj',
    'examples/AudioSceneStarter/Program.cs','examples/AudioSceneStarter/AudioAssets.cs','examples/AudioSceneStarter/AudioSceneStarter.csproj',
    'eng/verify-audio-assets.ps1','eng/verify-audio-scene.ps1')){
    [ordered]@{path=$taskName;sha256=(Audio-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Windows audio v1; all 49 capability categories remain active';products=$taskProducts;changedProducts=$taskChanged;
    sourceFiles=$taskSources;devices=$taskDevices;games=$taskGames;gameByteComparisons=$taskEqual;
    cpuPcmSha256=(Audio-Hash (Join-Path $ArtifactDirectory 'device-coreclr-v1/state/mixed.pcm'));legacyCpuChecks=@(53,36,71,60,33,39);
    imageComparison=(Read-AudioJson 'image-comparison-v1.json');sdkUpdated=$false;speakerAudibilityCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
