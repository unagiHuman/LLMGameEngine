[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-g5-sdk-20261020',[string]$SdkName='EngineSdk-v3',[string]$ConsumerName='consumer-v3')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function G5-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function G5-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
$taskSdk=Join-Path $ArtifactDirectory $SdkName;$taskManifest=G5-Json ($SdkName+'/binary-sdk.json');$taskSources=G5-Json ($SdkName+'/sources/source-manifest.json')
$taskConsumer=G5-Json ($ConsumerName+'/report.json');$taskGenerator=G5-Json 'generator-compat-v3/report.json'
if($taskManifest.profiles.Count-ne24-or$taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne6-or$taskConsumer.commands.Count-ne27-or
    -not$taskConsumer.engineSourceAbsent-or-not$taskConsumer.referenceSourceAbsent-or-not$taskConsumer.initialNugetCacheEmpty-or
    $taskGenerator.status-cne'passed'-or@($taskGenerator.comparisons.template|Select-Object -Unique).Count-ne21-or$taskGenerator.rejected.Count-ne18){throw 'G5_SDK_RESULTS'}
$taskManifestHash=G5-Hash (Join-Path $taskSdk 'binary-sdk.json')
if((G5-Hash (Join-Path $taskConsumer.sdk 'binary-sdk.json'))-cne$taskManifestHash-or(Test-Path (Join-Path $taskConsumer.sdk 'sources'))-or(Test-Path (Join-Path $taskConsumer.sdk 'src'))){throw 'G5_CONSUMER_SDK_CHANGED'}
$taskLibraryProof=@(foreach($runtime in @('coreclr','nativeaot')){foreach($f in Get-ChildItem (Join-Path $taskSdk ('lib/scene-window/'+$runtime)) -Filter '*.dll'){
    [ordered]@{runtime=$runtime;name=$f.Name;sha256=(G5-Hash $f.FullName);previousEqual=((G5-Hash $f.FullName)-ceq(G5-Hash (Join-Path $taskRoot ('artifacts/instant-game-animation-state-20261020/runtime-v3/'+$f.Name))))}
}})
if($taskLibraryProof.Count-ne30){throw 'G5_LIBRARY_COUNT'}
$taskCpuReuse=@(foreach($runtime in @('coreclr','nativeaot')){foreach($f in Get-ChildItem (Join-Path $taskSdk ('lib/scene-window/'+$runtime)) -Filter '*.dll'){
    $equal=(G5-Hash $f.FullName)-ceq(G5-Hash (Join-Path $ArtifactDirectory ('EngineSdk-v1/lib/scene-window/'+$runtime+'/'+$f.Name)))
    if(-not$equal){throw 'G5_CPU_PROOF_REQUIRES_NEW_RUN'};[ordered]@{runtime=$runtime;name=$f.Name;equal=$equal}
}})
$taskCpuCases=@(@('skeletal',49,'Skeletal animation: 49 checks passed.'),@('animation-mixer',49,'Animation mixer: 49 checks passed.'),@('animation-state',53,'Animation state: 53 checks passed.'))
$taskCpu=@(foreach($case in $taskCpuCases){foreach($runtime in @('coreclr','nativeaot')){
    $path='cpu-v1/'+$case[0]+'-'+$runtime;$r=G5-Json ($path+'/report.json')
    if($r.status-cne'passed'-or$r.fixtureCompileItems-ne2-or$r.engineProjectReferences-ne0-or-not(Get-Content (Join-Path $ArtifactDirectory ($path+'/tests.log')) -Raw).Contains($case[2])){throw 'G5_CPU_RESULT'}
    foreach($p in $r.inputProducts){$name=if($p.name){$p.name}else{Split-Path -Leaf $p.path};if((G5-Hash (Join-Path $taskSdk ('lib/scene-window/'+$runtime+'/'+$name)))-cne$p.sha256){throw 'G5_CPU_PRODUCT_CHANGED'}}
    [ordered]@{feature=$case[0];runtime=$runtime;checks=$case[1];report=$path+'/report.json';fixtureCompileItems=2;engineProjectReferences=0}
}})
$taskCpuPairs=@(foreach($case in $taskCpuCases){
    $a=Join-Path $ArtifactDirectory ('cpu-v1/'+$case[0]+'-coreclr/state');$b=Join-Path $ArtifactDirectory ('cpu-v1/'+$case[0]+'-nativeaot/state')
    foreach($f in Get-ChildItem $a -File){$equal=(G5-Hash $f.FullName)-ceq(G5-Hash (Join-Path $b $f.Name));if($f.Extension-ceq'.bin'-and-not$equal){throw 'G5_CPU_BINARY_STATE_DIFFERS'};[ordered]@{feature=$case[0];file=$f.Name;equal=$equal;coreclrSha256=(G5-Hash $f.FullName);nativeaotSha256=(G5-Hash (Join-Path $b $f.Name))}}
})
foreach($run in $taskConsumer.runs){
    if($run.engineProjectReferences-ne0-or$run.engineAssemblyReferences-ne11-or$run.compileItems-notin@(3,4)){throw 'G5_CONSUMER_BOUNDARY'}
    $game=Get-Content (Join-Path $run.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($game.engineRoot-cne''-or$game.publicProjectReferences.Count-ne0-or$game.binarySdk.manifestSha256-cne$taskManifestHash-or$game.binarySdk.profileId-cne($run.template+'-v1')){throw 'G5_GAME_PIN_CHANGED'}
    foreach($f in $game.files){if((G5-Hash (Join-Path $run.game $f.path))-cne$f.sha256){throw 'G5_GENERATED_GAME_CHANGED'};if($f.path.StartsWith('Content/',[StringComparison]::Ordinal)-and(G5-Hash (Join-Path $run.product $f.path))-cne$f.sha256){throw 'G5_PUBLISHED_CONTENT_CHANGED'}}
    if($run.runtime-ceq'CoreCLR'){foreach($lib in $taskLibraryProof|Where-Object runtime -CEQ 'coreclr'){if((G5-Hash (Join-Path $run.product $lib.name))-cne$lib.sha256){throw 'G5_PRODUCT_LIBRARY_CHANGED'}}}
}
$taskTemplateProof=@(foreach($key in @('skeletal','animation-mixer','animation-state')){foreach($f in Get-ChildItem (Join-Path $taskSdk ('templates/scene-'+$key)) -Recurse -File){
    $path='templates/scene-'+$key+'/'+[IO.Path]::GetRelativePath((Join-Path $taskSdk ('templates/scene-'+$key)),$f.FullName).Replace('\','/');$hash=G5-Hash $f.FullName
    if($hash-cne(G5-Hash (Join-Path $taskRoot ('assets/'+$path)))){throw 'G5_TEMPLATE_CHANGED'};[ordered]@{path=$path;sha256=$hash}
}})
$taskBuilds=@($taskConsumer.commands|Where-Object{$_.name.EndsWith('-build',[StringComparison]::Ordinal)})
if($taskBuilds.Count-ne6-or@($taskConsumer.commands|Where-Object exitCode -NE 0).Count){throw 'G5_BUILD_COMMANDS'}
$taskCode=@(foreach($path in @('src/Engine.Gameplay.SdkGenerator/Program.cs','src/Engine.Gameplay.SdkGenerator/SceneAnimationTemplate.cs','eng/export-binary-sdk.ps1','eng/binary-sdk/new-game.ps1','eng/verify-g5-sdk.ps1','eng/verify-g5-sdk-cpu.ps1','eng/verify-g5-template-generator.ps1','eng/play-g5-sdk.ps1','eng/record-g5-sdk-completion.ps1')){[ordered]@{path=$path;sha256=(G5-Hash (Join-Path $taskRoot $path))}})
[ordered]@{schemaVersion=1;status='passed';sdk=$taskSdk;manifestSha256=$taskManifestHash;sourceFingerprint=$taskManifest.sourceFingerprint;profiles=$taskManifest.profiles.Count;payloads=$taskManifest.files.Count;referenceSources=$taskSources.files.Count;
    sourceFreeConsumer=$taskConsumer.consumer;consumerReport=$ConsumerName+'/report.json';templates=$taskConsumer.templates;libraryProof=$taskLibraryProof;templateProof=$taskTemplateProof;cpu=$taskCpu;cpuStateComparisons=$taskCpuPairs;
    windows=$taskConsumer.runs;windowStateComparisons=$taskConsumer.stateComparisons;pngHashComparisons=$taskConsumer.pngComparisons;fullPixelComparisonPerformed=$false;legacyGeneratedFiles=$taskGenerator.comparisons.Count;rejectedDescriptors=$taskGenerator.rejected.Count;cpuReuseDllComparisons=$taskCpuReuse;
    sourceFiles=$taskCode;cpuChecksPerRuntime=151;presentFramesPerRuntime=450;clockTraceEqualFrames=450;ordinaryImageReadbackBytes=0;cpuImageTransferBytes=0;allResourcesRecovered=$true;nativeResolution=@(1920,1080);gpuPerformanceCertified=$false;webCertified=$false;allCategoriesComplete=$false;
    retainedFailures=@('consumer-v1: Mixer key/save input absent and BUSY_ACCEPTED; immutable SDK v1 retained','consumer-v2: real foreground acquisition rejected; immutable SDK v2 retained','focus-probe-v2 initial native build: toolhost PATH omitted System32/where.exe; fixed-tool PATH build and 150 Present passed')
}|ConvertTo-Json -Depth 13|Set-Content (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('G5 SDK complete: '+$ArtifactDirectory)
