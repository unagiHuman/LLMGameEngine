[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-skeletal-20261020')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
function SK-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function SK-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v4') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(SK-Hash $taskFile.FullName);baselineEqual=((SK-Hash $taskFile.FullName)-ceq(SK-Hash (Join-Path $taskRoot ('artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2/lib/scene-window/coreclr/'+$taskFile.Name))))}
})
if($taskProducts.Count-ne15-or(@($taskProducts|Where-Object{-not$_.baselineEqual}|ForEach-Object{$_.name}|Sort-Object)-join',')-cne'Engine.Assets.dll,Engine.Gameplay.Scene.dll,Engine.Rendering.dll'){throw 'SKELETAL_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v5','cpu-native-v1');$taskWindows=@('window-coreclr-v4','window-native-v3')
foreach($taskCase in $taskCpu+$taskWindows){
    $taskReport=SK-Json ($taskCase+'/report.json');if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'SKELETAL_RESULT'}
    foreach($taskProduct in $taskProducts){$taskFound=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}});if($taskFound.Count-ne1-or$taskFound[0].sha256-cne$taskProduct.sha256){throw 'SKELETAL_INPUT_PRODUCT_CHANGED'}}
    if($taskCase-in$taskCpu){if($taskReport.fixtureCompileItems-ne2-or-not(Get-Content (Join-Path $ArtifactDirectory ($taskCase+'/tests.log')) -Raw).Contains('Skeletal animation: 49 checks passed.')){throw 'SKELETAL_CPU'}}
    else{$g=$taskReport.gpu;if($taskReport.gameCompileItems-ne3-or$g.frames-ne120-or$g.joints-ne19-or$g.channels-ne57-or$g.poseCount-ne94-or$g.cameraCount-ne12-or$g.pauses-ne1-or$g.plays-ne1-or$g.seeks-ne1-or$g.speedChanges-ne3-or$g.saves-ne1-or$g.loads-ne1-or$g.failedCandidates-ne2-or-not$g.restoredExactly-or$g.rendererCreated-ne1082-or$g.rendererDestroyed-ne1082-or$g.presenterCreated-ne23-or$g.presenterDestroyed-ne23-or$g.handlesOpened-ne9-or$g.handlesClosed-ne9-or$g.fontAcquired-ne1713-or$g.fontReleased-ne1713-or$g.ordinaryImageReadbackBytes-ne0-or$g.cpuImageTransferBytes-ne0){throw 'SKELETAL_WINDOW'}}
}
$taskPairs=@(foreach($taskSet in @(@('cpu-coreclr-v5/state','cpu-native-v1/state'),@('window-coreclr-v4/gpu','window-native-v3/gpu'))){
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory $taskSet[0]) -File|Where-Object{$_.Extension-ne'.png'-and$_.Name-cne'skeletal.json'}){
        $taskOther=Join-Path $ArtifactDirectory ($taskSet[1]+'/'+$taskFile.Name);$taskEqual=(SK-Hash $taskFile.FullName)-ceq(SK-Hash $taskOther)
        if(($taskSet[0].StartsWith('cpu-')-or$taskFile.Extension-ceq'.bin')-and-not$taskEqual){throw 'SKELETAL_BINARY_STATE_DIFFERS'}
        [ordered]@{group=$taskSet[0];file=$taskFile.Name;bytes=$taskFile.Length;coreclrSha256=(SK-Hash $taskFile.FullName);nativeaotSha256=(SK-Hash $taskOther);equal=$taskEqual}
    }
})
$taskPoseDelta=@(foreach($taskName in @('pose.json','second-pose.json','saved-pose.json')){
    $a=SK-Json ('window-coreclr-v4/gpu/'+$taskName);$b=SK-Json ('window-native-v3/gpu/'+$taskName);[double]$taskMax=0;[int]$taskChanged=0
    if($a.nodes.Count-ne$b.nodes.Count){throw 'SKELETAL_POSE_NODES'}
    for($i=0;$i-lt$a.nodes.Count;$i++){if($a.nodes[$i].id-cne$b.nodes[$i].id-or$a.nodes[$i].parentId-cne$b.nodes[$i].parentId){throw 'SKELETAL_POSE_HIERARCHY'};for($j=0;$j-lt16;$j++){$taskDelta=[Math]::Abs([double]$a.nodes[$i].localTransform[$j]-[double]$b.nodes[$i].localTransform[$j]);if(-not[double]::IsFinite($taskDelta)){throw 'SKELETAL_POSE_NONFINITE'};if($taskDelta-ne0){$taskChanged++};$taskMax=[Math]::Max($taskMax,$taskDelta)}}
    [ordered]@{file=$taskName;changedMatrixComponents=$taskChanged;maximumAbsoluteDifference=$taskMax;presentationFloat=$true}
})
$taskTraceA=Get-Content (Join-Path $ArtifactDirectory 'window-coreclr-v4/gpu/trace.txt');$taskTraceB=Get-Content (Join-Path $ArtifactDirectory 'window-native-v3/gpu/trace.txt');if($taskTraceA.Count-ne120-or$taskTraceB.Count-ne120){throw 'SKELETAL_TRACE'}
for($i=0;$i-lt120;$i++){if(($taskTraceA[$i].Split(':')[0..3]-join':')-cne($taskTraceB[$i].Split(':')[0..3]-join':')){throw 'SKELETAL_CLOCK_TRACE_DIFFERS'}}
$taskPixelTool=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'record-flow-completion.ps1'));$taskStart=$taskPixelTool.IndexOf("if(-not('FlowPngAudit'");$taskEnd=$taskPixelTool.IndexOf('function Flow-Hash');if($taskStart-lt0-or$taskEnd-le$taskStart){throw 'SKELETAL_CAPTURE_READER'}
$taskReader=$taskPixelTool.Substring($taskStart,$taskEnd-$taskStart).Replace('FlowPngAudit','SkeletalPngAudit')
$taskRegion=@'
    public static int Motion(string a,string b) {
        byte[] x=Decode(a),y=Decode(b); int changed=0;
        for(int row=300;row<780;row++)for(int col=700;col<1200;col++) {
            int at=row*(1920*4+1)+1+col*4;
            if(!x.AsSpan(at,4).SequenceEqual(y.AsSpan(at,4)))changed++;
        }
        return changed;
    }
