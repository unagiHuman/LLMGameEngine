[CmdletBinding()]
param([string]$ArtifactDirectory = 'artifacts/instant-game-interaction-sdk-20261019')
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
$taskSdk=Join-Path $ArtifactDirectory 'EngineSdk-v3'
$taskOutput=Join-Path $ArtifactDirectory 'sdk-completion.json'
if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
function FileRecord([string]$Path){
    $taskFile=Get-Item -LiteralPath $Path
    [ordered]@{path=$taskFile.FullName;bytes=$taskFile.Length;sha256=(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
}
function SameBytes([string]$Left,[string]$Right){
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($Left))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($Right))
}
$taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
$taskSources=Get-Content -LiteralPath (Join-Path $taskSdk 'sources/source-manifest.json') -Raw|ConvertFrom-Json
$taskConsumer=Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'consumer-v1/report.json') -Raw|ConvertFrom-Json
$taskCli=Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'cli-regression-v1/report.json') -Raw|ConvertFrom-Json
$taskProfile=Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'profile-v1/report.json') -Raw|ConvertFrom-Json
if($taskManifest.profiles.Count-ne 10-or$taskManifest.files.Count-ne 478-or$taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne 2-or-not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty){throw 'SDK consumer evidence incomplete'}
if($taskCli.status-cne'passed'-or$taskCli.runs.Count-ne 1-or$taskCli.runs[0].runtime-cne'CoreCLR'-or$taskCli.runs[0].compileItems-ne 4-or$taskCli.runs[0].engineProjectReferences-ne 0){throw 'CLI regression incomplete'}
if($taskProfile.status-cne'passed'-or$taskProfile.windowProjects.Count-ne 11-or$taskProfile.sceneProjects.Count-ne 10-or$taskProfile.rejections.Count-ne 3){throw 'Profile boundary incomplete'}
foreach($taskFile in $taskManifest.files){
    $taskActual=FileRecord (Join-Path $taskSdk $taskFile.path)
    if($taskActual.sha256-cne$taskFile.sha256-or$taskActual.bytes-ne$taskFile.bytes){throw ('SDK payload changed: '+$taskFile.path)}
}
$taskWindows=@()
foreach($taskRuntime in @('coreclr','nativeaot')){
    $taskRecord=Join-Path $ArtifactDirectory ('consumer-v1/'+$taskRuntime+'-window')
    $taskReplay=Join-Path $ArtifactDirectory ('consumer-v1/'+$taskRuntime+'-replay')
    foreach($taskName in @('session.bin','logic.bin','input.json','scene-graph.json','selected.png','dragged.png','near.png','travel.png','far.png')){
        if(-not(SameBytes (Join-Path $taskRecord $taskName) (Join-Path $taskReplay $taskName))){throw ('Record/replay differs: '+$taskRuntime+'/'+$taskName)}
    }
    foreach($taskDirectory in @($taskRecord,$taskReplay)){
        $taskGpu=Get-Content -LiteralPath (Join-Path $taskDirectory 'window.json') -Raw|ConvertFrom-Json
        if($taskGpu.status-cne'passed'-or$taskGpu.frames-ne 28-or$taskGpu.score-ne 2-or$taskGpu.tick-ne 429-or$taskGpu.logicTick-ne 28-or$taskGpu.selfChecks-ne 9-or
            $taskGpu.ordinaryImageReadbackBytes-ne 0-or$taskGpu.cpuImageTransferBytes-ne 0-or$taskGpu.diagnosticCaptures-ne 5-or
            $taskGpu.rendererCreated-ne$taskGpu.rendererDestroyed-or$taskGpu.presenterCreated-ne$taskGpu.presenterDestroyed-or$taskGpu.consumerHandlesOpened-ne$taskGpu.consumerHandlesClosed){throw 'Window proof incomplete'}
        $taskWindows+=@([ordered]@{directory=$taskDirectory;gpu=$taskGpu})
    }
}
$taskExpected=Join-Path $ArtifactDirectory 'consumer-v1/coreclr-window'
$taskCross=@()
foreach($taskDirectory in @('consumer-v1/nativeaot-window','cross-native','cross-coreclr')){
    foreach($taskName in @('session.bin','logic.bin','input.json')){
        if(-not(SameBytes (Join-Path $taskExpected $taskName) (Join-Path $ArtifactDirectory ($taskDirectory+'/'+$taskName)))){throw ('Cross-runtime state differs: '+$taskDirectory+'/'+$taskName)}
    }
    if($taskDirectory.StartsWith('cross-')){
        $taskGpu=Get-Content -LiteralPath (Join-Path $ArtifactDirectory ($taskDirectory+'/window.json')) -Raw|ConvertFrom-Json
        if($taskGpu.frames-ne 28-or$taskGpu.score-ne 2-or-not$taskGpu.replayed-or$taskGpu.diagnosticCaptures-ne 0-or$taskGpu.rendererCreated-ne$taskGpu.rendererDestroyed-or$taskGpu.presenterCreated-ne$taskGpu.presenterDestroyed){throw 'Cross-runtime GPU proof incomplete'}
        $taskCross+=@([ordered]@{directory=$taskDirectory;gpu=$taskGpu})
    }
}
foreach($taskName in @('selected','dragged','near','travel','far')){
    if(-not(SameBytes (Join-Path $ArtifactDirectory ('direct-coreclr-v1/record/'+$taskName+'.png')) (Join-Path $taskExpected ($taskName+'.png')))){throw 'Direct example and SDK images differ'}
}
foreach($taskCheck in @(@{name='InputReplay.Tests';pattern='InputReplay passed: 71'},@{name='PointerPicking.Tests';pattern='53 checks passed'},@{name='InputActions.Tests';pattern='36 checks passed'})){
    if((Get-Content -LiteralPath (Join-Path $ArtifactDirectory ('sdk-cpu-v1/'+$taskCheck.name+'.log')) -Raw)-notmatch$taskCheck.pattern){throw 'SDK CPU regression incomplete'}
}
$taskApiPaths=@('src/Engine.Gameplay/InputRecording.cs','src/Engine.Gameplay/InputRecordingJson.cs','src/Engine.Gameplay/PointerInput.cs','src/Engine.Gameplay.Scene/LogicInputActions.cs','src/Engine.Gameplay.Scene/PointerInteraction.cs','src/Engine.Rendering/ScreenRay.cs','src/Engine.Rendering/RenderScenePicker.cs')
foreach($taskPath in $taskApiPaths){
    $taskExpectedSource=@($taskSources.files|Where-Object path -CEQ $taskPath)
    if($taskExpectedSource.Count-ne 1-or$taskExpectedSource[0].sha256-cne(FileRecord (Join-Path $taskRoot $taskPath)).sha256-or-not(SameBytes (Join-Path $taskRoot $taskPath) (Join-Path $taskSdk ('sources/'+$taskPath)))){throw ('SDK API reference differs: '+$taskPath)}
}
foreach($taskName in @('Program.cs.template','SceneGame.cs.template','Png.cs.template','sdk-template.json')){
    if(-not(SameBytes (Join-Path $taskRoot ('assets/templates/scene-window/'+$taskName)) (Join-Path $taskSdk ('templates/scene-window/'+$taskName)))){throw 'SDK raw template differs'}
}
$taskSourcePaths=@('assets/templates/scene-window/Program.cs.template','assets/templates/scene-window/SceneGame.cs.template','assets/templates/scene-window/README.md','src/Engine.Gameplay.SdkGenerator/SceneWindowTemplate.cs',
    'eng/export-binary-sdk.ps1','eng/verify-scene-sdk.ps1','eng/record-interaction-sdk-completion.ps1','spec/scene-window-sdk-v1.md','plans/instant-game-interaction-sdk-progress.md','plans/instant-game-capability-roadmap.md','AGENTS.md','plans/README.md')
