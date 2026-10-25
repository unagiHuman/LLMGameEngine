[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-physics2d-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function P2-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function P2-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function P2-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function P2-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "PHYSICS2D_LOG: $Path"}}
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-flipbook-20261019/runtime-v1'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v4') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(P2-Hash $taskFile.FullName);baselineEqual=(P2-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)
if($taskProducts.Count-ne15-or($taskChanged-join',')-cne'Engine.Gameplay.Scene.dll'){throw 'PHYSICS2D_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v2','cpu-native-v1');$taskGpu=@('window-coreclr-v4','window-native-v1')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=P2-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'PHYSICS2D_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'PHYSICS2D_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){P2-Log "$taskCase/tests.log" 'Physics2D: 40 checks passed.';if($taskReport.fixtureCompileItems-ne2){throw 'PHYSICS2D_CPU_SOURCES'}}
    else{
        $taskG=$taskReport.gpu
        if($taskReport.gameCompileItems-ne4-or$taskG.frames-ne180-or$taskG.pauses-ne2-or$taskG.saves-ne1-or$taskG.loads-ne1-or$taskG.failedLoads-ne1-or-not$taskG.restoredExactly-or
            $taskG.enters-ne1-or$taskG.stays-ne34-or$taskG.exits-ne1-or$taskG.jumps-ne1-or$taskG.landings-ne1-or$taskG.carries-ne5-or$taskG.wallHits-ne16-or$taskG.eventFacts-ne36-or$taskG.pixelChecks-ne4-or
            $taskG.rendererCreated-ne1522-or$taskG.rendererDestroyed-ne1522-or$taskG.presenterCreated-ne23-or$taskG.presenterDestroyed-ne23-or$taskG.handlesOpened-ne9-or$taskG.handlesClosed-ne9-or
            $taskG.fontAcquired-ne2328-or$taskG.fontReleased-ne2328-or$taskG.ordinaryImageReadbackBytes-ne0-or$taskG.cpuImageTransferBytes-ne0){throw 'PHYSICS2D_GPU_RESULT'}
    }
}
$taskComparisons=@(foreach($taskPair in @(@('cpu-coreclr-v2/state','cpu-native-v1/state',@('scene.bin','pending.bin','continued.bin','trace.txt')),
    @('window-coreclr-v4/gpu','window-native-v1/gpu',@('physics.bin','sprites.json','atlas.json','camera.bin','trace.txt','saved-physics.bin','saved-sprites.json','saved-camera.bin')))){
    foreach($taskFile in $taskPair[2]){
        $taskA=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile);if(-not(P2-Same $taskA $taskB)){throw 'PHYSICS2D_SAVED_BYTES_DIFFER'}
        [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(P2-Hash $taskA);equal=$true}
    }
})
$taskCaptures=@(foreach($taskRun in $taskGpu){foreach($taskName in @('carry','jump','paused','trigger','saved','restored','wall','near','far','travel','travel-end')){
    $taskPath=Join-Path $ArtifactDirectory ($taskRun+'/gpu/'+$taskName+'.png');if(-not(Test-Path -LiteralPath $taskPath)){throw 'PHYSICS2D_CAPTURE_MISSING'}
    [ordered]@{run=$taskRun;name=$taskName;width=1920;height=1080;sha256=(P2-Hash $taskPath)}
}})
$taskImagePairs=@(foreach($taskName in @('carry','jump','paused','trigger','saved','restored','wall','near','far','travel','travel-end')){
    [ordered]@{name=$taskName;pngEqual=(P2-Same (Join-Path $ArtifactDirectory ('window-coreclr-v4/gpu/'+$taskName+'.png')) (Join-Path $ArtifactDirectory ('window-native-v1/gpu/'+$taskName+'.png')))}
})
P2-Log 'legacy-flipbook-v1/tests.log' 'Sprite flipbook: 52 checks passed.'
foreach($taskProduct in $taskProducts){if((P2-Hash (Join-Path $ArtifactDirectory ('legacy-flipbook-v1/product/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'PHYSICS2D_LEGACY_PRODUCT'}}
$taskBuilds=@(foreach($taskPair in @(@('scene-build-v1.log',9.72),@('scene-build-v2.log',7.27),@('scene-build-v3.log',6.75),@('scene-build-v4.log',26.09))){$taskPath=$taskPair[0];P2-Log $taskPath '0 エラー';P2-Log $taskPath '0 個の警告';[ordered]@{log=$taskPath;seconds=$taskPair[1];warnings=0;errors=0;sha256=(P2-Hash (Join-Path $ArtifactDirectory $taskPath))}})
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/Physics2DTypes.cs','src/Engine.Gameplay.Scene/Physics2DScene.cs','src/Engine.Gameplay.Scene/Physics2DCodec.cs','src/Engine.Gameplay.Scene/GameplayEventAdapters.cs',
    'examples/Physics2DStarter/Program.cs','examples/Physics2DStarter/Physics2DLabWorld.cs','examples/Physics2DStarter/Physics2DSamples.cs','examples/Physics2DStarter/Physics2DStarter.csproj',
    'tests/Physics2D/Program.cs','tests/Physics2D/Physics2D.Tests.csproj','examples/GltfSceneStarter/Png.cs','eng/verify-physics2d.ps1','eng/verify-physics2d-window.ps1','eng/record-physics2d-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(P2-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='XY static/translation colliders and one upright character over the existing v15 session on Windows';products=$taskProducts;sourceFiles=$taskSources;engineBuilds=$taskBuilds;
    cpuChecksPerRuntime=40;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(P2-Json "$_/report.json")}});byteComparison=$taskComparisons;captures=$taskCaptures;imagePairs=$taskImagePairs;
    legacyFlipbookChecks=52;sdkUpdated=$false;includesDynamicBodies=$false;includesMultipleCharacters=$false;includesStructuralEdits=$false;exactBoxCastFaceNormals=$false;includesTilemap=$false;webVerified=$false;fpsCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
