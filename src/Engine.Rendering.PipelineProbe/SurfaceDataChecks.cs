using System.Diagnostics;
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
    private static (RenderShaderDefinition Shader,RenderShaderParameter<ShaderFloat> Rough) ScreenMaterial(float rough=.02f)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();var r=b.Uniform("authoredRoughness",rough);
        return (b.BuildSurface("screenSurface",surface with{Normal=b.Graph.Constant(new Vector3(0,3,4),ShaderSemantic.WorldNormal),Roughness=r.Expression}),r);
    }
    private static RenderSceneFrame ScreenScene(string hash,RenderShaderDefinition material,bool reverse=false)
    {
        var input=Input(hash);var b=new RenderSceneBuilder();b.AddMesh(ForwardGeometry.Quad());
        b.AddMaterial(input.Scene.Materials[0] with{Id="far",ProgramBinding=null});
        b.AddMaterial(input.Scene.Materials[0] with{Id="near",ProgramBinding=material.MaterialBinding("surface")});
        void Far()=>b.AddInstance("far","quad","far",Matrix4x4.CreateTranslation(-.15f,0,.3f),11,false);
        void Near()=>b.AddInstance("near","quad","near",Matrix4x4.CreateScale(.65f)*Matrix4x4.CreateTranslation(.2f,.12f,-.1f),22,false);
        if(reverse){Near();Far();}else{Far();Near();}
        return b.AddCamera("view",ForwardCamera.Patch).BuildFrame(input.Binding,"view",shadowEnabled:false);
    }
    private static RenderShaderDefinition ScreenRead(RenderForwardOutputs scene,bool mirror=false,bool invalid=false,bool color=false)
    {
        var b=new RenderShaderBuilder(color?RenderShaderKind.Color:RenderShaderKind.Compute);var g=b.Graph;
        var uv=g.Input<ShaderFloat2>("uv");
        if(invalid)uv=g.Divide(uv,g.Constant(Vector2.Zero));
        if(mirror){g.RegisterNative(new("mirrorUv",ShaderValueType.Float2,ShaderSemantic.None,[new("coord",ShaderValueType.Float2)],"float2(1.0-coord.x,coord.y)",[ShaderStage.Compute],[]));uv=g.Call<ShaderFloat2>("mirrorUv",null,ShaderValue.From(uv));}
        var normal=g.SampleNormal(b.Normal("normalRead",scene.Normal),uv);
        var rough=g.SampleRoughness(b.Roughness("roughnessRead",scene.Roughness),uv);
        var depth=g.SampleDepth(b.Depth("depthRead",scene.Depth),uv);
        if(color)
        {
            var light=g.Add(g.Dot(normal,g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal)),rough);
            return b.Build("screenEffect",g.Select(g.Less(depth,g.Constant(1f)),g.Scale(g.Constant(Vector4.One,ShaderSemantic.LinearColor),light),g.Constant(new Vector4(.02f,.025f,.04f,1),ShaderSemantic.LinearColor)));
        }
        g.RegisterNative(new("packSurface",ShaderValueType.Float4,ShaderSemantic.None,[new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("r",ShaderValueType.Float)],"float4(n,r)",[ShaderStage.Compute],[]));
        return b.Build("screenData",g.Select(g.Less(depth,g.Constant(1f)),g.Call<ShaderFloat4>("packSurface",null,ShaderValue.From(normal),ShaderValue.From(rough)),g.Constant(Vector4.Zero)));
    }
    private static RenderColor ScreenCompose(RenderAuthoringComposer c,RenderShaderDefinition material,bool temporal=false,bool invalid=false)
    {
        _=c.Material("surface",material);var scene=c.Forward("geometry","world","view");
        c.Compute("data",c.Resources.StorageBuffer("data",new(40,26)),ScreenRead(scene,invalid:invalid));
        c.Compute("mirror",c.Resources.StorageBuffer("mirror",new(13,7)),ScreenRead(scene,mirror:true));
        var color=c.Color("effect",scene.Color,ScreenRead(scene,color:true));
        if(temporal)
        {
            var h=c.Resources.History("warm",initial:Vector4.Zero);var b=new RenderShaderBuilder();var uv=b.Graph.Input<ShaderFloat2>("uv");
            var result=b.Build("screenTrail",b.Graph.Lerp(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Graph.Sample(b.History("previous",h),uv,b.Graph.Constant(0f)),b.Graph.Constant(.5f)));
            color=c.Color("trail",color,result);c.Resources.StoreHistory(h,color);
        }
        return color;
    }
    private static float[] ScreenOracle(int width,int height,float rough,bool mirror=false)
    {
        var data=new float[width*height*4];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float u=(x+.5f)/width,v=(y+.5f)/height;if(mirror)u=1-u;
            // The source is always 40 x 26. Clamp/nearest address at the source pixel center.
            float px=2*(Math.Min(39,(int)MathF.Floor(u*40))+.5f)/40-1;
            float py=2*(Math.Min(25,(int)MathF.Floor(v*26))+.5f)/26-1;
            int offset=(y*width+x)*4;
            if(px>=-.125f&&px<.525f&&py>=-.205f&&py<.445f){data[offset+1]=.6f;data[offset+2]=.8f;data[offset+3]=rough;}
            else if(px>=-.65f&&px<.35f&&py>=-.5f&&py<.5f){data[offset+2]=1;data[offset+3]=.6f;}
        }
        return data;
    }
    private static int ScreenDataRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Checks.AddRange(SurfaceSamplingApiChecks.Run());var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);var material=ScreenMaterial();
            var noSurface=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,3,128u*1024*1024,1024,128,"D32_SFLOAT",false,surfaceDataSupported:false);
            string noSurfaceJson=RenderTargetCompositionJson.WriteCapabilities(noSurface);var noSurfaceRestored=RenderTargetCompositionJson.ReadCapabilities(noSurfaceJson);
            Check("screen-capability-facts-roundtrip",!noSurfaceRestored.SurfaceDataSupported&&!noSurfaceRestored.Supports("surface-data-v1")&&RenderTargetCompositionJson.WriteCapabilities(noSurfaceRestored)==noSurfaceJson,"An inspected unavailable format/blend fact stays unavailable through serialization.");
            var twoAttachments=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,2,128u*1024*1024,1024,128,"D32_SFLOAT",false);
            Check("screen-device-third-attachment-required",!twoAttachments.Supports("surface-data-v1"),"Two-color Forward devices do not advertise the optional third attachment.");
            var apiColor=cooker.Cook(SurfaceSamplingApiChecks.ColorProgram(),RenderShaderKind.Color).Package;
            var apiCompute=cooker.Cook(SurfaceSamplingApiChecks.ComputeProgram(),RenderShaderKind.Compute).Package;
            Checks.AddRange(SurfaceSamplingApiChecks.RunPlan(apiColor,apiCompute,TargetDeclaredCapabilities(),output));
            var legacy=cooker.CookMaterial(material.Shader.Program).Package;var current=cooker.CookMaterial(material.Shader.Program,screenData:true).Package;
            Check("screen-material-schema",!legacy.HasScreenData&&legacy.Manifest.SchemaVersion==1&&current.HasScreenData&&current.Manifest.SchemaVersion==2&&current.Manifest.Products.Length==5,"Optional fifth compiled product, retaining old Material manifest/ABI.");
            Check("screen-material-old-products-identical",legacy.Manifest.SourceSha256==current.Manifest.SourceSha256&&legacy.Manifest.Products.SequenceEqual(current.Manifest.Products.Take(4)),"All four existing source/binary/reflection products are byte-identical.");
            var productFolder=Path.GetDirectoryName(current.PackagePath)!;string surfaceSource=Path.Combine(productFolder,"surface.slang");
            byte[] original=File.ReadAllBytes(surfaceSource);File.WriteAllText(surfaceSource,Encoding.UTF8.GetString(original)+"// altered");
            Reject("screen-material-tamper",()=>MaterialShaderPackage.Load(current.PackagePath));File.WriteAllBytes(surfaceSource,original);
            var manifest=current.Manifest with{Products=null!};var manifestPath=Path.Combine(output,"null-manifest.json");File.WriteAllText(manifestPath,JsonSerializer.Serialize(manifest,MaterialPackageJson.Default.MaterialShaderManifest));Reject("screen-material-null-products",()=>MaterialShaderPackage.Load(manifestPath));
            if(gpu){ScreenDataGpu(options["--shaders"],output,report,cooker,job,material,legacy);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.GetType().Name+": "+e.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void ScreenDataGpu(string shaders,string output,PipelineReport report,ShaderDevelopmentCooker cooker,RenderAuthoringJob job,
        (RenderShaderDefinition Shader,RenderShaderParameter<ShaderFloat> Rough) material,MaterialShaderPackage legacy)
    {
        string fixedFolder=Path.Combine(output,"fixed");Directory.CreateDirectory(fixedFolder);foreach(string file in new[]{"ui.vert.spv","ui.frag.spv","effects.comp.spv"})File.Copy(Path.Combine(shaders,file),Path.Combine(fixedFolder,file));
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(fixedFolder,"ui.vert.spv"),Path.Combine(fixedFolder,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(fixedFolder,"effects.comp.spv"));var settings=new RenderPipelineSettings(40,26,40,26);using var session=job.CreateSession(paths,settings,effects);
        var scene=ScreenScene(report.BuildHash,material.Shader);var input=scene.ToForwardFrameInput();
        var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ScreenCompose(c,material.Shader),RenderTargetProfile.WindowsLight);
        Check("screen-gpu-apply",result.Applied,JsonSerializer.Serialize(result.Diagnostics,AuthoringProbeJson.Default.RenderingAuthoringDiagnosticArray));report.Teardowns.Add(result.Application!.PreviousTeardown!);
        var initialData=session.ReadPipelineTensor("user-buffer-data");File.WriteAllBytes(Path.Combine(output,"surface-data.f32"),MemoryMarshal.AsBytes(initialData.AsSpan()).ToArray());File.WriteAllBytes(Path.Combine(output,"surface-expected.f32"),MemoryMarshal.AsBytes(ScreenOracle(40,26,.02f).AsSpan()).ToArray());
        Close("screen-final-normal-author-roughness",ScreenOracle(40,26,.02f),initialData);
        Close("screen-arbitrary-uv-other-extent",ScreenOracle(13,7,.02f,true),session.ReadPipelineTensor("user-buffer-mirror"));
        var frame=session.Capture(input);Check("screen-actual-barriers",frame.Graph.Resources.Any(r=>r.Id=="surface-data"&&r.Format=="RGBA32_SFLOAT")&&frame.ExecutedBarriers.Length==frame.Graph.Barriers.Length&&frame.Graph.Barriers.Any(b=>b.ResourceId=="surface-data"&&b.OldLayout=="color-attachment"&&b.NewLayout=="shader-read-only"),"The MRT and each consumer dependency are actual native GPU barriers.");
        byte[] stable=frame.ColorRgba;var reversed=ScreenScene(report.BuildHash,material.Shader,true);Check("screen-depth-winner-independent-order",session.Capture(reversed.ToForwardFrameInput()).ColorRgba.SequenceEqual(stable),"Depth winning Surface data is independent of instance declaration order.");
        int cooked=cooker.CookCount;var native=session.Resources();var changed=material.Shader.WithParameter(material.Rough,.23f);scene=ScreenScene(report.BuildHash,changed);input=scene.ToForwardFrameInput();frame=session.Capture(input);
        Close("screen-material-values-updated",ScreenOracle(40,26,.23f),session.ReadPipelineTensor("user-buffer-data"));
        Check("screen-material-update-no-cook",cooker.CookCount==cooked&&session.Resources().Created==native.Created,"Material authored value update reaches the MRT through the existing Uniform allocation.");
        var viewBuilder=new ColorPipelineBuilder();var viewShader=cooker.Cook(SurfaceSamplingApiChecks.ColorProgram(true),RenderShaderKind.Color).Package;
        var viewColor=viewBuilder.Shader("surfaceView",viewBuilder.SceneColor,viewShader,samples:new Dictionary<string,ColorSampleBinding>{{"normalRead",ColorSampleBinding.Normal(viewBuilder.SceneNormal)},{"roughnessRead",ColorSampleBinding.Roughness(viewBuilder.SceneRoughness)},{"depthRead",ColorSampleBinding.Depth()}});
        var viewPlan=viewBuilder.Build(viewBuilder.ToneMap("encode",viewColor));
        using(var viewRenderer=new ForwardRenderer(paths with{MaterialPackage=session.MaterialPackage,MaterialPrograms=session.MaterialPrograms},settings,effects with{ColorPipeline=viewPlan}))
        {
            _=viewRenderer.CapturePipeline(input);var hdr=viewRenderer.ReadPipelineTensor("extracted");var expected=hdr.ToArray();var fields=ScreenOracle(40,26,.23f);
            for(int y=0;y<26;y++)for(int x=0;x<40;x++)
            {
                int p=(y*40+x)*4;if(fields[p+2]==0)continue;
                float distance=MathF.Sqrt(MathF.Pow(2*(x+.5f)/40-1,2)+MathF.Pow(2*(y+.5f)/26-1,2)+MathF.Pow(4-.0625f,2));
                float amount=fields[p+1]*fields[p+3]*distance;for(int channel=0;channel<4;channel++)expected[p+channel]*=amount;
            }
            Close("screen-view-combined-abi",expected,viewRenderer.ReadPipelineTensor(viewColor.ResourceId));viewRenderer.Dispose();report.Teardowns.Add(viewRenderer.Resources());
        }
        var active=session.ExportColorPipeline();var legacyDefault=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package;
        string? legacyCode=null;try{using var r=new ForwardRenderer(paths with{MaterialPackage=legacyDefault,MaterialPrograms=session.MaterialPrograms},settings,effects with{ColorPipeline=active});}catch(RenderContractException e){legacyCode=e.Code;}
        Check("screen-legacy-product-rejected",legacyCode=="MATERIAL_SCREEN_DATA_REQUIRED","A legacy product cannot silently approximate the requested screen surface data.");
        var draw=session.Draw(input);Check("screen-draw-readback-zero",draw.ColorRgba.Length==0&&session.LastReadbackObservation()!.Copies.Length==0,"Normal Draw does not copy any image to CPU memory.");
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"accepted.dpv"),saved);Check("screen-owned-save-budget",saved.Length<=DevelopmentPipelinePackage.MaximumBytes&&DevelopmentPipelinePackage.Load(saved).MaterialHasScreenData,"Material products and schema6 Plan fit unchanged owned-save budget.");
        // DPV1 and DPV2 also preserve optional surface products, with no new save-format ambiguity.
        byte[] dpv1=DevelopmentPipelinePackage.Create(session.MaterialPackage!,null,settings,paths,effects.EffectsCompute);Check("screen-dpv1-closure",DevelopmentPipelinePackage.Load(dpv1).MaterialHasScreenData,"DPV1 can own a new optional product without a color plan.");
        Reject("screen-dpv2-budget-retained",()=>DevelopmentPipelinePackage.Create(session.MaterialPackage!,null,settings,paths,effects.EffectsCompute,active));
        var direct=new ColorPipelineBuilder();var shader=cooker.Cook(SurfaceSamplingApiChecks.ColorProgram(),RenderShaderKind.Color).Package;
        var simple=direct.Shader("surface",direct.SceneColor,shader,samples:new Dictionary<string,ColorSampleBinding>{{"normalRead",ColorSampleBinding.Normal(direct.SceneNormal)},{"roughnessRead",ColorSampleBinding.Roughness(direct.SceneRoughness)},{"depthRead",ColorSampleBinding.Depth()}});
        var simplePlan=direct.Build(direct.ToneMap("encode",simple));byte[] dpv2=DevelopmentPipelinePackage.Create(session.MaterialPackage!,null,settings,paths,effects.EffectsCompute,simplePlan);
        var portable=DevelopmentPipelinePackage.Load(dpv2);Check("screen-dpv2-closure",portable.ColorPipeline!.Inspect().Any(p=>p.ReadsSurface)&&portable.MaterialHasScreenData,"A smaller DPV2 Plan restores the typed packed-screen-data reads within the existing budget.");
        using(var directRenderer=new ForwardRenderer(paths with{MaterialPackage=session.MaterialPackage},settings,effects with{ColorPipeline=simplePlan}))
        using(var portableRenderer=portable.CreateRenderer())
        {var plain=Input(report.BuildHash);Check("screen-dpv2-gpu-restore",directRenderer.CapturePipeline(plain).ColorRgba.SequenceEqual(portableRenderer.CapturePipeline(plain).ColorRgba),"DPV2 owned optional MRT products execute the same simple screen effect.");directRenderer.Dispose();portableRenderer.Dispose();report.Teardowns.Add(directRenderer.Resources());report.Teardowns.Add(portableRenderer.Resources());}
        stable=session.Capture(input).ColorRgba;PngCapture.Write(Path.Combine(output,"surface-effect.png"),stable,40,26);
        Directory.Move(fixedFolder,fixedFolder+"-detached");Directory.Move(Path.Combine(output,"cook"),Path.Combine(output,"cook-detached"));
        try
        {
            using var restored=DevelopmentPipelinePackage.Load(saved).CreateRenderer();Check("screen-owned-gpu-restore",restored.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(stable),"Owned saved products need no source/fixed authoring folders.");restored.Dispose();report.Teardowns.Add(restored.Resources());
            ScreenRestoreProcess(output,report.BuildHash,stable);
        }
        finally{Directory.Move(fixedFolder+"-detached",fixedFolder);Directory.Move(Path.Combine(output,"cook-detached"),Path.Combine(output,"cook"));}
        var temporal=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ScreenCompose(c,changed,temporal:true),RenderTargetProfile.WindowsLight);
        Check("screen-history-connected",temporal.Applied,"Surface reads compose with public History through ordinary color passes.");report.Teardowns.Add(temporal.Application!.PreviousTeardown!);
        _=session.Capture(input);float[] warm=session.ReadColorHistory("warm");long frames=session.InspectColorHistory()[0].Frames;long revision=session.Revision;
        var failed=job.TryApply(session,revision,scene,"world",settings,effects,c=>ScreenCompose(c,changed,temporal:true,invalid:true),RenderTargetProfile.WindowsLight);
        Check("screen-invalid-uv-retains-warm",!failed.Applied&&session.Revision==revision&&session.InspectColorHistory()[0].Frames==frames&&session.ReadColorHistory("warm").SequenceEqual(warm),"Invalid UV GPU candidate is rejected; active version and warm History remain untouched.");if(failed.Application?.CandidateTeardown is {} teardown)report.Teardowns.Add(teardown);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("screen-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Accepted/rejected surface attachments, descriptors and pipelines reclaimed.");
    }
    private static void ScreenRestoreProcess(string output,string hash,byte[] expected)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string arg in new[]{"screen-restore","--package",Path.Combine(output,"accepted.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",hash})start.ArgumentList.Add(arg);
        using var p=Process.Start(start)!;var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();p.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());
        Check("screen-separate-pid-restore",p.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(expected),"Fresh Runtime process restores schema6 Plan/current Surface Material values without compiler or source folders.");
    }
    private static int ScreenRestore(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        try{Directory.CreateDirectory(options["--output"]);using var r=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--package"])).CreateRenderer();var scene=ScreenScene(options["--build-hash"],ScreenMaterial(.23f).Shader);File.WriteAllBytes(Path.Combine(options["--output"],"color.rgba"),r.CaptureComposition(scene,"world").ColorRgba);r.Dispose();Console.WriteLine("Restore PID="+Environment.ProcessId+" live="+r.Resources().Live+" bytes="+r.Resources().AllocationBytes);return r.Resources().Live==0&&r.Resources().AllocationBytes==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
