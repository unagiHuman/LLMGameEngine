[CmdletBinding()]param([string]$ArtifactRoot='artifacts/instant-game-light-lod-20261021')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent;$taskEvidence=Join-Path $taskRoot $ArtifactRoot
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1')
function Read-Proof([string]$Path){Get-Content -LiteralPath (Join-Path $taskEvidence $Path) -Raw|ConvertFrom-Json}
$taskConsumer=Read-SdkConsumerReport (Join-Path $taskEvidence 'consumer/report.json')
$taskSdk=Join-Path $taskEvidence 'EngineSdk-v3';$taskManifest=Get-Content (Join-Path $taskSdk 'binary-sdk.json') -Raw|ConvertFrom-Json
$taskPin=(Get-FileHash (Join-Path $taskSdk 'binary-sdk.json')).Hash.ToLowerInvariant()
if($taskConsumer.status-cne'passed'-or$taskConsumer.runs.Count-ne3-or(Test-Path (Join-Path $taskConsumer.sdk 'src'))-or(Test-Path (Join-Path $taskConsumer.sdk 'sources'))){throw 'Source-free consumer proof'}
if((Get-FileHash (Join-Path $taskConsumer.sdk 'binary-sdk.json')).Hash.ToLowerInvariant()-cne$taskPin){throw 'Consumer SDK mismatch'}
foreach($taskRun in $taskConsumer.runs){if(-not$taskRun.cacheStartedEmpty-or$taskRun.checks-ne31-or$taskRun.sceneChecks-ne25-or$taskRun.compileItems-ne9-or$taskRun.engineProjectReferences-ne0-or$taskRun.engineReferences.Count-ne7){throw 'Runtime proof'}}
if(@($taskConsumer.runs.resultSha256|Select-Object -Unique).Count-ne1){throw 'Host byte equality'}
$taskCompare=Read-Proof 'consumer/scene-comparison.json';$taskWindows=Read-Proof 'windows/report.json';$taskCompatibility=Read-Proof 'generator-compat/report.json'
if($taskCompare.status-cne'passed'-or$taskWindows.status-cne'passed'-or$taskCompatibility.status-cne'passed'-or$taskCompatibility.comparisons.Count-ne294-or$taskCompatibility.rejected.Count-ne8){throw 'Comparison/compatibility proof'}
foreach($taskRuntime in @('CoreCLR','NativeAOT')){
    $w=Read-Proof ('windows/'+$taskRuntime+'/window.json')
    if($w.status-cne'passed'-or$w.presents-ne180-or$w.cameraCount-lt18-or$w.movementFrames-lt16-or$w.rendererCreated-ne$w.rendererDestroyed-or$w.presenterCreated-ne$w.presenterDestroyed-or$w.handlesOpened-ne$w.handlesClosed-or$w.ordinaryReadbacks-ne0){throw 'Windows resource/camera proof'}
}
$taskBrowserFile=@(Get-ChildItem (Join-Path $taskEvidence 'browser') -Filter '*-browser-selftest.json' -File)
$taskDisposedFile=@(Get-ChildItem (Join-Path $taskEvidence 'browser') -Filter '*-browser-disposed.json' -File)
if($taskBrowserFile.Count-ne1-or$taskDisposedFile.Count-ne1){throw 'One actual browser proof required'}
$b=(Get-Content $taskBrowserFile[0].FullName -Raw|ConvertFrom-Json).report;$d=(Get-Content $taskDisposedFile[0].FullName -Raw|ConvertFrom-Json).report
if($b.status-cne'passed'-or$b.checks.Count-ne25-or$b.gpu.errors.Count-or$b.gpu.readbacks-ne0-or$b.audio.state-cne'running'-or$b.audio.nonzero-le0-or$b.scene.meshes-ne6){throw 'Browser drawing proof'}
foreach($id in @('1','2','3','4')){if($b.scene.objectIds.PSObject.Properties[$id].Value-le0){throw 'Browser ObjectId proof'}}
if(-not$d.disposed-or$d.cleanupErrors.Count-or$d.gpu.resources-ne0-or$d.gpu.logicalGpuBytes-ne0-or$d.audio.state-cne'closed'){throw 'Browser disposal proof'}
$taskReloadFiles=@(Get-ChildItem (Join-Path $taskEvidence 'browser-light-reload') -Filter '*-browser-reload.json' -File)
if($taskReloadFiles.Count-ne1){throw 'One Light Reload proof required'}
$taskReload=(Get-Content $taskReloadFiles[0].FullName -Raw|ConvertFrom-Json).report
if($taskReload.status-cne'passed'-or$taskReload.checks.Count-ne9-or$taskReload.gpu.ownedResources-ne0-or$taskReload.gpu.logicalGpuBytes-ne0-or$taskReload.gpu.errors.Count-or$taskReload.gpu.peakLogicalGpuBytes-gt268435456){throw 'Light basis GPU rollback proof'}
$taskInputs=Read-Proof 'source-inputs.json';foreach($f in $taskInputs){if((Get-FileHash (Join-Path $taskRoot $f.path)).Hash.ToLowerInvariant()-cne$f.sha256){throw ('Source changed: '+$f.path)}}
[ordered]@{status='passed';sdk=$taskSdk;sdkManifestSha256=$taskPin;profiles=$taskManifest.profiles.Count;payloadFiles=$taskManifest.files.Count;payloadBytes=($taskManifest.files.bytes|Measure-Object -Sum).Sum;consumer=$taskConsumer.consumer;sourceHashes=$taskInputs;runtimeSceneComparison=$taskCompare;windows=$taskWindows;browser=$b;disposed=$d;lightReload=$taskReload;compatibilityFiles=$taskCompatibility.comparisons.Count;negativeDescriptors=$taskCompatibility.rejected.Count;stable60FpsCertified=$false;scope='SceneGraph light transforms, primary deferred light value updates, immutable CPU distance topology LOD, 3 source-free cold SDK products, real Windows and Chrome; no automatic simplification, streaming, cascade light movement or full-game checkpoint.'}|ConvertTo-Json -Depth 45|Set-Content (Join-Path $taskEvidence 'completion.json') -Encoding utf8
Write-Output (Join-Path $taskEvidence 'completion.json')
