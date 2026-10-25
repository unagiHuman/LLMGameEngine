[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-text-sdk-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory));$taskSdk=Join-Path $ArtifactDirectory 'EngineSdk-v1'
function Read-TextSdkJson([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Same-TextSdkBytes([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Require-TextSdkLog([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "RESULT_MISSING: $Path"}}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
$taskSources=Get-Content -LiteralPath (Join-Path $taskSdk 'sources/source-manifest.json') -Raw|ConvertFrom-Json
$taskConsumer=Read-TextSdkJson 'consumer-v1/report.json';$taskCli=Read-TextSdkJson 'cli-regression-v1/report.json';$taskWindow=Read-TextSdkJson 'window-regression-v1/report.json'
if($taskManifest.profiles.Count-ne11-or$taskManifest.files.Count-ne489-or$taskSources.files.Count-ne2128-or$taskConsumer.status-cne'passed'-or
    $taskConsumer.runs.Count-ne2-or-not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty){throw 'SDK_UI_EVIDENCE'}
foreach($taskFile in $taskManifest.files){$taskPath=Join-Path $taskSdk $taskFile.path;if((Get-Item -LiteralPath $taskPath).Length-ne$taskFile.bytes-or(Get-FileHash -LiteralPath $taskPath).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw "SDK_PAYLOAD_CHANGED: $($taskFile.path)"}}
foreach($taskRun in $taskConsumer.runs){
    $taskGpu=$taskRun.gpu
    if($taskRun.compileItems-ne3-or$taskRun.engineProjectReferences-ne0-or$taskRun.referenceSourcesPresent-or$taskGpu.frames-ne40-or$taskGpu.score-ne3-or
        $taskGpu.uiActivations-ne3-or$taskGpu.worldClicks-ne1-or$taskGpu.cancelledPresses-ne1-or$taskGpu.blockedDown-ne2-or
        -not$taskGpu.resized-or-not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or$taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or
        $taskGpu.diagnosticCaptures-ne7-or$taskGpu.rendererCreated-ne206-or$taskGpu.rendererDestroyed-ne206-or$taskGpu.presenterCreated-ne24-or$taskGpu.presenterDestroyed-ne24-or
        $taskGpu.handlesOpened-ne9-or$taskGpu.handlesClosed-ne9-or$taskGpu.nativeTextAcquired-ne70-or$taskGpu.nativeTextReleased-ne70-or
        $taskGpu.textCacheHits-lt1-or$taskGpu.textCacheCookCalls-ne10-or$taskGpu.commonTextImports-ne1-or-not$taskGpu.commonTextCacheHit){throw 'SDK_UI_GPU'}
}
if($taskCli.status-cne'passed'-or$taskCli.runs.Count-ne1-or$taskCli.runs[0].compileItems-ne4-or$taskCli.runs[0].stateSha256-cne'18b9aa31bffb90498f885ec660baa05cb54a6a7b4657b9b6c01e97559c18e33d'-or
    $taskWindow.status-cne'passed'-or$taskWindow.runs.Count-ne1-or-not$taskWindow.runs[0].saveReplayIdentical){throw 'LEGACY_SDK_REGRESSION'}
foreach($taskCase in @('cache-coreclr-v1','cache-native-v1','sdk-cache-coreclr-v1','sdk-cache-native-v1')){
    Require-TextSdkLog "$taskCase/tests.log" 'Text cache: 39 checks passed; native=70/70;'
    if((Read-TextSdkJson "$taskCase/report.json").status-cne'passed'){throw 'CACHE_RESULT'}
}
foreach($taskCase in @(@('PointerPicking.Tests-sdk.log','Pointer picking: 53 checks passed.'),@('InputActions.Tests-sdk.log','Input actions/camera: 36 checks passed.'),
    @('InputReplay.Tests-sdk.log','InputReplay passed: 71;'),@('UiWidgets.Tests-sdk.log','UI widgets: 60 checks passed;'),@('TextAssets.Tests-sdk-v2.log','Text assets: 33 checks passed;'))){
    Require-TextSdkLog ('sdk-legacy-cpu-v1/'+$taskCase[0]) $taskCase[1]
}
$taskComparisons=@(foreach($taskFile in @('session.bin','logic.bin','events.txt','text-assets/header.texta')){
    $taskA=Join-Path $ArtifactDirectory ('consumer-v1/coreclr-window/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ('consumer-v1/nativeaot-window/'+$taskFile)
    if(-not(Same-TextSdkBytes $taskA $taskB)){throw "RUNTIME_BYTES_DIFFER: $taskFile"}
    [ordered]@{path=$taskFile;byteEqual=$true;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(Get-FileHash -LiteralPath $taskA).Hash.ToLowerInvariant()}
})
foreach($taskFile in @('text.texta','legacy-key.txt')){
    if(-not(Same-TextSdkBytes (Join-Path $ArtifactDirectory ('sdk-cache-coreclr-v1/state/'+$taskFile)) (Join-Path $ArtifactDirectory ('sdk-cache-native-v1/state/'+$taskFile)))){throw "CACHE_BYTES_DIFFER: $taskFile"}
}
$taskSourceNames=@('src/Engine.Gameplay/AssetCache.cs','src/Engine.Assets/TextAssetCache.cs','src/Engine.Assets/TextAsset.cs','src/Engine.Assets/TextAssetCodec.cs','src/Engine.Assets/WindowsTextRasterizer.cs',
    'src/Engine.Gameplay.Scene/UiDocument.cs','src/Engine.Gameplay.Scene/UiInteraction.cs','src/Engine.Rendering/UiCanvas.cs','src/Engine.Rendering/ForwardContracts.cs','src/Engine.Rendering/RenderGraphContracts.cs',
    'src/Engine.Rendering.Vulkan/UiOverlayGpu.cs','src/Engine.Rendering.Vulkan/ForwardRenderer.cs','src/Engine.Rendering.Vulkan/ForwardFrame.cs','src/Engine.Rendering.Vulkan/RenderPipeline.cs',
    'src/Engine.Gameplay.SdkGenerator/Program.cs','src/Engine.Gameplay.SdkGenerator/SceneWindowTemplate.cs')
$taskCodeMatches=@(foreach($taskName in $taskSourceNames){
    $taskA=Join-Path $taskRoot $taskName;$taskB=Join-Path $taskSdk ('sources/'+$taskName)
    if(-not(Same-TextSdkBytes $taskA $taskB)){throw "REFERENCE_CODE_CHANGED: $taskName"}
    [ordered]@{path=$taskName;byteEqual=$true;sha256=(Get-FileHash -LiteralPath $taskA).Hash.ToLowerInvariant()}
})
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/templates/scene-ui') -File){
    if(-not(Same-TextSdkBytes $taskFile.FullName (Join-Path $taskSdk ('templates/scene-ui/'+$taskFile.Name)))){throw 'UI_TEMPLATE_CHANGED'}
}
if(-not(Same-TextSdkBytes (Join-Path $taskRoot 'eng/binary-sdk/new-game.ps1') (Join-Path $taskSdk 'new-game.ps1'))){throw 'SDK_WRAPPER_CHANGED'}
$taskShader=Read-TextSdkJson 'shader-proof-v1.json';if($taskShader.status-cne'passed'-or-not$taskShader.cacheHit-or$taskShader.shaderProducts-ne14-or-not$taskShader.legacyFiveShadersEqual){throw 'SHADER_PROOF'}
$taskExport=Get-Content -LiteralPath (Join-Path $taskRoot 'artifacts/binary-sdk-export/2464957823e9465bb4529ce039c4fe0a/report.json') -Raw|ConvertFrom-Json
if($taskExport.status-cne'passed'){throw 'EXPORT_RESULT'}
[ordered]@{status='passed';scope='Windows Text cache / typed common cache / source-free scene-ui SDK';sdk=$taskSdk;profiles=11;payloadFiles=489;
    payloadBytes=($taskManifest.files|Measure-Object bytes -Sum).Sum;referenceSourceFiles=2128;sourceFingerprint=$taskManifest.sourceFingerprint;export=$taskExport;
    cacheChecksPerRuntime=39;cacheNativeReferences='70/70';consumer=$taskConsumer;runtimeByteComparison=$taskComparisons;apiSourceMatches=$taskCodeMatches;
    imageComparison=(Read-TextSdkJson 'image-comparison-v1.json');shader=$taskShader;legacyCpuChecks=@(53,36,71,60,33);legacyCli=$taskCli;legacyWindow=$taskWindow;
    remaining=@('Audio and full 49-category roadmap','private font files / automatic font invalidation / rich text / IME','Web / other targets / physical touch and gamepad',
        'advanced UI and UI transient-state persistence / full game checkpoint','unified cache integration for other asset types')
}|ConvertTo-Json -Depth 18|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
