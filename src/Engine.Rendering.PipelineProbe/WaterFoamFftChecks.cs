using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int WaterFoamFftRun(string[] args)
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
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            WaterFoamFftCpu();AuthoringCatalogCpuChecks();
            if(gpu)
            {
                using(var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook-fft")))
                    WaterLargeFftGpu(cooker,options["--shaders"],output,report);
                using(var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook-foam")))
                    WaterFoamGpu(cooker,options["--shaders"],output,report,options["--engine-root"]);
                report.GpuStatus="passed";
                Check("water-advance-reclaimed",report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"Accepted/cold/rejected/display owners reclaim tracked GPU resources.");
            }
            Check("water-advance-scope",true,"One periodic world-plane foam History and N64/256 radix-2 GPU transforms. Derived History is cold after owned load. No choppy/Jacobian, cascade/LOD, underwater or long-term 60FPS certification.");
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void WaterFoamFftCpu()
    {
        foreach(int n in new[]{8,16,32,64,128,256})
        {
            var fft=OceanFftAuthoring.Build(new(){Resolution=n,Size=new(6,5),MaximumAmplitude=.35f,Seed=7});
            Check("water-large-fft-cpu-"+n,fft.ComputePassCount<=10&&fft.Grid.VertexCount<=65536&&fft.CreateGeometry("water").Indices.Length<=196608
                &&fft.Grid.BufferExtent.Width<=512&&fft.InitialSpectrum.LogicalBytes==n*n*4&&fft.HeightBound<=.35f,
                "FFT size and raster grid are independent; strict existing pass/mesh/buffer/save budgets remain.");
            var duplicate=OceanFftAuthoring.Build(fft.Settings);
            Check("water-large-fft-owned-settings-"+n,fft.Bounds==duplicate.Bounds&&fft.InitialSpectrum.ContentSha256==duplicate.InitialSpectrum.ContentSha256
                &&fft.Shader.Program.IrSha256==duplicate.Shader.Program.IrSha256,"Owned author settings reproduce deterministic coefficient bytes and shader intent.");
        }
        Reject("water-large-fft-512-save-budget",()=>OceanFftAuthoring.Build(new(){Resolution=512}));
        Reject("water-large-fft-grid-budget",()=>OceanFftAuthoring.Build(new(){Resolution=256,GridResolution=256}));
        var options=new WaterFoamOptions{ProductionRate=2,DecayRate=.5f};
        double expected=1-Math.Exp(-2d*.2d);
        Check("water-foam-cpu-independent-rate",Math.Abs(WaterFoamAuthoring.EvaluateCoverage(0,1,.2f,options)-expected)<1e-6,"Independent scalar production/decay reference.");
        Check("water-foam-cpu-zero-step",Math.Abs(WaterFoamAuthoring.EvaluateCoverage(.4f,1,0,options)-.4f)<1e-7,"Repeated same-time frame does not advance foam.");
        Reject("water-foam-cpu-options",()=>WaterFoamAuthoring.EvaluateCoverage(0,1,.1f,options with{DecayRate=-1}));
        var clock=new RenderShaderBuilder(RenderShaderKind.Compute);var time=clock.HistoryClockUniform("clock",0);
        clock.Graph.RegisterNative(new("clockRecord",ShaderValueType.Float4,ShaderSemantic.None,[new("t",ShaderValueType.Float)],"float4(t,0.0,0.0,1.0)",[ShaderStage.Compute],["float32"]));
        var definition=clock.Build("clockIntent",clock.Graph.Call<ShaderFloat4>("clockRecord",null,ShaderValue.From(time.Expression)));
        Check("water-history-clock-owned-intent",definition.HistoryClockUniforms.Contains("clock")&&definition.WithParameter(time,.5f).HistoryClockUniforms.Contains("clock"),"Explicit scalar Clock declaration follows value edits without changing Shader IR.");
    }

    private static void WaterLargeFftGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var evidence=new List<WaterLargeFftEvidence>();
        foreach(int n in new[]{64,256})
        {
            var fft=OceanFftAuthoring.Build(new(){Resolution=n,Size=new(6,5),MaximumAmplitude=.35f,Seed=7});
            var material=OceanReflectiveMaterial();var scene=FftScene(report.BuildHash,fft,material);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
            using var session=job.CreateSession(paths,settings,effects);OceanFftComposition? waves=null;var times=new List<double>();double maximum=0;int savedBytes=0;
            try
            {
                var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
                {c.Resources.UseResourceProfile(RenderResourceProfile.Extended);waves=fft.Compose(c,"fft","water");c.Material("waterSurface",material);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(result,report);Check("water-large-fft-gpu-apply-"+n,result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                int cooked=cooker.CookCount;long native=session.Resources().Created;
                foreach(float time in new[]{0f,.37f})
                {
                    job.SetParameters(session,session.Revision,waves!.TimePassId,fft.WithTime(time));session.Draw(input);
                    var vertices=session.ReadPipelineTensor(waves.Vertices.ResourceId);int cells=fft.Grid.Width-1;
                    foreach(var point in new[]{(0,0),(cells,0),(0,cells),(cells,cells),(1,3),(cells/2,cells/2),(cells/3,cells/5),(cells-2,cells-1)})
                    {
                        var v=fft.EvaluateVertex(point.Item1,point.Item2,time);float[] expected=[v.Position.X,v.Position.Y,v.Position.Z,v.Normal.X,v.Normal.Y,v.Normal.Z,v.Uv.X,v.Uv.Y];
                        int offset=(point.Item2*fft.Grid.Width+point.Item1)*8;
                        for(int i=0;i<8;i++)maximum=Math.Max(maximum,Math.Abs((double)vertices[offset+i]-expected[i]));
                    }
                    Check("water-large-fft-sparse-dft-"+n+"-"+time.ToString(CultureInfo.InvariantCulture),vertices.Length==fft.Grid.VertexCount*8&&vertices.All(float.IsFinite)&&maximum<.0002d,
                        "Sparse independent double DFT at corners/interior and two times; max component error="+maximum.ToString("R",CultureInfo.InvariantCulture));
                    var spatial=session.ReadPipelineTensor(waves.SpatialBuffer.ResourceId);float imaginary=0;for(int i=1;i<spatial.Length;i+=4)imaginary=MathF.Max(imaginary,MathF.Abs(spatial[i]));
                    Check("water-large-fft-real-"+n+"-"+time.ToString(CultureInfo.InvariantCulture),imaginary<.00001f,"Hermitian height imaginary maximum="+imaginary);
                }
                var capture=session.Capture(input);var saved=job.SaveCurrent(session);savedBytes=saved.Length;File.WriteAllBytes(Path.Combine(output,"fft-"+n+".dpv"),saved);
                using(var cold=DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try{Check("water-large-fft-owned-cold-"+n,cold.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(capture.ColorRgba),"Full spectrum, fused transform, coarse Grid and current Time restore without a compiler.");}
                    finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
                }
                for(int i=0;i<9;i++)
                {
                    var before=session.Resources();job.SetParameters(session,session.Revision,waves!.TimePassId,fft.WithTime(.4f+i/60f));
                    var watch=Stopwatch.StartNew();var frame=session.Draw(input);watch.Stop();if(i>=3)times.Add(watch.Elapsed.TotalMilliseconds);
                    Check("water-large-fft-ordinary-"+n+"-"+i,frame.ColorRgba.Length==0&&cooker.CookCount==cooked&&session.Resources().Created==native
                        &&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Uniform-only animation; ordinary image/tensor transfer0 and no Cook/native object creation.");
                }
                evidence.Add(new(n,fft.Grid.Width-1,fft.ComputePassCount,fft.LogicalBufferBytes,fft.InitialSpectrum.LogicalBytes,savedBytes,maximum,times.ToArray()));
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        File.WriteAllText(Path.Combine(output,"large-fft.json"),JsonSerializer.Serialize(evidence.ToArray(),WaterAdvanceJson.Default.WaterLargeFftEvidenceArray)+"\n");
    }

    private static void WaterFoamGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report,string engineRoot)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var job=new RenderAuthoringJob(cooker);var fft=WaterFft();var scene=WaterScene(report.BuildHash,fft);var input=scene.ToForwardFrameInput();
        var optics=new WaterSurfaceOptions{FoamStrength=0};
        var options=new WaterFoamOptions{Resolution=16,Origin=new(-3,0,-2.5f),Size=new(6,5),Flow=new(3.75f,0),ProductionRate=2,DecayRate=.5f};
        OceanFftComposition? waves=null;WaterFoamComposition? foam=null;WaterSurfaceComposition? water=null;RenderShaderParameter<ShaderFloat>? gain=null;
        RenderColor Compose(RenderAuthoringComposer c,bool invalid=false)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);waves=fft.Compose(c,"fft","water");
            foam=WaterFoamAuthoring.Build(c,"foam",(shader,uv,world)=>
            {
                if(invalid)return shader.Graph.Constant(1.5f);
                gain=shader.Uniform("sourceGain",1f);
                shader.Graph.RegisterNative(new("foamTestStripe",ShaderValueType.Float,ShaderSemantic.None,
                    [new("uv",ShaderValueType.Float2),new("time",ShaderValueType.Float),new("gain",ShaderValueType.Float)],
                    "(uv.x<0.25&&time<0.1?gain:0.0)",[ShaderStage.Compute],["float32"]));
                return shader.Graph.Call<ShaderFloat>("foamTestStripe",null,ShaderValue.From(uv),ShaderValue.From(shader.RequireParameter<ShaderFloat>("waterFoamTime").Expression),ShaderValue.From(gain.Expression));
            },options);
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:RenderGBufferLayout.StandardHalf),
                memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:RenderGBufferLayout.StandardHalf))]);
            water=WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",accumulatedFoam:foam,options:optics);return water.Color;
        }
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c),RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(result,report);Check("water-foam-public-apply",result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var acceptedFoam=foam!;var acceptedWaves=waves!;var acceptedWater=water!;var acceptedGain=gain!;
                void Time(float seconds)
                {job.SetParameters(session,session.Revision,acceptedWaves.TimePassId,fft.WithTime(seconds));job.SetParameters(session,session.Revision,acceptedFoam.PassId,acceptedFoam.WithTime(seconds));}
                session.Draw(input);var initial=session.ReadPipelineTensor(acceptedFoam.Field.ResourceId);long generation=session.InspectColorHistory().Single().Generation;
                Check("water-foam-cold-empty",initial.Where((_,i)=>i%4==0).All(f=>f==0),"Derived field starts empty; author explicitly chooses first-frame integration.");
                Time(.05f);session.Draw(input);var first=session.ReadPipelineTensor(acceptedFoam.Field.ResourceId);float injected=(float)(1-Math.Exp(-2d*.05d));
                bool correct=true;for(int i=0;i<16*16;i++)correct&=Math.Abs(first[i*4]-(i%16<4?injected:0))<2e-6;
                Check("water-foam-production-independent",correct&&session.InspectColorHistory().Single().Generation==generation,"First step fills only the stripe; both clock updates preserve the accepted History generation.");
                Time(.15f);var warm=session.Capture(input);var shifted=session.ReadPipelineTensor(acceptedFoam.Field.ResourceId);double max=0;
                for(int i=0;i<16*16;i++){int donor=(i/16)*16+(i%16+15)%16;max=Math.Max(max,Math.Abs(shifted[i*4]-first[donor*4]*Math.Exp(-.5d*.1d)));}
                Check("water-foam-advection-decay",max<8e-6&&shifted.Where((_,i)=>i%4==0).Any(f=>f>.05f),"One world-grid cell of explicit flow and independent exponential decay after source removal; max="+max);
                var signals=session.ReadPipelineTensor(acceptedWater.Signal.ResourceId);
                Check("water-foam-public-signal-union",signals.Where((_,i)=>i%4==3).Any(f=>f>.02f),"Accumulated field reaches the actual water Signal.w and Color while instantaneous foam is disabled.");
                session.Capture(input);Check("water-foam-same-time-bit-idempotent",session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).SequenceEqual(shifted),"Diagnostic Capture and repeated Draw at the same completed clock do not inject/decay/advect twice.");
                var moved=WaterScene(report.BuildHash,fft,.5f).ToForwardFrameInput();session.Draw(moved);
                Check("water-foam-camera-world-stability",session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).SequenceEqual(shifted)&&session.InspectColorHistory().Single().Generation==generation,"Camera movement does not move or cold-reset the world field.");
                byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"foam.dpv"),saved);var owned=DevelopmentPipelinePackage.Load(saved);
                Check("water-foam-owned-clock-policy",owned.ColorPipeline!.UsesHistoryClocks&&owned.ColorPipeline.Inspect().Single(p=>p.Id==acceptedFoam.PassId).HistoryClockUniforms!.Contains("waterFoamTime"),"Clock role survives owned Plan22 save/load; raw GPU History is excluded.");
                using(var cold=owned.CreateRenderer())
                {
                    try
                    {
                        Check("water-foam-owned-starts-cold",cold.InspectColorHistory().Single() is{Valid:false,Frames:0},"Owner creation does not restore a stale numerical GPU cache.");
                        var coldFrame=cold.CaptureComposition(scene,"world");var coldField=cold.ReadPipelineTensor(acceptedFoam.Field.ResourceId);
                        Check("water-foam-owned-empty-and-idempotent",coldField.Where((_,i)=>i%4==0).All(f=>f==0)&&cold.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(coldFrame.ColorRgba),"Current clocks restore; two same-time cold frames remain empty and pixel-identical.");
                    }
                    finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
                }
                long revision=session.Revision;var beforeHistory=session.ReadColorHistory(acceptedFoam.History.Id);
                var rejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(rejected,report);
                Check("water-foam-invalid-source-old-warm",!rejected.Applied&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved)
                    &&session.ReadColorHistory(acceptedFoam.History.Id).SequenceEqual(beforeHistory),"Nonfinite/out-of-range injection cannot replace the warm field/owned values: "+string.Join(';',rejected.Diagnostics.Select(d=>d.Code)));
                Time(.05f);session.Draw(input);
                Check("water-foam-clock-rewind-empty",session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).Where((_,i)=>i%4==0).All(f=>f==0),"Clock reversal starts empty without integrating backward.");
                Time(.08f);session.Draw(input);
                Check("water-foam-after-rewind-progress",session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).Where((_,i)=>i%4==0).Any(f=>f>.02f),"A later bounded delta can produce foam again.");
                Time(1f);session.Draw(input);
                Check("water-foam-long-gap-empty",session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).Where((_,i)=>i%4==0).All(f=>f==0),"A missing interval beyond MaximumDeltaSeconds is rejected as empty instead of unbounded integration.");
                var changed=acceptedFoam.Shader.WithParameter(acceptedGain,.5f).WithParameter(acceptedFoam.Time,.15f);
                job.SetParameters(session,session.Revision,acceptedFoam.PassId,changed);session.Draw(input);
                Check("water-foam-real-appearance-reset",session.InspectColorHistory().Single().Generation>generation&&session.InspectColorHistory().Single().ResetReason=="appearance-change"
                    &&session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).Where((_,i)=>i%4==0).All(f=>f==0),"Ordinary source-value edits still cold-reset; Clock role does not suppress appearance changes.");
                long branchGeneration=session.InspectColorHistory().Single().Generation;var branch=input with{Binding=input.Binding with{SimEpoch=input.Binding.SimEpoch+1}};session.Draw(branch);
                Check("water-foam-branch-without-motion",session.InspectColorHistory().Single().Generation>branchGeneration&&session.InspectColorHistory().Single().ResetReason=="simulation-discontinuity", "Run/branch identity is checked even when world History has no Motion consumer.");
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        using(var displayCooker=new ShaderDevelopmentCooker(engineRoot,Path.Combine(output,"cook-display")))
            WaterFoamDisplayFixture(displayCooker,paths,settings,effects,new RenderAuthoringJob(displayCooker),output,report);
    }

    private static void WaterFoamDisplayFixture(ShaderDevelopmentCooker cooker,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,RenderAuthoringJob job,string output,PipelineReport report)
    {
        // Console FMV1 owns mesh bytes under its existing 16,384 vertex/49,152 index limit.
        // The transform stays N256; choose the public coarser drawing grid explicitly.
        var fft=OceanFftAuthoring.Build(new(){Resolution=256,GridResolution=64,Size=new(6,5),MaximumAmplitude=.35f,Seed=7});var scene=WaterScene(report.BuildHash,fft,consoleMeshes:true);
        var meshPayload=ForwardReloadPayload.EncodeMesh(fft.CreateGeometry("game-sphere"));
        Check("water-foam-console-mesh-owned-bounds",ForwardReloadPayload.DecodeMesh("game-sphere",meshPayload,ForwardReloadPayload.Hash(meshPayload)).Vertices.Length==fft.Grid.VertexCount,
            "Explicit grid64 round-trips within unchanged FMV1 mesh and visual payload budgets; N256 spectral resolution remains independent.");
        var options=new WaterFoamOptions{Resolution=64,Origin=new(-3,0,-2.5f),Size=fft.Settings.Size,Flow=new(.2f,0)};
        OceanFftComposition? waves=null;WaterFoamComposition? foam=null;
        RenderColor Compose(RenderAuthoringComposer c,bool alternate=false)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);waves=fft.Compose(c,"fft","game-sphere");
            foam=WaterFoamAuthoring.Build(c,"foam",(b,uv,world)=>WaterFoamAuthoring.SlopeSource(b,waves.SpatialBuffer,uv,.02f,.04f),options);
            var rb=new RenderGBufferLightingBuilder(RenderGBufferLayout.StandardHalf);
            var reflection=rb.BuildRadiance("waterReflectionRadiance",rb.Graph.Constant(new Vector3(.8f,.9f,1.2f),ShaderSemantic.LinearColor),addEmission:false);
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:RenderGBufferLayout.StandardHalf),memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,
                outputs:new Dictionary<string,RenderGBufferLightingDefinition>{{"reflection",reflection}},guideStorage:RenderDeferredGuideStorage.GBufferImage,
                layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:RenderGBufferLayout.StandardHalf))]);
            return WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",accumulatedFoam:foam,
                options:alternate?new(){Absorption=new(.6f,.12f,.03f),FoamStrength=.15f,RefractionStrength=.5f}:new(),reflection:view.Lighting["reflection"]).Color;
        }
        byte[] baseline;
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c),RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(result,report);
                Check("water-foam-large-combined-fixture",result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                baseline=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"console-water.dpv"),baseline);
                var alternate=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(alternate,report);
                Check("water-foam-large-optics-reload-fixture",alternate.Applied,string.Join(';',alternate.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                File.WriteAllBytes(Path.Combine(output,"console-water-alternate.dpv"),job.SaveCurrent(session));
                File.WriteAllText(Path.Combine(output,"console-water.json"),JsonSerializer.Serialize(new WaterAdvanceConfiguration(fft.Settings),WaterAdvanceJson.Default.WaterAdvanceConfiguration)+"\n");
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        var package=DevelopmentPipelinePackage.Load(baseline);using var display=package.CreateGpuPresentationRenderer();var walls=new List<double>();
        try
        {
            var displayScene=WaterScene(report.BuildHash,fft,width:1920,height:1080,consoleMeshes:true);display.DrawComposition(displayScene,"world");
            long generation=display.InspectColorHistory().Single().Generation;
            for(int i=1;i<=12;i++)
            {
                float time=i/60f;display.SetColorUniforms("user-"+waves!.TimePassId,fft.WithTime(time).Uniforms);display.SetColorUniforms(foam!.PassId,foam.WithTime(time).Uniforms);
                var before=display.Resources();long guard=display.InspectGeometryValidation().Single().HostMappedBytes;var watch=Stopwatch.StartNew();var frame=display.DrawComposition(displayScene,"world");watch.Stop();if(i>3)walls.Add(watch.Elapsed.TotalMilliseconds);
                Check("water-foam-large-1080-"+i,frame.ColorRgba.Length==0&&display.Resources().SubmittedSerial-before.SubmittedSerial==1&&display.Resources().Created==before.Created
                    &&display.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&display.InspectColorHistory().Single().Generation==generation
                    &&display.InspectGeometryValidation().Single().HostMappedBytes-guard==16,"N256/grid64/foam64 runs at real1080 with one Source/Post Submit and usual image/tensor transfer0; small guard16B.");
            }
            var frameCapture=display.CaptureComposition(displayScene,"world");PngCapture.Write(Path.Combine(output,"water-foam-1080p.png"),frameCapture.ColorRgba,1920,1080);
            var field=display.ReadPipelineTensor(foam!.Field.ResourceId);
            Check("water-foam-large-actual-injection",field.Where((_,i)=>i%4==0).Any(v=>v>.01f)&&field.All(float.IsFinite),"Published FFT slope source injects real foam into the completed world field.");
            File.WriteAllText(Path.Combine(output,"foam-1080p.json"),JsonSerializer.Serialize(new WaterFoamDisplayEvidence(fft.Settings.Resolution,fft.GridResolution,baseline.Length,options.LogicalBufferBytes,display.Resources().PeakAllocationBytes,walls.ToArray()),WaterAdvanceJson.Default.WaterFoamDisplayEvidence)+"\n");
        }
        finally{display.Dispose();report.Teardowns.Add(display.Resources());}
    }
}

internal sealed record WaterLargeFftEvidence(int Resolution,int GridResolution,int ComputePasses,long LogicalBufferBytes,int SpectrumBytes,int OwnedBytes,double SparseDftMaximumError,double[] WarmDrawMilliseconds);
internal sealed record WaterAdvanceConfiguration(OceanFftSettings Waves,string TimePassId="fft-spectrum",float SecondsPerTick=1f/64f,bool MovingCamera=true,string FoamTimePassId="foam-field");
internal sealed record WaterFoamDisplayEvidence(int FftResolution,int GridResolution,int OwnedBytes,long FoamLogicalBytes,long NativePeakBytes,double[] WarmDrawMilliseconds);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,IncludeFields=true)]
[JsonSerializable(typeof(WaterLargeFftEvidence[]))]
[JsonSerializable(typeof(WaterAdvanceConfiguration))]
[JsonSerializable(typeof(WaterFoamDisplayEvidence))]
internal sealed partial class WaterAdvanceJson:JsonSerializerContext;
