using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int OceanPriorityRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders" or "--phase" or "--package")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string phase=options.GetValueOrDefault("--phase","choppy");
        if(phase is not ("choppy" or "cascade" or "environment" or "motion" or "coast" or "underwater" or "interaction" or "api" or "cost")||phase=="cost"&&!options.ContainsKey("--package"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            OceanChoppyCpu(options["--engine-root"]);
            if(phase=="api")AuthoringCatalogCpuChecks();
            if(gpu)
            {
                if(phase=="cost")OceanCostGpu(options["--package"],output,report);
                else if(phase=="choppy")
                {
                    using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                    OceanChoppyGpu(cooker,options["--shaders"],output,report);
                    using var foamCooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook-foam"));
                    OceanChoppyFoamGpu(foamCooker,options["--shaders"],output,report);
                }
                else
                {
                    using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                    switch(phase)
                    {
                        case "cascade":OceanCascadeGpu(cooker,options["--shaders"],output,report);break;
                        case "environment":OceanEnvironmentGpu(cooker,options["--shaders"],output,report);break;
                        case "motion":OceanMotionGpu(cooker,options["--shaders"],output,report,options["--engine-root"]);break;
                        case "coast":OceanCoastGpu(cooker,options["--shaders"],output,report);break;
                        case "underwater":OceanUnderwaterGpu(cooker,options["--shaders"],output,report);break;
                        case "interaction":OceanInteractionGpu(cooker,options["--shaders"],output,report);break;
                    }
                }
                report.GpuStatus="passed";
                Check("ocean-priority-reclaimed",report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"All tracked owners reclaimed; no resource-budget increase.");
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static OceanFftDefinition PriorityFft(int n=64,float chop=.6f)=>OceanFftAuthoring.Build(new()
    {Resolution=n,GridResolution=Math.Min(n,64),Size=new(6,5),MaximumAmplitude=.35f,Seed=7,Choppiness=chop});

    private static void OceanChoppyCpu(string root)
    {
        var original=OceanFftAuthoring.Build(new(){Resolution=64,Size=new(6,5),MaximumAmplitude=.35f,Seed=7});
        var old=DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(root,"artifacts/water-foam-fft/gpu-v8/fft-64.dpv")));
        Check("ocean-choppy-zero-owned-ir",original.Shader.Program.IrSha256==old.ColorPipeline!.ShaderPackage("user-fft-spectrum").Program.IrSha256,
            "Default zero preserves the previously accepted evolution IR and exact seed contract.");
        var recipe=PriorityFft();var zero=PriorityFft(chop:0);float shift=0,seam=0;
        foreach(float time in new[]{0f,.37f})foreach(var uv in new[]{new Vector2(.25f,.375f),new Vector2(.5f,.5f),new Vector2(.75f,.625f)})
        {
            var choppy=recipe.Evaluate(uv,time);var plain=zero.Evaluate(uv,time);
            shift=MathF.Max(shift,new Vector2(choppy.Position.X-plain.Position.X,choppy.Position.Z-plain.Position.Z).Length());
            var metrics=recipe.EvaluateMetrics(uv,time);
            Check("ocean-choppy-cpu-metric-"+time+"-"+uv,Vector3.Distance(choppy.Normal,Vector3.Normalize(choppy.Normal))<1e-6f&&float.IsFinite(metrics.X)
                &&MathF.Abs(metrics.X-(metrics.Y*metrics.Z-metrics.W))<1e-6f,"Independent double DFT and periodic differences produce finite unit normals and determinant-consistent metrics.");
            var left=recipe.Evaluate(new(0,uv.Y),time);var right=recipe.Evaluate(new(1,uv.Y),time);
            seam=MathF.Max(seam,Vector3.Distance(left.Normal,right.Normal));
            seam=MathF.Max(seam,MathF.Abs(left.Position.Y-right.Position.Y));
        }
        Check("ocean-choppy-cpu-horizontal-seam",shift>1e-5f&&seam<1e-5f,"Horizontal waves move and retain periodic edge height/normals.");
        Reject("ocean-choppy-negative",()=>PriorityFft(chop:-1));
        Reject("ocean-choppy-over-bound",()=>PriorityFft(chop:11));
    }

    private static void OceanChoppyGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var recipe=PriorityFft();var material=OceanReflectiveMaterial();var scene=FftScene(report.BuildHash,recipe,material);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        using var session=job.CreateSession(paths,settings,effects);OceanFftComposition? waves=null;
        try
        {
            var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
            {c.Resources.UseResourceProfile(RenderResourceProfile.Extended);waves=recipe.Compose(c,"fft","water");c.Material("waterSurface",material);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(result,report);Check("ocean-choppy-public-apply",result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            double maximum=0;int cells=recipe.GridResolution;
            foreach(float time in new[]{0f,.37f})
            {
                job.SetParameters(session,session.Revision,waves!.TimePassId,recipe.WithTime(time));session.Draw(input);
                var vertices=session.ReadPipelineTensor(waves.Vertices.ResourceId);var metrics=session.ReadPipelineTensor(waves.ChoppyMetrics!.ResourceId);
                foreach(var point in new[]{(0,0),(cells,0),(0,cells),(cells,cells),(1,3),(cells/2,cells/2),(cells/3,cells/5),(cells-2,cells-1)})
                {
                    var vertex=recipe.EvaluateVertex(point.Item1,point.Item2,time);float[] expected=[vertex.Position.X,vertex.Position.Y,vertex.Position.Z,vertex.Normal.X,vertex.Normal.Y,vertex.Normal.Z,vertex.Uv.X,vertex.Uv.Y];
                    int offset=(point.Item2*recipe.Grid.Width+point.Item1)*8;
                    for(int i=0;i<8;i++)maximum=Math.Max(maximum,Math.Abs((double)vertices[offset+i]-expected[i]));
                    var m=recipe.EvaluateMetrics(new((float)point.Item1/cells,(float)point.Item2/cells),time);
                    float[] em=[m.X,m.Y,m.Z,m.W];int mo=((point.Item2%cells)*cells+point.Item1%cells)*4;
                    for(int i=0;i<4;i++)maximum=Math.Max(maximum,Math.Abs((double)metrics[mo+i]-em[i]));
                }
                Check("ocean-choppy-sparse-dft-"+time.ToString(CultureInfo.InvariantCulture),maximum<.0005&&vertices.All(float.IsFinite)&&metrics.All(float.IsFinite),
                    "Independent double DFT lattice differences versus actual positions/normals/Jacobian; maximum="+maximum.ToString("R",CultureInfo.InvariantCulture));
            }
            var capture=session.Capture(input);var owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"choppy.dpv"),owned);
            using(var cold=DevelopmentPipelinePackage.Load(owned).CreateRenderer())
            {try{Check("ocean-choppy-owned-cold",cold.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(capture.ColorRgba),"Complete choppy resource declarations restore compiler-free.");}finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}}
            int cooked=cooker.CookCount;long created=session.Resources().Created;
            for(int i=0;i<4;i++)
            {
                var before=session.Resources();job.SetParameters(session,session.Revision,waves!.TimePassId,recipe.WithTime(.5f+i/60f));var frame=session.Draw(input);
                Check("ocean-choppy-ordinary-"+i,frame.ColorRgba.Length==0&&cooker.CookCount==cooked&&session.Resources().Created==created
                    &&session.Resources().SubmittedSerial-before.SubmittedSerial==1&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Choppy animation uses one Submit, no ordinary image/tensor transfer, no Cook/native objects.");
            }
            PngCapture.Write(Path.Combine(output,"choppy.png"),capture.ColorRgba,OceanWidth,OceanHeight);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static void OceanChoppyFoamGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var strong=PriorityFft();float safeChop=MathF.Min(.6f,.2f*.6f/strong.HorizontalDisplacementLipschitzBound);
        var recipe=PriorityFft(chop:safeChop);var scene=WaterScene(report.BuildHash,recipe);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        using var session=job.CreateSession(paths,settings,effects);OceanFftComposition? waves=null;WaterFoamComposition? foam=null;
        RenderColor Compose(RenderAuthoringComposer c)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);waves=recipe.Compose(c,"fft","water");
            foam=WaterFoamAuthoring.Build(c,"foam",(b,uv,world)=>WaterFoamAuthoring.WorldJacobianSource(b,waves,world,1f,.02f),
                new WaterFoamOptions{Resolution=32,Size=recipe.Settings.Size,Origin=recipe.Settings.Origin-new Vector3(3,0,2.5f)});
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:RenderGBufferLayout.StandardHalf),
                memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:RenderGBufferLayout.StandardHalf))]);
            return WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",accumulatedFoam:foam,options:new(){FoamStrength=0}).Color;
        }
        try
        {
            var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,Compose,RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(result,report);Check("ocean-choppy-world-foam-apply",result.Applied,"Explicit contractive recipe: choppiness="+safeChop+", L="+recipe.HorizontalDisplacementLipschitzBound+"; "+string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            session.Draw(input);long generation=session.InspectColorHistory().Single().Generation;
            job.SetParameters(session,session.Revision,waves!.TimePassId,recipe.WithTime(.1f));job.SetParameters(session,session.Revision,foam!.PassId,foam.WithTime(.1f));session.Draw(input);
            var field=session.ReadPipelineTensor(foam.Field.ResourceId);
            Check("ocean-choppy-world-foam-injection",field.All(float.IsFinite)&&field.Where((_,i)=>i%4==0).Any(v=>v>.001f)
                &&session.InspectColorHistory().Single().Generation==generation,"Compression at displaced world locations injects real foam without resetting its clock History.");
            session.Draw(WaterScene(report.BuildHash,recipe,.5f).ToForwardFrameInput());
            Check("ocean-choppy-world-foam-camera-stable",field.SequenceEqual(session.ReadPipelineTensor(foam.Field.ResourceId)),"Moving camera at the same time keeps the anchored world field bit-identical.");
            var capture=session.Capture(input);PngCapture.Write(Path.Combine(output,"choppy-foam.png"),capture.ColorRgba,OceanWidth,OceanHeight);
            File.WriteAllBytes(Path.Combine(output,"choppy-foam.dpv"),job.SaveCurrent(session));
            var builder=new RenderShaderBuilder(RenderShaderKind.Compute);
            Reject("ocean-choppy-world-inverse-budget",()=>WaterFoamAuthoring.WorldJacobianSource(builder,waves,builder.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),inverseIterations:1));
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
