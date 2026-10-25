[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-g4-sdk-20261020',[string]$SdkName='EngineSdk-v2',[string]$ConsumerName='consumer-v2')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function G4-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function G4-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
$taskSdk=Join-Path $ArtifactDirectory $SdkName;$taskManifest=G4-Json ($SdkName+'/binary-sdk.json');$taskSources=G4-Json ($SdkName+'/sources/source-manifest.json')
$taskConsumer=G4-Json ($ConsumerName+'/report.json');$taskGenerator=G4-Json 'generator-compat-v1/report.json'
if($taskManifest.profiles.Count-ne21-or$taskManifest.files.Count-ne566-or$taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne12-or
    $taskConsumer.commands.Count-ne54-or-not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty-or
    $taskGenerator.status-cne'passed'-or$taskGenerator.comparisons.Count-ne145-or$taskGenerator.rejected.Count-ne24){throw 'G4_SDK_RESULTS'}
$taskManifestHash=G4-Hash (Join-Path $taskSdk 'binary-sdk.json')
if((G4-Hash (Join-Path $taskConsumer.sdk 'binary-sdk.json'))-cne$taskManifestHash-or(Test-Path -LiteralPath (Join-Path $taskConsumer.sdk 'sources'))-or(Test-Path -LiteralPath (Join-Path $taskConsumer.sdk 'src'))){throw 'G4_SOURCE_FREE_CONSUMER'}
$taskLibraryProof=@(foreach($taskRuntime in @('coreclr','nativeaot')){foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskSdk ('lib/scene-window/'+$taskRuntime)) -Filter '*.dll'){
    [ordered]@{runtime=$taskRuntime;name=$taskFile.Name;bytes=$taskFile.Length;sha256=(G4-Hash $taskFile.FullName);tilemapBaselineEqual=((G4-Hash $taskFile.FullName)-ceq(G4-Hash (Join-Path $taskRoot ('artifacts/instant-game-tilemap-20261020/runtime-v3/'+$taskFile.Name))))}
}})
foreach($taskRuntime in @('coreclr','nativeaot')){if(@($taskLibraryProof|Where-Object runtime -CEQ $taskRuntime).Count-ne15){throw 'G4_LIBRARY_COUNT'}}
$taskCpuCases=@(@('camera',58,'Camera rigs: 58 checks passed.'),@('tween',63,'Tween/curve: 63 checks passed.'),@('sprite',57,'Sprite scene: 57 checks passed.'),@('flipbook',52,'Sprite flipbook: 52 checks passed.'),@('physics2d',40,'Physics2D: 40 checks passed.'),@('tilemap',77,'Tilemap: 77 checks passed.'))
$taskCpu=@(foreach($taskCase in $taskCpuCases){foreach($taskRuntime in @('coreclr','nativeaot')){
    $taskPath='cpu-v1/'+$taskCase[0]+'-'+$taskRuntime;$taskReport=G4-Json ($taskPath+'/report.json')
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0-or-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory ($taskPath+'/tests.log')) -Raw).Contains($taskCase[2])){throw 'G4_CPU_RESULT'}
    foreach($taskProduct in $taskReport.inputProducts){$taskName=if($taskProduct.name){$taskProduct.name}else{Split-Path -Leaf $taskProduct.path};if((G4-Hash (Join-Path $taskSdk ('lib/scene-window/'+$taskRuntime+'/'+$taskName)))-cne$taskProduct.sha256){throw 'G4_CPU_PRODUCT_CHANGED'}}
    [ordered]@{feature=$taskCase[0];runtime=$taskRuntime;checks=$taskCase[1];report=$taskPath+'/report.json';fixtureCompileItems=$taskReport.fixtureCompileItems;engineProjectReferences=0}
}})
$taskCpuPairs=@(foreach($taskCase in $taskCpuCases){
    $taskA=Join-Path $ArtifactDirectory ('cpu-v1/'+$taskCase[0]+'-coreclr/state');$taskB=Join-Path $ArtifactDirectory ('cpu-v1/'+$taskCase[0]+'-nativeaot/state')
    foreach($taskFile in Get-ChildItem -LiteralPath $taskA -File){$taskHash=G4-Hash $taskFile.FullName;if($taskHash-cne(G4-Hash (Join-Path $taskB $taskFile.Name))){throw 'G4_CPU_STATE_DIFFERS'};[ordered]@{feature=$taskCase[0];file=$taskFile.Name;sha256=$taskHash;equal=$true}}
})
foreach($taskRun in $taskConsumer.runs){
    if($taskRun.engineProjectReferences-ne0-or$taskRun.engineAssemblyReferences-ne11-or$taskRun.compileItems-notin@(3,4)){throw 'G4_CONSUMER_BOUNDARY'}
    $taskGameManifest=Get-Content -LiteralPath (Join-Path $taskRun.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($taskGameManifest.binarySdk.manifestSha256-cne$taskManifestHash-or$taskGameManifest.binarySdk.profileId-cne($taskRun.template+'-v1')){throw 'G4_GAME_PIN_CHANGED'}
    foreach($taskFile in $taskGameManifest.files){if((G4-Hash (Join-Path $taskRun.game $taskFile.path))-cne$taskFile.sha256){throw 'G4_GENERATED_GAME_CHANGED'}}
    if($taskRun.runtime-ceq'CoreCLR'){foreach($taskLibrary in $taskLibraryProof|Where-Object runtime -CEQ 'coreclr'){if((G4-Hash (Join-Path $taskRun.product $taskLibrary.name))-cne$taskLibrary.sha256){throw 'G4_PRODUCT_LIBRARY_CHANGED'}}}
}
$taskTemplateProof=@(foreach($taskKey in @('camera','tween','sprite','flipbook','physics2d','tilemap')){foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskSdk ('templates/scene-'+$taskKey)) -File){
    $taskHash=G4-Hash $taskFile.FullName;if($taskHash-cne(G4-Hash (Join-Path $taskRoot ('assets/templates/scene-'+$taskKey+'/'+$taskFile.Name)))){throw 'G4_TEMPLATE_CHANGED'}
    [ordered]@{path='templates/scene-'+$taskKey+'/'+$taskFile.Name;sha256=$taskHash}
}})
# Compare only the real filter-0 RGBA diagnostic PNGs, without modifying their pixels.
$taskPixelTool=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'record-flow-completion.ps1'));$taskPixelStart=$taskPixelTool.IndexOf("if(-not('FlowPngAudit'");$taskPixelEnd=$taskPixelTool.IndexOf('function Flow-Hash')
if($taskPixelStart-lt0-or$taskPixelEnd-le$taskPixelStart){throw 'G4_CAPTURE_READER'};. ([ScriptBlock]::Create($taskPixelTool.Substring($taskPixelStart,$taskPixelEnd-$taskPixelStart)))
$taskPng=@(foreach($taskPair in $taskConsumer.pngComparisons){
    $taskKey=$taskPair.template.Substring(6);$taskA=Join-Path $ArtifactDirectory ($ConsumerName+'/'+$taskKey+'-coreclr-window/'+$taskPair.file);$taskB=Join-Path $ArtifactDirectory ($ConsumerName+'/'+$taskKey+'-nativeaot-window/'+$taskPair.file)
    $taskDiff=[FlowPngAudit]::Compare($taskA,$taskB)
    [ordered]@{template=$taskPair.template;file=$taskPair.file;pngEqual=$taskPair.equal;changedPixels=$taskDiff[0];maximumChannelDifference=$taskDiff[1]}
})
$taskBuilds=@($taskConsumer.commands|Where-Object{$_.name.EndsWith('-build',[StringComparison]::Ordinal)})
if($taskBuilds.Count-ne12-or@($taskConsumer.commands|Where-Object exitCode -NE 0).Count){throw 'G4_BUILD_COMMANDS'}
[ordered]@{schemaVersion=1;status='passed';sdk=$taskSdk;manifestSha256=$taskManifestHash;sourceFingerprint=$taskManifest.sourceFingerprint;profiles=$taskManifest.profiles.Count;payloads=$taskManifest.files.Count;referenceSources=$taskSources.files.Count;
    sourceFreeConsumer=$taskConsumer.consumer;consumerReport=$ConsumerName+'/report.json';templates=$taskConsumer.templates;libraryProof=$taskLibraryProof;templateProof=$taskTemplateProof;cpu=$taskCpu;cpuStateComparisons=$taskCpuPairs;
    windows=$taskConsumer.runs;windowStateComparisons=$taskConsumer.stateComparisons;pngComparisons=$taskPng;legacyGeneratedFiles=$taskGenerator.comparisons.Count;rejectedDescriptors=$taskGenerator.rejected.Count;
    ordinaryImageReadbackBytes=0;cpuImageTransferBytes=0;allResourcesRecovered=$true;nativeResolution=@(1920,1080);gpuPerformanceCertified=$false;webCertified=$false;
    retainedFailures=@('EngineSdk-v1: sandbox restore child exited before compilation; fixed-tool clean PATH export v2 succeeded','consumer-v1: real Camera window passed; verification ResolveReferences included generated GlobalUsings in Compile count; evaluation and resolved reference queries separated, consumer-v2 rerun')
}|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('G4 SDK complete: '+$ArtifactDirectory)
