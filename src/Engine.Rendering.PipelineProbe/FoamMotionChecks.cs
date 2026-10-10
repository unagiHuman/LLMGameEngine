using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int FoamMotionRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders" or "--phase" or "--package" or "--baseline")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        string phase=options.GetValueOrDefault("--phase","gpu");
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders")
            ||phase is not("api" or "gpu" or "cost")||phase=="cost"&&(!options.ContainsKey("--package")||!options.ContainsKey("--baseline")))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            PackedSurfaceHistoryCpuChecks();
            if(phase=="api")AuthoringCatalogCpuChecks();
            if(gpu)
            {
                if(phase=="cost")FoamMotionCost(options["--baseline"],options["--package"],output,report);
                else
                {
                    using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                    FoamMotionGpu(cooker,options["--shaders"],output,report);
                }
                report.GpuStatus="passed";
                Check("foam-motion-reclaimed",report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"All tracked successful, failed and cold owners reclaim native resources.");
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static OceanFftDefinition FoamMotionRecipe()
    {
        var settings=new OceanFftSettings{Resolution=64,GridResolution=64,Size=new(6,5),MaximumAmplitude=.35f,WindDirection=new(1,.3f),Seed=7,Choppiness=.6f};
        var strong=OceanFftAuthoring.Build(settings);
        return OceanFftAuthoring.Build(settings with{Choppiness=MathF.Min(.6f,.18f*.6f/strong.HorizontalDisplacementLipschitzBound)});
    }

    private static void FoamMotionGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var recipe=FoamMotionRecipe();var scene=WaterScene(report.BuildHash,recipe,consoleMeshes:true);var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        // The fixture rebuilds the immutable Camera frame. Keep the original authored
        // object identities; a new SceneBuilder owner otherwise means object recreation.
        ForwardFrameInput MovingInput(float shift)
        {
            var next=WaterScene(report.BuildHash,recipe,shift,consoleMeshes:true).ToForwardFrameInput();
            return next with{Scene=next.Scene with{Instances=next.Scene.Instances.Select(i=>i with
                {MotionIdentity=input.Scene.Instances.Single(old=>old.SourceEntityId==i.SourceEntityId).MotionIdentity}).ToArray()}};
        }
        var optics=new WaterSurfaceOptions{ShoreFoamDepth=.0001f,CrestFoamSlope=1,CrestFoamWidth=.01f,FoamStrength=.7f};
        static void Require(bool passed,string code){if(!passed)throw new RenderContractException(code);}
        OceanFftComposition? waves=null;WaterFoamComposition? foam=null;GeometryDeformationMotionComposition? motion=null;TemporalSurfaceHistoryComposition? temporal=null;
        RenderColor Compose(RenderAuthoringComposer c,bool transient,bool alternate=false,bool invalid=false)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);c.Resources.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget);
            waves=recipe.Compose(c,"fft","game-sphere");
            foam=WaterFoamAuthoring.Build(c,"foam",(b,uv,world)=>
            {
                if(!invalid)return WaterFoamAuthoring.WorldJacobianSource(b,waves,world,threshold:1.02f,width:.1f);
                var gain=b.Uniform("invalidGain",-1f);
                b.Graph.RegisterNative(new("invalidFoam",ShaderValueType.Float,ShaderSemantic.None,[new("x",ShaderValueType.Float)],"sqrt(x)",[ShaderStage.Compute],["float32"]));
                return b.Graph.Call<ShaderFloat>("invalidFoam",null,ShaderValue.From(gain.Expression));
            },new(){Resolution=64,Size=recipe.Settings.Size,Origin=recipe.Settings.Origin-new Vector3(3,0,2.5f),ProductionRate=3,DecayRate=.5f});
            var layout=RenderGBufferLayout.StandardHalfWithSurfaceUv;
            var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:layout),
                memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:layout))]);
            var lifetime=transient?RenderResourceLifetime.FrameTransient:RenderResourceLifetime.Retained;
            var water=WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",accumulatedFoam:foam,
                options:alternate?optics with{Absorption=new(.6f,.12f,.03f),FoamStrength=.2f,RefractionStrength=.5f}:optics,signalLifetime:lifetime);
            // Complete waterSignal reads before Motion writes so equal-size transient resources can alias.
            motion=GeometryDeformationMotionAuthoring.Build(c,view,"game-sphere","waterMotion",waves.Vertices,recipe.Grid.Width,recipe.Grid.Height,1,motionLifetime:lifetime);
            temporal=TemporalSurfaceHistoryAuthoring.Build(c,view,water.Color,"water-temporal",motion.Motion);
            return temporal.Color;
        }
        byte[] retained,optimized;long retainedBytes,optimizedBytes;
        using var session=job.CreateSession(paths,settings,effects);
        try
        {
            var first=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,false),RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(first,report);Check("foam-motion-retained-authoring",first.Applied,string.Join(';',first.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            retained=job.SaveCurrent(session);retainedBytes=session.Resources().AllocationBytes;
            var reference=session.Capture(input);
            var next=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(next,report);Check("foam-motion-transient-authoring",next.Applied,string.Join(';',next.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            optimizedBytes=session.Resources().AllocationBytes;var reuse=session.InspectTransientBufferReuse();
            var capture=session.Capture(input);
            Check("foam-motion-transient-exact-and-capacity",reference.ColorRgba.SequenceEqual(capture.ColorRgba)&&reuse is{LogicalBuffers:2,PhysicalBuffers:1}
                &&reuse.SavedAllocationBytes==(ulong)(OceanWidth*OceanHeight*16)&&optimizedBytes<retainedBytes,
                "Same shaders/clock/input and cold caches: retained vs transient RGBA exact; two nonoverlapping buffers share one physical allocation. Saved="+reuse.SavedAllocationBytes);
            File.WriteAllBytes(Path.Combine(output,"transient-cost-water.dpv"),job.SaveCurrent(session));
            var acceptedWaves=waves!;var acceptedFoam=foam!;var acceptedMotion=motion!;var acceptedTemporal=temporal!;
            Check("foam-motion-four-histories",session.InspectColorHistory().Length==4,"Foam + previous vertices + packed Surface + HDR use existing four slots.");
            void Time(float time)
            {job.SetParameters(session,session.Revision,acceptedWaves.TimePassId,recipe.WithTime(time));job.SetParameters(session,session.Revision,acceptedFoam.PassId,acceptedFoam.WithTime(time));}
            var generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();
            for(int i=1;i<=8;i++)
            {
                Time(i/60f);var moving=MovingInput(.05f*i);
                var before=session.Resources();int cooks=cooker.CookCount;session.Draw(moving);
                Check("foam-motion-animated-"+i,session.InspectColorHistory().Select(h=>h.Generation).SequenceEqual(generations)
                    &&session.Resources().Created==before.Created&&session.Resources().SubmittedSerial-before.SubmittedSerial==1&&cooker.CookCount==cooks
                    &&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Moving wave + Camera preserves all History generations; one fused Submit, ordinary image transfer0, no Cook/native creation. Generations="+string.Join(',',session.InspectColorHistory().Select(h=>h.Generation))+" vs "+string.Join(',',generations)+"; Created="+session.Resources().Created+" vs "+before.Created+"; Submit="+(session.Resources().SubmittedSerial-before.SubmittedSerial)+"; Cook="+cooker.CookCount+" vs "+cooks+"; Readback="+session.LastReadbackObservation()?.HostMappedBytes+" copies="+session.LastReadbackObservation()?.Copies.Length);
            }
            var field=session.ReadPipelineTensor(acceptedFoam.Field.ResourceId);var packed=session.ReadPipelineTensor(acceptedTemporal.PackedSurface.ResourceId);
            var rawDepth=session.ReadDeferredGBuffer("depth");var rawIds=session.ReadDeferredGBuffer("objectId");var rawNormal=session.ReadDeferredGBuffer("normal-rough");
            var depth=rawDepth.Values;var ids=rawIds.ObjectIds;
            var normal=rawNormal.Values;int foreground=0;double depthError=0,normalError=0;
            for(int pixel=0;pixel<ids.Length;pixel++)
            {
                var record=new Vector4(packed[pixel*4],packed[pixel*4+1],packed[pixel*4+2],packed[pixel*4+3]);var decoded=PackedTemporalSurfaceHistory.Decode(record);
                if(ids[pixel]==0){Require(record==new Vector4(1,0,0,0),"FOAM_MOTION_BACKGROUND");continue;}
                foreground++;var n=Vector3.Normalize(new((float)normal[pixel*4],(float)normal[pixel*4+1],(float)normal[pixel*4+2]));
                // Public CPU encoder verifies exact ID, depth and oct packing at the actual Half-normal boundary.
                var expected=PackedTemporalSurfaceHistory.Encode(depth[pixel],n,ids[pixel]);
                Require(record.Z==expected.Z&&record.W==expected.W,"FOAM_MOTION_PACKED_ID");depthError=Math.Max(depthError,Math.Abs(record.X-depth[pixel]));
                var decodedNormal=PackedTemporalSurfaceHistory.Decode(expected);
                normalError=Math.Max(normalError,Vector3.Distance(new(decoded.WorldNormal.X,decoded.WorldNormal.Y,decoded.WorldNormal.Z),n));
                Require(Vector3.Distance(decoded.WorldNormal,decodedNormal.WorldNormal)<.003f,"FOAM_MOTION_PACKED_NORMAL");
            }
            Check("foam-motion-packed-actual-gbuffer",foreground>100&&depthError==0&&normalError<.003,"Actual borrowed G-buffer: exact Depth/ID; bounded quantized Normal. foreground="+foreground+", vector error="+normalError);
            Check("foam-motion-world-foam-populated",field.All(float.IsFinite)&&field.Where((_,i)=>i%4==0).Any(v=>v>.01f),"Jacobian source generates real accumulated foam while true Motion and HDR Temporal execute.");
            var same=MovingInput(.4f);session.Capture(same);session.Capture(same);
            Check("foam-motion-same-clock-foam-bits",session.ReadPipelineTensor(acceptedFoam.Field.ResourceId).SequenceEqual(field),"Repeated same-clock HDR resolves do not advance world foam twice.");
            optimized=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"console-water.dpv"),optimized);File.WriteAllBytes(Path.Combine(output,"retained-water.dpv"),retained);
            long revision=session.Revision;var histories=session.InspectColorHistory().Select(h=>(h.Generation,h.Frames,h.ReadBuffer)).ToArray();
            var oldFoam=session.ReadColorHistory(acceptedFoam.History.Id);
            var failed=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,true,invalid:true),RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(failed,report);
            Check("foam-motion-gpu-failure-keeps-old",!failed.Applied&&failed.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal))
                &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(optimized)
                &&session.InspectColorHistory().Select(h=>(h.Generation,h.Frames,h.ReadBuffer)).SequenceEqual(histories)
                &&session.ReadColorHistory(acceptedFoam.History.Id).SequenceEqual(oldFoam),"NaN foam source refuses the complete GPU candidate; owned bytes, revision and all old History baselines remain accepted.");
            var alternate=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,true,alternate:true),RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(alternate,report);Check("foam-motion-optics-reload-fixture",alternate.Applied,string.Join(';',alternate.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            File.WriteAllBytes(Path.Combine(output,"console-water-alternate.dpv"),job.SaveCurrent(session));
            File.WriteAllText(Path.Combine(output,"console-water.json"),JsonSerializer.Serialize(new FoamMotionConfiguration(recipe.Settings),FoamMotionJson.Default.FoamMotionConfiguration)+"\n");
            var coldPackage=DevelopmentPipelinePackage.Load(optimized);
            using var cold=coldPackage.CreateRenderer();
            try
            {
                Check("foam-motion-owned-cold-caches",cold.InspectColorHistory().Length==4&&cold.InspectColorHistory().All(h=>!h.Valid&&h.Frames==0),"Owned Plan restores declarations, not pixels.");
                cold.DrawComposition(scene,"world");
                Check("foam-motion-owned-cold-foam-empty",cold.ReadPipelineTensor(acceptedFoam.Field.ResourceId).Where((_,i)=>i%4==0).All(v=>v==0),"Cold restore starts the world field empty at the stored clock.");
            }
            finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static void FoamMotionCost(string baseline,string package,string output,PipelineReport report)
    {
        var recipe=FoamMotionRecipe();var input=WaterScene(report.BuildHash,recipe,width:1920,height:1080,consoleMeshes:true).ToForwardFrameInput();
        var before=GpuSharingProbe.Performance(baseline,Path.Combine(output,"retained-1080p"),()=>input,0,measureSeconds:1);
        var after=GpuSharingProbe.Performance(package,Path.Combine(output,"transient-1080p"),()=>input,0,measureSeconds:1);
        Check("foam-motion-cost-1080p",before.Status=="passed"&&after.Status=="passed"&&after.DeferredGpu is not null,"Fixed wave/Camera cost; real 1080p producer and consumer Swapchain, Source/Post queries; normal image transfer0, both process resource recovery.");
        Check("foam-motion-cost-identical-shared-image",before.DiagnosticSha256==after.DiagnosticSha256,
            "Matched zero-clock retained/transient products generate exact shared RGBA with fresh caches; the diagnostic Capture is outside timing.");
        Check("foam-motion-cost-native-memory",after.ProducerResources!.PeakAllocationBytes<before.ProducerResources!.PeakAllocationBytes,"Same dimensions/components: retained peak="+before.ProducerResources.PeakAllocationBytes+", transient peak="+after.ProducerResources.PeakAllocationBytes);
        report.Teardowns.Add(before.ProducerResources);report.Teardowns.Add(after.ProducerResources);
    }
}

internal sealed record FoamMotionConfiguration(OceanFftSettings Waves,string TimePassId="fft-spectrum",float SecondsPerTick=1f/64f,bool MovingCamera=true,string FoamTimePassId="foam-field",bool DeformationTemporal=true);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,IncludeFields=true)]
[JsonSerializable(typeof(FoamMotionConfiguration))]
internal sealed partial class FoamMotionJson:JsonSerializerContext;
