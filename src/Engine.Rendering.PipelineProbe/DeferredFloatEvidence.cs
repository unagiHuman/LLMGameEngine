using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // One owned pipeline, no Cook. Default exports one cold GPU frame;
    // --cpu-only verifies and exports coordinates without constructing a Renderer.
    private static int DeferredFloatEvidenceRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool cpuOnly=false,presentation=false,hashOnly=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--cpu-only"){if(cpuOnly)return 2;cpuOnly=true;continue;}
            if(args[i]=="--presentation"){if(presentation)return 2;presentation=true;continue;}
            if(args[i]=="--hash-only"){if(hashOnly)return 2;hashOnly=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--payload")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--payload")||cpuOnly&&presentation)return 2;
        string workspace=Path.GetFullPath(Environment.CurrentDirectory),output=Path.GetFullPath(options["--output"]);
        if(!output.StartsWith(Path.TrimEndingDirectorySeparator(workspace)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
            ||Directory.Exists(output)||File.Exists(output))return 2;
        // A new directory below the workspace cannot use an existing junction to escape it.
        for(var parent=Directory.GetParent(output);parent is not null&&parent.FullName.StartsWith(workspace,StringComparison.OrdinalIgnoreCase);parent=parent.Parent)
            if(parent.Exists&&(parent.Attributes&FileAttributes.ReparsePoint)!=0)return 2;
        Directory.CreateDirectory(output);
        var report=new DeferredFloatEvidenceReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,WorkspaceDirectory=workspace,CpuOnly=cpuOnly,Presentation=presentation,HashOnly=hashOnly,
            AvxSupported=System.Runtime.Intrinsics.X86.Avx.IsSupported,FmaSupported=System.Runtime.Intrinsics.X86.Fma.IsSupported};
        string[] flags=["ENGINE_DEFERRED_LEGACY_ALLOCATIONS","ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION","ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING","ENGINE_GPU_PROFILE_DIRECTORY"];
        var previous=flags.ToDictionary(flag=>flag,Environment.GetEnvironmentVariable,StringComparer.Ordinal);
        try
        {
            foreach(string flag in flags)Environment.SetEnvironmentVariable(flag,null);
            Check("float-evidence-little-endian",BitConverter.IsLittleEndian,"Raw f32/u32 files preserve complete little-endian bits without JSON float conversion.");
            if(Environment.ProcessPath is{} host){report.HostPath=host;report.HostSha256=Hash(File.ReadAllBytes(host));}
            byte[] payload=File.ReadAllBytes(options["--payload"]);var package=DevelopmentPipelinePackage.Load(payload);
            report.PayloadSha256=package.PayloadSha256;report.PayloadBytes=payload.Length;report.PayloadRenderWidth=package.Settings.RenderWidth;report.PayloadRenderHeight=package.Settings.RenderHeight;
            report.RenderWidth=presentation?1920:package.Settings.RenderWidth;report.RenderHeight=presentation?1080:package.Settings.RenderHeight;
            report.OutputWidth=presentation?1920:package.Settings.OutputWidth;report.OutputHeight=presentation?1080:package.Settings.OutputHeight;
            Check("float-evidence-owned-deferred-guides",payload.AsSpan(0,4).SequenceEqual("DPV5"u8)&&package.Deferred is{Guides:not null}&&package.ColorPipeline?.InspectHistory().Length==4,"Use the same owned products and current values as the memory fixture; no compile or fixture product regeneration.");
            var fixture=new DeferredGuideFixture(new string('a',64),true);var scene=fixture.Frame(0,.5f,ForwardCamera.Game);var input=scene.ToForwardFrameInput();
            report.Tick=input.Binding.Tick;report.BuildHash=input.Binding.BuildHash;report.AssetHash=input.Binding.AssetHash;
            var camera=input.Scene.Camera;var view=RenderViewInputs.Create(camera);
            Receipt("camera-view-projection",Matrix(camera.ViewProjection),"Row-major Matrix4x4 fields M11..M44.");
            Receipt("camera-light-view-projection",Matrix(camera.LightViewProjection),"Row-major Matrix4x4 fields M11..M44.");
            Receipt("view-inverse-view-projection",Matrix(view.InverseViewProjection),"Actual RenderViewInputs.Create(camera) inverse VP, row-major M11..M44.");
            if(Matrix4x4.Invert(camera.ViewProjection,out var runtimeInverse))
                Receipt("bcl-inverse-view-projection",Matrix(runtimeInverse),"Diagnostic runtime-selected Matrix4x4.Invert; excluded from the coordinate receipt equality hash.",true);
            Receipt("camera-vectors-scalars",[camera.Eye.X,camera.Eye.Y,camera.Eye.Z,camera.ViewDirection.X,camera.ViewDirection.Y,camera.ViewDirection.Z,
                camera.DirectionToLight.X,camera.DirectionToLight.Y,camera.DirectionToLight.Z,camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,
                camera.LightIntensity,camera.Ambient,camera.Exposure,camera.JitterPixels.X,camera.JitterPixels.Y,camera.Orthographic?1f:0f],
                "Eye xyz; ViewDirection xyz; DirectionToLight xyz; LightColor xyz; LightIntensity; Ambient; Exposure; Jitter xy; Orthographic.");
            Receipt("view-uniform24",view.ExportUniforms(),"RenderViewInputs.Create(camera).ExportUniforms(): inverse VP, Eye, normalized Forward with reserved lanes.");
            float[] coordinates=new float[RenderViewInputs.CoordinateUniformFloatCount];view.WriteCoordinates(coordinates,report.RenderWidth,report.RenderHeight);
            Receipt("view-coordinate44",coordinates,"The same RenderViewInputs.Create + WriteCoordinates call used by Deferred lighting and coordinate Post bindings; inverse VP, Eye/width, Forward/height, VP, orthographic flag/reserved lanes.");
            foreach(var mesh in input.Scene.Meshes)
            {
                Receipt("mesh-"+mesh.Id,MemoryMarshal.Cast<ForwardVertex,float>(mesh.Vertices.AsSpan()).ToArray(),"Sequential vertices: Position xyz, Normal xyz, UV xy.");
                WriteRaw("cpu","mesh-"+mesh.Id+"-indices","u32",MemoryMarshal.AsBytes(mesh.Indices.AsSpan()),mesh.Indices.Length);
            }
            foreach(var material in input.Scene.Materials)
                Receipt("material-"+material.Id,[material.BaseColorLinear.X,material.BaseColorLinear.Y,material.BaseColorLinear.Z,material.BaseColorLinear.W,material.Metallic,material.Roughness],"Linear BaseColor rgba; Metallic; Roughness.");
            foreach(var instance in input.Scene.Instances)
            {
                string id=instance.ObjectId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Receipt("world-"+id,Matrix(instance.World),"Object World, row-major M11..M44.");
                Receipt("world-clip-"+id,Matrix(instance.World*camera.ViewProjection),"CPU World * camera VP, row-major M11..M44.");
            }
            if(cpuOnly)VerifyViewCoordinateMath(camera);
            report.CpuReceiptSha256=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.CpuReceipts.Select(r=>r.Id+"="+r.Sha256))));
            ForwardRenderer? renderer=null;
            if(!cpuOnly)
            try
            {
                renderer=presentation?package.CreateGpuPresentationRenderer():package.CreateRenderer();report.Device=renderer.DeviceInfo.Name;report.Initialization=renderer.LastColorHistoryInitialization();report.DiagnosticStagingMode=renderer.DeferredDiagnosticStagingMode;
                Check("float-evidence-default-policy",report.Initialization?.Mode=="seed-copy"&&report.DiagnosticStagingMode=="shared-renderer","Legacy comparison switches and GPU timestamp capture are unset for this diagnostic run.");
                var frame=renderer.DrawComposition(scene,"world");report.GpuOnlyDrawInvocations=1;report.GpuOnlyReadback=renderer.LastReadbackObservation();
                Check("float-evidence-actual-render-extent",frame.RenderWidth==report.RenderWidth&&frame.RenderHeight==report.RenderHeight&&frame.OutputWidth==report.OutputWidth&&frame.OutputHeight==report.OutputHeight,
                    presentation?"CreateGpuPresentationRenderer uses a fixed 1920x1080 producer; original owned package extent is recorded separately. This command does not create a consumer or measure Present.":"Actual completed draw extent matches the owned package settings.");
                report.RenderWidth=frame.RenderWidth;report.RenderHeight=frame.RenderHeight;report.OutputWidth=frame.OutputWidth;report.OutputHeight=frame.OutputHeight;
                Check("float-evidence-single-gpu-only-frame",frame.ColorRgba.Length==0&&report.GpuOnlyReadback is{HostMappedBytes:0,Copies.Length:0},"Exactly one public GPU-only Scene → world draw precedes read-only exports.");
                var before=State(renderer);report.BeforeDiagnostics=before;report.BeforeDiagnosticResources=renderer.Resources();
                string[] ids=package.ColorPipeline!.Inspect().Select(p=>p.Output).Concat(["extracted","deferred-guide-buffer","scaled"]).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
                Check("float-evidence-complete-contract",ids.Length==16&&before.Histories.Length==4
                    &&before.Histories.All(h=>h.Valid&&h.Frames==1)&&before.MotionFrames==1
                    &&before.Histories.SelectMany(h=>new[]{h.ReadBuffer,h.WriteBuffer}).Distinct().Count()==8,"Sixteen public Tensor outputs and four retained signals after one frame; all eight native History handles are independent.");
                var capture=renderer.CapturePipelineDevelopment(input);report.CaptureOrigin=capture.Origin;
                Check("float-evidence-same-frame-full-copy",capture.Graph.Passes.Length==3&&capture.Graph.Passes.All(p=>p.Id is "readback-pass" or "diagnostic-copy-pass" or "host-pass")
                    &&capture.ColorRgba.Length==report.OutputWidth*report.OutputHeight*4&&capture.Depth.Length==report.RenderWidth*report.RenderHeight&&capture.ObjectIds.Length==capture.Depth.Length,
                    "Final RGBA8 and actual same-frame G-buffer Depth/exact IDs come from the retained copy-only path.");
                WriteRaw("plane","color","rgba",capture.ColorRgba,capture.ColorRgba.Length);
                if(hashOnly)PngCapture.Write(Path.Combine(output,"color.png"),capture.ColorRgba,report.OutputWidth,report.OutputHeight);
                WriteRaw("plane","depth","f32",MemoryMarshal.AsBytes(capture.Depth.AsSpan()),capture.Depth.Length);
                WriteRaw("plane","objectId","u32",MemoryMarshal.AsBytes(capture.ObjectIds.AsSpan()),capture.ObjectIds.Length);
                var memory=renderer.PipelineMemoryObservation();
                foreach(string id in ids)
                {
                    float[] values=renderer.ReadPipelineTensor(id);var raw=MemoryMarshal.AsBytes(values.AsSpan());var read=renderer.LastPipelineTensorReadbackObservation()!;
                    Check("float-evidence-tensor-"+id,values.All(float.IsFinite)&&(ulong)raw.Length==memory.Single(m=>m.Resource==id).Bytes
                        &&read.HostMappedBytes==(ulong)raw.Length&&read.SubmittedSerial==read.CompletedSerial,"Complete raw f32 signal, exported only after its readback submission completes.");
                    WriteRaw("tensor",id,"f32",raw,values.Length);
                }
                foreach(var history in before.Histories)
                {
                    float[] values=renderer.ReadColorHistory(history.Id);
                    Check("float-evidence-history-"+history.Id,values.Length==report.RenderWidth*report.RenderHeight*4&&values.All(float.IsFinite),"Complete retained float4 History at the original owned render extent.");
                    WriteRaw("history",history.Id,"f32",MemoryMarshal.AsBytes(values.AsSpan()),values.Length);
                }
                var after=State(renderer);report.AfterDiagnostics=after;report.AfterDiagnosticResources=renderer.Resources();
                Check("float-evidence-diagnostics-nonadvance",SameFrame(before,after),"All exports retain Geometry/Lighting/Guide revisions, Motion frame/generation and all History frame/generation/handles; no extra draw or reset.");
                Check("float-evidence-all-raw-files",report.Files.Count(f=>f.Kind=="tensor")==16&&report.Files.Count(f=>f.Kind=="history")==4&&report.Files.Count(f=>f.Kind=="plane")==3,"Diagnostic files provide complete comparison evidence; this command applies no cross-runtime equality or tolerance criterion.");
                if(hashOnly)Check("float-evidence-hash-only-storage",report.Files.Where(f=>f.Kind is "tensor" or "history" or "plane").All(f=>f.File is null&&!f.Stored),
                    "All complete pixel values are hashed from the actual exported bytes; large raw signals are not written to disk. Only small CPU receipts and the Color PNG are stored.");
            }
            finally
            {
                if(renderer is not null)
                {
                    renderer.Dispose();report.Resources=renderer.Resources();var end=renderer.DevelopmentObservation();report.DeviceDestroyed=end.DeviceDestroyed;report.DeviceWaitIdleResult=end.DeviceWaitIdleResult;
                    Check("float-evidence-normal-dispose",report.Resources is{Live:0,AllocationBytes:0,Poisoned:false}&&report.Resources.Created==report.Resources.Destroyed&&end.DeviceDestroyed&&end.DeviceWaitIdleResult==0,"The one diagnostic Renderer reclaims all GPU/native resources normally.");
                }
            }
            report.Status="passed";
        }
        catch(Exception error){report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        finally{foreach(string flag in flags)Environment.SetEnvironmentVariable(flag,previous[flag]);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,DeferredFloatEvidenceJson.Default.DeferredFloatEvidenceReport)+"\n",new UTF8Encoding(false));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;

        void Receipt(string id,float[] values,string layout,bool runtimeReference=false)
        {
            var raw=MemoryMarshal.AsBytes(values.AsSpan());var file=WriteRaw(runtimeReference?"runtime-reference":"cpu",id,"f32",raw,values.Length);
            var receipt=new DeferredFloatCpuReceipt(id,file.File??throw new RenderContractException("FLOAT_EVIDENCE_CPU_STORAGE"),file.Sha256,layout,MemoryMarshal.Cast<float,uint>(values.AsSpan()).ToArray());
            (runtimeReference?report.RuntimeReferenceReceipts:report.CpuReceipts).Add(receipt);
        }
        void VerifyViewCoordinateMath(ForwardCamera camera)
        {
            // Cofactor/decimal is independent of the production double elimination.
            // Accuracy gates are fixed here; cross-runtime raw equality is a separate check.
            var perspective=ForwardCamera.Create(new(3,4,9),new(-1,.5f,0),new(5,9,4),Vector3.Zero);
            var orthographic=Matrix4x4.CreateOrthographic(14,9,.1f,80);orthographic.M22=-orthographic.M22;
            var ortho=perspective with{ViewProjection=Matrix4x4.CreateLookAt(perspective.Eye,new(-1,.5f,0),Vector3.UnitY)*orthographic,Orthographic=true};
            var asymmetric=perspective.ViewProjection;asymmetric.M31+=.125f;asymmetric.M32-=.0625f;
            var shear=new Matrix4x4(1,.25f,0,0,0,2,-.125f,0,.125f,0,3,0,4,-2,1,1);
            (string Id,ForwardCamera Camera)[] cases=
            [
                ("game",camera),("identity",ForwardCamera.Patch with{Eye=Vector3.Zero,ViewDirection=-Vector3.UnitZ}),
                ("perspective",perspective),("orthographic",ortho),("asymmetric",perspective with{ViewProjection=asymmetric}),
                ("shear",ForwardCamera.Patch with{ViewProjection=shear}),("small-scale",ForwardCamera.Patch with{ViewProjection=Matrix4x4.CreateScale(.01f,.02f,.04f)}),
                ("large-scale",ForwardCamera.Patch with{ViewProjection=Matrix4x4.CreateScale(100,200,400)})
            ];
            foreach(var item in cases)
            {
                var coordinate=RenderViewInputs.Create(item.Camera);var actual=Matrix(coordinate.InverseViewProjection);var source=Matrix(item.Camera.ViewProjection);
                var expected=DecimalInverse(source);
                double error=actual.Zip(expected,(a,e)=>Math.Abs(a-e)/Math.Max(1,Math.Abs(e))).Max();
                Check("view-inverse-decimal-"+item.Id,error<=1e-6,"Independent decimal cofactor inverse; maximum normalized error="+error.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" <= 1e-6.");
                double residual=0,sourceNorm=0,inverseNorm=0;
                for(int row=0;row<4;row++)
                {
                    double leftRow=0,rightRow=0,sourceRow=0,inverseRow=0;
                    for(int column=0;column<4;column++)
                    {
                        double left=0,right=0;
                        for(int lane=0;lane<4;lane++){left+=(double)source[row*4+lane]*actual[lane*4+column];right+=(double)actual[row*4+lane]*source[lane*4+column];}
                        leftRow+=Math.Abs(left-(row==column?1:0));rightRow+=Math.Abs(right-(row==column?1:0));
                        sourceRow+=Math.Abs((double)source[row*4+column]);inverseRow+=Math.Abs((double)actual[row*4+column]);
                    }
                    residual=Math.Max(residual,Math.Max(leftRow,rightRow));sourceNorm=Math.Max(sourceNorm,sourceRow);inverseNorm=Math.Max(inverseNorm,inverseRow);
                }
                // Absolute identity error scales with the VP and inverse coefficients.
                // For a double inverse rounded to float, ||delta inverse||inf is bounded
                // by u * ||inverse||inf (u=2^-24); 2u also covers double evaluation error.
                // Keep absolute residual visible instead of changing its failed threshold.
                double backwardError=residual/(sourceNorm*inverseNorm),roundingBound=2*Math.ScaleB(1.0,-24);
                Check("view-inverse-residual-"+item.Id,double.IsFinite(backwardError)&&backwardError<=roundingBound,
                    "Both products, independently accumulated in double; infinity-norm residual="+residual.ToString("R",System.Globalization.CultureInfo.InvariantCulture)
                    +"; VP norm="+sourceNorm.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"; inverse norm="+inverseNorm.ToString("R",System.Globalization.CultureInfo.InvariantCulture)
                    +"; normwise backward error="+backwardError.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" <= 2 * float unit roundoff (2^-24).");
                Receipt("coordinate-"+item.Id+"-vp",source,"Exact source matrix for the runtime comparison; row-major M11..M44.");
                float[] uniforms=new float[RenderViewInputs.CoordinateUniformFloatCount];coordinate.WriteCoordinates(uniforms,65,49);
                Receipt("coordinate-"+item.Id+"-uniforms",uniforms,"Production View44 ABI; compare all raw bytes between runtimes.");
            }
            foreach(var item in cases.Take(5))
            {
                var coordinate=RenderViewInputs.Create(item.Camera);var samples=new List<float>();var rayValues=new List<float>();
                foreach(var uv in new[]{new Vector2(.25f,.25f),new Vector2(.5f,.5f),new Vector2(.75f,.75f)})
                foreach(float depth in new[]{.125f,.5f,.875f})
                {
                    var sample=coordinate.Sample(uv,depth);var projected=coordinate.Project(sample.WorldPosition);
                    float error=Vector2.Distance(uv,projected.Uv),depthError=MathF.Abs(depth-projected.DeviceDepth);
                    Check("view-roundtrip-"+item.Id+"-"+samples.Count,sample.SurfaceValid&&projected.Valid&&error<=2e-5f&&depthError<=2e-5f,"Project/reconstruct on three UVs and three device depths; UV and depth error <= 2e-5.");
                    samples.AddRange([sample.WorldPosition.X,sample.WorldPosition.Y,sample.WorldPosition.Z,sample.ViewDepth,sample.CameraDistance,projected.Uv.X,projected.Uv.Y,projected.DeviceDepth]);
                    var incident=coordinate.IncidentDirection(sample.WorldPosition);
                    rayValues.AddRange([incident.X,incident.Y,incident.Z,coordinate.DepthIsMonotonic(uv)?1f:0f]);
                }
                Receipt("coordinate-"+item.Id+"-roundtrip",samples.ToArray(),"Production Sample and Project values for nine UV/depth pairs; exact runtime comparison is separate from the accuracy gates.");
                Receipt("coordinate-"+item.Id+"-ray",rayValues.ToArray(),"Production IncidentDirection xyz and DepthIsMonotonic flag for the same nine UV/depth pairs.");
            }
            var duplicate=Matrix4x4.Identity;duplicate.M21=1;duplicate.M22=0;
            var nonfinite=Matrix4x4.Identity;nonfinite.M11=float.NaN;
            var unrepresentable=Matrix4x4.Identity;unrepresentable.M11=float.Epsilon;
            foreach(var item in new[]{("singular",duplicate),("nonfinite",nonfinite),("inverse-nonfinite",unrepresentable)})
            {
                try{_=RenderViewInputs.Create(camera with{ViewProjection=item.Item2});throw new InvalidOperationException("Camera accepted "+item.Item1);}
                catch(RenderContractException error){Check("view-inverse-reject-"+item.Item1,error.Code=="COLOR_VIEW_CAMERA","Invalid View continues to reject with COLOR_VIEW_CAMERA.");}
            }
            Check("float-evidence-cpu-only",report.GpuOnlyDrawInvocations==0&&report.Device is null&&report.Files.All(f=>f.Kind is "cpu" or "runtime-reference"),"No Renderer, Vulkan device, Cook, GPU draw, or image readback is created in CPU mode.");
        }
        static double[] DecimalInverse(float[] values)
        {
            decimal[] matrix=values.Select(v=>(decimal)(double)v).ToArray();var cofactors=new decimal[16];
            for(int row=0;row<4;row++)for(int column=0;column<4;column++)
            {
                var minor=new decimal[9];int index=0;
                for(int r=0;r<4;r++)for(int c=0;c<4;c++)if(r!=row&&c!=column)minor[index++]=matrix[r*4+c];
                decimal determinant=minor[0]*(minor[4]*minor[8]-minor[5]*minor[7])-minor[1]*(minor[3]*minor[8]-minor[5]*minor[6])+minor[2]*(minor[3]*minor[7]-minor[4]*minor[6]);
                cofactors[row*4+column]=(row+column)%2==0?determinant:-determinant;
            }
            decimal divisor=0;for(int lane=0;lane<4;lane++)divisor+=matrix[lane]*cofactors[lane];
            var result=new double[16];for(int row=0;row<4;row++)for(int column=0;column<4;column++)result[row*4+column]=(double)(cofactors[column*4+row]/divisor);
            return result;
        }
        DeferredFloatRawFile WriteRaw(string kind,string id,string format,ReadOnlySpan<byte> raw,int elements)
        {
            if(id.Length is <1 or >128||id.Any(c=>c is not(>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_')))throw new RenderContractException("FLOAT_EVIDENCE_FILE_ID");
            string name=(kind=="plane"?id:kind+"-"+id)+"."+format;
            bool store=!hashOnly||kind is "cpu" or "runtime-reference";
            if(store)using(var stream=new FileStream(Path.Combine(output,name),FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(raw);
            var file=new DeferredFloatRawFile(kind,id,store?name:null,format=="rgba"?"rgba8":format+"-le",elements,raw.Length,Hash(raw)){Stored=store};report.Files.Add(file);return file;
        }
        static float[] Matrix(Matrix4x4 m)=>[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
        static DeferredFloatFrameState State(ForwardRenderer renderer)
        {
            var geometry=renderer.InspectDeferredGeometry();var lighting=renderer.InspectDeferredLighting();var guides=renderer.InspectDeferredGuides();var motion=renderer.InspectRenderMotion();
            return new(geometry.DrawRevision,lighting.Revision,lighting.SourceDrawRevision,guides.Revision,guides.SourceDrawRevision,motion?.Frames,motion?.Generation,
                renderer.InspectColorHistory().OrderBy(h=>h.Id,StringComparer.Ordinal).Select(h=>new DeferredFloatHistoryState(h.Id,h.Valid,h.Frames,h.Generation,h.ReadBuffer,h.WriteBuffer)).ToArray());
        }
        static bool SameFrame(DeferredFloatFrameState before,DeferredFloatFrameState after)=>before.GeometryRevision==after.GeometryRevision
            &&before.LightingRevision==after.LightingRevision&&before.LightingSourceDrawRevision==after.LightingSourceDrawRevision
            &&before.GuideRevision==after.GuideRevision&&before.GuideSourceDrawRevision==after.GuideSourceDrawRevision&&before.MotionFrames==after.MotionFrames
            &&before.MotionGeneration==after.MotionGeneration&&before.Histories.SequenceEqual(after.Histories);
    }
}

internal sealed record DeferredFloatRawFile(string Kind,string Id,string? File,string Format,int Elements,int Bytes,string Sha256)
{public bool Stored{get;init;}=true;}
internal sealed record DeferredFloatCpuReceipt(string Id,string File,string Sha256,string Layout,uint[] Bits);
internal sealed record DeferredFloatHistoryState(string Id,bool Valid,long Frames,long Generation,ulong ReadBuffer,ulong WriteBuffer);
internal sealed record DeferredFloatFrameState(long GeometryRevision,long LightingRevision,long LightingSourceDrawRevision,long GuideRevision,long GuideSourceDrawRevision,
    long? MotionFrames,long? MotionGeneration,DeferredFloatHistoryState[] Histories);
internal sealed class DeferredFloatEvidenceReport
{
    public string Status{get;set;}="failed";public string? Failure{get;set;}public string Runtime{get;set;}="";public int ProcessId{get;set;}public string WorkspaceDirectory{get;set;}="";
    public string? HostPath{get;set;}public string? HostSha256{get;set;}public string? BuildHash{get;set;}public string? AssetHash{get;set;}
    public string? PayloadSha256{get;set;}public int PayloadBytes{get;set;}public string? Device{get;set;}public int RenderWidth{get;set;}public int RenderHeight{get;set;}public int OutputWidth{get;set;}public int OutputHeight{get;set;}
    public int Tick{get;set;}public int GpuOnlyDrawInvocations{get;set;}public string? CaptureOrigin{get;set;}public string? DiagnosticStagingMode{get;set;}public ColorHistoryInitializationObservation? Initialization{get;set;}
    public bool CpuOnly{get;set;}public bool Presentation{get;set;}public bool HashOnly{get;set;}public int PayloadRenderWidth{get;set;}public int PayloadRenderHeight{get;set;}public bool AvxSupported{get;set;}public bool FmaSupported{get;set;}
    public string? CpuReceiptSha256{get;set;}public List<DeferredFloatCpuReceipt> CpuReceipts{get;set;}=[];public List<DeferredFloatCpuReceipt> RuntimeReferenceReceipts{get;set;}=[];public List<DeferredFloatRawFile> Files{get;set;}=[];public PipelineCheck[] Checks{get;set;}=[];
    public ForwardReadbackObservation? GpuOnlyReadback{get;set;}public DeferredFloatFrameState? BeforeDiagnostics{get;set;}public DeferredFloatFrameState? AfterDiagnostics{get;set;}
    public ForwardNativeResources? BeforeDiagnosticResources{get;set;}public ForwardNativeResources? AfterDiagnosticResources{get;set;}public ForwardNativeResources? Resources{get;set;}
    public bool DeviceDestroyed{get;set;}public int? DeviceWaitIdleResult{get;set;}
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DeferredFloatEvidenceReport))]
internal partial class DeferredFloatEvidenceJson:JsonSerializerContext;
