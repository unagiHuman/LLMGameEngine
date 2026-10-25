[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-sprite-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function Sprite-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Sprite-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Sprite-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Sprite-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "SPRITE_LOG: $Path"}}
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-tween-20261019/runtime-v2'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v3') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Sprite-Hash $taskFile.FullName);baselineEqual=(Sprite-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)
if($taskProducts.Count-ne15-or($taskChanged-join',')-cne'Engine.Assets.dll,Engine.Gameplay.Scene.dll,Engine.Rendering.dll,Engine.Rendering.Vulkan.dll'){throw 'SPRITE_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v3','cpu-native-v2');$taskGpu=@('window-coreclr-v2','window-native-v2')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=Sprite-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'SPRITE_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'SPRITE_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){Sprite-Log "$taskCase/tests.log" 'Sprite scene: 57 checks passed.';if($taskReport.fixtureCompileItems-ne2){throw 'SPRITE_CPU_SOURCES'}}
    else{
        $taskG=$taskReport.gpu
        if($taskReport.gameCompileItems-ne4-or$taskG.frames-ne90-or$taskG.flips-ne2-or$taskG.orders-ne1-or$taskG.frameChanges-ne1-or$taskG.saves-ne1-or$taskG.loads-ne1-or
            $taskG.failedRestores-ne1-or$taskG.clicks-ne1-or$taskG.selected-cne'red'-or$taskG.recycled-ne1-or$taskG.pixelChecks-ne4-or-not$taskG.restoredExactly-or
            $taskG.rendererCreated-ne178-or$taskG.rendererDestroyed-ne178-or$taskG.presenterCreated-ne23-or$taskG.presenterDestroyed-ne23-or$taskG.handlesOpened-ne9-or$taskG.handlesClosed-ne9-or
            $taskG.fontAcquired-ne123-or$taskG.fontReleased-ne123-or$taskG.ordinaryImageReadbackBytes-ne0-or$taskG.cpuImageTransferBytes-ne0-or$taskG.maximumOverlayQuads-ne8-or$taskG.maximumOverlayTextures-ne4-or$taskG.maximumOverlayTextureBytes-ne663668){throw 'SPRITE_GPU_RESULT'}
    }
}
$taskComparisons=@(foreach($taskPair in @(@('cpu-coreclr-v3/state','cpu-native-v2/state',@('atlas.json','scene.json','camera.bin')),
    @('window-coreclr-v2/gpu','window-native-v2/gpu',@('atlas.json','scene.json','camera.bin','tween.bin','saved-scene.json','saved-camera.bin','saved-tween.bin','trace.txt')))){
    foreach($taskFile in $taskPair[2]){
        $taskA=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile);$taskEqual=Sprite-Same $taskA $taskB
        if(-not$taskEqual){throw 'SPRITE_SAVED_BYTES_DIFFER'}
        [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(Sprite-Hash $taskA);equal=$taskEqual}
    }
})
$taskCaptures=@(foreach($taskRun in $taskGpu){foreach($taskName in @('blue-front','red-front','flip-x','flip-xy','saved','restored','failed-restore','near','travel','far','picked','recycled')){
    $taskPath=Join-Path $ArtifactDirectory ($taskRun+'/gpu/'+$taskName+'.png');if(-not(Test-Path -LiteralPath $taskPath)){throw 'SPRITE_CAPTURE_MISSING'}
    [ordered]@{run=$taskRun;name=$taskName;width=1920;height=1080;sha256=(Sprite-Hash $taskPath)}
}})
Sprite-Log 'legacy-ui-v2/text.log' 'Text assets: 33 checks passed; native 86/86;'
Sprite-Log 'legacy-ui-v2/widgets.log' 'UI widgets: 60 checks passed;'
foreach($taskLegacy in @('text','widgets')){foreach($taskProduct in $taskProducts){if((Sprite-Hash (Join-Path $ArtifactDirectory ('legacy-ui-v2/'+$taskLegacy+'/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'SPRITE_LEGACY_PRODUCT'}}}
$taskBuild=@(foreach($taskPair in @(@('Engine.Rendering.build.log',8.85),@('Engine.Assets.build.log',24.98),@('Scene-v1.build.log',5.23),@('Engine.Rendering.Vulkan.build.log',25.64),@('Scene-v2.build.log',6.59),@('Engine.Gameplay.Scene.build.log',6.32))){
    $taskPath='runtime-v3/'+$taskPair[0];Sprite-Log $taskPath '0 エラー';[ordered]@{log=$taskPath;seconds=$taskPair[1];warnings=0;errors=0;sha256=(Sprite-Hash (Join-Path $ArtifactDirectory $taskPath))}
})
$taskSources=@(foreach($taskName in @('src/Engine.Rendering/UiCanvas.cs','src/Engine.Rendering.Vulkan/UiOverlayGpu.cs','src/Engine.Assets/SpriteAtlas.cs',
    'src/Engine.Gameplay.Scene/Camera2D.cs','src/Engine.Gameplay.Scene/SpriteScene.cs','src/Engine.Gameplay.Scene/SpriteSceneCodec.cs',
    'examples/SpriteSceneStarter/Program.cs','examples/SpriteSceneStarter/SpriteLabWorld.cs','examples/SpriteSceneStarter/SpriteSamples.cs','examples/SpriteSceneStarter/SpriteSceneStarter.csproj',
    'tests/SpriteScene/Program.cs','tests/SpriteScene/SpriteScene.Tests.csproj','examples/GltfSceneStarter/Png.cs','eng/verify-sprites.ps1','eng/verify-sprite-window.ps1','eng/record-sprite-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(Sprite-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='World XY Sprite/Atlas/Camera on Windows';products=$taskProducts;sourceFiles=$taskSources;engineBuilds=$taskBuild;
    cpuChecksPerRuntime=57;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(Sprite-Json "$_/report.json")}});byteComparison=$taskComparisons;captures=$taskCaptures;
    legacyChecks=@(33,60);sdkUpdated=$false;gpuTimeScope='Sprite overlay is not separately timestamped; CPU Present includes shared producer/consumer work.';
    gpuSpriteTimeVerified=$false;includesPhysics2D=$false;includesFlipbook=$false;includesTilemap=$false;webVerified=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
