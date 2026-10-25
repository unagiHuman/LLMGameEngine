[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-tilemap-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function TM-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function TM-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function TM-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function TM-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "TILEMAP_LOG: $Path"}}
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-physics2d-20261019/runtime-v4'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v3') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(TM-Hash $taskFile.FullName);baselineEqual=(TM-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)
if($taskProducts.Count-ne15-or($taskChanged-join',')-cne'Engine.Gameplay.Scene.dll'){throw 'TILEMAP_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v2','cpu-native-v1');$taskGpu=@('window-coreclr-v5','window-native-v2')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=TM-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'TILEMAP_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'TILEMAP_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){TM-Log "$taskCase/tests.log" 'Tilemap: 77 checks passed.';if($taskReport.fixtureCompileItems-ne2){throw 'TILEMAP_CPU_SOURCES'}}
    else{
        $g=$taskReport.gpu
        if($taskReport.gameCompileItems-ne4-or$g.frames-ne270-or$g.pauses-ne2-or$g.paints-ne3-or$g.erases-ne1-or$g.visibility-ne2-or$g.rebakes-ne1-or$g.staleFrames-ne2-or
            $g.saves-ne1-or$g.loads-ne1-or$g.failedLoads-ne2-or$g.failedBakes-ne1-or-not$g.restoredExactly-or$g.enters-ne1-or$g.stays-ne51-or$g.exits-ne1-or$g.jumps-ne1-or$g.landings-ne1-or$g.wallHits-ne22-or
            $g.pixelChecks-ne4-or$g.posePixelChecks-ne2-or$g.maxVisible-ne350-or$g.sourceCells-ne800-or$g.colliders-ne8-or
            $g.rendererCreated-ne2242-or$g.rendererDestroyed-ne2242-or$g.presenterCreated-ne23-or$g.presenterDestroyed-ne23-or$g.handlesOpened-ne9-or$g.handlesClosed-ne9-or
            $g.fontAcquired-ne5618-or$g.fontReleased-ne5618-or$g.ordinaryImageReadbackBytes-ne0-or$g.cpuImageTransferBytes-ne0){throw 'TILEMAP_GPU_RESULT'}
    }
}
$taskComparisons=@(foreach($taskPair in @(@('cpu-coreclr-v2/state','cpu-native-v1/state',@('map.json','tiles.json','atlas.json','physics.bin','trace.txt')),
    @('window-coreclr-v5/gpu','window-native-v2/gpu',@('map.json','atlas.json','physics.bin','camera.bin','trace.txt','saved-map.json','saved-physics.bin','saved-camera.bin')))){
    foreach($taskFile in $taskPair[2]){
        $a=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$b=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile);if(-not(TM-Same $a $b)){throw 'TILEMAP_SAVED_BYTES_DIFFER'}
        [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $a).Length;sha256=(TM-Hash $a);equal=$true}
    }
})
$taskNames=@('baseline','jump','paint','rotate','saved','restored','wall','near','far','rebaked','travel','remote')
$taskCaptures=@(foreach($taskRun in $taskGpu){foreach($taskName in $taskNames){
    $taskPath=Join-Path $ArtifactDirectory ($taskRun+'/gpu/'+$taskName+'.png');if(-not(Test-Path -LiteralPath $taskPath)){throw 'TILEMAP_CAPTURE_MISSING'}
    [ordered]@{run=$taskRun;name=$taskName;width=1920;height=1080;sha256=(TM-Hash $taskPath)}
}})
$taskImagePairs=@(foreach($taskName in $taskNames){[ordered]@{name=$taskName;pngEqual=(TM-Same (Join-Path $ArtifactDirectory ('window-coreclr-v5/gpu/'+$taskName+'.png')) (Join-Path $ArtifactDirectory ('window-native-v2/gpu/'+$taskName+'.png')))}})
TM-Log 'legacy-physics2d-v1/tests.log' 'Physics2D: 40 checks passed.'
foreach($taskProduct in $taskProducts){if((TM-Hash (Join-Path $ArtifactDirectory ('legacy-physics2d-v1/product/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'TILEMAP_LEGACY_PRODUCT'}}
$taskBuilds=@(foreach($taskPair in @(@('scene-build-v1.log',29.70),@('scene-build-v2.log',7.58),@('scene-build-v3.log',27.90))){$taskPath=$taskPair[0];TM-Log $taskPath '0 エラー';TM-Log $taskPath '0 個の警告';[ordered]@{log=$taskPath;seconds=$taskPair[1];warnings=0;errors=0;sha256=(TM-Hash (Join-Path $ArtifactDirectory $taskPath))}})
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/TilemapTypes.cs','src/Engine.Gameplay.Scene/TilemapMap.cs','src/Engine.Gameplay.Scene/TilemapCodec.cs','src/Engine.Gameplay.Scene/TilemapRendering.cs','src/Engine.Gameplay.Scene/TilemapCollision.cs',
    'examples/TilemapStarter/Program.cs','examples/TilemapStarter/TilemapLabWorld.cs','examples/TilemapStarter/TilemapSamples.cs','examples/TilemapStarter/TilemapStarter.csproj',
    'tests/Tilemap/Program.cs','tests/Tilemap/Tilemap.Tests.csproj','examples/GltfSceneStarter/Png.cs','eng/verify-tilemap.ps1','eng/verify-tilemap-window.ps1','eng/record-tilemap-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(TM-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Bounded orthogonal Tilemap over Atlas/Camera2D/UI quads and full-cell 2D collision baking on Windows';products=$taskProducts;sourceFiles=$taskSources;engineBuilds=$taskBuilds;
    cpuChecksPerRuntime=77;maximumSourceCellsVerified=65536;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(TM-Json "$_/report.json")}});byteComparison=$taskComparisons;captures=$taskCaptures;imagePairs=$taskImagePairs;
    legacyPhysics2DChecks=40;sdkUpdated=$false;includesIsometric=$false;includesAutotile=$false;includesAnimatedTiles=$false;preservesPlayerStateOnRebake=$false;webVerified=$false;fpsCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
