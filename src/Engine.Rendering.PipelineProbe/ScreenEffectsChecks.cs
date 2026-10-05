using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int SfxWidth=64,SfxHeight=48;
    private static ForwardCamera SfxCamera(bool perspective=false)
    {
        var eye=new Vector3(0,0,4);var projection=perspective
            ?Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,4f/3,.1f,10)
            :Matrix4x4.CreateOrthographic(4,3,.1f,10);
        projection.M22=-projection.M22;
        return ForwardCamera.Patch with{ViewProjection=Matrix4x4.CreateLookAt(eye,Vector3.Zero,Vector3.UnitY)*projection,Eye=eye,Orthographic=!perspective};
    }
    private static RenderShaderDefinition SfxMaterial(bool mirror=false,bool target=false)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var s=b.MaterialSurface();
        var n=mirror?Vector3.Normalize(new Vector3(.55f,0,.835f)):Vector3.UnitZ;
        return b.BuildSurface(target?"redTarget":"screenPlane",s with{Normal=b.Graph.Constant(n,ShaderSemantic.WorldNormal),
            Roughness=b.Graph.Constant(.08f),LightingRadiance=b.Graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),
            Emission=b.Graph.Constant(target?new Vector3(2,.04f,.02f):new Vector3(.15f,.2f,.25f),ShaderSemantic.LinearColor)});
    }
    private static RenderSceneFrame SfxScene(string hash,bool mirror=false,bool target=true,bool perspective=false,bool owned=false)
    {
        var input=Input(hash);var b=new RenderSceneBuilder();b.AddMesh(ForwardGeometry.Quad());
        b.AddMaterial(input.Scene.Materials[0] with{Id="plane",ProgramBinding=owned?null:SfxMaterial(mirror).MaterialBinding("plane")});
        b.AddMaterial(input.Scene.Materials[0] with{Id="target",ProgramBinding=owned?null:SfxMaterial(target:true).MaterialBinding("target")});
        b.AddInstance("plane","quad","plane",Matrix4x4.CreateScale(1.4f,1.8f,1)*Matrix4x4.CreateTranslation(-.6f,0,0),1,false);
        if(target)b.AddInstance("target","quad","target",Matrix4x4.CreateScale(.65f,1.0f,1)*Matrix4x4.CreateTranslation(.5f,0,.4f),2,false);
        return b.AddCamera("view",SfxCamera(perspective)).BuildFrame(input.Binding,"view",shadowEnabled:false);
    }
    private sealed class SfxDefinitions
    {
        internal RenderShaderDefinition Ao=null!,Ssr=null!;
        internal RenderShaderParameter<ShaderFloat> Radius=null!,Thickness=null!;
    }
    private static RenderColor SfxCompose(RenderAuthoringComposer c,bool mirror,SfxDefinitions definitions,float radius=.8f,float thickness=.08f)
    {
        c.Material("plane",SfxMaterial(mirror));c.Material("target",SfxMaterial(target:true));
        var scene=c.Forward("scene","world","view");
        var aoBuffer=c.Resources.StorageBuffer("ao",new(SfxWidth,SfxHeight));
        var ao=new RenderShaderBuilder(RenderShaderKind.Compute);definitions.Radius=ao.Uniform("radius",radius);var bias=ao.Uniform("bias",.02f);
        var visibility=ScreenSpaceAmbientOcclusion.Visibility(ao.Graph,ao.Depth("depth",scene.Depth),ao.Normal("normal",scene.Normal),definitions.Radius.Expression,bias.Expression,16);
        definitions.Ao=ao.Build("ambientVisibility",ao.Graph.Compose(ao.Graph.Broadcast(visibility),ao.Graph.Constant(1f)));c.Compute("ao",aoBuffer,definitions.Ao);
        var reflectionBuffer=c.Resources.StorageBuffer("reflection",new(SfxWidth,SfxHeight));
        var ssr=new RenderShaderBuilder(RenderShaderKind.Compute);definitions.Thickness=ssr.Uniform("thickness",thickness);
        var reflection=ScreenSpaceReflection.Trace(ssr.Graph,ssr.Color("sceneColor",scene.Color),ssr.Depth("depth",scene.Depth),ssr.Normal("normal",scene.Normal),ssr.Roughness("roughness",scene.Roughness),
            ssr.Uniform("maxDistance",2.4f).Expression,definitions.Thickness.Expression,ssr.Uniform("maxRoughness",.5f).Expression,32);
        ssr.Graph.RegisterNative(new("packReflection",ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("distance",ShaderValueType.Float),new("confidence",ShaderValueType.Float)],"float4(uv,distance,confidence)",[ShaderStage.Compute],[]));
        definitions.Ssr=ssr.Build("screenReflection",ssr.Graph.Call<ShaderFloat4>("packReflection",null,ShaderValue.From(reflection.HitUv),ShaderValue.From(reflection.HitDistance),ShaderValue.From(reflection.Confidence)));
        c.Compute("reflection",reflectionBuffer,definitions.Ssr);
        var fields=new RenderShaderBuilder(RenderShaderKind.Compute);var uv=fields.Graph.Input<ShaderFloat2>("uv");
        var depth=fields.Graph.SampleDepth(fields.Depth("depth",scene.Depth),uv);var normal=fields.Graph.SampleNormal(fields.Normal("normal",scene.Normal),uv);
        fields.Graph.RegisterNative(new("packFields",ShaderValueType.Float4,ShaderSemantic.None,[new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("d",ShaderValueType.Float)],"float4(n,d)",[ShaderStage.Compute],[]));
        c.Compute("fields",c.Resources.StorageBuffer("fields",new(SfxWidth,SfxHeight)),fields.Build("surfaceFields",fields.Graph.Call<ShaderFloat4>("packFields",null,ShaderValue.From(normal),ShaderValue.From(depth))));
        var view=new RenderShaderBuilder(RenderShaderKind.Compute);var vu=view.Graph.Input<ShaderFloat2>("uv");var vd=view.Graph.SampleDepth(view.Depth("depth",scene.Depth),vu);
        var reconstructed=RenderViewShader.Reconstruct(view.Graph,RenderViewShader.TexelUv(view.Graph,vu),vd);var projected=RenderViewShader.Project(view.Graph,reconstructed.WorldPosition);
        view.Graph.RegisterNative(new("packView",ShaderValueType.Float4,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("depth",ShaderValueType.Float),new("valid",ShaderValueType.Bool)],"float4(uv,depth,valid?1.0:0.0)",[ShaderStage.Compute],[]));
        var viewResult=view.Graph.Call<ShaderFloat4>("packView",null,ShaderValue.From(projected.Uv),ShaderValue.From(projected.DeviceDepth),ShaderValue.From(reconstructed.Valid));
        c.Compute("view",c.Resources.StorageBuffer("view",new(17,13)),view.Build("coordinateRoundTrip",view.Graph.Select(reconstructed.Valid,viewResult,view.Graph.Constant(Vector4.Zero))));
        var composite=new RenderShaderBuilder();var g=composite.Graph;var cu=g.Input<ShaderFloat2>("uv");var original=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var a=g.Sample(composite.Buffer("aoData",aoBuffer),cu,g.Constant(0f));var r=g.Sample(composite.Buffer("reflectionData",reflectionBuffer),cu,g.Constant(0f));
        g.RegisterNative(new("readX",ShaderValueType.Float,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.x",[ShaderStage.Compute],[]));
        g.RegisterNative(new("readConfidence",ShaderValueType.Float,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.w",[ShaderStage.Compute],[]));
        g.RegisterNative(new("readHitUv",ShaderValueType.Float2,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.xy",[ShaderStage.Compute],[]));
        var v=g.Call<ShaderFloat>("readX",null,ShaderValue.From(a));var confidence=g.Call<ShaderFloat>("readConfidence",null,ShaderValue.From(r));var hitUv=g.Call<ShaderFloat2>("readHitUv",null,ShaderValue.From(r));
        var hitColor=g.Rgb(g.Sample(composite.Color("unreflectedScene",scene.Color),hitUv,g.Constant(0f)));
        var hit=g.Less(g.Constant(0f),confidence);var reflectionResult=new ShaderScreenReflection(g.Select(hit,hitColor,g.Constant(Vector3.Zero,ShaderSemantic.LinearColor)),hit,confidence,hitUv,g.Constant(0f));
        var shaded=ScreenSpaceAmbientOcclusion.Apply(g,original,v,composite.Uniform("aoStrength",mirror?0f:1f).Expression);
        return c.Color("composite",scene.Color,composite.Build("screenComposite",ScreenSpaceReflection.Add(g,shaded,reflectionResult,composite.Uniform("reflectionStrength",mirror?.6f:0f).Expression)));
    }
    private static int ScreenEffectsRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Checks.AddRange(RenderViewCoordinateApiChecks.Run());ScreenEffectsCpu();var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            if(gpu){ScreenEffectsGpu(options["--shaders"],output,report,cooker,job);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void ScreenEffectsCpu()
    {
        var g=new ShaderGraphBuilder();var d=g.Depth2D("d");var n=g.Normal2D("n");var radius=g.Constant(.5f);var bias=g.Constant(.01f);
        var ao=ScreenSpaceAmbientOcclusion.Visibility(g,d,n,radius,bias,8);var p=g.Build("ao",g.Compose(g.Broadcast(ao),g.Constant(1f)));
        Check("screen-effect-public-ao-generation",ComputeShaderAuthoring.Generate(p).Success&&p.IrSchemaVersion==9,"Public typed AO uses camera coordinates and owned schema9 IR.");
        void Rejection(string name,Action action){try{action();}catch(RenderContractException e){Check(name,true,e.Code);return;}catch(ShaderBuildException e){Check(name,true,e.Diagnostic.Code);return;}throw new RenderContractException("VERIFY_REJECTION_"+name);}
        Rejection("screen-effect-ao-budget",()=>ScreenSpaceAmbientOcclusion.Visibility(new(),d,n,radius,bias,33));
        Rejection("screen-effect-ssr-budget",()=>ScreenSpaceReflection.Trace(new(),d,d,n,d,radius,bias,radius,65));
        var other=new ShaderGraphBuilder();Rejection("screen-effect-graph-owner",()=>RenderViewShader.Project(other,g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition)));
        var camera=SfxCamera();var view=RenderViewInputs.Create(camera);var point=new Vector3(.3f,-.2f,.4f);var projected=view.Project(point);var sample=view.Sample(projected.Uv,projected.DeviceDepth);
        Check("screen-effect-camera-analytic-roundtrip",projected.Valid&&Vector3.Distance(sample.WorldPosition,point)<.00001f,"Real orthographic Vulkan camera coordinates round-trip world position.");
        Check("screen-effect-orthographic-incident",Vector3.Distance(view.IncidentDirection(new(1,1,0)),-Vector3.UnitZ)<1e-7f,"Parallel view rays remain constant away from the image center.");
        var perspective=RenderViewInputs.Create(SfxCamera(true));projected=perspective.Project(point);sample=perspective.Sample(projected.Uv,projected.DeviceDepth);
        Check("screen-effect-perspective-roundtrip",projected.Valid&&Vector3.Distance(sample.WorldPosition,point)<.0001f,"Perspective division is inverse to the original VP, preserving Vulkan device depth.");
        Check("screen-effect-project-validity",!view.Project(new(9,0,0)).Valid&&!view.Project(new(0,0,5)).Valid&&!view.Sample(Vector2.Zero,1).SurfaceValid,"Off-screen, behind-camera and background are explicit invalid results.");
        Check("screen-effect-nearest-center",RenderViewInputs.TexelUv(new(.1f,.2f),64,48)==new Vector2(6.5f/64,9.5f/48),"Depth nearest/clamp reconstruction uses the actual selected texel center.");
    }
    private static void ScreenEffectsGpu(string shaders,string output,PipelineReport report,ShaderDevelopmentCooker cooker,RenderAuthoringJob job)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(SfxWidth,SfxHeight,SfxWidth,SfxHeight);using var session=job.CreateSession(paths,settings,effects);
        report.Device=session.DeviceInfo;
        var definitions=new SfxDefinitions();var scene=SfxScene(report.BuildHash);var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>SfxCompose(c,false,definitions),RenderTargetProfile.WindowsLight);
        Check("screen-effects-gpu-apply",result.Applied,result.Diagnostics.FirstOrDefault()?.Code??"Applied");if(result.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
        var frame=session.Capture(scene.ToForwardFrameInput());var fields=session.ReadPipelineTensor("user-buffer-fields");var ao=session.ReadPipelineTensor("user-buffer-ao");
        float[] expected=AoOracle(fields,SfxCamera(),.8f,.02f,16);Close("screen-ao-independent-world-oracle",expected,ao);
        Check("screen-ao-occlusion-and-background",ao.Where((_,i)=>i%4==0).Min()<.995f&&ao.Where((_,i)=>i%4==0).Max()==1f,"Nearby visible geometry reduces visibility; background remains open.");
        PngCapture.Write(Path.Combine(output,"ao.png"),frame.ColorRgba,SfxWidth,SfxHeight);
        var flat=SfxScene(report.BuildHash,target:false);_=session.Capture(flat.ToForwardFrameInput());var flatAo=session.ReadPipelineTensor("user-buffer-ao");
        Check("screen-ao-flat-surface-open",flatAo.Where((_,i)=>i%4==0).All(v=>MathF.Abs(v-1)<.0001f),"A geometrically flat surface does not occlude itself.");
        foreach(bool perspective in new[]{false,true})
        {
            var changed=SfxScene(report.BuildHash,perspective:perspective);_=session.Capture(changed.ToForwardFrameInput());var viewFields=session.ReadPipelineTensor("user-buffer-fields");var coordinates=session.ReadPipelineTensor("user-buffer-view");
            ViewCoordinatesOracle(viewFields,coordinates,"screen-view-gpu-roundtrip-"+perspective);
        }
        scene=SfxScene(report.BuildHash,true);definitions=new();result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>SfxCompose(c,true,definitions),RenderTargetProfile.WindowsLight);
        Check("screen-ssr-gpu-apply",result.Applied,result.Diagnostics.FirstOrDefault()?.Code??"Applied");if(result.Application?.PreviousTeardown is {} beforeMirror)report.Teardowns.Add(beforeMirror);
        frame=session.Capture(scene.ToForwardFrameInput());fields=session.ReadPipelineTensor("user-buffer-fields");var reflection=session.ReadPipelineTensor("user-buffer-reflection");
        var reflectionOracle=SsrOracle(fields,SfxCamera(),2.4f,.08f,.5f,32);Close("screen-ssr-independent-world-ray-oracle",reflectionOracle,reflection);
        Check("screen-ssr-hit-and-miss",reflection.Where((_,i)=>i%4==3).Any(v=>v>.1f)&&reflection.Where((_,i)=>i%4==3).Any(v=>v==0),"Tilted mirror normal reaches a visible red target, with explicit misses elsewhere.");
        PngCapture.Write(Path.Combine(output,"ssr.png"),frame.ColorRgba,SfxWidth,SfxHeight);
        int cooked=cooker.CookCount;var resources=session.Resources();var changedAo=definitions.Ao.WithParameter(definitions.Radius,.55f);session.SetParameters(session.Revision,"ao",changedAo);_=session.Capture(scene.ToForwardFrameInput());
        Check("screen-effects-value-update-retains",cooker.CookCount==cooked&&session.Resources().Created==resources.Created,"Effect values update their current UBO; no Cook or native recreation.");
        var stable=session.Capture(scene.ToForwardFrameInput()).ColorRgba;long revision=session.Revision;var bad=new SfxDefinitions();
        result=job.TryApply(session,revision,scene,"world",settings,effects,c=>SfxCompose(c,true,bad,radius:0),RenderTargetProfile.WindowsLight);
        Check("screen-effects-invalid-candidate-retained",!result.Applied&&session.Revision==revision&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(stable),result.Diagnostics.FirstOrDefault()?.Code??"Rejected");if(result.Application?.CandidateTeardown is {} failed)report.Teardowns.Add(failed);
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"effects.dpv"),saved);var package=DevelopmentPipelinePackage.Load(saved);
        Check("screen-effects-owned-current-values",package.ColorPipeline!.Inspect().Single(p=>p.Id=="user-ao").Uniforms["radius"][0]==.55f&&package.ColorPipeline.Inspect().Any(p=>p.ReadsSurface),"Owned Plan saves current effect values, camera operation IR and same-frame Surface dependencies.");
        using(var restored=package.CreateRenderer()){Check("screen-effects-owned-gpu-restore",restored.CaptureComposition(SfxScene(report.BuildHash,true,owned:true),"world").ColorRgba.SequenceEqual(stable),"Owned restore needs no original source, compiler or authoring bindings.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(var arg in new[]{"screen-effects-restore","--package",Path.Combine(output,"effects.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(arg);
        using(var child=Process.Start(start)!){var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());Check("screen-effects-separate-process-restore",child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(stable),"Fresh Runtime process restores the saved effect Plan and values without Cook.");}
        var draw=session.Draw(scene.ToForwardFrameInput());Check("screen-effects-normal-draw-readback-zero",draw.ColorRgba.Length==0&&session.LastReadbackObservation()!.Copies.Length==0,"Ordinary AO/SSR GPU Draw performs no diagnostic image readback.");
        var compositePixels=session.ReadPipelineTensor("user-color-composite");
        SfxInlineColorGpu(job,session,settings,effects,scene,report,compositePixels);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("screen-effects-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Candidates, MRT, buffers, descriptors and shaders reclaimed.");
    }
    private static int ScreenEffectsRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--package"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();var pixels=renderer.CaptureComposition(SfxScene(args[5],true,owned:true),"world").ColorRgba;File.WriteAllBytes(Path.Combine(output,"color.rgba"),pixels);renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
    private static void ViewCoordinatesOracle(float[] fields,float[] coordinates,string name)
    {
        var expected=new float[17*13*4];for(int y=0;y<13;y++)for(int x=0;x<17;x++)
        {int sx=(int)(((x+.5f)/17)*SfxWidth),sy=(int)(((y+.5f)/13)*SfxHeight),i=(y*17+x)*4;float depth=fields[(sy*SfxWidth+sx)*4+3];if(depth>=1)continue;expected[i]=(sx+.5f)/SfxWidth;expected[i+1]=(sy+.5f)/SfxHeight;expected[i+2]=depth;expected[i+3]=1;}
        Close(name,expected,coordinates);
    }
    private static (Vector3 World,float ViewDepth,bool Valid) SfxUnproject(Vector2 uv,float depth,ForwardCamera camera)
    {
        if(depth is <0 or >=1)return default;Matrix4x4.Invert(camera.ViewProjection,out var inverse);var h=Vector4.Transform(new Vector4(uv*2-Vector2.One,depth,1),inverse);var world=new Vector3(h.X,h.Y,h.Z)/h.W;
        return (world,Vector3.Dot(world-camera.Eye,-camera.ViewDirection),true);
    }
    private static (Vector2 Uv,float Depth,bool Valid) SfxProject(Vector3 point,ForwardCamera camera)
    {
        var h=Vector4.Transform(new Vector4(point,1),camera.ViewProjection);if(h.W<=0||Vector3.Dot(point-camera.Eye,-camera.ViewDirection)<0)return default;var uv=new Vector2(h.X,h.Y)/h.W*.5f+new Vector2(.5f);float d=h.Z/h.W;
        return (uv,d,uv.X>=0&&uv.X<=1&&uv.Y>=0&&uv.Y<=1&&d>=0&&d<1);
    }
    private static (Vector3 World,float Depth,bool Valid) SfxNeighbor(float[] fields,Vector2 uv,ForwardCamera camera)
    {
        int x=Math.Min((int)(Math.Clamp(uv.X,0,1)*SfxWidth),SfxWidth-1),y=Math.Min((int)(Math.Clamp(uv.Y,0,1)*SfxHeight),SfxHeight-1);
        return SfxUnproject(new((x+.5f)/SfxWidth,(y+.5f)/SfxHeight),fields[(y*SfxWidth+x)*4+3],camera);
    }
    private static float[] AoOracle(float[] fields,ForwardCamera camera,float radius,float bias,int samples)
    {
        var result=new float[fields.Length];for(int y=0;y<SfxHeight;y++)for(int x=0;x<SfxWidth;x++)
        {
            int o=(y*SfxWidth+x)*4;var center=SfxUnproject(new((x+.5f)/SfxWidth,(y+.5f)/SfxHeight),fields[o+3],camera);float sum=0;
            if(center.Valid){var n=new Vector3(fields[o],fields[o+1],fields[o+2]);var t=Vector3.Normalize(Vector3.Cross(MathF.Abs(n.Z)<.999f?Vector3.UnitZ:Vector3.UnitX,n));var b=Vector3.Cross(n,t);
                for(int i=0;i<samples;i++){float z=(i+.5f)/samples,a=i*2.39996323f,r=MathF.Sqrt(1-z*z);var direction=t*(r*MathF.Cos(a))+b*(r*MathF.Sin(a))+n*z;var probe=SfxProject(center.World+direction*(radius*(.25f+.75f*z)),camera);if(!probe.Valid)continue;var neighbor=SfxNeighbor(fields,probe.Uv,camera);var delta=neighbor.World-center.World;float length=delta.Length(),dot=Vector3.Dot(n,delta);int nx=Math.Min((int)(probe.Uv.X*SfxWidth),SfxWidth-1),ny=Math.Min((int)(probe.Uv.Y*SfxHeight),SfxHeight-1);if(neighbor.Valid&&probe.Depth>fields[(ny*SfxWidth+nx)*4+3]&&length>1e-8&&length<radius&&dot>bias)sum+=Math.Clamp(dot/length,0,1)*(1-length/radius);}}
            float visibility=Math.Clamp(1-sum/samples,0,1);result[o]=result[o+1]=result[o+2]=visibility;result[o+3]=1;
        }return result;
    }
    private static float[] SsrOracle(float[] fields,ForwardCamera camera,float maxDistance,float thickness,float maxRoughness,int steps)
    {
        var result=new float[fields.Length];for(int y=0;y<SfxHeight;y++)for(int x=0;x<SfxWidth;x++)
        {
            int o=(y*SfxWidth+x)*4;var center=SfxUnproject(new((x+.5f)/SfxWidth,(y+.5f)/SfxHeight),fields[o+3],camera);if(!center.Valid)continue;
            var n=new Vector3(fields[o],fields[o+1],fields[o+2]);var incident=camera.Orthographic?-camera.ViewDirection:Vector3.Normalize(center.World-camera.Eye);var direction=Vector3.Reflect(incident,n);var origin=center.World+n*MathF.Min(thickness*.5f,maxDistance*.01f);
            for(int i=1;i<=steps;i++){float distance=maxDistance*i/steps;var point=origin+direction*distance;var projected=SfxProject(point,camera);if(!projected.Valid)continue;var q=SfxNeighbor(fields,projected.Uv,camera);float rayDepth=Vector3.Dot(point-camera.Eye,-camera.ViewDirection),delta=rayDepth-q.Depth;if(q.Valid&&Vector3.Dot(q.World-origin,direction)>2*thickness&&delta>=0&&delta<=thickness){float edge=Math.Clamp(MathF.Min(MathF.Min(projected.Uv.X,projected.Uv.Y),MathF.Min(1-projected.Uv.X,1-projected.Uv.Y))*10,0,1);result[o]=projected.Uv.X;result[o+1]=projected.Uv.Y;result[o+2]=distance;result[o+3]=MathF.Pow(1-.08f/maxRoughness,2)*(1-distance/maxDistance)*edge;break;}}
        }return result;
    }
}
