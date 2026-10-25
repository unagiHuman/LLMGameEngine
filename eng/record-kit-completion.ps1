[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-kit-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
$taskRuntime=Join-Path $ArtifactDirectory 'runtime-v2';$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-events-20261019/runtime-v3'
function Kit-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Kit-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Kit-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Kit-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "KIT_LOG: $Path"}}
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath $taskRuntime -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Kit-Hash $taskFile.FullName);baselineEqual=(Kit-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual})
if($taskProducts.Count-ne15-or$taskChanged.Count-ne1-or$taskChanged[0].name-cne'Engine.Gameplay.Scene.dll'){throw 'KIT_PRODUCT_BOUNDARY'}
foreach($taskCase in @('cpu-coreclr-v4','cpu-native-v4')){
    Kit-Log "$taskCase/tests.log" 'Gameplay kit: 65 checks passed; score=13; hp=85; goal=True;'
    $taskReport=Kit-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0-or$taskReport.fixtureCompileItems-ne3){throw 'KIT_CPU_RESULT'}
    $taskRecorded=@($taskReport.inputProducts|Where-Object name -CEQ 'Engine.Gameplay.Scene.dll')
    if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskChanged[0].sha256){throw 'KIT_CPU_DLL_CHANGED'}
}
$taskGames=@(foreach($taskCase in @('scene-coreclr-v1','scene-native-v1')){
    $taskReport=Kit-Json "$taskCase/report.json";$taskGpu=$taskReport.gpu
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0-or$taskReport.gameCompileItems-ne4-or$taskGpu.frames-ne40-or$taskGpu.score-ne13-or
        $taskGpu.uiActivations-ne4-or$taskGpu.worldClicks-ne1-or$taskGpu.cancelledPresses-ne1-or$taskGpu.blockedDown-ne3-or-not$taskGpu.resized-or-not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or
        $taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or$taskGpu.diagnosticCaptures-ne7-or$taskGpu.rendererCreated-ne238-or$taskGpu.rendererDestroyed-ne238-or
        $taskGpu.presenterCreated-ne24-or$taskGpu.presenterDestroyed-ne24-or$taskGpu.handlesOpened-ne9-or$taskGpu.handlesClosed-ne9-or$taskGpu.nativeTextAcquired-ne136-or$taskGpu.nativeTextReleased-ne136){throw 'KIT_GAME_RESULT'}
    Kit-Log "$taskCase/gpu/kit-result.txt" 'pickup=1;door=1;hp=85;score=13;time=0;goal=True;replay=True'
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{(Split-Path -Leaf $_.path)-ceq$taskProduct.name})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'KIT_GAME_DLL_CHANGED'}
    }
    [ordered]@{run=$taskCase;runtime=$taskReport.runtime;gpu=$taskGpu;physicsTicks=160;pickup=1;door=1;hp=85;timerRemaining=0;goalCompleted=$true;logicEventReplay=$true}
})
$taskComparison=Kit-Json 'byte-comparison-v4.json'
if($taskComparison.status-cne'passed'-or$taskComparison.comparisons.Count-ne8){throw 'KIT_BYTE_COMPARISON'}
foreach($taskItem in $taskComparison.comparisons){
    $taskA=Join-Path $ArtifactDirectory ($taskItem.first+'/'+$taskItem.file);$taskB=Join-Path $ArtifactDirectory ($taskItem.second+'/'+$taskItem.file)
    if(-not(Kit-Same $taskA $taskB)-or(Kit-Hash $taskA)-cne$taskItem.sha256){throw 'KIT_BYTES_CHANGED'}
}
if(-not(Kit-Same (Join-Path $ArtifactDirectory 'cpu-coreclr-v4/state/logic.bin') (Join-Path $ArtifactDirectory 'scene-coreclr-v1/gpu/logic.bin'))){throw 'KIT_SHARED_SCENARIO_DIVERGED'}
foreach($taskCase in @(@('EventTriggers.Tests','Event triggers: 67 checks passed;'),@('PointerPicking.Tests','Pointer picking: 53 checks passed.'),@('InputActions.Tests','Input actions/camera: 36 checks passed.'),
    @('InputReplay.Tests','InputReplay passed: 71;'),@('UiWidgets.Tests','UI widgets: 60 checks passed;'))){Kit-Log "legacy-cpu-v2/$($taskCase[0]).log" $taskCase[1]}
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/GameplayVitals.cs','src/Engine.Gameplay.Scene/GameplayObjectives.cs','src/Engine.Gameplay.Scene/GameplayLinks.cs',
    'tests/GameplayKit/Program.cs','tests/GameplayKit/GameplayKit.Tests.csproj','examples/GameplayKitStarter/Program.cs','examples/GameplayKitStarter/KitScene.cs',
    'examples/GameplayKitStarter/KitScenario.cs','examples/GameplayKitStarter/GameplayKitStarter.csproj','examples/GltfSceneStarter/Png.cs',
    'eng/verify-gameplay-kit.ps1','eng/verify-kit-scene.ps1')){[ordered]@{path=$taskName;sha256=(Kit-Hash (Join-Path $taskRoot $taskName))}})
[ordered]@{status='passed';scope='Windows composable HP / score / timer / pickup / door / goal';products=$taskProducts;changedProducts=@('Engine.Gameplay.Scene.dll');sourceFiles=$taskSources;
    cpuChecksPerRuntime=65;games=$taskGames;byteComparison=$taskComparison;legacyCpuChecks=@(67,53,36,71,60);imageComparison=(Kit-Json 'image-comparison-v2.json');
    sdkUpdated=$false;completeGameCheckpoint=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
