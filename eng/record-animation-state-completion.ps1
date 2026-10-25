[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-animation-state-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function AS-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function AS-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
$taskProducts=@(foreach($taskFile in Get-ChildItem (Join-Path $ArtifactDirectory 'runtime-v3') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;sha256=(AS-Hash $taskFile.FullName);baselineEqual=((AS-Hash $taskFile.FullName)-ceq(AS-Hash (Join-Path $taskRoot ('artifacts/instant-game-animation-mixer-20261020/runtime-v2/'+$taskFile.Name))))}
})
if($taskProducts.Count-ne15-or(@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)-join',')-cne'Engine.Gameplay.Scene.dll'){throw 'STATE_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v2','cpu-native-v1');$taskWindows=@('window-coreclr-v1','window-native-v1')
foreach($taskCase in $taskCpu+$taskWindows){
    $r=AS-Json ($taskCase+'/report.json');if($r.status-cne'passed'-or$r.engineProjectReferences-ne0){throw 'STATE_RESULT'}
    foreach($p in $taskProducts){$found=@($r.inputProducts|Where-Object{if($_.name){$_.name-ceq$p.name}else{(Split-Path -Leaf $_.path)-ceq$p.name}});if($found.Count-ne1-or$found[0].sha256-cne$p.sha256){throw 'STATE_PRODUCT_CHANGED'}}
    if($taskCase-in$taskCpu){if($r.fixtureCompileItems-ne2-or-not(Get-Content (Join-Path $ArtifactDirectory ($taskCase+'/tests.log')) -Raw).Contains('Animation state: 53 checks passed.')){throw 'STATE_CPU'}}
    else{$g=$r.gpu;if($r.gameCompileItems-ne4-or$g.frames-ne180-or$g.changes-ne10-or$g.statesSeen-ne4-or$g.interruptCuts-ne1-or-not$g.queuedTriggerObserved-or$g.dashEntries-ne3-or$g.events-ne12-or$g.footsteps-ne10-or$g.failedCandidates-ne2-or-not$g.restoredExactly-or$g.rendererCreated-ne$g.rendererDestroyed-or$g.presenterCreated-ne$g.presenterDestroyed-or$g.handlesOpened-ne$g.handlesClosed-or$g.fontAcquired-ne$g.fontReleased-or$g.ordinaryImageReadbackBytes-ne0-or$g.cpuImageTransferBytes-ne0){throw 'STATE_WINDOW'}}
}
$taskPairs=@(foreach($taskSet in @(@('cpu-coreclr-v2/state','cpu-native-v1/state'),@('window-coreclr-v1/gpu','window-native-v1/gpu'))){
    foreach($f in Get-ChildItem (Join-Path $ArtifactDirectory $taskSet[0]) -File|Where-Object{$_.Extension-ceq'.bin'-or$_.Name-in@('events.txt','changes.txt')}){
        $other=Join-Path $ArtifactDirectory ($taskSet[1]+'/'+$f.Name);$equal=(AS-Hash $f.FullName)-ceq(AS-Hash $other);if(-not$equal){throw 'STATE_SAVED_STATE_OR_EVENTS_DIFFER'}
        [ordered]@{group=$taskSet[0];file=$f.Name;bytes=$f.Length;equal=$equal;sha256=(AS-Hash $f.FullName)}
    }
})
$taskPoses=@(foreach($set in @(@('cpu-coreclr-v2/state/pose.json','cpu-native-v1/state/pose.json'),@('cpu-coreclr-v2/state/fox-pose.json','cpu-native-v1/state/fox-pose.json'),@('window-coreclr-v1/gpu/pose.json','window-native-v1/gpu/pose.json'),@('window-coreclr-v1/gpu/saved-pose.json','window-native-v1/gpu/saved-pose.json'))){
    $a=AS-Json $set[0];$b=AS-Json $set[1];[double]$maximum=0;[int]$changed=0
    if($a.nodes.Count-ne$b.nodes.Count){throw 'STATE_POSE_NODES'}
    for($i=0;$i-lt$a.nodes.Count;$i++){if($a.nodes[$i].id-cne$b.nodes[$i].id-or$a.nodes[$i].parentId-cne$b.nodes[$i].parentId){throw 'STATE_POSE_HIERARCHY'};for($j=0;$j-lt16;$j++){$delta=[Math]::Abs([double]$a.nodes[$i].localTransform[$j]-[double]$b.nodes[$i].localTransform[$j]);if(-not[double]::IsFinite($delta)){throw 'STATE_POSE_NONFINITE'};if($delta-ne0){$changed++};$maximum=[Math]::Max($maximum,$delta)}}
    [ordered]@{file=$set[0];equal=((AS-Hash (Join-Path $ArtifactDirectory $set[0]))-ceq(AS-Hash (Join-Path $ArtifactDirectory $set[1])));changedMatrixComponents=$changed;maximumAbsoluteDifference=$maximum}
})
$a=Get-Content (Join-Path $ArtifactDirectory 'window-coreclr-v1/gpu/trace.txt');$b=Get-Content (Join-Path $ArtifactDirectory 'window-native-v1/gpu/trace.txt');if($a.Count-ne180-or$b.Count-ne180){throw 'STATE_TRACE'}
for($i=0;$i-lt180;$i++){if(($a[$i].Split(':')[0..6]-join':')-cne($b[$i].Split(':')[0..6]-join':')){throw 'STATE_CLOCK_TRACE_DIFFERS'}}
$taskImages=@(foreach($f in Get-ChildItem (Join-Path $ArtifactDirectory 'window-coreclr-v1/gpu') -Filter '*.png'){[ordered]@{file=$f.Name;pngEqual=((AS-Hash $f.FullName)-ceq(AS-Hash (Join-Path $ArtifactDirectory ('window-native-v1/gpu/'+$f.Name))))}})
if($taskImages.Count-ne14){throw 'STATE_CAPTURES'}
$taskProfiles=@(Get-Content -LiteralPath (Get-ChildItem (Join-Path $ArtifactDirectory 'gpu-profile-native-v1') -Filter 'producer-*.ndjson').FullName|ForEach-Object{$_|ConvertFrom-Json})
$taskTimes=@($taskProfiles|Where-Object{$_.sequence-gt20-and$_.sequence-notin@(24,30,40,59,74,82,100,128,136,146,174)}|ForEach-Object{$_.passes|Where-Object passId -CEQ 'forward-pass'|ForEach-Object{$_.gpuMilliseconds}}|Sort-Object)
if($taskProfiles.Count-ne180-or$taskTimes.Count-ne149){throw 'STATE_PROFILE'}
if(-not(Get-Content (Join-Path $ArtifactDirectory 'legacy-mixer-v1/tests.log') -Raw).Contains('Animation mixer: 49 checks passed.')){throw 'STATE_LEGACY'}
$taskLegacy=@(foreach($file in @('mix.bin','fox.bin')){ $now=Join-Path $ArtifactDirectory ('legacy-mixer-v1/state/'+$file);$old=Join-Path $taskRoot ('artifacts/instant-game-animation-mixer-20261020/cpu-coreclr-v2/state/'+$file);$equal=(AS-Hash $now)-ceq(AS-Hash $old);if(-not$equal){throw 'STATE_LEGACY_SNAPSHOT_CHANGED'};[ordered]@{file=$file;equal=$equal;bytes=(Get-Item $now).Length} })
$taskSources=@(foreach($p in @('src/Engine.Gameplay.Scene/AnimationStateMachineDefinition.cs','src/Engine.Gameplay.Scene/GltfAnimationStateMachine.cs','src/Engine.Gameplay.Scene/GltfAnimationStateSnapshot.cs','src/Engine.Gameplay.Scene/GltfAnimationPlayer.cs','src/Engine.Gameplay.Scene/GltfAnimationMixer.cs','src/Engine.Gameplay.Scene/GltfAnimationMixerEvents.cs','src/Engine.Gameplay.Scene/GltfAnimationMixerSnapshot.cs','tests/AnimationStateMachine/Program.cs','tests/AnimationStateMachine/Fixtures.cs','tests/AnimationStateMachine/AnimationStateMachine.Tests.csproj','examples/AnimationStateStarter/StateLabDefinition.cs','examples/AnimationStateStarter/Program.cs','examples/AnimationStateStarter/AnimationStateWorld.cs','examples/AnimationStateStarter/AnimationStateStarter.csproj','eng/verify-animation-state.ps1','eng/verify-animation-state-window.ps1','eng/play-animation-state.ps1','eng/record-animation-state-completion.ps1')){[ordered]@{path=$p;sha256=(AS-Hash (Join-Path $taskRoot $p))}})
[ordered]@{status='passed';scope='G5 typed animation state graph, finite states, trigger priority/exit gates and atomic snapshots';products=$taskProducts;sourceFiles=$taskSources;cpuChecksPerRuntime=53;games=@($taskWindows|ForEach-Object{[ordered]@{run=$_;result=(AS-Json ($_+'/report.json'))}});byteComparisons=$taskPairs;poseMatrixDifferences=$taskPoses;clockTraceEqualFrames=180;imageHashes=$taskImages;fullPixelComparisonPerformed=$false;
    gpuProfile=[ordered]@{run='gpu-profile-native-v1';frames=180;warmup=20;captureFramesExcluded=@(24,30,40,59,74,82,100,128,136,146,174);samples=149;forwardPassMedianMs=$taskTimes[74];forwardPassMaximumMs=($taskTimes|Measure-Object -Maximum).Maximum;excludesUiPresenterAndSharedCopy=$true};
    asset=[ordered]@{path='assets/models/fox/Fox.glb';sha256=(AS-Hash (Join-Path $taskRoot 'assets/models/fox/Fox.glb'));source='https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Fox';modified=$false;licenses='CC0-1.0 model; CC-BY-4.0 animation/rigging/conversion'};
    legacyMixerChecks=49;legacySnapshotComparisons=$taskLegacy;allResourcesRecovered=$true;sdkUpdated=$false;stateMachineImplemented=$true;webVerified=$false;fpsCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 13|Set-Content (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('Animation state complete: '+$ArtifactDirectory)

