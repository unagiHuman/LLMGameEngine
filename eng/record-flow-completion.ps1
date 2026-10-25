[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-flow-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot;$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
# This reader accepts only the unchanged filter-0 RGBA captures emitted by the example's Png.Write.
if(-not('FlowPngAudit'-as[type])){Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Buffers.Binary;
using System.Text;
public static class FlowPngAudit {
    static byte[] Decode(string path) {
        if(new FileInfo(path).Length>32*1024*1024)throw new Exception("PNG_SIZE");
        byte[] png=File.ReadAllBytes(path); using var data=new MemoryStream(); bool header=false;
        if(png.Length<8 || !png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new Exception("PNG_HEADER");
        for(int i=8;i<png.Length;) {
            if(i+12>png.Length)throw new Exception("PNG_CHUNK"); int length=BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i,4));
            if(length<0 || (long)i+12+length>png.Length)throw new Exception("PNG_LENGTH"); string type=Encoding.ASCII.GetString(png,i+4,4);
            if(type=="IHDR") { if(length!=13 || BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i+8,4))!=1920 || BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i+12,4))!=1080 || png[i+16]!=8 || png[i+17]!=6)throw new Exception("PNG_FORMAT"); header=true; }
            if(type=="IDAT")data.Write(png,i+8,length); i+=12+length;
        }
        if(!header)throw new Exception("PNG_HEADER"); data.Position=0; using var zip=new ZLibStream(data,CompressionMode.Decompress); byte[] raw=new byte[1080*(1920*4+1)]; zip.ReadExactly(raw);
        if(zip.ReadByte()!=-1)throw new Exception("PNG_DATA"); for(int y=0;y<1080;y++)if(raw[y*(1920*4+1)]!=0)throw new Exception("PNG_FILTER"); return raw;
    }
    public static int[] Compare(string a,string b) {
        byte[] x=Decode(a),y=Decode(b); int pixels=0,max=0,minX=1920,minY=1080,maxX=-1,maxY=-1;
        for(int row=0;row<1080;row++)for(int col=0;col<1920;col++) { int at=row*(1920*4+1)+1+col*4; bool changed=false;
            for(int c=0;c<4;c++) {int d=Math.Abs(x[at+c]-y[at+c]); if(d!=0)changed=true; max=Math.Max(max,d);}
            if(changed){pixels++;minX=Math.Min(minX,col);minY=Math.Min(minY,row);maxX=Math.Max(maxX,col);maxY=Math.Max(maxY,row);}
        }
        return new[]{pixels,max,minX,minY,maxX,maxY};
    }
}
'@}
function Flow-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Flow-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Flow-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Flow-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "FLOW_LOG: $Path"}}
$taskRuntime=Join-Path $ArtifactDirectory 'runtime-v2';$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-kit-20261019/runtime-v2'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath $taskRuntime -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Flow-Hash $taskFile.FullName);baselineEqual=(Flow-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual})
if($taskProducts.Count-ne15-or$taskChanged.Count-ne1-or$taskChanged[0].name-cne'Engine.Gameplay.Scene.dll'){throw 'FLOW_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v4','cpu-native-v2');$taskGpu=@('scene-coreclr-v4','scene-native-v1')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=Flow-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'FLOW_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'FLOW_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){
        Flow-Log "$taskCase/tests.log" 'Scene flow: 53 checks passed; real owners 5/5.'
        if($taskReport.fixtureCompileItems-ne2){throw 'FLOW_CPU_SOURCES'}
    }else{
        $taskG=$taskReport.gpu
        if($taskReport.gameCompileItems-ne3-or$taskG.frames-ne60-or$taskG.commands-ne10-or$taskG.saves-ne2-or$taskG.restores-ne1-or$taskG.failedCandidates-ne1-or
            $taskG.gameovers-ne1-or-not$taskG.staleReleaseSafe-or$taskG.cancelled-ne1-or$taskG.stoppedFrames-ne5-or$taskG.sceneCreated-ne7-or$taskG.sceneDisposed-ne7-or
            $taskG.rendererCreated-ne666-or$taskG.rendererDestroyed-ne666-or$taskG.presenterCreated-ne23-or$taskG.presenterDestroyed-ne23-or$taskG.handlesOpened-ne9-or$taskG.handlesClosed-ne9-or
            $taskG.fontAcquired-ne619-or$taskG.fontReleased-ne619-or$taskG.ordinaryImageReadbackBytes-ne0-or$taskG.cpuImageTransferBytes-ne0-or
            $taskG.result-cne'scene=red;phase=Play;score=7;time=13;physics=28;revision=9;activation=6'){throw 'FLOW_GPU_RESULT'}
    }
}
$taskPairs=@(@('cpu-coreclr-v4/state','cpu-native-v2/state',@('checkpoint.bin','physics.bin','logic.bin')),
    @('scene-coreclr-v4/gpu','scene-native-v1/gpu',@('checkpoint.bin','final.bin','result.txt','trace.txt')))
$taskComparisons=@(foreach($taskPair in $taskPairs){foreach($taskFile in $taskPair[2]){
    $taskA=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile)
    if(-not(Flow-Same $taskA $taskB)){throw 'FLOW_BYTES_DIFFER'}
    [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(Flow-Hash $taskA);equal=$true}
}})
$taskImages=@(foreach($taskName in @('title','pause','near','travel','failed-candidate','game-over','retry','far')){
    $taskA=Join-Path $ArtifactDirectory ('scene-coreclr-v4/gpu/'+$taskName+'.png');$taskB=Join-Path $ArtifactDirectory ('scene-native-v1/gpu/'+$taskName+'.png')
    $taskDifference=[FlowPngAudit]::Compare($taskA,$taskB)
    [ordered]@{name=$taskName;width=1920;height=1080;firstSha256=(Flow-Hash $taskA);secondSha256=(Flow-Hash $taskB);encodedBytesEqual=(Flow-Same $taskA $taskB);
        differentPixels=$taskDifference[0];maximumChannelDifference=$taskDifference[1];bounds=@($taskDifference[2..5])}
})
Flow-Log 'legacy-cpu-v1/kit.log' 'Gameplay kit: 65 checks passed;'
Flow-Log 'legacy-cpu-v1/events.log' 'Event triggers: 67 checks passed;'
$taskBuild=Flow-Json 'engine-build-receipt.json'
foreach($taskSource in $taskBuild.sourceHashes){if((Flow-Hash (Join-Path $taskRoot $taskSource.path))-cne$taskSource.sha256){throw 'FLOW_ENGINE_SOURCE_CHANGED'}}
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/GameplaySceneFlow.cs','src/Engine.Gameplay.Scene/GameplaySceneFlowCodec.cs',
    'examples/SceneFlowStarter/Program.cs','examples/SceneFlowStarter/FlowLevel.cs','examples/SceneFlowStarter/SceneFlowStarter.csproj',
    'tests/SceneFlow/Program.cs','tests/SceneFlow/SceneFlow.Tests.csproj','examples/GltfSceneStarter/Png.cs','eng/verify-scene-flow.ps1','eng/verify-flow-scene.ps1','eng/record-flow-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(Flow-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Windows owned scene flow / explicit physics+Logic checkpoint';products=$taskProducts;sourceFiles=$taskSources;engineBuild=$taskBuild;
    cpuChecksPerRuntime=53;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(Flow-Json "$_/report.json")}});byteComparison=$taskComparisons;images=$taskImages;
    legacyCpuChecks=@(65,67);sdkUpdated=$false;includesCameraUiAudioState=$false;crossOwnerSimulationStepAtomic=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
