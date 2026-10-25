[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-g6-sdk-20261020',[string]$SdkName='EngineSdk-v3',[string]$ConsumerName='consumer-v3')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function G6-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function G6-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
$taskSdk=Join-Path $ArtifactDirectory $SdkName;$taskManifest=G6-Json ($SdkName+'/binary-sdk.json');$taskSources=G6-Json ($SdkName+'/sources/source-manifest.json')
$taskConsumer=G6-Json ($ConsumerName+'/report.json');$taskGenerator=G6-Json 'generator-compat-v1/report.json';$taskVisual=G6-Json 'visual-review.json'
if($taskManifest.profiles.Count-ne29-or$taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne10-or$taskConsumer.commands.Count-ne50-or
    -not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty-or
    $taskGenerator.status-cne'passed'-or@($taskGenerator.comparisons.template|Select-Object -Unique).Count-ne24-or$taskGenerator.rejected.Count-ne30-or
    $taskVisual.status-cne'reviewed'-or$taskVisual.features.Count-ne5){throw 'G6_SDK_RESULTS'}
$taskManifestHash=G6-Hash (Join-Path $taskSdk 'binary-sdk.json')
$taskGeneratorProof=@(foreach($f in Get-ChildItem -LiteralPath ([IO.Path]::GetDirectoryName($taskGenerator.currentGenerator)) -Filter '*.dll' -File){
    $hash=G6-Hash $f.FullName;if($hash-cne(G6-Hash (Join-Path $taskSdk ('tools/generator/'+$f.Name)))){throw 'G6_GENERATOR_PROOF_CHANGED'}
    [ordered]@{name=$f.Name;sha256=$hash}
})
if((G6-Hash (Join-Path $taskConsumer.sdk 'binary-sdk.json'))-cne$taskManifestHash-or(Test-Path (Join-Path $taskConsumer.sdk 'sources'))-or(Test-Path (Join-Path $taskConsumer.sdk 'src'))){throw 'G6_CONSUMER_SDK_CHANGED'}
$taskLibraryProof=@(foreach($runtime in @('coreclr','nativeaot')){foreach($f in Get-ChildItem (Join-Path $taskSdk ('lib/scene-window/'+$runtime)) -Filter '*.dll'){
    [ordered]@{runtime=$runtime;name=$f.Name;sha256=(G6-Hash $f.FullName);previousEqual=((G6-Hash $f.FullName)-ceq(G6-Hash (Join-Path $taskRoot ('artifacts/instant-game-g6-dialogue-20261020/runtime-v3/'+$f.Name))))}
}})
if($taskLibraryProof.Count-ne30){throw 'G6_LIBRARY_COUNT'}
$taskCpuCases=@(@('navigation-npc',61,1),@('combat',53,2),@('spawn-wave',56,2),@('inventory',60,2),@('dialogue',56,2))
$taskCpu=@(foreach($case in $taskCpuCases){foreach($runtime in @('coreclr','nativeaot')){
    $path='cpu-v1/'+$case[0]+'-'+$runtime;$r=G6-Json ($path+'/report.json');$result=G6-Json ($path+'/state/result.json')
    if($r.status-cne'passed'-or$r.fixtureCompileItems-ne$case[2]-or$r.engineProjectReferences-ne0-or$result.status-cne'passed'-or$result.checks-ne$case[1]){throw 'G6_CPU_RESULT'}
    foreach($p in $r.inputProducts){if((G6-Hash (Join-Path $taskSdk ('lib/scene-window/'+$runtime+'/'+$p.name)))-cne$p.sha256){throw 'G6_CPU_PRODUCT_CHANGED'}}
    [ordered]@{feature=$case[0];runtime=$runtime;checks=$case[1];report=$path+'/report.json';fixtureCompileItems=$case[2];engineProjectReferences=0}
}})
$taskCpuPairs=@(foreach($case in $taskCpuCases){
    $a=Join-Path $ArtifactDirectory ('cpu-v1/'+$case[0]+'-coreclr/state');$b=Join-Path $ArtifactDirectory ('cpu-v1/'+$case[0]+'-nativeaot/state')
    foreach($f in Get-ChildItem $a -File){$equal=(G6-Hash $f.FullName)-ceq(G6-Hash (Join-Path $b $f.Name));if(-not$equal){throw 'G6_CPU_STATE_DIFFERS'};[ordered]@{feature=$case[0];file=$f.Name;equal=$equal;sha256=(G6-Hash $f.FullName)}}
})
foreach($run in $taskConsumer.runs){
    if($run.engineProjectReferences-ne0-or$run.engineAssemblyReferences-ne11-or$run.compileItems-notin@(3,4)-or-not$run.initialNugetCacheEmpty-or$run.restoredPackages-lt1){throw 'G6_CONSUMER_BOUNDARY'}
    $game=Get-Content (Join-Path $run.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($game.engineRoot-cne''-or$game.publicProjectReferences.Count-ne0-or$game.binarySdk.manifestSha256-cne$taskManifestHash-or$game.binarySdk.profileId-cne($run.template+'-v1')){throw 'G6_GAME_PIN_CHANGED'}
    foreach($f in $game.files){if((G6-Hash (Join-Path $run.game $f.path))-cne$f.sha256){throw 'G6_GENERATED_GAME_CHANGED'}}
    if($run.runtime-ceq'CoreCLR'){foreach($lib in $taskLibraryProof|Where-Object runtime -CEQ 'coreclr'){if((G6-Hash (Join-Path $run.product $lib.name))-cne$lib.sha256){throw 'G6_PRODUCT_LIBRARY_CHANGED'}}}
    foreach($pair in @(@('rendererCreated','rendererDestroyed'),@('presenterCreated','presenterDestroyed'),@('handlesOpened','handlesClosed'),@('fontAcquired','fontReleased'))){if($run.gpu.($pair[0])-ne$run.gpu.($pair[1])){throw 'G6_RESOURCE_LEAK'}}
    if($run.gpu.frames-ne180-or$run.gpu.ordinaryImageReadbackBytes-ne0-or$run.gpu.cpuImageTransferBytes-ne0-or-not$run.gpu.restoredExactly){throw 'G6_WINDOW_RESULT'}
}
if(@($taskConsumer.runs.nugetPackages|Select-Object -Unique).Count-ne10){throw 'G6_SHARED_CONSUMER_CACHE'}
$taskTemplateProof=@(foreach($key in @('navigation-npc','combat','spawn-wave','inventory','dialogue')){foreach($f in Get-ChildItem (Join-Path $taskSdk ('templates/scene-'+$key)) -Recurse -File){
    $path='templates/scene-'+$key+'/'+[IO.Path]::GetRelativePath((Join-Path $taskSdk ('templates/scene-'+$key)),$f.FullName).Replace('\','/');$hash=G6-Hash $f.FullName
    if($hash-cne(G6-Hash (Join-Path $taskRoot ('assets/'+$path)))){throw 'G6_TEMPLATE_CHANGED'};[ordered]@{path=$path;sha256=$hash}
}})
$taskBuilds=@($taskConsumer.commands|Where-Object{$_.name.EndsWith('-build',[StringComparison]::Ordinal)})
if($taskBuilds.Count-ne10-or@($taskConsumer.commands|Where-Object exitCode -NE 0).Count){throw 'G6_BUILD_COMMANDS'}
$taskCode=@(foreach($path in @('src/Engine.Gameplay.SdkGenerator/Program.cs','src/Engine.Gameplay.SdkGenerator/SceneG6Template.cs','eng/export-binary-sdk.ps1','eng/binary-sdk/new-game.ps1','eng/verify-g6-sdk.ps1','eng/verify-g6-sdk-cpu.ps1','eng/verify-g6-template-generator.ps1','eng/play-g6-sdk.ps1','eng/record-g6-sdk-completion.ps1')){[ordered]@{path=$path;sha256=(G6-Hash (Join-Path $taskRoot $path))}})
[ordered]@{schemaVersion=1;status='passed';sdk=$taskSdk;manifestSha256=$taskManifestHash;sourceFingerprint=$taskManifest.sourceFingerprint;profiles=$taskManifest.profiles.Count;payloads=$taskManifest.files.Count;referenceSources=$taskSources.files.Count;
    sourceFreeConsumer=$taskConsumer.consumer;consumerReport=$ConsumerName+'/report.json';templates=$taskConsumer.templates;libraryProof=$taskLibraryProof;templateProof=$taskTemplateProof;cpu=$taskCpu;cpuStateComparisons=$taskCpuPairs;
    windows=$taskConsumer.runs;windowStateComparisons=$taskConsumer.stateComparisons;pngHashComparisons=$taskConsumer.pngComparisons;visualReview=$taskVisual;legacyGeneratedFiles=$taskGenerator.comparisons.Count;rejectedDescriptors=$taskGenerator.rejected.Count;
    sourceFiles=$taskCode;generatorProof=$taskGeneratorProof;cpuChecksPerRuntime=286;presentFramesPerRuntime=900;independentEmptyCaches=10;ordinaryImageReadbackBytes=0;cpuImageTransferBytes=0;allResourcesRecovered=$true;nativeResolution=@(1920,1080);gpuPerformanceCertified=$false;webCertified=$false;allCategoriesComplete=$false;
    retainedFailures=@('EngineSdk-v1 / export-v1.log: reference source snapshot changed during export; failed output retained, sources frozen and new EngineSdk-v2 exported',
        'consumer-v1: all first four window self-tests passed; Combat CoreCLR accepted an unscheduled frame 5 shot and had a different snapshot; original trace and products retained',
        'combat-core-repeat-v1: same CoreCLR product independently rerun for 180 presents; final arena matched the original NativeAOT run',
        'consumer-v2: Spawn NativeAOT detected focused=true / real foreground=0 and stopped; original results retained; SDK v3 self-tests add bounded focus retries and take owned synchronous HWND input before the next queue pump')
}|ConvertTo-Json -Depth 14|Set-Content (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('G6 SDK complete: '+$ArtifactDirectory)
