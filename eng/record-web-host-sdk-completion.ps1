[CmdletBinding()]param([string]$EvidenceRoot='artifacts/instant-game-web-sdk-20261021')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent;$taskEvidence=[IO.Path]::GetFullPath($EvidenceRoot)
function Task-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
$taskSdk=Join-Path $taskEvidence 'EngineSdk-v2';$taskSdkHash=Task-Hash (Join-Path $taskSdk 'binary-sdk.json')
$taskManifest=Get-Content -LiteralPath (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
if($taskManifest.profiles.Count-ne31){throw 'Profiles'}
$taskConsumer=Get-Content -LiteralPath (Join-Path $taskEvidence 'consumer-v3/report.json') -Raw|ConvertFrom-Json
if($taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne3-or-not$taskConsumer.sourcesAbsent-or@($taskConsumer.commands|Where-Object exitCode -NE 0).Count){throw 'Consumer'}
if((Task-Hash (Join-Path $taskConsumer.sdk 'binary-sdk.json'))-cne$taskSdkHash){throw 'Consumer SDK pin'}
if((Test-Path -LiteralPath (Join-Path $taskConsumer.sdk 'sources'))-or(Test-Path -LiteralPath (Join-Path $taskConsumer.sdk 'src'))){throw 'Consumer sources present'}
$taskRuntimeHashes=@(foreach($taskRun in $taskConsumer.runs){
    if(-not$taskRun.cacheStartedEmpty-or$taskRun.checks-ne31-or$taskRun.compileItems-ne4-or$taskRun.engineProjectReferences-ne0){throw 'Runtime boundary'}
    $taskGame=Get-Content -LiteralPath (Join-Path $taskRun.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    foreach($taskFile in $taskGame.files){if((Task-Hash (Join-Path $taskRun.game $taskFile.path))-cne$taskFile.sha256){throw 'Generated files changed'}}
    Task-Hash (Join-Path $taskEvidence ('consumer-v3/'+$taskRun.runtime+'-verification.json'))
})
if(@($taskRuntimeHashes|Select-Object -Unique).Count-ne1){throw 'Runtime JSON differs'}
$taskCompatibility=Get-Content -LiteralPath (Join-Path $taskEvidence 'generator-compat-v2/report.json') -Raw|ConvertFrom-Json
if($taskCompatibility.status-cne'passed'-or$taskCompatibility.comparisons.Count-ne270-or$taskCompatibility.rejected.Count-ne8){throw 'Compatibility'}
if((Task-Hash $taskCompatibility.currentGenerator)-cne(Task-Hash (Join-Path $taskSdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll'))){throw 'Generator proof differs'}
$taskBrowserRoot=Join-Path $taskEvidence 'browser-v1';$taskBrowser=Get-Content -LiteralPath (Join-Path $taskBrowserRoot '004-browser-selftest.json') -Raw|ConvertFrom-Json
$taskDispose=Get-Content -LiteralPath (Join-Path $taskBrowserRoot '005-browser-disposed.json') -Raw|ConvertFrom-Json
if($taskBrowser.report.status-cne'passed'-or$taskBrowser.report.checks.Count-ne13-or$taskBrowser.report.audio.nonzero-le0-or$taskBrowser.report.audio.state-cne'running'-or$taskBrowser.report.gpu.errors.Count){throw 'Browser'}
if(-not$taskDispose.report.disposed-or$taskDispose.report.cleanupErrors.Count-or$taskDispose.report.audio.state-cne'closed'-or$taskDispose.report.audio.scheduled-ne0-or-not$taskDispose.report.gpu.disposed-or$taskDispose.report.state.shots-ne3-or$taskDispose.report.trusted.keys-lt2){throw 'Disposal / trusted input / restore'}
$taskWindows=Get-Content -LiteralPath (Join-Path $taskEvidence 'windows-consumer-v1/report.json') -Raw|ConvertFrom-Json
if($taskWindows.status-cne'passed'-or$taskWindows.runs.Count-ne2){throw 'Windows Source-free game checks'}
$taskScopePaths=@('eng/export-binary-sdk.ps1','eng/private/export-browser-host-sdk.ps1','src/Engine.Gameplay.SdkGenerator/Program.cs','src/Engine.Gameplay.SdkGenerator/BinarySdkBinding.cs','src/Engine.Gameplay.SdkGenerator/BrowserHostTemplate.cs','eng/verify-web-host-sdk.ps1','eng/verify-web-host-template-generator.ps1','eng/record-web-host-sdk-completion.ps1','eng/play-web-host-sdk.ps1')
$taskScopePaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'eng/binary-sdk') -File|ForEach-Object{[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
$taskScopePaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/templates/browser-host') -File -Recurse|ForEach-Object{[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
$taskOutput=Join-Path $taskEvidence 'completion.json';if(Test-Path -LiteralPath $taskOutput){throw 'Completion exists'}
[ordered]@{status='passed';observedUtc=[DateTimeOffset]::UtcNow.ToString('o');sdk=$taskSdk;manifestSha256=$taskSdkHash;profiles=31;payloadFiles=$taskManifest.files.Count;payloadBytes=($taskManifest.files|Measure-Object bytes -Sum).Sum;
    referenceSources=(Get-Content -LiteralPath (Join-Path $taskSdk 'sources/source-manifest.json') -Raw|ConvertFrom-Json).files.Count;
    consumer=$taskConsumer.consumer;sourcesAbsent=$true;runs=$taskConsumer.runs;portableJsonSha256=$taskRuntimeHashes[0];oldTemplates=30;unchangedGeneratedFiles=270;rejectedDescriptors=8;
    windowsReport='windows-consumer-v1/report.json';browserReport='browser-v1/004-browser-selftest.json';browserChecks=13;browserAudio=$taskBrowser.report.audio;browserGpu=$taskBrowser.report.gpu;disposed=$true;
    png=@(Get-ChildItem -LiteralPath $taskBrowserRoot -Filter '*.png' -File|ForEach-Object{@{name=$_.Name;bytes=$_.Length;sha256=Task-Hash $_.FullName}});
    sourceHashes=@($taskScopePaths|Sort-Object -Unique|ForEach-Object{@{path=$_;sha256=Task-Hash (Join-Path $taskRoot $_)}});
    scope='Source-free binary SDK from separate empty NuGet/HTTP/CLI caches and empty Emscripten cache, common C# client in CoreCLR/NativeAOT/WASM, actual Windows Host and real browser. Browser rendering remains client-owned; full Scene Web migration, device listening/latency and 60FPS are separate.'}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath $taskOutput -Encoding utf8
Write-Output $taskOutput
