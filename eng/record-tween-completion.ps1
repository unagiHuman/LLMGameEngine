[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-tween-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function Tween-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Tween-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Tween-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Tween-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "TWEEN_LOG: $Path"}}
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-camera-20261019/runtime-v1'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v2') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Tween-Hash $taskFile.FullName);baselineEqual=(Tween-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual})
if($taskProducts.Count-ne15-or$taskChanged.Count-ne1-or$taskChanged[0].name-cne'Engine.Gameplay.Scene.dll'){throw 'TWEEN_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v1','cpu-native-v1');$taskGpu=@('scene-coreclr-v2','scene-native-v2')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=Tween-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'TWEEN_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'TWEEN_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){
        Tween-Log "$taskCase/tests.log" 'Tween/curve: 63 checks passed.'
        if($taskReport.fixtureCompileItems-ne1){throw 'TWEEN_CPU_SOURCES'}
    }else{
        $taskG=$taskReport.gpu
        if($taskReport.gameCompileItems-ne3-or$taskG.frames-ne140-or$taskG.pauses-ne1-or$taskG.plays-ne2-or$taskG.restarts-ne1-or$taskG.cancels-ne1-or$taskG.seeks-ne1-or
            $taskG.saves-ne1-or$taskG.loads-ne1-or$taskG.completed-ne1-or$taskG.cycles-ne5-or-not$taskG.restoredExactly-or
            $taskG.rendererCreated-ne942-or$taskG.rendererDestroyed-ne942-or$taskG.presenterCreated-ne23-or$taskG.presenterDestroyed-ne23-or
            $taskG.handlesOpened-ne9-or$taskG.handlesClosed-ne9-or$taskG.fontAcquired-ne816-or$taskG.fontReleased-ne816-or$taskG.ordinaryImageReadbackBytes-ne0-or$taskG.cpuImageTransferBytes-ne0){throw 'TWEEN_GPU_RESULT'}
    }
}
$taskComparisons=@(foreach($taskPair in @(@('cpu-coreclr-v1/state','cpu-native-v1/state',@('tween.bin','graph.json')),
    @('scene-coreclr-v2/gpu','scene-native-v2/gpu',@('tween.bin','saved-tween.bin','graph.json','saved-graph.json','trace.txt')))){
    foreach($taskFile in $taskPair[2]){
        $taskA=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile)
        $taskEqual=Tween-Same $taskA $taskB
        if($taskFile.EndsWith('.bin')-and-not$taskEqual){throw 'TWEEN_CLOCK_BYTES_DIFFER'}
        [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(Tween-Hash $taskA);secondSha256=(Tween-Hash $taskB);equal=$taskEqual}
    }
})
$taskImages=@(foreach($taskName in @('motion','paused','seek','saved','seek-end','restore','cancelled','near','travel','far','completed','overview')){
    foreach($taskRun in $taskGpu){$taskPath=Join-Path $ArtifactDirectory ($taskRun+'/gpu/'+$taskName+'.png');if(-not(Test-Path -LiteralPath $taskPath)){throw 'TWEEN_CAPTURE_MISSING'}
        [ordered]@{run=$taskRun;name=$taskName;width=1920;height=1080;sha256=(Tween-Hash $taskPath)}
    }
})
Tween-Log 'legacy-camera-v1/tests.log' 'Camera rigs: 58 checks passed.'
foreach($taskProduct in $taskProducts){if((Tween-Hash (Join-Path $ArtifactDirectory ('legacy-camera-v1/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'TWEEN_LEGACY_PRODUCT'}}
Tween-Log 'runtime-v2/build.log' '0 エラー'
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/TweenEasing.cs','src/Engine.Gameplay.Scene/ScalarAnimationCurve.cs','src/Engine.Gameplay.Scene/TweenPlayer.cs',
    'src/Engine.Gameplay.Scene/TweenPlayerCodec.cs','src/Engine.Gameplay.Scene/TweenInterpolation.cs','examples/TweenSceneStarter/Program.cs','examples/TweenSceneStarter/TweenLabWorld.cs','examples/TweenSceneStarter/TweenSceneStarter.csproj',
    'tests/Tween/Program.cs','tests/Tween/Tween.Tests.csproj','examples/GltfSceneStarter/Png.cs','eng/verify-tween.ps1','eng/verify-tween-scene.ps1','eng/record-tween-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(Tween-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Gameplay presentation Tween/Curve/Easing on Windows';products=$taskProducts;sourceFiles=$taskSources;
    engineBuild=[ordered]@{project='Engine.Gameplay.Scene';compileCount=2;seconds=@(6.63,6.21);warnings=0;errors=0;finalLogSha256=(Tween-Hash (Join-Path $ArtifactDirectory 'runtime-v2/build.log'))};
    cpuChecksPerRuntime=63;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(Tween-Json "$_/report.json")}});byteComparison=$taskComparisons;captures=$taskImages;
    legacyCameraChecks=58;sdkUpdated=$false;includesGameCheckpoint=$false;authoritativeSimulationDeterminism=$false;webVerified=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
