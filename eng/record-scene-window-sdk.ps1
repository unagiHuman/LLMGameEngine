[CmdletBinding()]
param([Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$EvidenceDirectory=[IO.Path]::GetFullPath($EvidenceDirectory)
$taskOutput=Join-Path $EvidenceDirectory 'sdk-completion.json'
if(Test-Path -LiteralPath $taskOutput){throw 'OUTPUT_EXISTS'}
$taskSdk=Join-Path $EvidenceDirectory 'EngineSdk-v2'
$taskManifest=Get-Content (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
$taskSnapshot=Get-Content (Join-Path $taskSdk 'sources/source-manifest.json') -Raw|ConvertFrom-Json
$taskConsumer=Get-Content (Join-Path $EvidenceDirectory 'consumer-v1/report.json') -Raw|ConvertFrom-Json
$taskLegacy=Get-Content (Join-Path $EvidenceDirectory 'cli-regression-v1/report.json') -Raw|ConvertFrom-Json
if($taskConsumer.status-cne'passed'-or$taskLegacy.status-cne'passed'){throw 'Consumer result incomplete'}
$taskA=[IO.File]::ReadAllBytes((Join-Path $EvidenceDirectory 'consumer-v1/coreclr-window/session.bin'))
$taskB=[IO.File]::ReadAllBytes((Join-Path $EvidenceDirectory 'consumer-v1/nativeaot-window/session.bin'))
if(-not [Linq.Enumerable]::SequenceEqual[byte]($taskA,$taskB)){throw 'State bytes differ'}
$taskImages=@()
foreach($taskPair in @(@{current='coreclr';previous='coreclr'},@{current='nativeaot';previous='native'})){
    foreach($taskName in @('near','far','mouse-look','keyboard-moved')){
        $taskNow=Join-Path $EvidenceDirectory ('consumer-v1/'+$taskPair.current+'-window/'+$taskName+'.png')
        $taskOld=Join-Path $taskRoot ('artifacts/instant-game-window-20261019/window-'+$taskPair.previous+'-v3/gpu/'+$taskName+'.png')
        $taskHash=(Get-FileHash -LiteralPath $taskNow).Hash.ToLowerInvariant()
        if($taskHash-cne(Get-FileHash -LiteralPath $taskOld).Hash.ToLowerInvariant()){throw 'Previous phase PNG differs'}
        $taskImages+=[ordered]@{runtime=$taskPair.current;name=$taskName;pngSha256=$taskHash;matchesPreviousPhase=$true}
    }
}
$taskFiles=@('eng/engine.ps1','eng/export-binary-sdk.ps1','eng/private/development-engine-bundle.ps1','eng/binary-sdk/new-game.ps1',
    'eng/verify-scene-sdk.ps1','eng/verify-scene-window-profile.ps1','src/Engine.Gameplay.SdkGenerator/Program.cs',
    'src/Engine.Gameplay.SdkGenerator/SceneWindowTemplate.cs','src/Samples.SceneWindow/Samples.SceneWindow.csproj',
    'src/Samples.SceneWindow/packages.development-coreclr.lock.json','src/Samples.SceneWindow/packages.development-native.lock.json',
    'src/Engine.Platform.Windows/Engine.Platform.Windows.csproj','src/Engine.Platform.Windows/GameWindow.cs','src/Engine.Platform.Windows/WindowNative.cs',
    'src/Engine.Platform.Windows/packages.development-coreclr.lock.json','src/Engine.Platform.Windows/packages.development-native.lock.json',
    'src/Engine.Gameplay/InputActions.cs','src/Engine.Gameplay.Scene/FreeCameraController.cs','src/Engine.Rendering.Vulkan/ForwardWindowPresenter.cs',
    'src/Engine.Rendering.Vulkan/ForwardGpuSharing.cs','src/Engine.Rendering.Vulkan/SharedGpuPresentation.cs')+
    @(Get-ChildItem (Join-Path $taskRoot 'assets/templates/scene-window') -File|ForEach-Object{'assets/templates/scene-window/'+$_.Name})
$taskInputs=foreach($taskFile in $taskFiles){
    $taskHash=(Get-FileHash -LiteralPath (Join-Path $taskRoot $taskFile)).Hash.ToLowerInvariant()
    $taskFound=@($taskSnapshot.files|Where-Object path -CEQ $taskFile)
    $taskScope='workspace-tool-or-sample-input'
    if($taskFound.Count){
        if($taskFound[0].sha256-cne$taskHash){throw "Frozen source differs: $taskFile"}
        $taskScope='reference-source-snapshot'
    }elseif($taskFile.StartsWith('assets/templates/scene-window/')){
        $taskPayload='templates/scene-window/'+[IO.Path]::GetFileName($taskFile)
        $taskFound=@($taskManifest.files|Where-Object path -CEQ $taskPayload)
        if($taskFound.Count-ne 1-or$taskFound[0].sha256-cne$taskHash){throw 'Template payload differs'}
        $taskScope='binary-template-payload'
    }elseif($taskFile.StartsWith('src/Engine.')){throw "Engine reference source missing: $taskFile"}
    [ordered]@{path=$taskFile;sha256=$taskHash;evidenceScope=$taskScope}
}
$taskNative=$taskConsumer.runs|Where-Object runtime -CEQ 'NativeAOT'
[ordered]@{status='passed';scope='source-free-interactive-window-sdk';sdk=[ordered]@{path=$taskSdk;
    manifestSha256=(Get-FileHash -LiteralPath (Join-Path $taskSdk 'binary-sdk.json')).Hash.ToLowerInvariant();
    profiles=$taskManifest.profiles.Count;payloadFiles=$taskManifest.files.Count;payloadBytes=($taskManifest.files|Measure-Object bytes -Sum).Sum;referenceSources=$taskSnapshot.files.Count};
    consumer=$taskConsumer;stateBytesEqual=$true;stateBytes=$taskA.Length;
    nativeExecutableSha256=(Get-FileHash -LiteralPath (Join-Path $taskNative.product 'WindowSdkCheck.exe')).Hash.ToLowerInvariant();
    gpu=[ordered]@{coreclr=(Get-Content (Join-Path $EvidenceDirectory 'consumer-v1/coreclr-window/window.json') -Raw|ConvertFrom-Json);
        nativeaot=(Get-Content (Join-Path $EvidenceDirectory 'consumer-v1/nativeaot-window/window.json') -Raw|ConvertFrom-Json)};
    previousPhaseImages=$taskImages;crossRuntimeImages='image-comparison.json';legacyScene=$taskLegacy;profileDefinition='profile-v2/report.json';sources=@($taskInputs);
    remaining=@('physical device validation','Web common host','input recording and LogicRule','pointer picking and drag','other camera modes','remaining 49-category roadmap items')
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output "SDK receipt: $($taskInputs.Count) input hashes; $($taskA.Length) equal state bytes; 8 unchanged PNGs."