[ordered]@{
    schemaVersion=1;status='passed';scope='scene-window-picking-input-recording-logic-sdk-windows';createdUtc=[DateTime]::UtcNow.ToString('O');
    sdk=FileRecord (Join-Path $taskSdk 'binary-sdk.json');profiles=$taskManifest.profiles.Count;payloadFiles=$taskManifest.files.Count;payloadBytes=($taskManifest.files|Measure-Object bytes -Sum).Sum;
    referenceSourceFiles=$taskSources.files.Count;referenceSourceFingerprint=$taskSources.sourceFingerprint;referenceApiFilesVerified=$taskApiPaths;
    consumer=$taskConsumer;windows=$taskWindows;crossRuntimeGpu=$taskCross;crossRuntimeStateEqual=$true;
    session=FileRecord (Join-Path $taskExpected 'session.bin');logic=FileRecord (Join-Path $taskExpected 'logic.bin');input=FileRecord (Join-Path $taskExpected 'input.json');
    nativeImages=Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'image-comparison-v1.json') -Raw|ConvertFrom-Json;
    cpu=[ordered]@{recompiledTests=$false;inputLogic=71;picking=53;actionCamera=36};profile=$taskProfile;cliRegression=$taskCli;
    sources=@($taskSourcePaths|ForEach-Object{FileRecord (Join-Path $taskRoot $_)});
    sourceSnapshotStage='Engine/SDK generator sources match the export. Final verification scripts and progress are later workspace evidence; templates are payload, not reference sources.';
    limitations=@('Windows x64; real Gamepad/Touch and Web remain unverified.','CPU picking is before GPU deformation/material coverage.','Session and Logic are separate state owners, not an aggregate checkpoint.','Cross-runtime float SceneGraph and pixels differ.','Calibration primitives do not certify ocean realism or 60FPS.','The full 49-category goal remains active.')
}|ConvertTo-Json -Depth 16|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