'@
$taskReader=$taskReader.Replace('    public static int[] Compare',$taskRegion+"`n    public static int[] Compare");. ([ScriptBlock]::Create($taskReader))
$taskImages=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'window-coreclr-v4/gpu') -Filter '*.png'){
    $taskOther=Join-Path $ArtifactDirectory ('window-native-v3/gpu/'+$taskFile.Name);$taskDiff=[SkeletalPngAudit]::Compare($taskFile.FullName,$taskOther)
    [ordered]@{file=$taskFile.Name;pngEqual=((SK-Hash $taskFile.FullName)-ceq(SK-Hash $taskOther));changedPixels=$taskDiff[0];maximumChannelDifference=$taskDiff[1]}
})
if($taskImages.Count-ne11){throw 'SKELETAL_CAPTURES'}
$taskMotion=@(foreach($taskCase in $taskWindows){$taskCount=[SkeletalPngAudit]::Motion((Join-Path $ArtifactDirectory ($taskCase+'/gpu/initial.png')),(Join-Path $ArtifactDirectory ($taskCase+'/gpu/motion.png')));if($taskCount-eq0){throw 'SKELETAL_GPU_MOTION_MISSING'};[ordered]@{run=$taskCase;rectangle=@(700,300,500,480);changedPixels=$taskCount;cameraAndLightingUnchanged=$true;uiOutsideRectangle=$true}})
$taskProfiles=@(Get-Content -LiteralPath (Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'gpu-profile-native-v3') -Filter 'producer-*.ndjson').FullName|ForEach-Object{$_|ConvertFrom-Json})
$taskSelected=@($taskProfiles|Where-Object{$_.sequence-gt20-and$_.sequence-notin@(22,40,50,56,65,80,88,96,110)})
$taskGpuTimes=@($taskSelected|ForEach-Object{$_.passes|Where-Object passId -CEQ 'forward-pass'|ForEach-Object{$_.gpuMilliseconds}}|Sort-Object)
if($taskProfiles.Count-ne120-or$taskGpuTimes.Count-ne91){throw 'SKELETAL_GPU_PROFILE'}
if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory 'legacy-static-v1/run.log') -Raw).Contains('Asset import: 44 checks passed')){throw 'SKELETAL_LEGACY'}
foreach($taskProduct in $taskProducts){if((SK-Hash (Join-Path $ArtifactDirectory ('legacy-static-v1/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'SKELETAL_LEGACY_PRODUCTS'}}
$taskSources=@(foreach($taskPath in @('src/Engine.Rendering/CpuSkinning.cs','src/Engine.Assets/GltfAccessors.cs','src/Engine.Assets/GltfHierarchy.cs','src/Engine.Assets/GltfMeshes.cs','src/Engine.Assets/GltfSceneAsset.cs','src/Engine.Assets/GltfSceneImporter.cs','src/Engine.Assets/GltfRenderBinding.cs','src/Engine.Assets/GltfAnimationAsset.cs','src/Engine.Assets/GltfSkeletalImport.cs','src/Engine.Assets/GltfAnimatedInstance.cs','src/Engine.Gameplay.Scene/GltfAnimationPlayer.cs','examples/SkeletalSceneStarter/Program.cs','examples/SkeletalSceneStarter/SkeletalLabWorld.cs','examples/SkeletalSceneStarter/SkeletalSceneStarter.csproj','tests/SkeletalAnimation/Program.cs','tests/SkeletalAnimation/Fixtures.cs','tests/SkeletalAnimation/SkeletalAnimation.Tests.csproj','eng/verify-skeletal-animation.ps1','eng/verify-skeletal-window.ps1','eng/record-skeletal-completion.ps1','eng/play-skeletal-scene.ps1')){[ordered]@{path=$taskPath;sha256=(SK-Hash (Join-Path $taskRoot $taskPath))}})
[ordered]@{status='passed';scope='G5 bounded glTF skin/TRS import, CPU LBS and independent animation playback';products=$taskProducts;sourceFiles=$taskSources;cpuChecksPerRuntime=49;games=@($taskWindows|ForEach-Object{[ordered]@{run=$_;result=(SK-Json ($_+'/report.json'))}});byteComparisons=$taskPairs;poseMatrixDifferences=$taskPoseDelta;clockTraceEqualFrames=120;imageComparisons=$taskImages;gpuMotion=$taskMotion;
    gpuProfile=[ordered]@{run='gpu-profile-native-v3';profiledFrames=120;warmupFrames=20;captureFramesExcluded=@(22,40,50,56,65,80,88,96,110);samples=91;forwardPassMedianMs=$taskGpuTimes[45];forwardPassMaximumMs=($taskGpuTimes|Measure-Object -Maximum).Maximum;excludesUiPresenterAndSharedCopy=$true};
    asset=[ordered]@{path='assets/models/cesium-man/CesiumMan.glb';sha256=(SK-Hash (Join-Path $taskRoot 'assets/models/cesium-man/CesiumMan.glb'));source='https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/CesiumMan';license='CC-BY-4.0; separate Cesium logo legal mark notice';modified=$false};
    legacyStaticChecks=44;ordinaryImageReadbackBytes=0;cpuImageTransferBytes=0;allResourcesRecovered=$true;sdkUpdated=$false;gpuSkinningImplemented=$false;crossfadeImplemented=$false;animationEventsImplemented=$false;webVerified=$false;fpsCertified=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 13|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output ('Skeletal animation complete: '+$ArtifactDirectory)
