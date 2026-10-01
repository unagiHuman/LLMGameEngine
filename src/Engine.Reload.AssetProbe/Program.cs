using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Vulkan;

namespace Engine.Reload.AssetProbe;

internal static class Program
{
    private static readonly UTF8Encoding Utf8=new(false,true);
    private static readonly string[] Options=["--suite","--presentation","--states","--vertex","--fragmentA","--fragmentB","--compiler","--invalidSource","--output"];
    private static int Main(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool validate=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--validate"){if(validate)return 2;validate=true;continue;}
            if(i+1>=args.Length||!Options.Contains(args[i],StringComparer.Ordinal)||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!new[]{"--suite","--presentation","--states","--output"}.All(options.ContainsKey)||options.Count!=(validate?4:9))return 2;
        string output=Path.GetFullPath(options["--output"]);
        if(File.Exists(output)||Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())return 2;
        Directory.CreateDirectory(output);
        var report=new AssetProbeReport{Mode=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,Architecture=RuntimeInformation.ProcessArchitecture.ToString(),RuntimeIdentifier=RuntimeInformation.RuntimeIdentifier,RuntimeVersion=Environment.Version.ToString(),Os=RuntimeInformation.OSDescription};
        HotAssetRenderer? renderer=null;
        try
        {
            report.BuildFiles=BuildFiles();report.BuildHash=Hash(Utf8.GetBytes(string.Join("\n",report.BuildFiles.Select(file=>file.Name+"="+file.Sha256))+"\n"));
            report.RuntimeHostPath=Environment.ProcessPath??throw new InvalidDataException("RUNTIME_HOST");report.RuntimeHostSha256=Hash(Read(report.RuntimeHostPath,64*1024*1024));
            report.ManagedHeapBytesBefore=GC.GetTotalMemory(false);using(var initialProcess=Process.GetCurrentProcess())report.WorkingSetBytesBefore=initialProcess.WorkingSet64;
            byte[] suite=Read(options["--suite"],32768),presentation=Read(options["--presentation"],32768),states=Read(options["--states"],4*1024*1024);
            report.SuiteSha256=Hash(suite);report.PresentationSha256=Hash(presentation);report.StatesSha256=Hash(states);
            File.WriteAllBytes(Path.Combine(output,"suite.json"),suite);File.WriteAllBytes(Path.Combine(output,"presentation.json"),presentation);File.WriteAllBytes(Path.Combine(output,"cycle-states.json"),states);
            using var fixture=JsonDocument.Parse(suite);using var fixedPresentation=JsonDocument.Parse(presentation);using var stateDocument=JsonDocument.Parse(states);
            ValidateFixture(fixture.RootElement,fixedPresentation.RootElement);CycleState[] bindings=ValidateStates(stateDocument.RootElement);
            var presentationValues=fixedPresentation.RootElement;float oddHalf=presentationValues.GetProperty("oddHalfExtent").GetSingle(),evenHalf=presentationValues.GetProperty("evenHalfExtent").GetSingle();
            byte[] oddTexture=presentationValues.GetProperty("oddTextureRgba").EnumerateArray().Select(value=>value.GetByte()).ToArray(),evenTexture=presentationValues.GetProperty("evenTextureRgba").EnumerateArray().Select(value=>value.GetByte()).ToArray();
            Check(report,"frozen-fixtures-and-100-state-bindings",bindings.Length==100,"Presentation fixed geometry/palette and exact State SHA for each contiguous cycle were validated before GPU construction.");
            CheckCpuValidation(report);
            if(!validate)
            {
                string compiler=Path.GetFullPath(options["--compiler"]),invalidSource=Path.Combine(output,"invalid-compile-source.slang");
                report.CompilerSha256=Hash(Read(compiler,64*1024*1024));byte[] invalidSourceBytes=Read(options["--invalidSource"],65536);report.InvalidSourceSha256=Hash(invalidSourceBytes);File.WriteAllBytes(invalidSource,invalidSourceBytes);
                int[] failureCycles=fixture.RootElement.GetProperty("failureCycles").EnumerateArray().Select(value=>value.GetInt32()).ToArray();
                if(!failureCycles.SequenceEqual(new[]{25,50,75}))throw new InvalidDataException("FAILURE_CYCLES");
                string invalid=Path.Combine(output,"invalid.spv");File.WriteAllBytes(invalid,new byte[20]);
                renderer=new(options["--vertex"],options["--fragmentB"],ReloadMesh.Square(evenHalf),new(1,1,evenTexture));report.Device=renderer.DeviceInfo;
                byte[] initialColor=[evenTexture[2],evenTexture[1],evenTexture[0],255];
                byte[] previous=renderer.Capture();report.InitialFrame=SaveFrame(output,"initial",1,"initial",previous,renderer,bindings[0],evenHalf,initialColor);
                CheckImage(report,"initial",previous,evenHalf,initialColor);
                long initialLive=renderer.Resources().TotalLive;long initialAllocation=renderer.Resources().AllocationBytes;
                float activeHalf=evenHalf;byte[] textureRgba=evenTexture.ToArray();bool fragmentB=true;
                foreach(CycleState state in bindings)
                {
                    bool odd=state.Cycle%2==1;
                    foreach(string kind in new[]{"mesh","texture","shader"})
                    {
                        var watch=Stopwatch.StartNew();HotAssetExchange accepted;
                        switch(kind)
                        {
                            case "mesh":activeHalf=odd?oddHalf:evenHalf;accepted=renderer.TryReplaceMesh(ReloadMesh.Square(activeHalf));break;
                            case "texture":textureRgba=(odd?oddTexture:evenTexture).ToArray();accepted=renderer.TryReplaceTexture(new(1,1,textureRgba));break;
                            default:fragmentB=!odd;accepted=renderer.TryReplaceFragment(options[odd?"--fragmentA":"--fragmentB"]);break;
                        }
                        byte[] rgba=renderer.Capture();double total=watch.Elapsed.TotalMilliseconds;uint expectedEpoch=checked((uint)((state.Cycle-1)*3+Array.IndexOf(new[]{"mesh","texture","shader"},kind)+2));
                        byte[] color=fragmentB?[textureRgba[2],textureRgba[1],textureRgba[0],255]:textureRgba.ToArray();string name="cycle-"+state.Cycle.ToString("D4",CultureInfo.InvariantCulture)+"-"+kind;
                        Check(report,name+"-accepted",accepted.Accepted&&accepted.RenderEpoch==expectedEpoch&&accepted.Retirement is {FenceResult:"Success"}&&accepted.Retirement.OldLastUsedSerial>0&&accepted.Retirement.CompletedSerial>=accepted.Retirement.OldLastUsedSerial&&accepted.Retirement.WaitedSubmissionSerial==accepted.Retirement.CompletedSerial,"New resource created and bound after old-use submission had a real successful fence wait.");
                        Check(report,name+"-changed",!previous.AsSpan().SequenceEqual(rgba),"Full GPU readback must change for every accepted Mesh/Texture/Shader operation.");
                        CheckImage(report,name,rgba,activeHalf,color);
                        var frame=SaveFrame(output,name,state.Cycle,kind,rgba,renderer,state,activeHalf,color);report.Frames.Add(frame);
                        var resources=renderer.Resources();Check(report,name+"-bounded-resources",resources.TotalLive==initialLive&&resources.AllocationBytes==initialAllocation,"Mutable live resources and driver-reported allocation requirements return to initial fixed-size baseline.");
                        Check(report,name+"-new-native-handles",accepted.Retirement is not null&&accepted.Retirement.RetiredHandles.All(old=>resources.ActiveHandles.Where(active=>active.Role==kind&&active.Type==old.Type).All(active=>active.Handle!=old.Handle)),"Both old and new native resources existed before retirement; accepted resource native handles differ from the retired handles.");
                        HotAssetHashes heldHashes=renderer.ActiveHashes;uint heldEpoch=renderer.RenderEpoch;long beforeCreates=resources.Types.Sum(type=>type.Created);
                        var rejected=kind switch{"mesh"=>renderer.TryReplaceMesh(new([float.NaN,0,0,0,0,0,0,0,0,0,0,0])),"texture"=>renderer.TryReplaceTexture(new(1,1,[1,2,3,0])),_=>renderer.TryReplaceFragment(invalid)};
                        byte[] afterInvalid=renderer.Capture();string rejectedRaw=name+"-after-invalid.rgba";File.WriteAllBytes(Path.Combine(output,rejectedRaw),afterInvalid);
                        var afterResources=renderer.Resources();Check(report,name+"-rejection-holds-full-frame",!rejected.Accepted&&rejected.Retirement is null&&renderer.RenderEpoch==heldEpoch&&renderer.ActiveHashes==heldHashes&&rgba.AsSpan().SequenceEqual(afterInvalid)&&afterResources.TotalLive==initialLive&&afterResources.Types.Sum(type=>type.Created)==beforeCreates,"Invalid candidate rejected before GPU resource creation; full old RGBA, asset hashes, epoch and live ledger remain exact.");
                        report.Operations.Add(new(state.Cycle,kind,accepted,rejected,total,frame.RgbaSha256,rejectedRaw,Hash(afterInvalid),resources));previous=rgba;
                    }
                    if(failureCycles.Contains(state.Cycle))
                    {
                        HotAssetHashes held=renderer.ActiveHashes;uint epoch=renderer.RenderEpoch;HotResourceSnapshot resources=renderer.Resources();
                        AssetCompileFailure failure=CompileFailure(compiler,invalidSource,output,state.Cycle,report.CompilerSha256,report.InvalidSourceSha256);
                        byte[] retained=renderer.Capture();string raw="compile-failure-"+state.Cycle.ToString("D4",CultureInfo.InvariantCulture)+".rgba";File.WriteAllBytes(Path.Combine(output,raw),retained);
                        failure=failure with{RgbaPath=raw,RgbaSha256=Hash(retained),RetainedRenderEpoch=renderer.RenderEpoch,RetainedAssets=renderer.ActiveHashes,StateSha256=state.StateSha256};report.CompileFailures.Add(failure);
                        Check(report,"cycle-"+state.Cycle+"-real-slang-failure-retains-frame",failure.ExitCode!=0&&!failure.OutputExists&&failure.DiagnosticConfirmed&&renderer.RenderEpoch==epoch&&renderer.ActiveHashes==held&&previous.AsSpan().SequenceEqual(retained)&&renderer.Resources().TotalLive==resources.TotalLive&&renderer.Resources().Types.Sum(type=>type.Created)==resources.Types.Sum(type=>type.Created),"Actual pinned Slang compile attempt failed without output; no swap was requested and same live renderer retains full actual GPU RGBA, assets, State SHA and epoch.");
                    }
                }
                report.BeforeDispose=renderer.Resources();Check(report,"300-real-exchanges-final-epoch",report.Operations.Count==300&&renderer.RenderEpoch==301&&report.Operations.GroupBy(operation=>operation.Kind).All(group=>group.Count()==100),"100 exchanges per Mesh/Texture/Shader in this same actual GPU session; success only advances RenderEpoch.");
                Check(report,"three-live-session-compile-failures",report.CompileFailures.Count==3&&report.CompileFailures.Select(failure=>failure.Cycle).SequenceEqual(new[]{25,50,75}),"Compile failures occurred in the same live 100-cycle GPU renderer at all frozen failure injection cycles.");
                Check(report,"real-submit-completion-and-fences",report.BeforeDispose.SubmittedSerial==report.BeforeDispose.CompletedSerial&&report.BeforeDispose.RealFenceWaitCalls>=report.BeforeDispose.SubmittedSerial&&report.BeforeDispose.SubmittedSerial>=701,"All upload/render submissions completed with real bounded Vulkan fence waits.");
                report.GpuStatus="passed";
            }
            else report.GpuStatus="unverified";
        }
        catch(Exception error){report.Failure=error.GetType().Name+": "+error.Message;}
        finally
        {
            if(renderer is not null)
            {
                try{renderer.Dispose();report.AfterDispose=renderer.Resources();Check(report,"dispose-zero-mutable-live",report.AfterDispose.TotalLive==0&&report.AfterDispose.AllocationBytes==0&&report.AfterDispose.Types.All(type=>type.Live==0&&type.Created==type.Destroyed),"Every tracked replacement/transient handle and allocation was destroyed/freed; driver internal memory remains unmeasured.");}
                catch(Exception error){report.Failure=(report.Failure??"")+"; dispose: "+error.Message;}
            }
            report.ManagedHeapBytes=GC.GetTotalMemory(false);using var process=Process.GetCurrentProcess();report.WorkingSetBytes=process.WorkingSet64;
            report.Latencies=report.Operations.GroupBy(operation=>operation.Kind).Select(group=>Timing(group.Key,group.Select(operation=>operation.TotalMilliseconds).ToArray())).ToArray();
            report.Status=report.Failure is null&&report.Checks.All(check=>check.Passed)?"passed":"failed";
            string json=JsonSerializer.Serialize(report,AssetJsonContext.Default.AssetProbeReport);File.WriteAllText(Path.Combine(output,"report.json"),json+"\n",Utf8);Console.WriteLine(json);
        }
        return report.Status=="passed"?0:1;
    }
    private static byte[] Read(string path,int maximum)
    {var info=new FileInfo(path);if(!info.Exists||info.Length<1||info.Length>maximum)throw new InvalidDataException("INPUT_SIZE");return File.ReadAllBytes(path);}
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static AssetBuildFile[] BuildFiles()
    {
        string[] names=RuntimeFeature.IsDynamicCodeSupported?["Engine.Reload.AssetProbe.dll","Engine.Rendering.dll","Engine.Rendering.Vulkan.dll","Silk.NET.Core.dll","Silk.NET.Vulkan.dll"]:["Engine.Reload.AssetProbe.exe"];
        return names.OrderBy(name=>name,StringComparer.Ordinal).Select(name=>new AssetBuildFile(name,Hash(Read(Path.Combine(AppContext.BaseDirectory,name),64*1024*1024)))).ToArray();
    }
    private static AssetCompileFailure CompileFailure(string compiler,string source,string output,int cycle,string compilerHash,string sourceHash)
    {
        string prefix="compile-failure-"+cycle.ToString("D4",CultureInfo.InvariantCulture),product=Path.Combine(output,prefix+".spv");string[] arguments=[source,"-target","spirv","-profile","spirv_1_3","-entry","fragmentMain","-stage","fragment","-o",product];
        var start=new ProcessStartInfo(compiler){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string argument in arguments)start.ArgumentList.Add(argument);
        var watch=Stopwatch.StartNew();using var process=Process.Start(start)??throw new InvalidOperationException("SHADER_COMPILER_START");var stdoutTask=process.StandardOutput.ReadToEndAsync();var stderrTask=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(30000)){process.Kill(entireProcessTree:true);process.WaitForExit(5000);throw new InvalidOperationException("SHADER_COMPILER_TIMEOUT");}
        string stdout=stdoutTask.GetAwaiter().GetResult(),stderr=stderrTask.GetAwaiter().GetResult();double milliseconds=watch.Elapsed.TotalMilliseconds;
        string stdoutPath=prefix+".stdout.log",stderrPath=prefix+".stderr.log";File.WriteAllText(Path.Combine(output,stdoutPath),stdout,Utf8);File.WriteAllText(Path.Combine(output,stderrPath),stderr,Utf8);
        return new(cycle,compiler,compilerHash,source,sourceHash,arguments,process.ExitCode,File.Exists(product),(stdout+stderr).Contains("symbolThatDoesNotExist",StringComparison.Ordinal),stdoutPath,Hash(Utf8.GetBytes(stdout)),stderrPath,Hash(Utf8.GetBytes(stderr)),milliseconds,"","",0,null,"");
    }
    private static void Check(AssetProbeReport report,string name,bool passed,string detail)=>report.Checks.Add(new(name,passed,detail));
    private static void ValidateFixture(JsonElement suite,JsonElement presentation)
    {
        if(suite.GetProperty("schemaVersion").GetInt32()!=1||suite.GetProperty("suiteVersion").GetString()!="w21-w28-windows-reload-alpha-v1"||suite.GetProperty("cycles").GetInt32()!=100||suite.GetProperty("assetUpdatesPerKind").GetInt32()!=100)throw new InvalidDataException("SUITE_CONTRACT");
        if(presentation.GetProperty("schemaVersion").GetInt32()!=1||presentation.GetProperty("contractId").GetString()!="w22-hot-assets-presentation-v1"||presentation.GetProperty("width").GetInt32()!=256||presentation.GetProperty("height").GetInt32()!=256||presentation.GetProperty("rowZero").GetString()!="top"||presentation.GetProperty("meshVertexCount").GetInt32()!=6||presentation.GetProperty("vertexStrideFloats").GetInt32()!=4||presentation.GetProperty("oddHalfExtent").GetDouble()!=.5||presentation.GetProperty("evenHalfExtent").GetDouble()!=.75||presentation.GetProperty("textureWidth").GetInt32()!=1||presentation.GetProperty("textureHeight").GetInt32()!=1||presentation.GetProperty("fragmentA").GetString()!="sample rgba"||presentation.GetProperty("fragmentB").GetString()!="sample bgra"||presentation.GetProperty("initialMesh").GetString()!="even"||presentation.GetProperty("initialTexture").GetString()!="even"||presentation.GetProperty("initialFragment").GetString()!="B"||presentation.GetProperty("cycles").GetInt32()!=100||presentation.GetProperty("expectedSuccessfulExchanges").GetInt32()!=300||presentation.GetProperty("expectedFinalRenderEpoch").GetInt32()!=301)throw new InvalidDataException("PRESENTATION_CONTRACT");
        static bool Values(JsonElement root,string field,int[] expected)=>root.GetProperty(field).EnumerateArray().Select(value=>value.GetInt32()).SequenceEqual(expected);
        if(!Values(presentation,"oddTextureRgba",[32,96,224,255])||!Values(presentation,"evenTextureRgba",[224,64,32,255])||!Values(presentation,"clearRgba",[5,6,10,255])||!presentation.GetProperty("cycleOrder").EnumerateArray().Select(value=>value.GetString()).SequenceEqual(new[]{"mesh","texture","shader"}))throw new InvalidDataException("PRESENTATION_PALETTE");
    }
    private static CycleState[] ValidateStates(JsonElement root)
    {
        if(root.ValueKind!=JsonValueKind.Array||root.GetArrayLength()!=100)throw new InvalidDataException("STATE_COUNT");var states=new List<CycleState>();int cycle=0;
        foreach(var item in root.EnumerateArray())
        {
            if(item.ValueKind!=JsonValueKind.Object||item.EnumerateObject().Count()!=3||item.GetProperty("cycle").GetInt32()!=++cycle)throw new InvalidDataException("STATE_SEQUENCE");string canonical=item.GetProperty("canonicalState").GetString()??throw new InvalidDataException("STATE_SCHEMA"),sha=item.GetProperty("stateSha256").GetString()??"";
            byte[] canonicalBytes=Utf8.GetBytes(canonical);
            if(canonicalBytes.Length>65536)throw new InvalidDataException("STATE_SIZE: canonical UTF-8 State exceeds 65536 bytes.");
            if(Hash(canonicalBytes)!=sha)throw new InvalidDataException("STATE_HASH");
            using var state=JsonDocument.Parse(canonicalBytes);if(state.RootElement.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("STATE_SCHEMA");states.Add(new(cycle,canonical,sha));
        }
        return states.ToArray();
    }
    private static void CheckCpuValidation(AssetProbeReport report)
    {
        Check(report,"mesh-valid-byte-shape",ReloadMesh.Square(.5f).ValidatedBytes().Length==96,"Six XY/UV vertices, fixed little-endian float bytes.");
        void Reject(string name,Action action){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(report,name,rejected,"Invalid presentation candidate rejected by bounded CPU validation.");}
        Reject("mesh-nonfinite",()=>new ReloadMesh([float.NaN,0,0,0,0,0,0,0,0,0,0,0]).ValidatedBytes());Reject("mesh-layout",()=>new ReloadMesh([0,0,0,0]).ValidatedBytes());Reject("mesh-out-of-bounds",()=>ReloadMesh.Square(2).ValidatedBytes());
        Reject("texture-nonopaque",()=>new ReloadTexture(1,1,[1,2,3,0]).ValidatedHashBytes());Reject("texture-short",()=>new ReloadTexture(1,1,[1]).ValidatedHashBytes());Reject("texture-too-large",()=>new ReloadTexture(65,1,new byte[260]).ValidatedHashBytes());
    }
    private static AssetFrame SaveFrame(string output,string name,int cycle,string kind,byte[] rgba,HotAssetRenderer renderer,CycleState state,float half,byte[] color)
    {
        string raw=name+".rgba",png=name+".png";File.WriteAllBytes(Path.Combine(output,raw),rgba);PngCapture.Write(Path.Combine(output,png),rgba,256,256);
        return new(name,cycle,kind,renderer.RenderEpoch,renderer.ActiveHashes,state.CanonicalState,state.StateSha256,half,color.Select(value=>(int)value).ToArray(),raw,Hash(rgba),png,Hash(File.ReadAllBytes(Path.Combine(output,png))),renderer.Resources().SubmittedSerial,renderer.Resources().CompletedSerial);
    }
    private static void CheckImage(AssetProbeReport report,string name,byte[] rgba,float half,byte[] color)
    {
        int samples=0,mismatch=0;const double band=4.0/256;
        for(int y=0;y<256;y++)for(int x=0;x<256;x++)
        {
            double nx=2.0*(x+.5)/256-1,ny=2.0*(y+.5)/256-1;double edge=Math.Max(Math.Abs(nx),Math.Abs(ny))-half;if(Math.Abs(edge)<=band)continue;
            ReadOnlySpan<byte> expected=edge<0?color:ReloadAssetContent.ClearRgba;ReadOnlySpan<byte> actual=rgba.AsSpan((y*256+x)*4,4);samples++;
            if(!actual.SequenceEqual(expected))mismatch++;
        }
        Check(report,name+"-fixed-rectangle-palette",mismatch==0,$"Independent square interior/exterior oracle excluding 2 pixels at edges: {samples} samples, {mismatch} mismatches.");
    }
    private static AssetTiming Timing(string kind,double[] values)
    {Array.Sort(values);return new(kind,values.Length,values[(int)Math.Ceiling(values.Length*.5)-1],values[(int)Math.Ceiling(values.Length*.95)-1],values[^1],2000,values[(int)Math.Ceiling(values.Length*.95)-1]<=2000,"CPU wall clock begins before candidate validation/create/upload/fence/swap/retire and ends after the actual accepted draw/readback; includes real GPU wait, excludes PNG/file writes.");}
}
internal sealed record CycleState(int Cycle,string CanonicalState,string StateSha256);
internal sealed record AssetCheck(string Name,bool Passed,string Detail);
internal sealed record AssetBuildFile(string Name,string Sha256);
internal sealed record AssetCompileFailure(int Cycle,string CompilerPath,string CompilerSha256,string SourcePath,string SourceSha256,string[] Arguments,int ExitCode,bool OutputExists,bool DiagnosticConfirmed,string StdoutPath,string StdoutSha256,string StderrPath,string StderrSha256,double Milliseconds,string RgbaPath,string RgbaSha256,uint RetainedRenderEpoch,HotAssetHashes? RetainedAssets,string StateSha256);
internal sealed record AssetFrame(string Name,int Cycle,string Kind,uint RenderEpoch,HotAssetHashes Assets,string CanonicalState,string StateSha256,float HalfExtent,int[] ColorRgba,string RgbaPath,string RgbaSha256,string PngPath,string PngSha256,long SubmittedSerial,long CompletedSerial);
internal sealed record AssetOperation(int Cycle,string Kind,HotAssetExchange Accepted,HotAssetExchange Rejected,double TotalMilliseconds,string AcceptedRgbaSha256,string RejectedRgbaPath,string RejectedRgbaSha256,HotResourceSnapshot Resources);
internal sealed record AssetTiming(string Kind,int Count,double P50Milliseconds,double P95Milliseconds,double MaxMilliseconds,double GoalP95Milliseconds,bool GoalMet,string Scope);
internal sealed class AssetProbeReport
{
    public string SuiteVersion{get;set;}="w22-w28-hot-assets-gpu-v1";public string Status{get;set;}="failed";public string GpuStatus{get;set;}="unverified";public string? Failure{get;set;}
    public string Mode{get;set;}="";public int ProcessId{get;set;}public string Architecture{get;set;}="";public string RuntimeIdentifier{get;set;}="";public string RuntimeVersion{get;set;}="";public string Os{get;set;}="";
    public string SuiteSha256{get;set;}="";public string PresentationSha256{get;set;}="";public string StatesSha256{get;set;}="";public VulkanDeviceInfo? Device{get;set;}
    public AssetBuildFile[] BuildFiles{get;set;}=[];public string BuildHash{get;set;}="";public string RuntimeHostPath{get;set;}="";public string RuntimeHostSha256{get;set;}="";
    public string CompilerSha256{get;set;}="";public string InvalidSourceSha256{get;set;}="";public List<AssetCompileFailure> CompileFailures{get;set;}=[];
    public List<AssetCheck> Checks{get;set;}=[];public AssetFrame? InitialFrame{get;set;}public List<AssetFrame> Frames{get;set;}=[];public List<AssetOperation> Operations{get;set;}=[];
    public HotResourceSnapshot? BeforeDispose{get;set;}public HotResourceSnapshot? AfterDispose{get;set;}public AssetTiming[] Latencies{get;set;}=[];public long ManagedHeapBytesBefore{get;set;}public long WorkingSetBytesBefore{get;set;}public long ManagedHeapBytes{get;set;}public long WorkingSetBytes{get;set;}
    public string Scope{get;set;}="Fixed clip-space square + 1x1 opaque nearest RGBA8 texture; actual hardware Vulkan readback. State is SHA-bound opaque Host canonical State, presentation never mutates it. Tracked mutable-resource handles/allocations exclude fixed renderer overhead and driver-internal memory; RSS/managed heap are observations, not leak proof. Only compiler-owned fixed shader ABI is supported; structural SPIR-V validation is not a full validator. No watcher, window, arbitrary mesh import, asynchronous multi-frame resource manager, GPU timestamp or validation-layer claim.";
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AssetProbeReport))]
internal partial class AssetJsonContext:JsonSerializerContext;
