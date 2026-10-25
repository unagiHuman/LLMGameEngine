[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-host-sdk-20261021',[string]$SdkName='EngineSdk-v1',[string]$ConsumerName='consumer-v1')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function Host-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Host-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
$taskSdk=Join-Path $ArtifactDirectory $SdkName;$taskManifest=Host-Json ($SdkName+'/binary-sdk.json');$taskSources=Host-Json ($SdkName+'/sources/source-manifest.json')
$taskConsumer=Host-Json ($ConsumerName+'/report.json');$taskGenerator=Host-Json 'generator-compat-v1/report.json';$taskVisual=Host-Json 'visual-review.json'
if($taskManifest.profiles.Count-ne30-or$taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne2-or$taskConsumer.commands.Count-ne10-or
    -not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty-or
    $taskGenerator.status-cne'passed'-or@($taskGenerator.comparisons.template|Select-Object -Unique).Count-ne29-or$taskGenerator.rejected.Count-ne6-or$taskVisual.status-cne'reviewed'){throw 'HOST_COMPLETION_PROOF'}
$taskManifestHash=Host-Hash (Join-Path $taskSdk 'binary-sdk.json')
if((Host-Hash (Join-Path $taskConsumer.sdk 'binary-sdk.json'))-cne$taskManifestHash-or(Test-Path (Join-Path $taskConsumer.sdk 'sources'))-or(Test-Path (Join-Path $taskConsumer.sdk 'src'))){throw 'HOST_SOURCE_FREE_PROOF'}
$taskGeneratorProof=@(foreach($f in Get-ChildItem ([IO.Path]::GetDirectoryName($taskGenerator.currentGenerator)) -Filter '*.dll' -File){
    $hash=Host-Hash $f.FullName;if($hash-cne(Host-Hash (Join-Path $taskSdk ('tools/generator/'+$f.Name)))){throw 'HOST_GENERATOR_CHANGED'};[ordered]@{file=$f.Name;sha256=$hash}
})
$taskCpu=@(foreach($runtime in @('core','native')){
    $path='cpu-'+$runtime+'-v1';$r=Host-Json ($path+'/report.json');$state=Host-Json ($path+'/state/result.json');$family=if($runtime-ceq'core'){'coreclr'}else{'nativeaot'}
    if($r.status-cne'passed'-or$r.fixtureCompileItems-ne1-or$r.engineProjectReferences-ne0-or$state.checks-ne46-or$state.status-cne'passed'){throw 'HOST_CPU_RESULT'}
    foreach($f in $r.inputProducts){if((Host-Hash (Join-Path $taskSdk ('lib/physics/'+$family+'/'+$f.name)))-cne$f.sha256){throw 'HOST_CPU_LIBRARY_CHANGED'}}
    [ordered]@{runtime=$family;checks=46;report=$path+'/report.json';engineProjectReferences=0;compileItems=1}
})
$taskCpuPairs=@(foreach($f in Get-ChildItem (Join-Path $ArtifactDirectory 'cpu-core-v1/state') -File){$hash=Host-Hash $f.FullName;if($hash-cne(Host-Hash (Join-Path $ArtifactDirectory ('cpu-native-v1/state/'+$f.Name)))){throw 'HOST_CPU_DIFFERENCE'};[ordered]@{file=$f.Name;sha256=$hash;equal=$true}})
$taskLibraries=@(foreach($runtime in @('coreclr','nativeaot')){foreach($f in Get-ChildItem (Join-Path $taskSdk ('lib/scene-window/'+$runtime)) -Filter '*.dll'){
    [ordered]@{runtime=$runtime;file=$f.Name;sha256=(Host-Hash $f.FullName);previousEqual=((Host-Hash $f.FullName)-ceq(Host-Hash (Join-Path $taskRoot ('artifacts/instant-game-g6-sdk-20261020/EngineSdk-v3/lib/scene-window/'+$runtime+'/'+$f.Name))))}
}})
foreach($run in $taskConsumer.runs){
    if($run.compileItems-ne3-or$run.engineProjectReferences-ne0-or$run.engineAssemblyReferences-ne11-or-not$run.initialNugetCacheEmpty-or$run.restoredPackages-lt1){throw 'HOST_SOURCE_BOUNDARY'}
    $m=Get-Content (Join-Path $run.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($m.schemaVersion-ne31-or$m.engineRoot-cne''-or$m.publicProjectReferences.Count-ne0-or$m.binarySdk.manifestSha256-cne$taskManifestHash-or$m.binarySdk.profileId-cne'scene-host-v1'){throw 'HOST_GAME_PIN_CHANGED'}
    foreach($f in $m.files){if((Host-Hash (Join-Path $run.game $f.path))-cne$f.sha256){throw 'HOST_GENERATED_GAME_CHANGED'}}
    if($run.runtime-ceq'CoreCLR'){foreach($lib in $taskLibraries|Where-Object runtime -CEQ 'coreclr'){if((Host-Hash (Join-Path $run.product $lib.file))-cne$lib.sha256){throw 'HOST_PRODUCT_LIBRARY_CHANGED'}}}
    foreach($pair in @(@('rendererCreated','rendererDestroyed'),@('presenterCreated','presenterDestroyed'),@('handlesOpened','handlesClosed'),@('fontAcquired','fontReleased'))){if($run.gpu.($pair[0])-ne$run.gpu.($pair[1])){throw 'HOST_RESOURCE_RETAINED'}}
    if($run.gpu.frames-ne180-or$run.gpu.updates-ne138-or$run.gpu.tick-ne126-or$run.gpu.shots-ne4-or$run.gpu.score-ne4-or$run.gpu.focusStops-ne1-or$run.gpu.cappedFrames-ne1-or$run.gpu.movementFrames-ne8-or$run.gpu.failedCandidates-ne1-or-not$run.gpu.restoredExactly-or$run.gpu.ordinaryImageReadbackBytes-ne0-or$run.gpu.cpuImageTransferBytes-ne0){throw 'HOST_WINDOW_RESULT'}
}
if(@($taskConsumer.runs.nugetPackages|Select-Object -Unique).Count-ne2-or@($taskConsumer.commands|Where-Object exitCode -NE 0).Count){throw 'HOST_CONSUMER_COMMANDS'}
foreach($pair in $taskConsumer.stateComparisons){$a=Join-Path $ArtifactDirectory ($ConsumerName+'/host-coreclr-window/'+$pair.file);$b=Join-Path $ArtifactDirectory ($ConsumerName+'/host-nativeaot-window/'+$pair.file);if(-not$pair.equal-or(Host-Hash $a)-cne$pair.sha256-or(Host-Hash $b)-cne$pair.sha256){throw 'HOST_STATE_CHANGED'}}
foreach($pair in $taskConsumer.pngComparisons){if((Host-Hash (Join-Path $ArtifactDirectory ($ConsumerName+'/host-coreclr-window/'+$pair.file)))-cne$pair.coreclrSha256-or(Host-Hash (Join-Path $ArtifactDirectory ($ConsumerName+'/host-nativeaot-window/'+$pair.file)))-cne$pair.nativeaotSha256){throw 'HOST_PNG_CHANGED'}}
$taskTemplates=@(foreach($f in Get-ChildItem (Join-Path $taskSdk 'templates/scene-host') -File){$path='templates/scene-host/'+$f.Name;$hash=Host-Hash $f.FullName;if($hash-cne(Host-Hash (Join-Path $taskRoot ('assets/'+$path)))){throw 'HOST_TEMPLATE_CHANGED'};[ordered]@{file=$path;sha256=$hash}})
$taskCode=@(foreach($path in @('src/Engine.Gameplay.SdkGenerator/SceneHostTemplate.cs','src/Engine.Gameplay.SdkGenerator/Program.cs','eng/export-binary-sdk.ps1','eng/binary-sdk/new-game.ps1','eng/verify-host-sdk.ps1','eng/verify-host-template-generator.ps1','eng/play-host-sdk.ps1','eng/record-host-sdk-completion.ps1')){[ordered]@{file=$path;sha256=(Host-Hash (Join-Path $taskRoot $path))}})
[ordered]@{status='passed';sdk=$taskSdk;manifestSha256=$taskManifestHash;profiles=$taskManifest.profiles.Count;payloads=$taskManifest.files.Count;referenceSources=$taskSources.files.Count;sourceFingerprint=$taskManifest.sourceFingerprint;
    consumerReport=$ConsumerName+'/report.json';sourceFreeConsumer=$taskConsumer.consumer;independentEmptyCaches=2;windows=$taskConsumer.runs;commands=$taskConsumer.commands;libraryProof=$taskLibraries;templateProof=$taskTemplates;generatorProof=$taskGeneratorProof;
    cpu=$taskCpu;cpuStateComparisons=$taskCpuPairs;stateComparisons=$taskConsumer.stateComparisons;pngComparisons=$taskConsumer.pngComparisons;visualReview=$taskVisual;legacyGeneratedFiles=$taskGenerator.comparisons.Count;rejectedDescriptors=$taskGenerator.rejected.Count;sourceFiles=$taskCode;
    cpuChecksPerRuntime=46;presentFramesPerRuntime=180;fixedUpdatesPerRuntime=138;ordinaryImageReadbackBytes=0;cpuImageTransferBytes=0;allResourcesRecovered=$true;gpuPerformanceCertified=$false;webCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 12|Set-Content (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('Host SDK completion: '+(Join-Path $ArtifactDirectory 'completion.json'))
