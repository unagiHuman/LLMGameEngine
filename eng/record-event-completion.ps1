[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-events-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
$taskRuntime=Join-Path $ArtifactDirectory 'runtime-v3';$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/lib/scene-window/coreclr'
function Event-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Event-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Event-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Event-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "EVENT_LOG: $Path"}}
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath $taskRuntime -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Event-Hash $taskFile.FullName);baselineEqual=(Event-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual})
if($taskProducts.Count-ne15-or$taskChanged.Count-ne1-or$taskChanged[0].name-cne'Engine.Gameplay.Scene.dll'){throw 'EVENT_PRODUCT_BOUNDARY'}
foreach($taskCase in @('cpu-coreclr-v4','cpu-native-v4')){
    Event-Log "$taskCase/tests.log" 'Event triggers: 67 checks passed; physics enter/stay/exit=1/24/1;'
    $taskReport=Event-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0-or$taskReport.fixtureCompileItems-ne2){throw 'EVENT_CPU_RESULT'}
    $taskRecorded=@($taskReport.inputProducts|Where-Object name -CEQ 'Engine.Gameplay.Scene.dll')
    if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskChanged[0].sha256){throw 'EVENT_CPU_DLL_CHANGED'}
}
$taskGames=@(foreach($taskCase in @('scene-coreclr-v4','scene-native-v3')){
    $taskReport=Event-Json "$taskCase/report.json";$taskGpu=$taskReport.gpu
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0-or$taskReport.gameCompileItems-ne4-or$taskGpu.frames-ne40-or$taskGpu.score-ne113-or
        $taskGpu.uiActivations-ne3-or$taskGpu.worldClicks-ne1-or$taskGpu.cancelledPresses-ne1-or$taskGpu.blockedDown-ne2-or-not$taskGpu.resized-or-not$taskGpu.anchorRetained-or-not$taskGpu.keyboardFocus-or
        $taskGpu.ordinaryImageReadbackBytes-ne0-or$taskGpu.cpuImageTransferBytes-ne0-or$taskGpu.diagnosticCaptures-ne7-or$taskGpu.rendererCreated-ne230-or$taskGpu.rendererDestroyed-ne230-or
        $taskGpu.presenterCreated-ne24-or$taskGpu.presenterDestroyed-ne24-or$taskGpu.handlesOpened-ne9-or$taskGpu.handlesClosed-ne9-or$taskGpu.nativeTextAcquired-ne117-or$taskGpu.nativeTextReleased-ne117){throw 'EVENT_GAME_RESULT'}
    Event-Log "$taskCase/gpu/event-result.txt" 'pickup=1;door=1;contacts=1;score=113;replay=True'
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{(Split-Path -Leaf $_.path)-ceq$taskProduct.name})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'EVENT_GAME_DLL_CHANGED'}
    }
    [ordered]@{run=$taskCase;runtime=$taskReport.runtime;gpu=$taskGpu;physicsTicks=160;pickup=1;door=1;positiveContactEvents=1;logicEventReplay=$true}
})
$taskComparison=Event-Json 'byte-comparison-v4.json'
if($taskComparison.status-cne'passed'-or$taskComparison.comparisons.Count-ne9){throw 'EVENT_BYTE_COMPARISON'}
foreach($taskItem in $taskComparison.comparisons){
    $taskA=Join-Path $ArtifactDirectory ($taskItem.first+'/'+$taskItem.file);$taskB=Join-Path $ArtifactDirectory ($taskItem.second+'/'+$taskItem.file)
    if(-not(Event-Same $taskA $taskB)-or(Event-Hash $taskA)-cne$taskItem.sha256){throw 'EVENT_BYTES_CHANGED'}
}
foreach($taskCase in @(@('PointerPicking.Tests','Pointer picking: 53 checks passed.'),@('InputActions.Tests','Input actions/camera: 36 checks passed.'),
    @('InputReplay.Tests','InputReplay passed: 71;'),@('UiWidgets.Tests','UI widgets: 60 checks passed;'))){Event-Log "legacy-cpu-v3/$($taskCase[0]).log" $taskCase[1]}
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/GameplayEvents.cs','src/Engine.Gameplay.Scene/GameplayEventFilters.cs','src/Engine.Gameplay.Scene/GameplayEventCodec.cs',
    'src/Engine.Gameplay.Scene/GameplayEventAdapters.cs','src/Engine.Gameplay.Scene/LogicEventTriggers.cs','src/Engine.Gameplay.Scene/PrimitiveScene.cs',
    'tests/EventTriggers/Program.cs','tests/EventTriggers/PhysicsFixture.cs','tests/EventTriggers/EventTriggers.Tests.csproj',
    'examples/EventTriggerStarter/Program.cs','examples/EventTriggerStarter/EventScene.cs','examples/EventTriggerStarter/EventRules.cs','examples/EventTriggerStarter/EventTriggerStarter.csproj',
    'examples/GltfSceneStarter/Png.cs','eng/verify-event-triggers.ps1','eng/verify-event-scene.ps1')){
    [ordered]@{path=$taskName;sha256=(Event-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Windows common event / conditions / saved Logic trigger';products=$taskProducts;changedProducts=@('Engine.Gameplay.Scene.dll');sourceFiles=$taskSources;
    cpuChecksPerRuntime=67;games=$taskGames;byteComparison=$taskComparison;legacyCpuChecks=@(53,36,71,60);imageComparison=(Event-Json 'image-comparison-v3.json');
    sdkUpdated=$false;completeGameCheckpoint=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
