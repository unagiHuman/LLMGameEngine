using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int Water1080Run(string[] args)
    {
        var options = new Dictionary<string,string>(); bool gpu = false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length || args[i] is not("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            GBufferHalfCpuChecks();AuthoringCatalogCpuChecks();
            var recipe=WaterFft();var reproduced=OceanFftAuthoring.Build(recipe.Settings);
            Check("water-console-reproducible-recipe",recipe.Settings.WindDirection==new Vector2(1,.3f)&&recipe.InitialSpectrum.ContentSha256==reproduced.InitialSpectrum.ContentSha256&&recipe.Bounds==reproduced.Bounds&&recipe.Shader.Uniforms.All(p=>p.Value.SequenceEqual(reproduced.Shader.Uniforms[p.Key])),"Retained authoring settings reproduce exact spectrum, bounds and uniforms; wind normalization is local and does not re-normalize exported settings.");
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            if(gpu){Water1080Gpu(cooker,options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static RenderSceneFrame WaterOverflowScene(RenderSceneFrame source, RenderShaderDefinition material)
    {
        var input=source.ToForwardFrameInput();var b=new RenderSceneBuilder();
        foreach(var mesh in input.Scene.Meshes)b.AddMesh(mesh);
        for(int i=0;i<input.Scene.Materials.Length;i++)b.AddMaterial(input.Scene.Materials[i] with{ProgramBinding=i==1?material.MaterialBinding("overflow"):null});
        for(int i=0;i<input.Scene.Instances.Length;i++)
        {var instance=input.Scene.Instances[i];b.AddInstance("overflow-instance-"+i,input.Scene.Meshes[instance.MeshIndex].Id,input.Scene.Materials[instance.MaterialIndex].Id,instance.World,instance.ObjectId,false);}
        return b.AddCamera("view",input.Scene.Camera).BuildFrame(input.Binding,"view",shadowEnabled:false,instanced:false);
    }

    private static void Water1080Gpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var fft=WaterFft();var scene=WaterScene(report.BuildHash,fft);var job=new RenderAuthoringJob(cooker);
        var optics=new WaterSurfaceOptions{ShoreFoamDepth=.55f,CrestFoamSlope=.001f,CrestFoamWidth=.015f,FoamStrength=.6f};
        OceanFftComposition? spectrum=null;WaterSurfaceComposition? water=null;
        RenderColor Compose(RenderAuthoringComposer c,RenderGBufferLayout layout,WaterSurfaceOptions? values=null,bool console=false,RenderShaderDefinition? overflow=null)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
            if(overflow is not null)c.Material("overflow",overflow);
            spectrum=fft.Compose(c,"fft",console?"game-sphere":"water");
            var rb=new RenderGBufferLightingBuilder(layout);
            var reflection=rb.BuildRadiance("waterReflectionRadiance",rb.Graph.Constant(new Vector3(.8f,.9f,1.2f),ShaderSemantic.LinearColor),addEmission:false);
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:layout),
                memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,
                outputs:new Dictionary<string,RenderGBufferLightingDefinition>{{"reflection",reflection}},guideStorage:RenderDeferredGuideStorage.GBufferImage,
                layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:layout))]);
            water=WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",values??optics,reflection:view.Lighting["reflection"]);return water.Color;
        }
        byte[] full32,half,consoleBase,consoleAlternate;long logical32=0,logicalHalf=0,peak=0,allocated=0;double meanError=0;int p99=0,maxError=0;var walls=new List<double>();
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var first=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,RenderGBufferLayout.Standard),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(first,report);Check("water-half-reference-apply",first.Applied,string.Join(';',first.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var reference=session.Capture(scene.ToForwardFrameInput());var refDepth=session.ReadDeferredGBuffer("depth");var refIds=session.ReadDeferredGBuffer("objectId");var refNormal=session.ReadDeferredGBuffer("normal-rough");
                full32=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"water-rgba32.dpv"),full32);
                var next=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,RenderGBufferLayout.StandardHalf),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(next,report);Check("water-half-apply",next.Applied,string.Join(';',next.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var current=session.Capture(scene.ToForwardFrameInput());var ids=session.ReadDeferredGBuffer("objectId");var depth=session.ReadDeferredGBuffer("depth");
                var normal=session.ReadDeferredGBuffer("normal-rough");
                Check("water-half-exact-depth-id",ids.ObjectIds.SequenceEqual(refIds.ObjectIds)&&depth.Values.SequenceEqual(refDepth.Values),"Half applies only to Surface RGBA planes; native Depth and uint ObjectId remain exact.");
                float normalError=normal.Values.Zip(refNormal.Values,(a,b)=>MathF.Abs(a-b)).Max();
                Check("water-half-normal-precision",normal.Format=="R16G16B16A16Sfloat"&&normalError<=.001f,"Raw guide is half-quantized; water explicitly normalizes before Snell/Fresnel, max component error="+normalError);
                var errors=current.ColorRgba.Zip(reference.ColorRgba,(a,b)=>Math.Abs(a-b)).Order().ToArray();meanError=errors.Average();p99=errors[(int)(errors.Length*.99)];maxError=errors[^1];
                Check("water-half-image-quality",meanError<1&&p99<=8,"Fixed same-scene comparison: mean byte difference="+meanError+", p99="+p99+", max="+maxError+"; refraction boundary maximum is reported separately.");
                var activeSpectrum=spectrum!;job.SetParameters(session,session.Revision,activeSpectrum.TimePassId,fft.WithTime(.75f));current=session.Capture(scene.ToForwardFrameInput());
                half=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"water-half.dpv"),half);
                using(var cold=DevelopmentPipelinePackage.Load(half).CreateRenderer())
                {
                    try{var restored=cold.CaptureComposition(scene,"world");Check("water-half-owned-cold",restored.ColorRgba.SequenceEqual(current.ColorRgba)&&cold.InspectDeferredGeometry().Images.Count(i=>i.Format=="R16G16B16A16Sfloat")==3,"Owned layout v2 and current Time restore exact pixels without Compile.");}
                    finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
                }
                var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();
                var overflow=b.BuildSurface("halfOverflow",surface with{Emission=b.Graph.Constant(new Vector3(65536),ShaderSemantic.LinearColor)});
                var badScene=WaterOverflowScene(scene,overflow);long revision=session.Revision;
                var bad=job.TryApply(session,revision,badScene,"world",settings,effects,c=>Compose(c,RenderGBufferLayout.StandardHalf,overflow:overflow),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(bad,report);
                Check("water-half-unused-emission-overflow-old-hold",!bad.Applied&&bad.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal))&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(half)&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(current.ColorRgba),"Finite float32 Emission 65536 overflows explicit Half even when authored Lighting does not consume it; existing all-plane GPU guard rejects the complete candidate and preserves old pixels/current values. Applied="+bad.Applied+", diagnostics="+string.Join(';',bad.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var consoleScene=WaterScene(report.BuildHash,fft,consoleMeshes:true);
                var consoleApply=job.TryApply(session,session.Revision,consoleScene,"world",settings,effects,c=>Compose(c,RenderGBufferLayout.StandardHalf,console:true),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(consoleApply,report);Check("water-console-owned-baseline",consoleApply.Applied,string.Join(';',consoleApply.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                consoleBase=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"console-water.dpv"),consoleBase);
                var alternate=job.TryApply(session,session.Revision,consoleScene,"world",settings,effects,c=>Compose(c,RenderGBufferLayout.StandardHalf,optics with{Absorption=new(.6f,.12f,.03f),FoamStrength=.15f,RefractionStrength=.5f},console:true),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(alternate,report);Check("water-console-owned-optics-alternate",alternate.Applied,string.Join(';',alternate.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                consoleAlternate=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"console-water-alternate.dpv"),consoleAlternate);
                File.WriteAllText(Path.Combine(output,"console-water.json"),JsonSerializer.Serialize(new WaterConsoleConfiguration(fft.Settings),Water1080Json.Default.WaterConsoleConfiguration)+"\n");
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        var old=DevelopmentPipelinePackage.Load(full32);logical32=old.Deferred!.LogicalBytes(1920,1080,includeSurfaceGuides:true,includeGuideImage:true);
        Reject("water-1080-rgba32-budget-refused",()=>{using var refused=old.CreateGpuPresentationRenderer();});
        var package=DevelopmentPipelinePackage.Load(half);logicalHalf=package.Deferred!.LogicalBytes(1920,1080,includeSurfaceGuides:true,includeGuideImage:true);
        using(var renderer=package.CreateGpuPresentationRenderer())
        {
            try
            {
                var displayScene=WaterScene(report.BuildHash,fft,width:1920,height:1080);var capture=renderer.CaptureComposition(displayScene,"world");
                var main=renderer.InspectDeferredGeometry();var layer=renderer.InspectDeferredLayer("background");
                allocated=main.AllocationBytes+renderer.InspectDeferredLighting().AllocationBytes+renderer.InspectDeferredOutput("reflection").AllocationBytes+layer.Geometry.AllocationBytes+layer.Lighting.AllocationBytes;
                Check("water-1080-actual-half-images",capture.RenderWidth==1920&&capture.RenderHeight==1080&&main.Images.Count(i=>i.Format=="R16G16B16A16Sfloat")==3&&layer.Geometry.Images.Count(i=>i.Format=="R16G16B16A16Sfloat")==3&&main.Images.Single(i=>i.Id=="objectId").Format=="R32Uint","Both actual 1080p G-buffers have three native RGBA16F planes and exact R32uint IDs.");
                Check("water-1080-budget",logical32>RenderDeferredPipelineDefinition.MaximumMemoryBudget&&logicalHalf<=RenderDeferredPipelineDefinition.MaximumMemoryBudget&&allocated<=RenderDeferredPipelineDefinition.MaximumMemoryBudget,"Dedicated logical32="+logical32+", half="+logicalHalf+", observed native dedicated="+allocated+"; max256MiB unchanged.");
                PngCapture.Write(Path.Combine(output,"water-1080p.png"),capture.ColorRgba,1920,1080);
                Reject("water-1080-full-plane-readback-bounded",()=>renderer.ReadDeferredGBuffer("normal-rough"));
                var roi=renderer.ReadDeferredGBuffer("normal-rough",800,400,32,32);Check("water-1080-half-roi",roi.Values.Length==32*32*4&&roi.Values.All(float.IsFinite),"Explicit bounded Half ROI decodes to float32 diagnostics.");
                for(int i=0;i<15;i++)
                {
                    renderer.SetColorUniforms("user-fft-spectrum",fft.WithTime(.75f+i/60f).Uniforms);var before=renderer.Resources();long guard=renderer.InspectGeometryValidation().Single().HostMappedBytes;
                    var watch=Stopwatch.StartNew();var ordinary=renderer.DrawComposition(displayScene,"world");watch.Stop();var after=renderer.Resources();if(i>=3)walls.Add(watch.Elapsed.TotalMilliseconds);
                    Check("water-1080-draw-"+i,ordinary.ColorRgba.Length==0&&after.SubmittedSerial-before.SubmittedSerial==1&&after.Created==before.Created&&renderer.LastReadbackObservation() is{Copies.Length:0,HostMappedBytes:0}&&renderer.InspectGeometryValidation().Single().HostMappedBytes-guard==16,"Animated FFT/layer/water one Submit, usual image transfer0, geometry guard16B and native creation0.");
                }
                peak=renderer.Resources().PeakAllocationBytes;
            }
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        }
        walls.Sort();File.WriteAllText(Path.Combine(output,"water-memory.json"),JsonSerializer.Serialize(new Water1080Evidence(logical32,logicalHalf,allocated,peak,meanError,p99,maxError,walls.ToArray()),Water1080Json.Default.Water1080Evidence)+"\n");
        Check("water-1080-short-cost",true,"12 warm offscreen draws median="+(walls[5]+walls[6])*.5+"ms, max="+walls[^1]+"ms; actual Present and long-term 60FPS are separate.");
        Check("water-1080-reclaimed",report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"Tracked accepted/rejected/cold/display owners reclaim GPU objects and allocations.");
    }
}

internal sealed record WaterConsoleConfiguration(OceanFftSettings Waves,string TimePassId="fft-spectrum",float SecondsPerTick=1f/64f,bool MovingCamera=true);
internal sealed record Water1080Evidence(long Rgba32LogicalBytes,long HalfLogicalBytes,long HalfDedicatedNativeBytes,long TotalPeakNativeBytes,double MeanColourByteError,int P99ColourByteError,int MaximumColourByteError,double[] WarmDrawMilliseconds);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,IncludeFields=true)]
[JsonSerializable(typeof(WaterConsoleConfiguration))]
[JsonSerializable(typeof(Water1080Evidence))]
internal sealed partial class Water1080Json:JsonSerializerContext;
