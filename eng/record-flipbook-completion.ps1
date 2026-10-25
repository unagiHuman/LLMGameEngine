[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-flipbook-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function Flip-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Flip-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Flip-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Flip-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "FLIP_LOG: $Path"}}
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-sprite-20261019/runtime-v3'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v1') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Flip-Hash $taskFile.FullName);baselineEqual=(Flip-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)
if($taskProducts.Count-ne15-or($taskChanged-join',')-cne'Engine.Assets.dll,Engine.Gameplay.Scene.dll'){throw 'FLIP_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v2','cpu-native-v1');$taskGpu=@('window-coreclr-v1','window-native-v1')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=Flip-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'FLIP_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'FLIP_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){Flip-Log "$taskCase/tests.log" 'Sprite flipbook: 52 checks passed.';if($taskReport.fixtureCompileItems-ne2){throw 'FLIP_CPU_SOURCES'}}
    else{
        $taskG=$taskReport.gpu
        if($taskReport.gameCompileItems-ne4-or$taskG.frames-ne100-or$taskG.pauses-ne1-or$taskG.plays-ne2-or$taskG.speedChanges-ne3-or$taskG.seeks-ne1-or$taskG.cancels-ne1-or$taskG.flips-ne2-or
            $taskG.saves-ne1-or$taskG.loads-ne1-or$taskG.failedLoads-ne1-or-not$taskG.restoredExactly-or$taskG.frameCoverage-ne4-or$taskG.frameChanges-ne24-or$taskG.reverseCompleted-ne1-or$taskG.clicks-ne1-or$taskG.selected-cne'walk'-or$taskG.pixelChecks-ne4-or
            $taskG.rendererCreated-ne578-or$taskG.rendererDestroyed-ne578-or$taskG.presenterCreated-ne23-or$taskG.presenterDestroyed-ne23-or$taskG.handlesOpened-ne9-or$taskG.handlesClosed-ne9-or
            $taskG.fontAcquired-ne774-or$taskG.fontReleased-ne774-or$taskG.ordinaryImageReadbackBytes-ne0-or$taskG.cpuImageTransferBytes-ne0){throw 'FLIP_GPU_RESULT'}
    }
}
$taskComparisons=@(foreach($taskPair in @(@('cpu-coreclr-v2/state','cpu-native-v1/state',@('clip.json','flipbook.bin','scene.json')),
    @('window-coreclr-v1/gpu','window-native-v1/gpu',@('atlas.json','variable-clip.json','uniform-clip.json','scene.json','main.bin','ping.bin','reverse.bin','camera.bin','trace.txt','saved-scene.json','saved-main.bin','saved-ping.bin','saved-reverse.bin','saved-camera.bin')))){
    foreach($taskFile in $taskPair[2]){
        $taskA=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile);if(-not(Flip-Same $taskA $taskB)){throw 'FLIP_SAVED_BYTES_DIFFER'}
        [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(Flip-Hash $taskA);equal=$true}
    }
})
$taskCaptures=@(foreach($taskRun in $taskGpu){foreach($taskName in @('frame-1','frame-3','paused','seek','saved','restored','cancelled','flipped','near','travel','far','picked')){
    $taskPath=Join-Path $ArtifactDirectory ($taskRun+'/gpu/'+$taskName+'.png');if(-not(Test-Path -LiteralPath $taskPath)){throw 'FLIP_CAPTURE_MISSING'}
    [ordered]@{run=$taskRun;name=$taskName;width=1920;height=1080;sha256=(Flip-Hash $taskPath)}
}})
Flip-Log 'legacy-sprite-v1/tests.log' 'Sprite scene: 57 checks passed.'
foreach($taskProduct in $taskProducts){if((Flip-Hash (Join-Path $ArtifactDirectory ('legacy-sprite-v1/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'FLIP_LEGACY_PRODUCT'}}
$taskBuilds=@(foreach($taskPair in @(@('Engine.Assets.build.log',4.66),@('Engine.Gameplay.Scene.build.log',5.08))){$taskPath='runtime-v1/'+$taskPair[0];Flip-Log $taskPath '0 エラー';[ordered]@{log=$taskPath;seconds=$taskPair[1];warnings=0;errors=0;sha256=(Flip-Hash (Join-Path $ArtifactDirectory $taskPath))}})
$taskSources=@(foreach($taskName in @('src/Engine.Assets/SpriteFlipbookClip.cs','src/Engine.Gameplay.Scene/SpriteFlipbookPlayer.cs','src/Engine.Gameplay.Scene/SpriteFlipbookCodec.cs',
    'examples/SpriteFlipbookStarter/Program.cs','examples/SpriteFlipbookStarter/FlipbookLabWorld.cs','examples/SpriteFlipbookStarter/FlipbookSamples.cs','examples/SpriteFlipbookStarter/SpriteFlipbookStarter.csproj',
    'tests/SpriteFlipbook/Program.cs','tests/SpriteFlipbook/SpriteFlipbook.Tests.csproj','examples/GltfSceneStarter/Png.cs','eng/verify-flipbook.ps1','eng/verify-flipbook-window.ps1','eng/record-flipbook-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(Flip-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Atlas sprite flipbook over the existing Tween clock on Windows';products=$taskProducts;sourceFiles=$taskSources;engineBuilds=$taskBuilds;
    cpuChecksPerRuntime=52;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(Flip-Json "$_/report.json")}});byteComparison=$taskComparisons;captures=$taskCaptures;
    legacySpriteChecks=57;sdkUpdated=$false;includesAnimationEvents=$false;includesCrossfade=$false;includesPhysics2D=$false;includesTilemap=$false;webVerified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
