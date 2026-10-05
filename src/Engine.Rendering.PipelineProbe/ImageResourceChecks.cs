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
    private static RenderShaderDefinition ImageDataDefinition(bool invalid=false, bool color=false)
    {
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;
        if(color)return shader.Build("imageColorData",g.Constant(new Vector4(1.5f,.4f,.75f,.5f)));
        var uv=g.Input<ShaderFloat2>("uv");
        g.RegisterNative(new("imageValues",ShaderValueType.Float4,ShaderSemantic.None,
            [new("coord",ShaderValueType.Float2,ShaderSemantic.None)],
            invalid?"float4(asfloat(2143289344),-2.0,3.0,-4.0)":"float4(coord.x*4.0-2.0,coord.y*8.0-4.0,coord.x+coord.y,-0.25)",
            [ShaderStage.Compute],[]));
        return shader.Build(invalid?"invalidImageData":"imageData",g.Call<ShaderFloat4>("imageValues",null,ShaderValue.From(uv)));
    }

    // The image producer, typed sampler and automatic Cook are all ordinary public authoring APIs.
    private static RenderColor ImageResourceCompose(RenderAuthoringComposer c,bool invalidData=false,bool invalidCoordinate=false,Action<RenderShaderDefinition>? captureDefinition=null)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        var scene=c.Forward("geometry","main-scene","main-view");
        var source=c.Resources.StorageBuffer("signed",new(13,7));
        c.Compute("signed-data",source,ImageDataDefinition(invalidData));
        foreach(var format in new[]{RenderImageFormat.R32Float,RenderImageFormat.Rg32Float,RenderImageFormat.Rgba32Float})
        {
            string name="channels-"+(int)format;
            var image=c.Resources.Image(name,source,format);
            var output=c.Resources.StorageBuffer("sample-"+(int)format,new(13,7));
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;
            var uv=g.Input<ShaderFloat2>("uv");var sampled=shader.Image("source",image);
            var value=g.Sample(sampled,uv,g.Constant(0f));
            if(invalidCoordinate&&format==RenderImageFormat.R32Float)
            {
                g.RegisterNative(new("badImageCoord",ShaderValueType.Float2,ShaderSemantic.None,[],"float2(asfloat(2143289344),0.0)",[ShaderStage.Compute],[]));
                value=g.SampleWhen(sampled,g.Call<ShaderFloat2>("badImageCoord"),g.Constant(0f),g.Constant(false),g.Constant(Vector4.One));
            }
            c.Compute("sample-"+(int)format,output,shader.Build("imageSample"+(int)format,value));
        }
        var temporary=c.Resources.StorageBuffer("temporary",new(13,7),lifetime:RenderResourceLifetime.FrameTransient);
        c.Resources.Copy("temporary-copy",source,temporary);
        var colorData=c.Resources.StorageBuffer("color-data",new(13,7));
        c.Compute("color-data",colorData,ImageDataDefinition(color:true));
        var colorImage=c.Resources.Image("color-image",colorData,RenderImageFormat.Rgba32Float,ShaderSemantic.LinearColor);
        var colorShader=new RenderShaderBuilder();var cg=colorShader.Graph;
        var definition=colorShader.Build("imageDisplay",cg.Sample(colorShader.Image("source",colorImage),cg.Input<ShaderFloat2>("uv"),cg.Constant(0f)));
        captureDefinition?.Invoke(definition);return c.Color("image-display",scene.Color,definition);
    }

    private static int ImageResourceRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));
        report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();
        report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);
            var build=job.Build(c=>ImageResourceCompose(c),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
            Check("image-public-authoring-build",build.Succeeded,string.Join(",",build.Diagnostics.Select(d=>d.Code)));
            var plan=build.RequirePlan();
            ImageResourceCpuChecks(plan,output);
            if(gpu)
            {
                var material=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment("surface-glow")).Package;
                var paths=DeferredPaths(options["--shaders"],material);
                var effects=new RenderPipelineShaderPaths(Path.Combine(options["--shaders"],"effects.comp.spv")){ImagePackingCompute=Path.Combine(options["--shaders"],"resource-pack.comp.spv")};
                ImageResourceGpuChecks(job,plan,material,paths,effects,report,output);
                report.GpuStatus="passed";
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));
        return report.Status=="passed"?0:1;
    }

    private static ColorPipelinePlan ImageCapacityPlan(PostShaderPackage generator,RenderResourceProfile profile,int computePasses,RenderDeviceCapabilities caps)
    {
        var b=new RenderTargetCompositionBuilder();b.Colors.UseResourceProfile(profile);var scene=b.Forward("geometry","main-scene","main-view");
        for(int i=0;i<computePasses;i++)b.Colors.Compute("capacity-"+i,generator,b.Colors.StorageBuffer("capacity-"+i,new(1,1)));
        return b.Compile(scene.Color,RenderTargetProfile.WindowsLight,caps);
    }

    private static void ImageResourceCpuChecks(ColorPipelinePlan plan,string output)
    {
        var generator=plan.ShaderPackage("user-signed-data");var sampler=plan.ShaderPackage("user-sample-1");
        string json=ColorPipelineJson.Write(plan),file=Path.Combine(output,"images-plan.json");File.WriteAllText(file,json);
        var restored=ColorPipelineJson.Load(file);
        using var declaration=JsonDocument.Parse(json);
        Check("image-json-schema11-owned-declaration",declaration.RootElement.GetProperty("schemaVersion").GetInt32()==11&&ColorPipelineJson.Write(restored)==json&&restored.InspectImages().SequenceEqual(plan.InspectImages())&&restored.InspectBuffers().SequenceEqual(plan.InspectBuffers())&&restored.ResourceProfile==RenderResourceProfile.Extended,
            "Plan JSON preserves Image channels/semantic, typed sample edges, transient lifetime and explicit Profile without pixel data.");
        var recompiled=RenderTargetCompositionBuilder.Recompile(plan,RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
        Check("image-recompile-preserves-resource-contract",recompiled.InspectImages().SequenceEqual(plan.InspectImages())&&recompiled.InspectBuffers().SequenceEqual(plan.InspectBuffers())&&recompiled.ResourceProfile==plan.ResourceProfile,
            "Profile recompilation retains image producers, lifetimes and capacity contract.");
        var b=new ColorPipelineBuilder();var source=b.StorageBuffer("source",RenderBufferExtent.Render);
        SurfaceReject("image-before-producer",()=>b.Image("early",source),"RENDER_BUFFER_PRODUCER_REQUIRED");
        b.Compute("source",generator,source);
        SurfaceReject("image-invalid-format",()=>b.Image("invalid",source,(RenderImageFormat)3),"RENDER_IMAGE_FORMAT");
        SurfaceReject("image-srgb-explicit-rejection",()=>b.Image("srgb",source,RenderImageFormat.Rgba32Float,ShaderSemantic.SrgbColor),"RENDER_IMAGE_SRGB_UNSUPPORTED");
        SurfaceReject("image-color-requires-four-channels",()=>b.Image("invalid-color",source,RenderImageFormat.Rg32Float,ShaderSemantic.LinearColor),"RENDER_IMAGE_COLOR_CHANNELS");
        SurfaceReject("image-owner-source",()=>new ColorPipelineBuilder().Image("foreign",source),"COLOR_PLAN_OWNER");
        var image=b.Image("image",source,RenderImageFormat.R32Float);
        var foreign=new ColorPipelineBuilder();var destination=foreign.StorageBuffer("destination",new(1,1));
        SurfaceReject("image-owner-sampling",()=>foreign.Compute("foreign",sampler,destination,samples:new Dictionary<string,ColorSampleBinding>{{"source",ColorSampleBinding.Image(image)}}),"COLOR_PLAN_OWNER");
        var transient=b.StorageBuffer("temporary",RenderBufferExtent.Render,lifetime:RenderResourceLifetime.FrameTransient);b.Copy("copy",source,transient);
        var history=b.NumericHistory("history");
        SurfaceReject("image-transient-history-rejected",()=>b.StoreHistory(history,transient),"COLOR_HISTORY_RETAINED_SOURCE_REQUIRED");
        SurfaceReject("image-profile-after-declaration",()=>b.UseResourceProfile(RenderResourceProfile.Extended),"RENDER_RESOURCE_PROFILE_BEFORE_DECLARATIONS");
        SurfaceReject("image-standard-seventeen-passes-rejected",()=>ImageCapacityPlan(generator,RenderResourceProfile.Standard,16,TargetDeclaredCapabilities()),"COLOR_HISTORY_GRAPH_BUDGET");
        var extended=ImageCapacityPlan(generator,RenderResourceProfile.Extended,23,TargetDeclaredCapabilities());
        Check("image-extended-twenty-four-passes",extended.Inspect().Length==24&&extended.InspectBuffers().Length==23&&extended.ResourceProfile==RenderResourceProfile.Extended,
            "The explicit Extended Profile permits 23 authored Compute producers and one automatic Tone pass; Standard still rejects pass 17.");
        SurfaceReject("image-extended-twenty-five-passes-rejected",()=>ImageCapacityPlan(generator,RenderResourceProfile.Extended,24,TargetDeclaredCapabilities()),"COLOR_HISTORY_GRAPH_BUDGET");
        AuthoringCatalogCpuChecks();
    }

    private static void ImageResourceValues(ForwardRenderer renderer,string name)
    {
        float[] original=renderer.ReadPipelineTensor("user-buffer-signed");
        Check(name+"-signed-finite",original.All(float.IsFinite)&&original.Min()<0&&original.Max()>0&&original.Where((_,i)=>i%4==3).All(v=>v==-.25f),"Source values include signed RGB and negative alpha; numerical sampling does not clamp or convert colors.");
        foreach(int channels in new[]{1,2,4})
        {
            float[] packed=renderer.ReadPipelineImage("user-image-channels-"+channels),sampled=renderer.ReadPipelineTensor("user-buffer-sample-"+channels);
            var expectedPacked=new float[13*7*channels];var expectedSampled=new float[original.Length];
            for(int pixel=0;pixel<13*7;pixel++)for(int component=0;component<4;component++)
            {
                float expected=component<channels?original[pixel*4+component]:component==3?1f:0f;
                expectedSampled[pixel*4+component]=expected;if(component<channels)expectedPacked[pixel*channels+component]=expected;
            }
            Check(name+"-packed-bits-"+channels,MemoryMarshal.AsBytes(expectedPacked.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(packed.AsSpan())),"Every retained R32/RG32/RGBA32 channel exactly matches the source float bits.");
            Check(name+"-texture-bits-"+channels,MemoryMarshal.AsBytes(expectedSampled.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(sampled.AsSpan())),"Every typed nearest texture sample exactly matches source bits, missing RGB zero and alpha one.");
        }
        float[] color=renderer.ReadPipelineTensor("user-buffer-color-data"),colorImage=renderer.ReadPipelineImage("user-image-color-image"),display=renderer.ReadPipelineTensor("user-color-image-display");
        Check(name+"-linear-color-bits",MemoryMarshal.AsBytes(color.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(colorImage.AsSpan()))&&Enumerable.Range(0,display.Length).All(i=>BitConverter.SingleToUInt32Bits(display[i])==BitConverter.SingleToUInt32Bits(color[i%4])),"LinearColor Image sampling preserves HDR and alpha before explicit Tone conversion.");
        SurfaceReject(name+"-transient-public-read-rejected",()=>renderer.ReadPipelineTensor("user-buffer-temporary"),"PIPELINE_RESOURCE_TRANSIENT: user-buffer-temporary");
    }

    private static Dictionary<string,byte[]> ImageResourceSnapshot(ForwardRenderer renderer,byte[] color)
    {
        var values=new Dictionary<string,byte[]>(StringComparer.Ordinal){["color.rgba"]=color};
        foreach(int channels in new[]{1,2,4})
        {
            values.Add("packed-"+channels+".f32",MemoryMarshal.AsBytes(renderer.ReadPipelineImage("user-image-channels-"+channels).AsSpan()).ToArray());
            values.Add("sample-"+channels+".f32",MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-sample-"+channels).AsSpan()).ToArray());
        }
        foreach(string id in new[]{"signed","color-data"})values.Add(id+".f32",MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-"+id).AsSpan()).ToArray());
        values.Add("color-image.f32",MemoryMarshal.AsBytes(renderer.ReadPipelineImage("user-image-color-image").AsSpan()).ToArray());
        values.Add("display.f32",MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-color-image-display").AsSpan()).ToArray());
        return values;
    }

    private static void ImageResourceGpuChecks(RenderAuthoringJob job,ColorPipelinePlan declared,MaterialShaderPackage material,ForwardShaderPaths paths,RenderPipelineShaderPaths effects,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(40,26,40,26);var scene=TargetScene(report.BuildHash);RenderDeviceCapabilities caps;
        using(var probe=new ForwardRenderer(paths,settings,effects))
        {caps=probe.Capabilities;report.Device=probe.DeviceInfo;probe.Dispose();report.Teardowns.Add(probe.Resources());}
        var plan=RenderTargetCompositionBuilder.Recompile(declared,RenderTargetProfile.WindowsLight,caps);
        Dictionary<string,byte[]> expected;
        using(var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan}))
        {
            try
            {
                var capture=renderer.CaptureComposition(scene,"main-scene");ImageResourceValues(renderer,"image-gpu");expected=ImageResourceSnapshot(renderer,capture.ColorRgba);
                SaveCompositionCapture("images",capture,report,output);
                long created=renderer.Resources().Created;_=renderer.DrawComposition(scene,"main-scene");
                Check("image-normal-no-transfer",renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&renderer.Resources().Created==created,"Normal Image production/consumption copies only GPU resources, with no image CPU transfer or new allocation.");
                ImageResourceValues(renderer,"image-repeat");
                var repeated=ImageResourceSnapshot(renderer,renderer.CapturePipelineDevelopment(scene.ToForwardFrameInput()).ColorRgba);
                Check("image-repeat-bits",expected.All(p=>repeated[p.Key].AsSpan().SequenceEqual(p.Value)),"A subsequent frame and retained diagnostic reads preserve all packed and sampled values.");
            }
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        }
        byte[] payload=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,plan);string package=Path.Combine(output,"images.dpv");File.WriteAllBytes(package,payload);
        var owned=DevelopmentPipelinePackage.Load(payload);
        Check("image-owned-compressed-color-envelope",payload.AsSpan(0,4).SequenceEqual("DPV6"u8)&&owned.PayloadSha256==Hash(payload),"Lossless DPV6 owns the full color closure inside the unchanged 512KiB physical budget; logical payload remains color v2.");
        var corruptLength=payload.ToArray();System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(corruptLength.AsSpan(4),DevelopmentPipelinePackage.MaximumExpandedBytes+1);
        SurfaceReject("image-owned-expanded-budget-rejected",()=>DevelopmentPipelinePackage.Load(corruptLength),"DEV_PIPELINE_EXPANDED_SIZE");
        SurfaceReject("image-owned-trailing-byte-rejected",()=>DevelopmentPipelinePackage.Load(payload.Concat(new byte[]{0}).ToArray()),"DEV_PIPELINE_EXPANDED_SIZE");
        Check("image-owned-contract",payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.ColorPipeline!.InspectImages().SequenceEqual(plan.InspectImages())&&owned.ColorPipeline.InspectBuffers().SequenceEqual(plan.InspectBuffers())&&owned.ColorPipeline.ResourceProfile==RenderResourceProfile.Extended,"Owned DPV retains the original Image/lifetime/Profile declaration and packing Shader inside its existing byte limit.");
        using(var restored=owned.CreateRenderer())
        {
            try
            {
                var restoredColor=restored.CaptureComposition(scene,"main-scene").ColorRgba;ImageResourceValues(restored,"image-owned-cold");
                var actual=ImageResourceSnapshot(restored,restoredColor);
                Check("image-owned-cold-all-bits",expected.All(p=>actual[p.Key].AsSpan().SequenceEqual(p.Value)),"Owned cold reconstruction exactly reproduces all image channels, sampled Float4 values and final Color.");
            }
            finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
        }
        string cook=Path.Combine(output,"cook"),detached=Path.Combine(output,"cook-detached");Directory.Move(cook,detached);
        try{ImageResourceChild(package,Path.Combine(output,"restored"),report.BuildHash,expected,report,output);}finally{Directory.Move(detached,cook);}
        using(var extended=new ForwardRenderer(paths,settings,effects with{ColorPipeline=ImageCapacityPlan(plan.ShaderPackage("user-signed-data"),RenderResourceProfile.Extended,23,caps)}))
        {
            try{var frame=extended.DrawComposition(scene,"main-scene");Check("image-extended-24-real-gpu",frame.Graph.Passes.Count(p=>p.Id.StartsWith("user-capacity-",StringComparison.Ordinal))==23&&extended.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"All 23 declared Compute producers and automatic Tone execute within the Extended graph capacity without readback.");}
            finally{extended.Dispose();report.Teardowns.Add(extended.Resources());}
        }
        using(var session=new PipelineDevelopmentSession(paths,settings,effects with{ColorPipeline=plan}))
        {
            try
            {
                byte[] previous=session.Capture(scene.ToForwardFrameInput()).ColorRgba;long revision=session.Revision;
                var accepted=session.TryApplyComposition(revision,plan,settings,effects,scene,"main-scene");
                if(accepted.PreviousTeardown is{} oldResources)report.Teardowns.Add(oldResources);
                Check("image-session-valid-transient-candidate",accepted.Applied&&session.Revision==revision+1&&accepted.Frame!.ColorRgba.SequenceEqual(previous),"Candidate validation reads every private transient/packing output while retaining the public read restrictions.");
                revision=session.Revision;
                RenderShaderDefinition? foreignDefinition=null;
                var foreignBuild=job.Build(c=>ImageResourceCompose(c,captureDefinition:d=>foreignDefinition=d),RenderTargetProfile.WindowsLight,caps);
                Check("image-parameter-foreign-same-declaration",foreignBuild.Succeeded&&foreignDefinition!.Program.IrSha256==plan.ShaderPackage("user-image-display").Program.IrSha256,"A separate builder creates the same program and resource IDs with different owned Image handles.");
                SurfaceReject("image-parameter-foreign-owner-rejected",()=>session.SetParameters(revision,"user-image-display",foreignDefinition!),"AUTHORING_PARAMETER_RESOURCES_CHANGED");
                Check("image-parameter-revision-kept",session.Revision==revision,"Invalid parameter rebinding does not replace the accepted resources or Revision.");
                byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"images-session.dpv"),saved);
                using(var savedRenderer=DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try{var savedColor=savedRenderer.CaptureComposition(scene,"main-scene").ColorRgba;var savedValues=ImageResourceSnapshot(savedRenderer,savedColor);Check("image-session-owned-save-cold",expected.All(p=>savedValues[p.Key].AsSpan().SequenceEqual(p.Value)),"Session saves its owned packing Shader and complete declaration for bit-identical cold reconstruction.");}
                    finally{savedRenderer.Dispose();report.Teardowns.Add(savedRenderer.Resources());}
                }
                foreach(bool invalidCoordinate in new[]{false,true})
                {
                    var bad=job.Build(c=>ImageResourceCompose(c,!invalidCoordinate,invalidCoordinate),RenderTargetProfile.WindowsLight,caps);
                    Check("image-invalid-build-"+invalidCoordinate,bad.Succeeded,string.Join(",",bad.Diagnostics.Select(d=>d.Code)));
                    var rejected=session.TryApplyComposition(revision,bad.RequirePlan(),settings,effects,scene,"main-scene");
                    if(rejected.CandidateTeardown is{} resources)report.Teardowns.Add(resources);
                    Check("image-nonfinite-rejected-"+invalidCoordinate,!rejected.Applied&&rejected.Code=="COLOR_PASS_NONFINITE_RESULT"&&session.Revision==revision&&rejected.CandidateTeardown is{Live:0,AllocationBytes:0}&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(previous),"Nonfinite source or disabled conditional sample coordinate rejects the candidate and preserves the accepted image/Revision; "+rejected.Code);
                }
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        Check("image-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),"Every successful renderer, cold restore, capacity renderer and rejected candidate reclaims its tracked resources.");
    }

    private static void ImageResourceChild(string package,string destination,string hash,Dictionary<string,byte[]> expected,PipelineReport report,string output)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string argument in new[]{"image-resource-restore","--payload",package,"--output",destination,"--build-hash",hash})start.ArgumentList.Add(argument);
        using var child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();
        File.WriteAllText(Path.Combine(output,"child.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(output,"child.stderr.log"),stderr.GetAwaiter().GetResult());
        Check("image-owned-different-pid",child.Id!=Environment.ProcessId&&child.ExitCode==0&&expected.All(p=>File.ReadAllBytes(Path.Combine(destination,p.Key)).AsSpan().SequenceEqual(p.Value)),"A different PID reproduces complete cold GPU values using only the owned DPV after source Cook folders are detached.");
        var resources=JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(destination,"resources.json")),PipelineJson.Default.ForwardNativeResources)??throw new RenderContractException("VERIFY_IMAGE_RESTORE_RESOURCES");report.Teardowns.Add(resources);
    }

    private static int ImageResourceRestore(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--output" or "--payload" or "--build-hash")||!options.TryAdd(args[i],args[++i]))return 2;
        try
        {
            string output=options["--output"];if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
            using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(options["--payload"])).CreateRenderer();
            try
            {
                var color=renderer.CaptureComposition(TargetScene(options["--build-hash"]),"main-scene").ColorRgba;
                ImageResourceValues(renderer,"image-child");foreach(var item in ImageResourceSnapshot(renderer,color))File.WriteAllBytes(Path.Combine(output,item.Key),item.Value);
            }
            finally{renderer.Dispose();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(renderer.Resources(),PipelineJson.Default.ForwardNativeResources));}
            return renderer.Resources() is{Live:0,AllocationBytes:0} resources&&resources.Created==resources.Destroyed?0:1;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
