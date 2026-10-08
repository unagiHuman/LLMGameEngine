using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int ComputeReuseWidth=8,ComputeReuseHeight=4;
    private static readonly string[] ComputeReusePasses=["user-medium","user-sky","user-result"];
    private static readonly string[] ComputeReuseTensors=["user-buffer-medium","user-buffer-sky","user-buffer-result","user-buffer-witness"];
    private sealed record ComputeReuseDefinitions(RenderShaderDefinition Medium,RenderShaderDefinition Sky,RenderShaderDefinition Result,
        RenderShaderDefinition Color,RenderShaderParameter<ShaderFloat> Gain,RenderShaderParameter<ShaderFloat> Guard,
        RenderShaderParameter<ShaderFloat> Sun,RenderShaderParameter<ShaderFloat> Energy,RenderShaderParameter<ShaderFloat> Observer);

    // CPU-only mode still cooks public packages: resource eligibility and saved-schema checks exercise real package validation.
    private static int ComputeReuseRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var texture=ComputeReuseTexture();var cube=ComputeReuseCube();
            var dummy=new ColorPipelineBuilder();var medium=dummy.StorageBuffer("medium",new(ComputeReuseWidth,ComputeReuseHeight));
            var sky=dummy.StorageBuffer("sky",medium.Extent);var result=dummy.StorageBuffer("result",medium.Extent);
            var definitions=ComputeReuseDefinition(texture,cube,medium,sky,result);
            var packages=new[]{definitions.Medium,definitions.Sky,definitions.Result,definitions.Color}.Select(d=>cooker.Cook(d).Package).ToArray();
            ComputeReuseCpu(cooker,definitions,packages,texture,cube,output);
            if(gpu){ComputeReuseGpu(cooker,options["--shaders"],texture,cube,report,output);report.GpuStatus="passed";}
            Check("compute-reuse-scope",true,"Renderer-local opt-in retained Compute reuse with exact declared uniform/View inputs, immutable texture/Cube identity and completed producer generations. Shader Cook cache is separate; no asynchronous execution or persisted GPU result.");
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static Texture2DAsset ComputeReuseTexture(byte red=64)=>new(1,1,[red,128,192,255],TextureColorSpace.Data);
    private static TextureCubeAsset ComputeReuseCube(float red=4f)
    {
        var faces=new float[6][];for(int face=0;face<6;face++)faces[face]=[red,2f,3f,1f];return new(1,faces);
    }

    private static ComputeReuseDefinitions ComputeReuseDefinition(Texture2DAsset texture,TextureCubeAsset cube,
        RenderStorageBuffer medium,RenderStorageBuffer sky,RenderStorageBuffer result,float gain=.5f,float guard=1f)
    {
        var m=new RenderShaderBuilder(RenderShaderKind.Compute);var g=m.Graph;
        var gainParameter=m.Uniform("gain",gain);var guardParameter=m.Uniform("guard",guard);
        var uv=g.Input<ShaderFloat2>("uv");var tex=g.Sample(m.Texture("immutableTexture",texture),uv,g.Constant(0f));
        var cub=g.SampleCube(m.Cube("immutableCube",cube),g.Constant(Vector3.UnitY,ShaderSemantic.WorldDirection),g.Constant(0f));
        g.RegisterNative(new("reuseMediumValue",ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("tex",ShaderValueType.Float4),new("cub",ShaderValueType.Float4,ShaderSemantic.LinearColor),
                new("gain",ShaderValueType.Float),new("guard",ShaderValueType.Float)],
            "float4(uv.x+tex.x+cub.x,uv.y+tex.y+cub.y,uv.x*uv.y+tex.z+cub.z,1.0)*gain/(guard>=0.0?1.0:guard-guard)",
            [ShaderStage.Compute],["float32"]));
        var mediumDefinition=m.Build("reuseMedium",g.Call<ShaderFloat4>("reuseMediumValue",null,ShaderValue.From(uv),ShaderValue.From(tex),ShaderValue.From(cub),
            ShaderValue.From(gainParameter.Expression),ShaderValue.From(guardParameter.Expression)));

        var s=new RenderShaderBuilder(RenderShaderKind.Compute);var sg=s.Graph;
        var sun=s.Uniform("sunCosine",0f);var energy=s.Uniform("solarEnergy",1.5f);var observer=s.Uniform("observerHeight",12f);
        var sampled=sg.Sample(s.Buffer("medium",medium,TextureFilter.Nearest),sg.Input<ShaderFloat2>("uv"),sg.Constant(0f));
        sg.RegisterNative(new("reuseSkyValue",ShaderValueType.Float4,ShaderSemantic.None,
            [new("medium",ShaderValueType.Float4),new("sun",ShaderValueType.Float),new("energy",ShaderValueType.Float),new("height",ShaderValueType.Float),
                new("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "float4(medium.x*energy+sun,medium.y+height*0.01+eye.x*0.1,medium.z+eye.z*0.01,1.0)",[ShaderStage.Compute],["float32"]));
        var skyDefinition=s.Build("reuseSky",sg.Call<ShaderFloat4>("reuseSkyValue",null,ShaderValue.From(sampled),ShaderValue.From(sun.Expression),
            ShaderValue.From(energy.Expression),ShaderValue.From(observer.Expression),ShaderValue.From(RenderViewShader.Eye(sg))));
        var r=new RenderShaderBuilder(RenderShaderKind.Compute);var rg=r.Graph;
        var resultDefinition=r.Build("reuseResult",rg.Scale(rg.Sample(r.Buffer("source",sky,TextureFilter.Nearest),rg.Input<ShaderFloat2>("uv"),rg.Constant(0f)),rg.Constant(2f)));
        var c=new RenderShaderBuilder();var cg=c.Graph;
        var rgb=cg.Rgb(cg.Sample(c.Buffer("source",result,TextureFilter.Nearest),cg.Input<ShaderFloat2>("uv"),cg.Constant(0f)));
        var colorDefinition=c.Build("reuseColor",cg.Compose(VolumeFogShader.LinearRadiance(cg,rgb),cg.Constant(1f)));
        return new(mediumDefinition,skyDefinition,resultDefinition,colorDefinition,gainParameter,guardParameter,sun,energy,observer);
    }

    private static RenderColor ComputeReuseCompose(RenderAuthoringComposer c,Texture2DAsset texture,TextureCubeAsset cube,
        Action<ComputeReuseDefinitions> capture,float gain=.5f,float guard=1f)
    {
        var scene=c.Forward("scene","world","view");
        var medium=c.Resources.StorageBuffer("medium",new(ComputeReuseWidth,ComputeReuseHeight));var sky=c.Resources.StorageBuffer("sky",medium.Extent);
        var result=c.Resources.StorageBuffer("result",medium.Extent);var witness=c.Resources.StorageBuffer("witness",medium.Extent);
        var every=c.Resources.StorageBuffer("every",medium.Extent);
        var definitions=ComputeReuseDefinition(texture,cube,medium,sky,result,gain,guard);capture(definitions);
        c.Compute("medium",medium,definitions.Medium,RenderComputeUpdateMode.WhenInputsChange);
        c.Compute("sky",sky,definitions.Sky,RenderComputeUpdateMode.WhenInputsChange);
        c.Compute("result",result,definitions.Result,RenderComputeUpdateMode.WhenInputsChange);
        c.Compute("every",every,definitions.Medium); // Existing signature remains an actual dispatch every Draw.
        c.Resources.Copy("witness",result,witness);
        return c.Color("display",scene.Color,definitions.Color);
    }

    private static ColorPipelinePlan ComputeReusePlan(ComputeReuseDefinitions definitions,PostShaderPackage[] packages,
        IReadOnlyDictionary<string,ColorSampleBinding> immutable,RenderDeviceCapabilities caps,RenderComputeUpdateMode mode)
    {
        var b=new RenderTargetCompositionBuilder();var scene=b.Forward("scene","world","view");
        var medium=b.Colors.StorageBuffer("medium",new(ComputeReuseWidth,ComputeReuseHeight));var sky=b.Colors.StorageBuffer("sky",medium.Extent);
        var result=b.Colors.StorageBuffer("result",medium.Extent);
        b.Colors.Compute("medium",packages[0],medium,mode,definitions.Medium.Uniforms,immutable);
        b.Colors.Compute("sky",packages[1],sky,mode,definitions.Sky.Uniforms,new Dictionary<string,ColorSampleBinding>{{"medium",ColorSampleBinding.Buffer(medium,TextureFilter.Nearest)}});
        b.Colors.Compute("result",packages[2],result,mode,samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Buffer(sky,TextureFilter.Nearest)}});
        var color=b.Colors.Shader("display",scene.Color,packages[3],samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Buffer(result,TextureFilter.Nearest)}});
        return b.Compile(color,RenderTargetProfile.WindowsLight,caps);
    }

    private static void ComputeReuseCpu(ShaderDevelopmentCooker cooker,ComputeReuseDefinitions definitions,PostShaderPackage[] packages,
        Texture2DAsset texture,TextureCubeAsset cube,string output)
    {
        string texPath=Path.Combine(output,"immutable.ftx2"),cubePath=Path.Combine(output,"immutable.cub1");
        File.WriteAllBytes(texPath,ForwardTexturePayload.Encode(texture));File.WriteAllBytes(cubePath,CubePayload.Encode(cube));
        var immutable=new Dictionary<string,ColorSampleBinding>{{"immutableTexture",ColorSampleBinding.TextureFile(texPath)},{"immutableCube",ColorSampleBinding.CubeFile(cubePath)}};
        var caps=new RenderDeviceCapabilities("declared Cube fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,cubeSamplingSupported:true);
        var cached=ComputeReusePlan(definitions,packages,immutable,caps,RenderComputeUpdateMode.WhenInputsChange);
        var every=ComputeReusePlan(definitions,packages,immutable,caps,RenderComputeUpdateMode.EveryFrame);
        string json=ColorPipelineJson.Write(cached),everyJson=ColorPipelineJson.Write(every),path=Path.Combine(output,"reuse-plan.json");
        File.WriteAllText(path,json,new UTF8Encoding(false));var restored=ColorPipelineJson.Load(path);
        Check("compute-reuse-schema17-roundtrip",json.Contains("\"schemaVersion\": 17",StringComparison.Ordinal)&&ColorPipelineJson.Write(restored)==json
            &&restored.UsesComputeReuse&&restored.Inspect().Count(p=>p.UpdateMode==RenderComputeUpdateMode.WhenInputsChange)==3,
            "Canonical opt-in pass metadata, immutable assets, View and typed producer chain round trip together.");
        Check("compute-reuse-everyframe-old-encoding",everyJson.Contains("\"schemaVersion\": 16",StringComparison.Ordinal)&&!everyJson.Contains("updateMode",StringComparison.Ordinal)
            &&!every.UsesComputeReuse&&cached.Composition!.Identity!=every.Composition!.Identity,
            "Cube/View EveryFrame stays schema16 with no new field; opt-in reuse changes static composition identity.");
        void BadJson(string id,string text,string code){string bad=Path.Combine(output,id+".json");File.WriteAllText(bad,text,new UTF8Encoding(false));ComputeReuseReject(id,()=>ColorPipelineJson.Load(bad),code);}
        BadJson("compute-reuse-schema-downgrade",json.Replace("\"schemaVersion\": 17","\"schemaVersion\": 16",StringComparison.Ordinal),"COLOR_PLAN_JSON_FIELD");
        BadJson("compute-reuse-schema-required",everyJson.Replace("\"schemaVersion\": 16","\"schemaVersion\": 17",StringComparison.Ordinal),"RENDER_COMPUTE_REUSE_JSON_VERSION");
        BadJson("compute-reuse-json-numeric-enum",json.Replace("WhenInputsChange","1",StringComparison.Ordinal),"RENDER_COMPUTE_UPDATE_MODE");
        BadJson("compute-reuse-json-explicit-default",json.Replace("WhenInputsChange","EveryFrame",StringComparison.Ordinal),"RENDER_COMPUTE_UPDATE_MODE");
        var recompiled=RenderTargetCompositionBuilder.Recompile(cached,RenderTargetProfile.WindowsStandard,caps);
        Check("compute-reuse-recompile-retains-policy",recompiled.Inspect().Where(p=>p.Kind=="compute").All(p=>p.UpdateMode==RenderComputeUpdateMode.WhenInputsChange),"Target/profile recompilation preserves authored reuse policy and its dependency topology.");
        var legacy=cooker.Cook(GeneralDataProgram(),RenderShaderKind.Compute).Package;
        var old=new ColorPipelineBuilder();old.Compute("legacy",legacy,old.StorageBuffer("legacy",new(2,2)),new Dictionary<string,float[]>{{"gain",[1f]}});
        string oldJson=ColorPipelineJson.Write(old.Build(old.ToneMap("tone",old.SceneColor)));string oldPath=Path.Combine(output,"legacy-plan.json");File.WriteAllText(oldPath,oldJson);
        Check("compute-reuse-legacy-schema5",oldJson.Contains("\"schemaVersion\": 5",StringComparison.Ordinal)&&!oldJson.Contains("updateMode",StringComparison.Ordinal)
            &&ColorPipelineJson.Write(ColorPipelineJson.Load(oldPath))==oldJson,"Old cube-free numerical Compute writer/reader bytes remain schema5.");
        var transient=new ColorPipelineBuilder();ComputeReuseReject("compute-reuse-transient-output",()=>transient.Compute("cached",packages[0],
            transient.StorageBuffer("out",new(2,2),lifetime:RenderResourceLifetime.FrameTransient),RenderComputeUpdateMode.WhenInputsChange,definitions.Medium.Uniforms,immutable),"RENDER_COMPUTE_REUSE_RETAINED_REQUIRED");
        foreach(string sourceKind in new[]{"every-frame","copy","frame-transient","history"})
        {
            var b=new ColorPipelineBuilder();var source=b.StorageBuffer("source",new(2,2),lifetime:sourceKind=="frame-transient"?RenderResourceLifetime.FrameTransient:RenderResourceLifetime.Retained);
            b.Compute("producer",legacy,source,new Dictionary<string,float[]>{{"gain",[1f]}});
            ColorSampleBinding binding=ColorSampleBinding.Buffer(source);
            if(sourceKind=="copy"){var copied=b.StorageBuffer("copied",source.Extent);b.Copy("copy",source,copied);binding=ColorSampleBinding.Buffer(copied);}
            if(sourceKind=="history")binding=ColorSampleBinding.NumericHistory(b.NumericHistory("old"));
            var dest=b.StorageBuffer("dest",source.Extent);var bindings=new Dictionary<string,ColorSampleBinding>{{"source",binding}};
            ComputeReuseReject("compute-reuse-reject-"+sourceKind,()=>b.Compute("cached",packages[2],dest,RenderComputeUpdateMode.WhenInputsChange,samples:bindings),"RENDER_COMPUTE_REUSE_FRAME_RESOURCE");
        }
        foreach(string sourceKind in new[]{"depth","color","image","motion","shadow"})
        {
            var b=new ColorPipelineBuilder();var s=new RenderShaderBuilder(RenderShaderKind.Compute);var g=s.Graph;var uv=g.Input<ShaderFloat2>("uv");ShaderExpr<ShaderFloat4> data;
            if(sourceKind=="depth")data=g.Compose(g.Broadcast(g.SampleDepth(s.Depth("frame",b.SceneDepth),uv)),g.Constant(1f));
            else if(sourceKind=="motion")
            {
                var motion=RenderMotionShader.Sample(g,s.Motion("frame",b.SceneMotion),uv);
                data=g.Compose(g.Broadcast(motion.PreviousDeviceDepth),g.Constant(1f));
            }
            else if(sourceKind=="shadow")
            {
                var shadow=new RenderDirectionalShadow("sun","world",RenderLight.Directional("sun-light",-Vector3.UnitZ,Vector3.One,1f,true),Matrix4x4.Identity,16);
                var visibility=g.ShadowVisibility(s.Shadow("frame",shadow),g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
                data=g.Compose(g.Broadcast(visibility),g.Constant(1f));
            }
            else
            {
                ShaderSampled2D sampled;
                if(sourceKind=="image")
                {
                    var source=b.StorageBuffer("source",new(2,2));b.Compute("producer",legacy,source,new Dictionary<string,float[]>{{"gain",[1f]}});
                    sampled=s.Image("frame",b.Image("image",source));
                }
                else sampled=s.Color("frame",b.SceneColor);
                var value=g.Sample(sampled,uv,g.Constant(0f));data=sourceKind=="image"?value:AtmosphereProbeNumeric(g,value);
            }
            var definition=s.Build("reuseFrame"+sourceKind,data);var package=cooker.Cook(definition).Package;var dest=b.StorageBuffer("dest",new(2,2));
            ComputeReuseReject("compute-reuse-reject-"+sourceKind,()=>b.Compute("cached",package,dest,RenderComputeUpdateMode.WhenInputsChange,definition.Uniforms,definition.Samples),"RENDER_COMPUTE_REUSE_FRAME_RESOURCE");
        }
    }

    private static void ComputeReuseReject(string id,Action action,string code)
    {
        try{action();}catch(RenderContractException error){Check(id,error.Code.StartsWith(code,StringComparison.Ordinal),error.Code);return;}
        throw new RenderContractException("VERIFY_COMPUTE_REUSE_REJECTION_"+id);
    }

    private static float[] ComputeReuseMediumExpected(Texture2DAsset texture,TextureCubeAsset cube,float gain)
    {
        var values=new float[ComputeReuseWidth*ComputeReuseHeight*4];var t=texture.Sample(Vector2.Zero);var c=cube.Sample(Vector3.UnitY,0f);
        for(int y=0;y<ComputeReuseHeight;y++)for(int x=0;x<ComputeReuseWidth;x++)
        {
            float u=(x+.5f)/ComputeReuseWidth,v=(y+.5f)/ComputeReuseHeight;int i=(y*ComputeReuseWidth+x)*4;
            values[i]=(u+t.X+c.X)*gain;values[i+1]=(v+t.Y+c.Y)*gain;values[i+2]=(u*v+t.Z+c.Z)*gain;values[i+3]=gain;
        }
        return values;
    }
    private static float[] ComputeReuseSkyExpected(float[] medium,Vector3 eye,float sun,float energy,float observer)
    {
        var values=new float[medium.Length];for(int i=0;i<values.Length;i+=4)
        {values[i]=medium[i]*energy+sun;values[i+1]=medium[i+1]+observer*.01f+eye.X*.1f;values[i+2]=medium[i+2]+eye.Z*.01f;values[i+3]=1f;}return values;
    }
    private static void ComputeReuseClose(string id,float[] expected,float[] actual)
    {
        float max=expected.Length==actual.Length?expected.Zip(actual,(a,b)=>MathF.Abs(a-b)).Max():float.PositiveInfinity;
        Check(id,actual.All(float.IsFinite)&&max<=.00002f,"Declared absolute f32 tolerance 0.00002; all texels/components max="+max.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
    }
    private static bool ComputeReuseBits(float[] a,float[] b)=>MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static bool ComputeReuseSame(RenderComputeReuseObservation[] before,RenderComputeReuseObservation[] after)
        =>before.Length==after.Length&&before.Zip(after,(a,b)=>a.PassId==b.PassId&&a.Output==b.Output&&a.UpdateMode==b.UpdateMode&&a.Valid==b.Valid
            &&a.Generation==b.Generation&&a.Executions==b.Executions&&a.Reuses==b.Reuses&&a.LastReason==b.LastReason
            &&a.ImmutableInputsSha256==b.ImmutableInputsSha256&&a.ViewUniformFloats==b.ViewUniformFloats&&a.ProducerPasses.SequenceEqual(b.ProducerPasses)).All(v=>v);
    private static void ComputeReuseTransition(string id,RenderComputeReuseObservation[] before,RenderComputeReuseObservation[] after,params string[] changed)
    {
        bool valid=after.Length==3&&after.All(s=>s.Valid&&s.UpdateMode==RenderComputeUpdateMode.WhenInputsChange);
        foreach(var previous in before)
        {
            var next=after.Single(s=>s.PassId==previous.PassId);bool execute=changed.Contains(previous.PassId,StringComparer.Ordinal);
            valid&=next.Generation==previous.Generation+(execute?1:0)&&next.Executions==previous.Executions+(execute?1:0)&&next.Reuses==previous.Reuses+(execute?0:1);
        }
        Check(id,valid,"Executed: "+string.Join(',',changed)+"; completed generation/execution/reuse counters match this frame exactly.");
    }
    private static void ComputeReuseOracles(string id,PipelineDevelopmentSession session,Texture2DAsset texture,TextureCubeAsset cube,
        float gain,ForwardCamera camera,float sun,float energy,float observer)
    {
        var medium=ComputeReuseMediumExpected(texture,cube,gain);var sky=ComputeReuseSkyExpected(medium,camera.Eye,sun,energy,observer);var result=sky.Select(v=>v*2f).ToArray();
        ComputeReuseClose(id+"-medium",medium,session.ReadPipelineTensor(ComputeReuseTensors[0]));
        ComputeReuseClose(id+"-sky",sky,session.ReadPipelineTensor(ComputeReuseTensors[1]));
        ComputeReuseClose(id+"-result",result,session.ReadPipelineTensor(ComputeReuseTensors[2]));
        Check(id+"-copy-exact",ComputeReuseBits(session.ReadPipelineTensor(ComputeReuseTensors[2]),session.ReadPipelineTensor(ComputeReuseTensors[3])),"Every-frame Copy consumes the completed or newly generated retained numerical result without stale bytes.");
    }

    private static void ComputeReuseGpu(ShaderDevelopmentCooker cooker,string shaders,Texture2DAsset texture,TextureCubeAsset cube,
        PipelineReport report,string output)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(AtmosphereWidth,AtmosphereHeight,AtmosphereWidth,AtmosphereHeight);
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var job=new RenderAuthoringJob(cooker);
        var scene=AtmosphereScene(report.BuildHash);var input=scene.ToForwardFrameInput();
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;ComputeReuseDefinitions? definitions=null;
        try
        {
            var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ComputeReuseCompose(c,texture,cube,d=>definitions=d),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied,report);Check("compute-reuse-public-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Three retained cached Compute producers, one EveryFrame producer and a Color/Copy consumer applied.");
            var frame=applied.Application!.Frame!;var initial=session.InspectComputeReuse();
            Check("compute-reuse-cold-chain-once",initial.Length==3&&initial.All(s=>s.Valid&&s.Generation==1&&s.Executions==1&&s.Reuses==0)
                &&initial.Single(s=>s.PassId=="user-medium").ViewUniformFloats==0&&initial.Single(s=>s.PassId=="user-sky").ViewUniformFloats==44
                &&initial.Single(s=>s.PassId=="user-sky").ProducerPasses.SequenceEqual(new[]{"user-medium"})
                &&initial.Single(s=>s.PassId=="user-result").ProducerPasses.SequenceEqual(new[]{"user-sky"}),
                "Initial producer generation is visible to both downstream keys in the same submitted frame; medium is frame independent, sky uses actual runtime View payload.");
            float gain=.5f,sun=0f,energy=1.5f,observer=12f;
            ComputeReuseOracles("compute-reuse-cold",session,texture,cube,gain,input.Scene.Camera,sun,energy,observer);
            SaveCompositionCapture("compute-reuse-cold",frame,report,output);
            int cooks=cooker.CookCount;long created=session.Resources().Created;
            var before=initial;var draw=session.Draw(input);var after=session.InspectComputeReuse();ComputeReuseTransition("compute-reuse-unchanged",before,after);
            Check("compute-reuse-ordinary-no-transfer",draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&session.Resources().Created==created,
                "Reuse, Copy and Color run with no mapped image/numerical bytes and no new native resource.");
            var warm=session.Capture(input);ComputeReuseTransition("compute-reuse-capture-reuses",after,session.InspectComputeReuse());
            Check("compute-reuse-current-execution-inspect",ComputeReusePasses.All(id=>warm.Graph.Passes.Single(p=>p.Id==id) is{SourceSymbol:"ForwardRenderer.ReuseComputeResult",ShaderSha256:""})
                &&warm.Graph.Passes.Single(p=>p.Id=="user-every").ShaderSha256.Length==64
                &&ComputeReusePasses.All(id=>warm.ExecutedBarriers.Any(b=>b.Plan.BeforePass==id&&b.Execution=="vkCmdPipelineBarrier-compute-reuse"))
                &&warm.GpuTimestamps.Count(t=>ComputeReusePasses.Contains(t.PassId,StringComparer.Ordinal))==3
                &&warm.GpuTimestamps.Where(t=>ComputeReusePasses.Contains(t.PassId,StringComparer.Ordinal)).All(t=>t.QueryResult==0&&t.StartTicks.HasValue&&t.EndTicks.HasValue),
                "Reuse markers report no shader dispatch and current-frame timestamps/barriers; legacy EveryFrame still reports its real shader hash.");
            ComputeReuseOracles("compute-reuse-warm",session,texture,cube,gain,input.Scene.Camera,sun,energy,observer);
            void UpdateSky(string id,RenderShaderDefinition next)
            {
                var previous=session.InspectComputeReuse();session.SetParameters(session.Revision,"sky",next);definitions=definitions! with{Sky=next};
                _=session.Draw(input);ComputeReuseTransition(id,previous,session.InspectComputeReuse(),"user-sky","user-result");
                ComputeReuseOracles(id,session,texture,cube,gain,input.Scene.Camera,sun,energy,observer);
            }
            sun=.25f;UpdateSky("compute-reuse-sun",definitions!.Sky.WithParameter(definitions.Sun,sun));
            energy=2.25f;UpdateSky("compute-reuse-energy",definitions!.Sky.WithParameter(definitions.Energy,energy));
            observer=42f;UpdateSky("compute-reuse-observer",definitions!.Sky.WithParameter(definitions.Observer,observer));
            before=session.InspectComputeReuse();session.SetParameters(session.Revision,"sky",definitions!.Sky);_=session.Draw(input);
            ComputeReuseTransition("compute-reuse-identical-typed-values",before,session.InspectComputeReuse());
            before=session.InspectComputeReuse();session.SetParameters(session.Revision,"medium",definitions.Medium.WithParameter(definitions.Guard,2f));
            session.SetParameters(session.Revision,"medium",definitions.Medium);_=session.Draw(input);
            ComputeReuseTransition("compute-reuse-final-value-restored",before,session.InspectComputeReuse());
            sun=0f;UpdateSky("compute-reuse-positive-zero",definitions.Sky.WithParameter(definitions.Sun,sun));
            sun=BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));UpdateSky("compute-reuse-negative-zero-bits",definitions!.Sky.WithParameter(definitions.Sun,sun));
            gain=.75f;before=session.InspectComputeReuse();var newMedium=definitions!.Medium.WithParameter(definitions.Gain,gain);
            session.SetParameters(session.Revision,"medium",newMedium);definitions=definitions with{Medium=newMedium};_=session.Draw(input);
            ComputeReuseTransition("compute-reuse-propagates-upstream",before,session.InspectComputeReuse(),ComputeReusePasses);
            ComputeReuseOracles("compute-reuse-upstream",session,texture,cube,gain,input.Scene.Camera,sun,energy,observer);
            before=session.InspectComputeReuse();var camera=input.Scene.Camera;var eye=camera.Eye+new Vector3(.75f,.25f,.5f);
            var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3f,(float)AtmosphereWidth/AtmosphereHeight,.1f,10f);projection.M22=-projection.M22;
            camera=camera with{Eye=eye,ViewDirection=Vector3.Normalize(eye),ViewProjection=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*projection};
            input=input with{Scene=input.Scene with{Camera=camera}};_=session.Draw(input);
            ComputeReuseTransition("compute-reuse-actual-view-change",before,session.InspectComputeReuse(),"user-sky","user-result");
            ComputeReuseOracles("compute-reuse-view",session,texture,cube,gain,camera,sun,energy,observer);
            before=session.InspectComputeReuse();input=input with{Binding=input.Binding with{Tick=input.Binding.Tick+1},Scene=input.Scene with{Camera=camera with{Exposure=1.1f}}};
            _=session.Draw(input);ComputeReuseTransition("compute-reuse-frame-light-value-independent",before,session.InspectComputeReuse());
            before=session.InspectComputeReuse();var invalidInput=input with{Scene=input.Scene with{Camera=input.Scene.Camera with{ViewProjection=default}}};
            Reject("compute-reuse-invalid-view-rejected",()=>session.Draw(invalidInput));
            Check("compute-reuse-invalid-frame-keeps-generation",ComputeReuseSame(before,session.InspectComputeReuse()),"Early malformed View rejection leaves the completed owner cache and counters intact.");
            session.ResetComputeReuse("focused-reset");Check("compute-reuse-reset-invalidates",session.InspectComputeReuse().All(s=>!s.Valid&&s.LastReason=="reset:focused-reset"),"Explicit same-owner reset invalidates derived results after prior GPU work completes.");
            _=session.Draw(input);ComputeReuseTransition("compute-reuse-reset-regenerates",before,session.InspectComputeReuse(),ComputeReusePasses);
            Check("compute-reuse-updates-no-cook-native",cooker.CookCount==cooks&&session.Resources().Created==created,"Uniform, runtime View, exact-bit change and reset never recook shaders or create native resources.");
            var latest=session.Capture(input);var tensors=ComputeReuseTensors.ToDictionary(r=>r,session.ReadPipelineTensor,StringComparer.Ordinal);
            foreach(var tensor in tensors)File.WriteAllBytes(Path.Combine(output,tensor.Key+".f32"),MemoryMarshal.AsBytes(tensor.Value.AsSpan()).ToArray());
            byte[] payload=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"compute-reuse.dpv"),payload);var owned=DevelopmentPipelinePackage.Load(payload);
            Check("compute-reuse-owned-schema17-budget",payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&payload.AsSpan(0,4).SequenceEqual("DPV6"u8)
                &&owned.ColorPipeline!.UsesComputeReuse&&owned.ColorPipeline.Inspect().Count(p=>p.UpdateMode==RenderComputeUpdateMode.WhenInputsChange)==3,
                "Only declaration/products/current uniform values are saved; GPU results stay renderer-local. Existing compressed 512KiB closure: "+payload.Length+" bytes.");
            long revision=session.Revision;before=session.InspectComputeReuse();
            var invalid=job.TryApply(session,revision,scene,"world",settings,effects,c=>ComputeReuseCompose(c,texture,cube,_=>{},gain,-1f),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(invalid,report);Check("compute-reuse-invalid-candidate-old-warm",!invalid.Applied&&invalid.Application?.CandidateTeardown is{Live:0,AllocationBytes:0}
                &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(payload)&&ComputeReuseSame(before,session.InspectComputeReuse())
                &&session.Capture(input).ColorRgba.SequenceEqual(latest.ColorRgba)&&tensors.All(t=>ComputeReuseBits(t.Value,session.ReadPipelineTensor(t.Key))),
                "A fresh owner executes non-finite cached output before acceptance; rejection reclaims candidate and preserves old completed cache/Revision/owned values: "+(invalid.Diagnostics.FirstOrDefault()?.Code??"missing"));
            string cookPath=Path.GetFullPath(Path.Combine(output,"cook")),detached=Path.GetFullPath(Path.Combine(output,"cook-detached"));
            string prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(output))+Path.DirectorySeparatorChar;
            if(!cookPath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||!detached.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new RenderContractException("VERIFY_COMPUTE_REUSE_COOK_PATH");
            Directory.Move(cookPath,detached);
            try
            {
                using var restored=owned.CreateRenderer();try
                {
                    Check("compute-reuse-owned-starts-cold",restored.InspectComputeReuse().All(s=>!s.Valid&&s.Generation==0&&s.Executions==0&&s.Reuses==0),"Restored owner has no serialized valid generation or stale GPU table.");
                    var cold=restored.CapturePipeline(input);var coldStates=restored.InspectComputeReuse();
                    Check("compute-reuse-owned-regenerates-exact",cold.ColorRgba.SequenceEqual(latest.ColorRgba)&&coldStates.All(s=>s.Valid&&s.Generation==1&&s.Executions==1)
                        &&tensors.All(t=>ComputeReuseBits(t.Value,restored.ReadPipelineTensor(t.Key)))&&cooker.CookCount==cooks,
                        "Detached Cook folders: owned cold recomputation reproduces every tensor bit and pixel from latest parameters and runtime View.");
                    var restoredDraw=restored.DrawPipeline(input);ComputeReuseTransition("compute-reuse-owned-warm-skips",coldStates,restored.InspectComputeReuse());
                    Check("compute-reuse-owned-ordinary-no-transfer",restoredDraw.ColorRgba.Length==0&&restored.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Owned warm ordinary Draw transfers no image or numeric bytes.");
                }
                finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
            }
            finally{Directory.Move(detached,cookPath);}
            var changedTexture=ComputeReuseTexture(96);var changedCube=ComputeReuseCube(5f);var previousHash=session.InspectComputeReuse().Single(s=>s.PassId=="user-medium").ImmutableInputsSha256;
            var replacement=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ComputeReuseCompose(c,changedTexture,changedCube,_=>{}),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(replacement,report);Check("compute-reuse-immutable-assets-new-owner",replacement.Applied&&session.InspectComputeReuse().All(s=>s.Generation==1&&s.Executions==1&&s.Reuses==0)
                &&session.InspectComputeReuse().Single(s=>s.PassId=="user-medium").ImmutableInputsSha256!=previousHash&&cooker.CookCount==cooks,
                "New immutable Texture/Cube contents have a distinct dependency identity; replacement begins cold with no shader recook.");
            ComputeReuseOracles("compute-reuse-replaced-assets",session,changedTexture,changedCube,.5f,scene.ToForwardFrameInput().Scene.Camera,0f,1.5f,12f);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("compute-reuse-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Successful owners and rejected non-finite candidate reclaim every tracked native allocation.");
    }
}
