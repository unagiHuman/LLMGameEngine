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
    private const int GBufferWidth=65,GBufferHeight=49;
    private const uint GBufferNamedId=0xf0000011;
    private static RenderShaderDefinition GBufferMaterial(float roughness=.02f)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();
        var data=b.Texture("detailNormal",new Texture2DAsset(1,1,[128,160,255,255],TextureColorSpace.Data));
        var sampled=b.Graph.Sample(data,b.Graph.Input<ShaderFloat2>("uv"),b.Graph.Constant(0f));
        var normal=MaterialNormalMapping.ToWorld(b.Graph,MaterialNormalMapping.Decode(b.Graph,sampled,b.Graph.Constant(.6f)));
        return b.BuildSurface("gbufferSurface",surface with{Roughness=b.Uniform("rawRoughness",roughness).Expression,
            Normal=normal,Emission=b.Graph.Constant(new Vector3(.15f,.25f,.35f),ShaderSemantic.LinearColor)});
    }
    private static RenderSceneFrame GBufferScene(string hash,MaterialProgramBinding? binding,bool moved=false,float exposure=1)
    {
        var original=Input(hash);var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad());
        b.AddMaterial(original.Scene.Materials[0] with{Id="plain",BaseColorLinear=new(.2f,.3f,.4f,1),Metallic=.25f,Roughness=.6f,ProgramBinding=null});
        b.AddMaterial(original.Scene.Materials[0] with{Id="authored",BaseColorLinear=new(.6f,.4f,.2f,1),Metallic=.5f,Roughness=.6f,ProgramBinding=binding});
        b.AddInstance("left","quad","plain",Matrix4x4.CreateScale(.8f,.8f,1)*Matrix4x4.CreateTranslation(-.45f,0,0),7,false);
        b.AddInstance("right","quad","authored",Matrix4x4.CreateScale(.8f,.8f,1)*Matrix4x4.CreateTranslation(moved?.2f:.45f,0,0),GBufferNamedId,false);
        return b.AddCamera("view",ForwardCamera.Patch with{Exposure=exposure,Ambient=exposure*9,LightIntensity=exposure*7}).BuildFrame(original.Binding,"view",shadowEnabled:false);
    }
    private static ForwardShaderPaths GBufferPaths(string shaders,MaterialShaderPackage material,MaterialProgramLibrary library)=>new(
        Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
        Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"))
        {MaterialPackage=material,MaterialPrograms=library};
    private static int GBufferRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Checks.AddRange(GBufferApiChecks.Run(options["--engine-root"]));
            if(gpu){GBufferGpu(new(options["--engine-root"],Path.Combine(output,"cook")),options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static RenderGBufferLayout GBufferRepacked()
    {
        var planes=RenderGBufferLayout.Standard.Attachments;return new("repacked",planes.Reverse().Select(p=>new RenderGBufferAttachment(p.Id,p.Channels.Reverse().ToArray())));
    }
    private static void WriteGBufferFiles(string folder,IReadOnlyDictionary<string,byte[]> files)
    {Directory.CreateDirectory(folder);foreach(var pair in files)File.WriteAllBytes(Path.Combine(folder,pair.Key),pair.Value);}
    private static Dictionary<string,GBufferPlaneCapture> GBufferReadAll(ForwardRenderer renderer,RenderGBufferProducer producer)
    {
        var values=producer.Layout.Attachments.ToDictionary(a=>a.Id,a=>renderer.ReadGBuffer(producer,a.Id),StringComparer.Ordinal);
        values.Add("depth",renderer.ReadGBuffer(producer,"depth"));values.Add("objectId",renderer.ReadGBuffer(producer,"objectId"));return values;
    }
    private static byte[] GBufferBytes(RenderGBufferProducer producer,Dictionary<string,GBufferPlaneCapture> planes)
    {
        using var stream=new MemoryStream();foreach(var a in producer.Layout.Attachments)stream.Write(MemoryMarshal.AsBytes(planes[a.Id].Values.AsSpan()));
        stream.Write(MemoryMarshal.AsBytes(planes["objectId"].ObjectIds.AsSpan()));stream.Write(MemoryMarshal.AsBytes(planes["depth"].Values.AsSpan()));return stream.ToArray();
    }
    private static void GBufferGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var defaultProgram=MaterialShaderAuthoring.SurfaceFragment();var definition=GBufferMaterial();
        var defaultMaterial=cooker.CookMaterial(defaultProgram).Package;var namedMaterial=cooker.CookMaterial(definition.Program).Package;
        var materialFiles=namedMaterial.ExportFiles();var materialFile=materialFiles.Keys.First();byte originalByte=materialFiles[materialFile][0];materialFiles[materialFile][0]^=1;
        Check("gbuffer-material-export-isolation",namedMaterial.ExportFiles()[materialFile][0]==originalByte,"Portable Material products return independent owned bytes.");
        var binding=definition.MaterialBinding("surface");var library=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"surface",namedMaterial}},new Dictionary<string,MaterialProgramBinding>{{"authored",binding}});
        var standard=RenderGBufferLayout.Standard;var repacked=GBufferRepacked();
        var standardDefault=cooker.CookGBuffer(defaultProgram,standard).Package;var standardNamed=cooker.CookGBuffer(definition.Program,standard).Package;
        var otherDefault=cooker.CookGBuffer(defaultProgram,repacked).Package;var otherNamed=cooker.CookGBuffer(definition.Program,repacked).Package;
        int cookCount=cooker.CookCount;var hit=cooker.CookGBuffer(defaultProgram,standard);Check("gbuffer-cook-reuse",hit.CacheHit&&cooker.CookCount==cookCount&&hit.Package.Manifest.CacheKey==standardDefault.Manifest.CacheKey,"Owned cache includes layout and source, not current Material values.");
        var exported=standardNamed.ExportFiles();string key=standardNamed.Manifest.CacheKey;exported["gbuffer.spv"][0]^=1;
        Check("gbuffer-export-isolation",standardNamed.Manifest.CacheKey==key&&RenderGBufferPackage.LoadFiles(standardNamed.ExportFiles()).Manifest.CacheKey==key,"Public export bytes cannot mutate accepted package.");
        Reject("gbuffer-export-corruption",()=>RenderGBufferPackage.LoadFiles(exported));
        var products=standardNamed.Manifest.Products;products[0]=products[0] with{BinarySha256=new string('0',64)};
        Check("gbuffer-manifest-isolation",standardNamed.Manifest.Products[0].BinarySha256!=new string('0',64),"Manifest products returned to callers are independent copies.");
        var paths=GBufferPaths(shaders,defaultMaterial,library);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"),Path.Combine(shaders,"neural.comp.spv"));
        using var renderer=new ForwardRenderer(paths,new(GBufferWidth,GBufferHeight,GBufferWidth,GBufferHeight),effects);
        report.Device=renderer.DeviceInfo;
        var scene=GBufferScene(report.BuildHash,binding);
        var named=new Dictionary<string,RenderGBufferPackage>{{"surface",standardNamed}};
        var producer=renderer.CreateGBufferProducer("main","world","view",standardDefault,named,GBufferWidth,GBufferHeight);
        var other=renderer.CreateGBufferProducer("packing","world","view",otherDefault,new Dictionary<string,RenderGBufferPackage>{{"surface",otherNamed}},GBufferWidth,GBufferHeight);
        var draw=renderer.DrawGBuffer(producer,scene,"world");
        Check("gbuffer-draw-gpu-only",draw.ImageReadbackBytes==0&&draw.CpuImageTransferBytes==0&&renderer.LastReadbackObservation() is null&&draw.DrawCalls==2,"Normal draw retains all attachments without copy/map or Forward/Shadow/UI execution.");
        Check("gbuffer-graph-producer",draw.Graph.Passes.Length==2&&draw.Graph.Passes.All(p=>!p.Id.Contains("forward-pass",StringComparison.Ordinal)&&!p.Id.Contains("shadow-pass",StringComparison.Ordinal))&&draw.Graph.Barriers.Count(b=>b.NextAccess=="compute-sampled-read")==5,"Each attribute/ID/depth attachment has an explicit shader-readable transition.");
        var pixels=GBufferReadAll(renderer,producer);GBufferOracle(producer,pixels,.02f);
        var inspection=renderer.InspectGBuffer(producer);Check("gbuffer-inspect-allocation",inspection.Images.Length==5&&inspection.LogicalBytes==standard.LogicalBytes(65,49,inspection.Images.Single(i=>i.Id=="depth").Format=="D16Unorm"?2:4)&&inspection.AllocationBytes>=inspection.LogicalBytes&&inspection.DrawRevision==1,"Actual named images, logical bytes and Vulkan allocation are inspectable.");
        var roi=renderer.ReadGBuffer(producer,"base-metal",20,20,3,2);Check("gbuffer-read-roi",roi.Values.SequenceEqual(Enumerable.Range(0,2).SelectMany(y=>pixels["base-metal"].Values.AsSpan(((y+20)*65+20)*4,12).ToArray()))&&renderer.InspectGBuffer(producer).DrawRevision==1,"A retained ROI copy does not rasterize or advance rendering History.");
        Reject("gbuffer-read-invalid-roi",()=>renderer.ReadGBuffer(producer,"depth",64,0,2,1));
        _=renderer.DrawGBuffer(other,scene,"world");var otherPixels=GBufferReadAll(renderer,other);GBufferOracle(other,otherPixels,.02f);
        Check("gbuffer-repacking-identical-fields",
            GBufferFields(producer,pixels).SequenceEqual(GBufferFields(other,otherPixels))
            && pixels["objectId"].ObjectIds.SequenceEqual(otherPixels["objectId"].ObjectIds)
            && pixels["depth"].Values.SequenceEqual(otherPixels["depth"].Values),
            "Reordering attachments and all channels preserves field values, IDs and depth.");
        var baseline=GBufferBytes(producer,pixels);_=renderer.DrawGBuffer(producer,GBufferScene(report.BuildHash,binding,exposure:17),"world");
        Check("gbuffer-no-light-or-exposure",GBufferBytes(producer,GBufferReadAll(renderer,producer)).SequenceEqual(baseline),"Attributes remain identical when old Camera light/ambient/exposure settings change.");
        var forward=renderer.DrawPipeline(scene.ToForwardFrameInput());bool forwardGpuOnly=forward.ColorRgba.Length==0&&renderer.LastReadbackObservation()!.HostMappedBytes==0;
        Check("gbuffer-forward-coexistence",forwardGpuOnly&&GBufferBytes(producer,GBufferReadAll(renderer,producer)).SequenceEqual(baseline),"The previous Forward graphics route still runs and leaves retained G-buffer attributes untouched.");
        long revision=renderer.InspectGBuffer(producer).DrawRevision;long live=renderer.Resources().Live;
        Reject("gbuffer-layout-failure",()=>renderer.CreateGBufferProducer("bad","world","view",standardDefault,new Dictionary<string,RenderGBufferPackage>{{"surface",otherNamed}},65,49));
        Reject("gbuffer-budget-failure",()=>renderer.CreateGBufferProducer("huge","world","view",standardDefault,named,1920,1080));
        Reject("gbuffer-view-failure",()=>renderer.DrawGBuffer(producer,scene,"wrongWorld"));
        Check("gbuffer-failure-old-retained",renderer.InspectGBuffer(producer).DrawRevision==revision&&renderer.Resources().Live==live&&GBufferBytes(producer,GBufferReadAll(renderer,producer)).SequenceEqual(baseline),"CPU declaration failures occur before resource creation or accepted image mutation.");
        int cooked=cooker.CookCount;var changed=GBufferMaterial(.123f).MaterialBinding("surface");
        _=renderer.DrawGBuffer(producer,GBufferScene(report.BuildHash,changed),"world");var changedPixels=GBufferReadAll(renderer,producer);GBufferOracle(producer,changedPixels,.123f);
        Check("gbuffer-uniform-no-cook",cooker.CookCount==cooked&&renderer.Resources().Live==live,"Same IR/descriptor layout changes only owned Material Uniforms.");
        _=renderer.DrawGBuffer(producer,GBufferScene(report.BuildHash,changed,moved:true),"world");var moved=GBufferReadAll(renderer,producer);
        Check("gbuffer-object-movement",!moved["objectId"].ObjectIds.SequenceEqual(changedPixels["objectId"].ObjectIds),"Rigid pose changes update raster coverage and exact identity without recompiling.");
        _=renderer.DrawGBuffer(producer,GBufferScene(report.BuildHash,changed),"world");var portablePixels=GBufferBytes(producer,GBufferReadAll(renderer,producer));
        string portable=Path.Combine(output,"portable");Directory.CreateDirectory(portable);
        WriteGBufferFiles(Path.Combine(portable,"default-material"),defaultMaterial.ExportFiles());WriteGBufferFiles(Path.Combine(portable,"surface-material"),namedMaterial.ExportFiles());
        WriteGBufferFiles(Path.Combine(portable,"default-gbuffer"),standardDefault.ExportFiles());WriteGBufferFiles(Path.Combine(portable,"surface-gbuffer"),standardNamed.ExportFiles());
        File.WriteAllBytes(Path.Combine(portable,"normal.texture"),ForwardTexturePayload.Encode(binding.Textures["detailNormal"]));
        var savedLibrary=new MaterialProgramLibrary(library.Programs,new Dictionary<string,MaterialProgramBinding>{{"authored",changed}});
        File.WriteAllText(Path.Combine(portable,"library.json"),MaterialProgramLibraryJson.Write(savedLibrary,_=>Path.Combine(portable,"surface-material","package.json"),_=>Path.Combine(portable,"normal.texture")));
        var childStart=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)childStart.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string argument in new[]{"gbuffer-restore","--package",portable,"--output",Path.Combine(output,"restored"),"--shaders",shaders,"--build-hash",report.BuildHash})childStart.ArgumentList.Add(argument);
        using(var child=Process.Start(childStart)!)
        {
            var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(output,"restore.stderr.log"),stderr.GetAwaiter().GetResult());
            Check("gbuffer-other-pid-owned",child.Id!=Environment.ProcessId&&child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored","fields.bin")).SequenceEqual(portablePixels),"Another process loads only owned Package/Material/Texture/layout products and redraws the same fields.");
        }
        renderer.ReleaseGBufferProducer(other);Reject("gbuffer-released-handle",()=>renderer.DrawGBuffer(other,scene,"world"));
        renderer.Dispose();report.Teardowns.Add(renderer.Resources());Check("gbuffer-native-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"Normal retained image, pipeline, framebuffer, staging and descriptor resources are reclaimed.");
    }
    private static float[] GBufferFields(RenderGBufferProducer producer,Dictionary<string,GBufferPlaneCapture> planes)
    {
        var layout=producer.Layout;
        var attachments=layout.Attachments;
        var fields=attachments.SelectMany(attachment=>attachment.Channels)
            .Where(field=>field!=RenderGBufferChannel.Zero).Order();
        var result=new List<float>();
        foreach(var field in fields)
        {
            var location=layout.Find(field);
            var attachment=attachments[location.Attachment];
            var values=planes[attachment.Id].Values;
            int stride=attachment.StorageFormat==RenderGBufferAttachmentFormat.Rg32Float?2:4;
            for(int p=location.Component;p<values.Length;p+=stride)result.Add(values[p]);
        }
        return result.ToArray();
    }
    private static void GBufferOracle(RenderGBufferProducer producer,Dictionary<string,GBufferPlaneCapture> planes,float roughness)
    {
        var namedNormal=Vector3.Normalize(new Vector3((128f/255*2-1)*.6f,(160f/255*2-1)*.6f,1));float maximum=0;int covered=0;
        for(int y=0;y<producer.Height;y++)for(int x=0;x<producer.Width;x++)
        {
            float wx=2f*(x+.5f)/producer.Width-1,wy=2f*(y+.5f)/producer.Height-1;
            uint id=MathF.Abs(wy)<.4f?(MathF.Abs(wx+.45f)<.4f?7u:MathF.Abs(wx-.45f)<.4f?GBufferNamedId:0u):0u;int p=y*producer.Width+x;
            if(planes["objectId"].ObjectIds[p]!=id)throw new RenderContractException("VERIFY_GBUFFER_ID_ORACLE "+p);
            if(id!=0)covered++;float depth=id==0?1:.25f;maximum=MathF.Max(maximum,MathF.Abs(planes["depth"].Values[p]-depth));
            foreach(var a in producer.Layout.Attachments)for(int c=0;c<4;c++)
            {
                var f=a.Channel(c);float expected=id==0?0:f switch
                {
                    RenderGBufferChannel.BaseColorR=>id==7?.2f:.6f,RenderGBufferChannel.BaseColorG=>id==7?.3f:.4f,RenderGBufferChannel.BaseColorB=>id==7?.4f:.2f,
                    RenderGBufferChannel.Metallic=>id==7?.25f:.5f,RenderGBufferChannel.NormalX=>id==7?0:namedNormal.X,RenderGBufferChannel.NormalY=>id==7?0:namedNormal.Y,RenderGBufferChannel.NormalZ=>id==7?1:namedNormal.Z,
                    RenderGBufferChannel.Roughness=>id==7?.6f:roughness,RenderGBufferChannel.EmissionR=>id==7?0:.15f,RenderGBufferChannel.EmissionG=>id==7?0:.25f,RenderGBufferChannel.EmissionB=>id==7?0:.35f,RenderGBufferChannel.Coverage=>1,_=>0
                };
                maximum=MathF.Max(maximum,MathF.Abs(planes[a.Id].Values[p*4+c]-expected));
            }
        }
        Check("gbuffer-independent-fields-"+producer.Layout.Id+"-"+roughness,maximum<.0001f&&covered>500,"Independent rectangles/Surface/normal-map/depth oracle max error "+maximum+"; exact uint ID >2^24; background clear and authored roughness before lighting floor.");
    }
    private static int GBufferRestore(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        try
        {
            string package=options["--package"],output=options["--output"];Directory.CreateDirectory(output);
            var material=MaterialShaderPackage.Load(Path.Combine(package,"default-material","package.json"));var library=MaterialProgramLibraryJson.Load(Path.Combine(package,"library.json"));
            using var renderer=new ForwardRenderer(GBufferPaths(options["--shaders"],material,library),new(GBufferWidth,GBufferHeight,GBufferWidth,GBufferHeight),new(Path.Combine(options["--shaders"],"effects.comp.spv"),Path.Combine(options["--shaders"],"neural.comp.spv")));
            var producer=renderer.CreateGBufferProducer("restored","world","view",RenderGBufferPackage.Load(Path.Combine(package,"default-gbuffer","package.json")),new Dictionary<string,RenderGBufferPackage>{{"surface",RenderGBufferPackage.Load(Path.Combine(package,"surface-gbuffer","package.json"))}},GBufferWidth,GBufferHeight);
            _=renderer.DrawGBuffer(producer,GBufferScene(options["--build-hash"],library.Defaults["authored"]),"world");File.WriteAllBytes(Path.Combine(output,"fields.bin"),GBufferBytes(producer,GBufferReadAll(renderer,producer)));
            renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
