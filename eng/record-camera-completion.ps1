[CmdletBinding()]
param([string]$ArtifactDirectory='artifacts/instant-game-camera-20261019')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$ArtifactDirectory=[IO.Path]::GetFullPath((Join-Path $taskRoot $ArtifactDirectory))
# Read only the example's fixed 1920x1080, filter-0 RGBA PNG captures.
if(-not('CameraPngAudit'-as[type])){Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;
using System.Buffers.Binary;
using System.Text;
public static class CameraPngAudit {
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
function Camera-Hash([string]$Path){(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
function Camera-Json([string]$Path){Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw|ConvertFrom-Json}
function Camera-Same([string]$A,[string]$B){[Convert]::ToBase64String([IO.File]::ReadAllBytes($A))-ceq[Convert]::ToBase64String([IO.File]::ReadAllBytes($B))}
function Camera-Log([string]$Path,[string]$Text){if(-not(Get-Content -LiteralPath (Join-Path $ArtifactDirectory $Path) -Raw).Contains($Text)){throw "CAMERA_LOG: $Path"}}
$taskBaseline=Join-Path $taskRoot 'artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/lib/scene-window/coreclr'
$taskProducts=@(foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $ArtifactDirectory 'runtime-v1') -Filter '*.dll'){
    [ordered]@{name=$taskFile.Name;bytes=$taskFile.Length;sha256=(Camera-Hash $taskFile.FullName);baselineEqual=(Camera-Same $taskFile.FullName (Join-Path $taskBaseline $taskFile.Name))}
})
$taskChanged=@($taskProducts|Where-Object{-not$_.baselineEqual})
if($taskProducts.Count-ne15-or$taskChanged.Count-ne1-or$taskChanged[0].name-cne'Engine.Gameplay.Scene.dll'){throw 'CAMERA_PRODUCTS'}
$taskCpu=@('cpu-coreclr-v3','cpu-native-v1');$taskGpu=@('scene-coreclr-v2','scene-native-v1')
foreach($taskCase in $taskCpu+$taskGpu){
    $taskReport=Camera-Json "$taskCase/report.json"
    if($taskReport.status-cne'passed'-or$taskReport.engineProjectReferences-ne0){throw 'CAMERA_BOUNDARY'}
    foreach($taskProduct in $taskProducts){
        $taskRecorded=@($taskReport.inputProducts|Where-Object{if($_.name){$_.name-ceq$taskProduct.name}else{(Split-Path -Leaf $_.path)-ceq$taskProduct.name}})
        if($taskRecorded.Count-ne1-or$taskRecorded[0].sha256-cne$taskProduct.sha256){throw 'CAMERA_INPUT_PRODUCT_CHANGED'}
    }
    if($taskCase-in$taskCpu){
        Camera-Log "$taskCase/tests.log" 'Camera rigs: 58 checks passed.'
        if($taskReport.fixtureCompileItems-ne1){throw 'CAMERA_CPU_SOURCES'}
    }else{
        $taskG=$taskReport.gpu
        if($taskReport.gameCompileItems-ne3-or$taskG.frames-ne100-or$taskG.modes-ne6-or$taskG.blocked-ne34-or$taskG.cuts-ne7-or$taskG.lost-ne1-or-not$taskG.reacquired-or
            $taskG.saves-ne1-or$taskG.loads-ne1-or$taskG.rendererCreated-ne374-or$taskG.rendererDestroyed-ne374-or$taskG.presenterCreated-ne23-or$taskG.presenterDestroyed-ne23-or
            $taskG.handlesOpened-ne9-or$taskG.handlesClosed-ne9-or$taskG.fontAcquired-ne229-or$taskG.fontReleased-ne229-or$taskG.ordinaryImageReadbackBytes-ne0-or$taskG.cpuImageTransferBytes-ne0){throw 'CAMERA_GPU_RESULT'}
    }
}
$taskComparisons=@(foreach($taskPair in @(@('cpu-coreclr-v3/state','cpu-native-v1/state',@('camera.bin','physics.bin')),
    @('scene-coreclr-v2/gpu','scene-native-v1/gpu',@('camera.bin','saved-camera.bin','graph.json','physics.bin','trace.txt')))){
    foreach($taskFile in $taskPair[2]){
        $taskA=Join-Path $ArtifactDirectory ($taskPair[0]+'/'+$taskFile);$taskB=Join-Path $ArtifactDirectory ($taskPair[1]+'/'+$taskFile)
        if(-not(Camera-Same $taskA $taskB)){throw 'CAMERA_BYTES_DIFFER'}
        [ordered]@{first=$taskPair[0];second=$taskPair[1];file=$taskFile;bytes=(Get-Item -LiteralPath $taskA).Length;sha256=(Camera-Hash $taskA);equal=$true}
    }
})
$taskImages=@(foreach($taskName in @('follow','fps','tps','orbit','top-down','free','near','travel','far','restore','missing','reacquired')){
    $taskA=Join-Path $ArtifactDirectory ('scene-coreclr-v2/gpu/'+$taskName+'.png');$taskB=Join-Path $ArtifactDirectory ('scene-native-v1/gpu/'+$taskName+'.png')
    $taskDifference=[CameraPngAudit]::Compare($taskA,$taskB)
    [ordered]@{name=$taskName;width=1920;height=1080;firstSha256=(Camera-Hash $taskA);secondSha256=(Camera-Hash $taskB);encodedBytesEqual=(Camera-Same $taskA $taskB);
        differentPixels=$taskDifference[0];maximumChannelDifference=$taskDifference[1];bounds=@($taskDifference[2..5])}
})
Camera-Log 'legacy-cpu-v1/input.log' 'Input actions/camera: 36 checks passed.'
Camera-Log 'legacy-cpu-v1/flow.log' 'Scene flow: 53 checks passed; real owners 5/5.'
foreach($taskLegacy in @('input','flow')){foreach($taskProduct in $taskProducts){if((Camera-Hash (Join-Path $ArtifactDirectory ('legacy-cpu-v1/'+$taskLegacy+'/'+$taskProduct.name)))-cne$taskProduct.sha256){throw 'CAMERA_LEGACY_PRODUCT'}}}
Camera-Log 'runtime-v1/build.log' '0 エラー'
$taskSources=@(foreach($taskName in @('src/Engine.Gameplay.Scene/CameraRig.cs','src/Engine.Gameplay.Scene/CameraRigCodec.cs','src/Engine.Gameplay.Scene/CameraPhysicsObstruction.cs',
    'examples/CameraRigStarter/Program.cs','examples/CameraRigStarter/CameraLabWorld.cs','examples/CameraRigStarter/CameraRigStarter.csproj',
    'tests/CameraRig/Program.cs','tests/CameraRig/CameraRig.Tests.csproj','examples/GltfSceneStarter/Png.cs',
    'eng/verify-camera-rig.ps1','eng/verify-camera-scene.ps1','eng/record-camera-completion.ps1')){
    [ordered]@{path=$taskName;sha256=(Camera-Hash (Join-Path $taskRoot $taskName))}
})
[ordered]@{status='passed';scope='Windows presentation camera rigs / explicit camera state';products=$taskProducts;sourceFiles=$taskSources;
    engineBuild=[ordered]@{project='Engine.Gameplay.Scene';compileCount=1;seconds=26.44;warnings=0;errors=0;logSha256=(Camera-Hash (Join-Path $ArtifactDirectory 'runtime-v1/build.log'))};
    cpuChecksPerRuntime=58;games=@($taskGpu|ForEach-Object{[ordered]@{run=$_;result=(Camera-Json "$_/report.json")}});byteComparison=$taskComparisons;images=$taskImages;
    legacyCpuChecks=@(36,53);sdkUpdated=$false;includesSimulationState=$false;characterMovementKit=$false;webVerified=$false;naturalRenderingAccepted=$false;allCategoriesComplete=$false
}|ConvertTo-Json -Depth 14|Set-Content -LiteralPath (Join-Path $ArtifactDirectory 'completion.json') -Encoding utf8
Write-Output (Join-Path $ArtifactDirectory 'completion.json')
