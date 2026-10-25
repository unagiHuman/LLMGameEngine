[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-animation-mixer-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function AM-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function AM-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
$taskProducts=@(foreach($taskFile in Get-ChildItem (Join-Path $ArtifactDirectory 'runtime-v2') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;sha256=(AM-Hash $taskFile.FullName);baselineEqual=((AM-Hash $taskFile.FullName)-ceq(AM-Hash (Join-Path $taskRoot ('artifacts/instant-game-skeletal-20261020/runtime-v4/'+$taskFile.Name))))}
})
if($taskProducts.Count-ne15-or(@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)-join',')-cne'Engine.Assets.dll,Engine.Gameplay.Scene.dll'){throw 'MIX_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v2','cpu-native-v1');$taskWindows=@('window-coreclr-v1','window-native-v1')
foreach($taskCase in $taskCpu+$taskWindows){
    $r=AM-Json ($taskCase+'/report.json');if($r.status-cne'passed'-or$r.engineProjectReferences-ne0){throw 'MIX_RESULT'}
    foreach($p in $taskProducts){$found=@($r.inputProducts|Where-Object{if($_.name){$_.name-ceq$p.name}else{(Split-Path -Leaf $_.path)-ceq$p.name}});if($found.Count-ne1-or$found[0].sha256-cne$p.sha256){throw 'MIX_PRODUCT_CHANGED'}}
    if($taskCase-in$taskCpu){if($r.fixtureCompileItems-ne2-or-not(Get-Content (Join-Path $ArtifactDirectory ($taskCase+'/tests.log')) -Raw).Contains('Animation mixer: 49 checks passed.')){throw 'MIX_CPU'}}
    else{$g=$r.gpu;if($r.gameCompileItems-ne3-or$g.frames-ne150-or$g.fades-ne3-or$g.events-ne11-or$g.footsteps-ne8-or$g.failedCandidates-ne2-or-not$g.restoredExactly-or$g.rendererCreated-ne$g.rendererDestroyed-or$g.presenterCreated-ne$g.presenterDestroyed-or$g.handlesOpened-ne$g.handlesClosed-or$g.fontAcquired-ne$g.fontReleased-or$g.ordinaryImageReadbackBytes-ne0-or$g.cpuImageTransferBytes-ne0){throw 'MIX_WINDOW'}}
}
$taskPairs=@(foreach($taskSet in @(@('cpu-coreclr-v2/state','cpu-native-v1/state'),@('window-coreclr-v1/gpu','window-native-v1/gpu'))){
    foreach($f in Get-ChildItem (Join-Path $ArtifactDirectory $taskSet[0]) -File|Where-Object{$_.Extension-ceq'.bin'-or$_.Name-ceq'events.txt'}){
        $other=Join-Path $ArtifactDirectory ($taskSet[1]+'/'+$f.Name);$equal=(AM-Hash $f.FullName)-ceq(AM-Hash $other);if(-not$equal){throw 'MIX_SAVED_STATE_OR_EVENTS_DIFFER'}
        [ordered]@{group=$taskSet[0];file=$f.Name;bytes=$f.Length;equal=$equal;sha256=(AM-Hash $f.FullName)}
    }
})
$taskPoses=@(foreach($set in @(@('cpu-coreclr-v2/state/pose.json','cpu-native-v1/state/pose.json'),@('cpu-coreclr-v2/state/fox-pose.json','cpu-native-v1/state/fox-pose.json'),@('window-coreclr-v1/gpu/pose.json','window-native-v1/gpu/pose.json'),@('window-coreclr-v1/gpu/saved-pose.json','window-native-v1/gpu/saved-pose.json'))){
    $a=AM-Json $set[0];$b=AM-Json $set[1];[double]$maximum=0;[int]$changed=0
    if($a.nodes.Count-ne$b.nodes.Count){throw 'MIX_POSE_NODES'}
    for($i=0;$i-lt$a.nodes.Count;$i++){if($a.nodes[$i].id-cne$b.nodes[$i].id-or$a.nodes[$i].parentId-cne$b.nodes[$i].parentId){throw 'MIX_POSE_HIERARCHY'};for($j=0;$j-lt16;$j++){$delta=[Math]::Abs([double]$a.nodes[$i].localTransform[$j]-[double]$b.nodes[$i].localTransform[$j]);if(-not[double]::IsFinite($delta)){throw 'MIX_POSE_NONFINITE'};if($delta-ne0){$changed++};$maximum=[Math]::Max($maximum,$delta)}}
    [ordered]@{file=$set[0];equal=((AM-Hash (Join-Path $ArtifactDirectory $set[0]))-ceq(AM-Hash (Join-Path $ArtifactDirectory $set[1])));changedMatrixComponents=$changed;maximumAbsoluteDifference=$maximum}
})
$a=Get-Content (Join-Path $ArtifactDirectory 'window-coreclr-v1/gpu/trace.txt');$b=Get-Content (Join-Path $ArtifactDirectory 'window-native-v1/gpu/trace.txt');if($a.Count-ne150-or$b.Count-ne150){throw 'MIX_TRACE'}
for($i=0;$i-lt150;$i++){if(($a[$i].Split(':')[0..6]-join':')-cne($b[$i].Split(':')[0..6]-join':')){throw 'MIX_CLOCK_TRACE_DIFFERS'}}
$taskImages=@(foreach($f in Get-ChildItem (Join-Path $ArtifactDirectory 'window-coreclr-v1/gpu') -Filter '*.png'){[ordered]@{file=$f.Name;pngEqual=((AM-Hash $f.FullName)-ceq(AM-Hash (Join-Path $ArtifactDirectory ('window-native-v1/gpu/'+$f.Name))))}})
if($taskImages.Count-ne12){throw 'MIX_CAPTURES'}
$taskProfiles=@(Get-Content -LiteralPath (Get-ChildItem (Join-Path $ArtifactDirectory 'gpu-profile-native-v1') -Filter 'producer-*.ndjson').FullName|ForEach-Object{$_|ConvertFrom-Json})
$taskTimes=@($taskProfiles|Where-Object{$_.sequence-gt20-and$_.sequence-notin@(23,36,48,52,74,100,110,118,128,140)}|ForEach-Object{$_.passes|Where-Object passId -CEQ 'forward-pass'|ForEach-Object{$_.gpuMilliseconds}}|Sort-Object)
if($taskProfiles.Count-ne150-or$taskTimes.Count-ne120){throw 'MIX_PROFILE'}
if(-not(Get-Content (Join-Path $ArtifactDirectory 'legacy-skeletal-v1/tests.log') -Raw).Contains('Skeletal animation: 49 checks passed.')){throw 'MIX_LEGACY'}
$taskSources=@(foreach($p in @('src/Engine.Assets/GltfSceneAsset.cs','src/Engine.Assets/GltfAnimationBlend.cs','src/Engine.Gameplay.Scene/GltfAnimationMixer.cs','src/Engine.Gameplay.Scene/GltfAnimationMixerEvents.cs','src/Engine.Gameplay.Scene/GltfAnimationMixerSnapshot.cs','tests/AnimationMixer/Program.cs','tests/AnimationMixer/Fixtures.cs','tests/AnimationMixer/AnimationMixer.Tests.csproj','examples/AnimationMixerStarter/Program.cs','examples/AnimationMixerStarter/AnimationMixWorld.cs','examples/AnimationMixerStarter/AnimationMixerStarter.csproj','eng/verify-animation-mixer.ps1','eng/verify-animation-mixer-window.ps1','eng/play-animation-mixer.ps1','eng/record-animation-mixer-completion.ps1')){[ordered]@{path=$p;sha256=(AM-Hash (Join-Path $taskRoot $p))}})
[ordered]@{status='passed';scope='G5 two-voice local TRS crossfade, bounded presentation markers and mid-fade snapshots';products=$taskProducts;sourceFiles=$taskSources;cpuChecksPerRuntime=49;games=@($taskWindows|ForEach-Object{[ordered]@{run=$_;result=(AM-Json ($_+'/report.json'))}});byteComparisons=$taskPairs;poseMatrixDifferences=$taskPoses;clockTraceEqualFrames=150;imageHashes=$taskImages;fullPixelComparisonPerformed=$false;
    gpuProfile=[ordered]@{run='gpu-profile-native-v1';frames=150;warmup=20;captureFramesExcluded=@(23,36,48,52,74,100,110,118,128,140);samples=120;forwardPassMedianMs=$taskTimes[60];forwardPassMaximumMs=($taskTimes|Measure-Object -Maximum).Maximum;excludesUiPresenterAndSharedCopy=$true};
    asset=[ordered]@{path='assets/models/fox/Fox.glb';sha256=(AM-Hash (Join-Path $taskRoot 'assets/models/fox/Fox.glb'));source='https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Fox';modified=$false;licenses='CC0-1.0 model; CC-BY-4.0 animation/rigging/conversion'};
    legacySkeletalChecks=49;allResourcesRecovered=$true;sdkUpdated=$false;stateMachineImplemented=$false;webVerified=$false;fpsCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 13|Set-Content (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('Animation mixer complete: '+$ArtifactDirectory)
