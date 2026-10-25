[CmdletBinding()]param([string]$EvidenceRoot='artifacts/instant-game-web-host-20261021')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent;$taskEvidence=[IO.Path]::GetFullPath($EvidenceRoot)
function Task-Hash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
$taskReports=@('core-v3/verification.json','native-v3/verification.json','wasm-node-v5/verification.json')
$taskHashes=@(foreach($taskRelative in $taskReports){$taskPath=Join-Path $taskEvidence $taskRelative;$taskResult=Get-Content -LiteralPath $taskPath -Raw|ConvertFrom-Json;if($taskResult.status-cne'passed'-or$taskResult.checks.Count-ne31){throw 'Portable checks'};Task-Hash $taskPath})
if(@($taskHashes|Select-Object -Unique).Count-ne1){throw 'Portable JSON bytes differ'}
$taskBrowserRoot=Join-Path $taskEvidence 'browser-v5'
$taskSelf=Get-Content -LiteralPath (Join-Path $taskBrowserRoot '004-browser-selftest.json') -Raw|ConvertFrom-Json
$taskDisposed=Get-Content -LiteralPath (Join-Path $taskBrowserRoot '005-browser-disposed.json') -Raw|ConvertFrom-Json
if($taskSelf.report.status-cne'passed'-or$taskSelf.report.checks.Count-ne13-or$taskSelf.report.portableChecks-ne31-or$taskSelf.report.audio.state-cne'running'-or$taskSelf.report.audio.nonzero-le0-or$taskSelf.report.gpu.errors.Count-ne0){throw 'Browser checks'}
if(-not$taskDisposed.report.disposed-or$taskDisposed.report.cleanupErrors.Count-ne0-or$taskDisposed.report.audio.state-cne'closed'-or$taskDisposed.report.audio.scheduled-ne0-or-not$taskDisposed.report.gpu.disposed-or$taskDisposed.report.gpu.errors.Count-ne0-or$taskDisposed.report.trusted.keys-lt2-or$taskDisposed.report.trusted.pointers-lt1-or$taskDisposed.report.state.shots-ne3){throw 'Browser disposal / trusted input / restored HUD'}
$taskAdapters=Get-Content -LiteralPath (Join-Path $taskEvidence 'adapters-v1/report.json') -Raw|ConvertFrom-Json
if($taskAdapters.status-cne'passed'-or$taskAdapters.checks.Count-ne13){throw 'Adapter fixtures'}
$taskSdk=Join-Path $taskRoot 'artifacts/instant-game-host-sdk-20261021/EngineSdk-v1'
$taskSdkHash=Task-Hash (Join-Path $taskSdk 'binary-sdk.json')
if($taskSdkHash-cne'f12741e11e5c799c194c3bfedd7373c7ef8f6344b68c51b2b7a289c3b1fd0666'){throw 'Existing SDK changed'}
foreach($taskBuild in @('core-v3','native-v3','wasm-v3')){
    foreach($taskDll in @('Engine.Core.dll','Engine.Gameplay.dll')){
        if((Task-Hash (Join-Path $taskSdk ('lib/scene-window/coreclr/'+$taskDll)))-cne(Task-Hash (Join-Path $taskEvidence ($taskBuild+'/lib/'+$taskDll)))){throw 'Base DLL changed'}
    }
}
$taskSite=Join-Path $taskEvidence 'site-v6';$taskPublication=Get-Content -LiteralPath (Join-Path $taskSite 'publication.json') -Raw|ConvertFrom-Json
foreach($taskFile in $taskPublication.files){if((Task-Hash (Join-Path $taskSite $taskFile.name))-cne$taskFile.sha256){throw 'Publication changed'}}
$taskSourcePaths=@('src/Engine.Gameplay.Browser.Runtime/BrowserGameHost.cs','src/Engine.Gameplay.Browser.Runtime/Engine.Gameplay.Browser.Runtime.csproj','src/Engine.Gameplay.Browser.Runtime/packages.host.lock.json',
    'eng/build-browser-host.ps1','eng/publish-browser-host.ps1','eng/play-browser-host.ps1','eng/preview-browser-host.cjs','eng/webgpu-sdk/game-host.mjs','eng/verify-browser-host-wasm.cjs','eng/verify-browser-host-adapters.mjs','eng/record-browser-host-completion.ps1')
$taskSourcePaths+=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'examples/BrowserHostStarter') -File -Recurse|Where-Object {$_.FullName -notmatch '[\\/](obj|bin)[\\/]'}|ForEach-Object {[IO.Path]::GetRelativePath($taskRoot,$_.FullName).Replace('\','/')})
$taskClean=Get-Content -LiteralPath (Join-Path $taskRoot 'artifacts/maintenance-20261021/cleanup-result.json') -Raw|ConvertFrom-Json
if($taskClean.status-cne'deleted'-or$taskClean.remainingTargets-ne0){throw 'Cleanup receipt'}
$taskCompletion=[ordered]@{status='passed';observedUtc=[DateTimeOffset]::UtcNow.ToString('o');
    cleanup=@{directories=$taskClean.entries.Count;files=$taskClean.deletedFiles;logicalBytes=$taskClean.deletedBytes;receipt='artifacts/maintenance-20261021/cleanup-result.json'};
    products=@('core-v3/product','native-v3/product','wasm-v3/product');portableChecksPerRuntime=31;portableRawJsonSha256=$taskHashes[0];portableReports=$taskReports;
    adapterFixtureChecks=13;browserChecks=13;browser='Chrome / actual NativeAOT-LLVM WASM + WebGPU + Web Audio';browserEvidence='browser-v5';
    browserAudio=$taskSelf.report.audio;browserGpu=$taskSelf.report.gpu;disposed=$taskDisposed.report.disposed;cleanupErrors=$taskDisposed.report.cleanupErrors;trustedInput=$taskDisposed.report.trusted;restoredShots=$taskDisposed.report.state.shots;
    png=@(Get-ChildItem -LiteralPath $taskBrowserRoot -Filter '*.png' -File|ForEach-Object{@{name=$_.Name;bytes=$_.Length;sha256=Task-Hash $_.FullName}});
    existingSdkManifestUnchanged=$taskSdkHash;engineCoreAndGameplayReused=$true;publication='site-v6/publication.json';
    sources=@($taskSourcePaths|Sort-Object -Unique|ForEach-Object{@{path=$_;sha256=Task-Hash (Join-Path $taskRoot $_)}});
    scope='Browser adapter, portable client, source-free DLL game references, actual WASM / GPU / AudioContext. Client-owned WebGPU example; no full Scene Web migration, standalone Web SDK, hardware audio listening, GPU allocation counter or 60FPS certification.'}
$taskPath=Join-Path $taskEvidence 'completion.json';if(Test-Path -LiteralPath $taskPath){throw 'Completion exists'}
$taskCompletion|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $taskPath -Encoding utf8
Write-Output $taskPath
