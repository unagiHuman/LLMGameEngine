using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxLab;
using Samples.VfxEmitters;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxEmittersRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false,appearanceOnly=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(args[i]=="--appearance-only"){appearanceOnly=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders" or "--restore-pipeline" or "--snapshot")
                ||!options.TryAdd(args[i],args[++i]))return 2;
        }
        bool restore=options.ContainsKey("--restore-pipeline");
        if(!options.ContainsKey("--output")||restore&&!options.ContainsKey("--snapshot")
            ||!restore&&(!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders")))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,
            HostPath=Environment.ProcessPath!,BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")))};
        try
        {
            if(restore)VfxEmitterOwnedRestore(options["--restore-pipeline"],options["--snapshot"],output,report);
            else
            {
                VfxEmitterCpuChecks();using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                var job=new RenderAuthoringJob(cooker);var fixture=new VfxEmitterFixture(report.BuildHash,VfxEmitterOptions());
                var controller=new GpuParticleEmitterController(fixture.Options);var frame=controller.Frame();
                var built=job.Build(c=>fixture.Compose(c,frame),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
                Check("emitter-public-cook",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var plan=built.RequirePlan();string json=ColorPipelineJson.Write(plan);File.WriteAllText(Path.Combine(output,"plan.json"),json);
                using(var declared=JsonDocument.Parse(json))
                    Check("emitter-json26-roundtrip",declared.RootElement.GetProperty("schemaVersion").GetInt32()==26&&plan.UsesNumericHistoryInputs
                        &&plan.UsesGeometryHistory&&plan.InspectHistory().Length==3&&ColorPipelineJson.Write(ColorPipelineJson.Load(Path.Combine(output,"plan.json")))==json,
                        "Numerical input roles, finite packet, three Histories and Geometry dependencies survive owned JSON26 reload.");
                var missing=new RenderDeviceCapabilities("fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,
                    TargetDeclaredCapabilities().Implementations.Where(value=>value!=ColorPipelinePlan.NumericHistoryInputCapability));
                var rejected=job.Build(c=>fixture.Compose(c,frame),RenderTargetProfile.WindowsLight,missing);
                var legacy=new VfxLabScene(report.BuildHash,8);var v1=job.Build(c=>legacy.Compose(c),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities());
                using var oldJson=JsonDocument.Parse(ColorPipelineJson.Write(v1.RequirePlan()));
                Check("emitter-capability-and-v1-optin",!rejected.Succeeded&&rejected.Diagnostics.Any(d=>d.Message.Contains(ColorPipelinePlan.NumericHistoryInputCapability))
                    &&oldJson.RootElement.GetProperty("schemaVersion").GetInt32()==25&&!v1.RequirePlan().UsesNumericHistoryInputs,
                    "Missing numerical input capability is refused; the original burst keeps JSON25 and its cold-restart contract.");
                if(gpu){if(appearanceOnly){var shaders=options["--shaders"];var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));AppearancePreservationRepro(job,paths,new(192,128,192,128),new(Path.Combine(shaders,"effects.comp.spv")),fixture,report);}else VfxEmitterGpu(job,cooker,options["--shaders"],output,report);report.GpuStatus="passed";}
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static GpuParticleEmitterOptions VfxEmitterOptions()=>new(){Capacity=64,Rate=16,Seed=17,LifetimeSeconds=2,Radius=.035f,
        Origin=new(0,1,0),OriginMinimum=new(-2,-2,-2),OriginMaximum=new(2,3,2),SpawnExtent=new(.03f,.02f,.03f),
        Velocity=new(.2f,1,0),VelocitySpread=new(.1f,.2f,.1f),Gravity=new(0,-1,0)};
    private static bool VfxEmitterRejected(Action action)
    {try{action();return false;}catch(RenderContractException){return true;}}
    private static void VfxEmitterCpuChecks()
    {
        var options=VfxEmitterOptions();options.Validate();var mesh=GpuParticleEmitterAuthoring.CreateMesh("sparks",options);mesh.Validate();
        Check("emitter-fixed-capacity",mesh.Vertices.Length==256&&mesh.Indices.Length==768&&options.LogicalStateAndVertexBytes==25600,
            "Sixty-four fixed slots and the 8x8 control packet have explicit bounded logical storage.");
        var fractional=new GpuParticleEmitterController(options with{Rate=3.5f},running:false);
        fractional.Start(0);fractional.Stop(.25f);fractional.Start(.5f);fractional.Stop(.75f);fractional.Start(1);
        var fractionFrame=fractional.Frame(1.25f);
        Check("emitter-rate-fraction-carry",fractionFrame.ScheduledBirthCount(fractional.Options)==2&&fractionFrame.Sections[1].RateFraction==.875f
            &&fractionFrame.Sections[2].RateFraction==.75f,"Sub-particle rate phase survives Stop/Start rather than discarding each interval remainder.");
        var commands=new GpuParticleEmitterController(options,running:false);commands.Burst(0,1,5);string stable=commands.Save();commands.Burst(0,1,5);
        bool duplicate=commands.Save()==stable;
        bool conflict=VfxEmitterRejected(()=>commands.Burst(0,1,6))&&commands.Save()==stable;
        bool badOrigin=VfxEmitterRejected(()=>commands.Move(0,new(100,0,0)))&&commands.Save()==stable;
        commands.Burst(1,2,2);string chronological=commands.Save();
        Check("emitter-command-atomicity",duplicate&&conflict&&badOrigin&&VfxEmitterRejected(()=>commands.Stop(.5f))&&commands.Save()==chronological,
            "Identical events are idempotent; conflicting, out-of-order and out-of-envelope edits retain the accepted input.");
        var retries=new GpuParticleEmitterController(options,running:false);retries.Burst(0,1,5);retries.Move(1,new(.5f,1,0));
        string movedSave=retries.Save();retries.Burst(0,1,5);
        var clockOrder=new GpuParticleEmitterController(options);clockOrder.Stop(1);clockOrder.Move(2,new(.5f,1,0));clockOrder.Seek(3);
        string orderSave=clockOrder.Save();var orderRestored=GpuParticleEmitterController.Restore(orderSave);
        Check("emitter-retry-and-restored-command-time",retries.Save()==movedSave&&orderRestored.Frame().LastCommandTime==2
            &&VfxEmitterRejected(()=>clockOrder.Start(1.5f))&&VfxEmitterRejected(()=>orderRestored.Start(1.5f))
            &&clockOrder.Save()==orderSave&&orderRestored.Save()==orderSave,
            "Move does not change an identified burst retry; owned restore preserves the latest stopped/no-op command time.");
        var bounded=new GpuParticleEmitterController(options,running:false);
        for(int i=0;i<GpuParticleEmitterOptions.MaximumSections;i++)bounded.Burst(i*.125f,i+1,1);
        string boundedSave=bounded.Save();bool packet=VfxEmitterRejected(()=>bounded.Burst(2,99,1))&&bounded.Save()==boundedSave;
        var ordinal=new GpuParticleEmitterController(options,running:false);ordinal.Burst(0,1,GpuParticleEmitterOptions.MaximumOrdinal);
        string ordinalSave=ordinal.Save();
        Check("emitter-packet-and-ordinal-limits",packet&&VfxEmitterRejected(()=>ordinal.Burst(0,2,1))&&ordinal.Save()==ordinalSave
            &&VfxEmitterRejected(()=>new GpuParticleEmitterOptions{Rate=float.NaN}.Validate()),
            "Seventeen sections, ordinal exhaustion and nonfinite options are rejected before changing the input.");
        var playback=new GpuParticleEmitterController(options);playback.Pause();playback.Advance(.125f);bool held=playback.Time==0;
        playback.Step(.125f);bool stepped=playback.Time==.125f&&playback.Paused;playback.Resume();playback.Advance(.125f);
        string playbackSave=playback.Save();var restored=GpuParticleEmitterController.Restore(playbackSave);
        Check("emitter-playback-and-owned-input",held&&stepped&&playback.Time==.25f&&restored.Save()==playbackSave
            &&VfxEmitterRejected(()=>playback.Step(.5f))&&playback.Save()==playbackSave,
            "Pause holds clock; Step advances once; Resume and strict owned reconstruction keep the current finite rate interval.");
        string unknown=playbackSave.Replace("\"schemaVersion\":1","\"schemaVersion\":1,\"unknown\":0",StringComparison.Ordinal);
        string repeated=playbackSave.Replace("\"schemaVersion\":1","\"schemaVersion\":1,\"schemaVersion\":1",StringComparison.Ordinal);
        Check("emitter-effect-json-strict",GpuParticleEmitterController.Restore(playbackSave).Save()==playbackSave
            &&VfxEmitterRejected(()=>GpuParticleEmitterSnapshotJson.Parse(unknown))&&VfxEmitterRejected(()=>GpuParticleEmitterSnapshotJson.Parse(repeated)),
            "Effect JSON round-trips canonically and rejects unknown or duplicate root fields.");
        var noHistory=new RenderShaderBuilder(RenderShaderKind.Compute);var role=noHistory.NumericHistoryInputUniform("packet",Vector4.One);
        Check("emitter-role-declaration-validation",VfxEmitterRejected(()=>new RenderShaderBuilder(RenderShaderKind.Color).NumericHistoryInputUniform("packet",1f))
            &&VfxEmitterRejected(()=>noHistory.Build("missingHistory",role.Expression)),
            "State-input roles require a numerical Compute History consumer rather than silently exempting arbitrary appearance values.");
        foreach(var example in Enum.GetValues<EmitterExample>())
        {
            var lab=new EmitterLabScene(new string('a',64),example);lab.Options.Validate();
            ForwardFrameValidation.Validate(lab.Frame(0,192,128).ToForwardFrameInput());
            if(GpuParticleEmitterController.Restore(lab.Controller.Save()).Save()!=lab.Controller.Save())
                throw new RenderContractException("VERIFY_EMITTER_SAMPLE_INPUT");
        }
        Check("emitter-game-csharp-examples",true,"Sparks, rain and dust use compiled public game-side Scene, Material and finite owned controller input.");
    }

    private sealed class VfxEmitterFixture
    {
        public GpuParticleEmitterOptions Options {get;}
        public RenderShaderDefinition Material {get;}=GpuParticleAuthoring.EmissiveMaterial(new(12,3,.25f));
        public RenderSceneFrame Source {get;}
        public GpuParticleEmitterComposition? Composition {get;private set;}
        public VfxEmitterFixture(string identity,GpuParticleEmitterOptions options)
        {
            Options=options;
            var scene=new RenderSceneBuilder().AddMesh(GpuParticleEmitterAuthoring.CreateMesh("sparks",options)).AddMesh(ForwardGeometry.Ground("floor"))
                .AddMaterial(new("particle",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"VfxEmitterChecks")
                    {Blend=ForwardMaterialBlend.Additive,ProgramBinding=Material.MaterialBinding("sparkSurface")})
                .AddOpaqueMaterial("floor-material",new(.025f,.03f,.04f,1)).AddInstance("burst","sparks","particle",Matrix4x4.Identity,3,false)
                .AddInstance("floor-object","floor","floor-material",Matrix4x4.Identity,1,false)
                .AddCamera("view",ForwardCamera.Create(new(3,2.4f,5),new(0,.8f,0),new(-3,6,4),Vector3.Zero));
            Source=scene.BuildFrame(Input(identity).Binding,"view",shadowEnabled:false);
        }
        public RenderColor Compose(RenderAuthoringComposer composer,GpuParticleEmitterFrame frame)
        {
            Composition=GpuParticleEmitterAuthoring.BuildEmitter(composer,"emitter","sparks",Options,frame);
            composer.Material("sparkSurface",Material);return composer.Forward("scene","world","view").Color;
        }
    }

    private readonly record struct VfxEmitterBirth(int Ordinal,float Time,Vector3 Origin,Vector3 Velocity);
    private static Vector3 VfxEmitterRandom(int ordinal,int seed)
    {
        float Channel(uint salt)
        {
            unchecked
            {
                uint bits=BitConverter.SingleToUInt32Bits(ordinal+1f)^(BitConverter.SingleToUInt32Bits(seed+1f)+salt);
                bits=(bits^61u)^(bits>>16);bits*=9u;bits^=bits>>4;bits*=668265261u;bits^=bits>>15;
                return (bits>>8)/16777216f;
            }
        }
        return new(Channel(17),Channel(31),Channel(53));
    }
    // Independent enumeration of births, rather than the implementation's count/modulo/selector helpers.
    // Focused inputs use exact binary times and integral rate to avoid uncertain threshold rounding.
    private static VfxEmitterBirth?[] VfxEmitterReference(GpuParticleEmitterOptions options,GpuParticleEmitterFrame frame)
    {
        var slots=new VfxEmitterBirth?[options.Capacity];
        int killed=0;
        foreach(var section in frame.Sections)
        {
            if(frame.Time<section.StartTime)continue;
            if(section.Kill){killed=section.FirstOrdinal;continue;}
            int count=section.BurstCount>0?section.BurstCount:(int)Math.Floor(
                Math.Max(0,Math.Min(frame.Time,section.EndTime)-section.StartTime)*options.Rate+section.RateFraction);
            for(int local=0;local<count;local++)
            {
                int ordinal=section.FirstOrdinal+local;
                float birth=section.BurstCount>0?section.StartTime:(float)(section.StartTime+(local+1.0-section.RateFraction)/options.Rate);
                var velocity=options.Velocity+(VfxEmitterRandom(ordinal,options.Seed)*2-Vector3.One)*options.VelocitySpread;
                var origin=section.Origin+(VfxEmitterRandom(ordinal,options.Seed+197)*2-Vector3.One)*options.SpawnExtent;
                slots[ordinal%options.Capacity]=new(ordinal,birth,origin,velocity);
            }
        }
        for(int slot=0;slot<slots.Length;slot++)if(slots[slot] is {} birth&&birth.Ordinal+1<=killed)slots[slot]=null;
        return slots;
    }
    private static void VfxEmitterOracleCheck(string name,GpuParticleEmitterOptions options,GpuParticleEmitterFrame frame,
        float[] births,float[] velocities,float[] vertices)
    {
        var reference=VfxEmitterReference(options,frame);double error=0;bool generations=true,bounds=true;
        Vector3[] corners=[new(1,1,1),new(-1,-1,1),new(-1,1,-1),new(1,-1,-1)];var envelope=options.Bounds;
        for(int slot=0;slot<options.Capacity;slot++)
        {
            var expected=reference[slot];generations&=velocities[slot*4+3]==(expected is {} birth?birth.Ordinal+1:0);
            float age=expected is {} born?Math.Clamp(frame.Time-born.Time,0,options.LifetimeSeconds):options.LifetimeSeconds;
            Vector3 center=expected is {} live?live.Origin+live.Velocity*age+options.Gravity*(.5f*age*age):options.Origin;
            if(expected is {} active)
            {
                error=Math.Max(error,Vector3.Distance(active.Origin,new(births[slot*4],births[slot*4+1],births[slot*4+2])));
                error=Math.Max(error,Math.Abs(active.Time-births[slot*4+3]));
                error=Math.Max(error,Vector3.Distance(active.Velocity,new(velocities[slot*4],velocities[slot*4+1],velocities[slot*4+2])));
            }
            for(int vertex=0;vertex<4;vertex++)
            {
                int index=slot*32+vertex*8;var actual=new Vector3(vertices[index],vertices[index+1],vertices[index+2]);
                var point=center+corners[vertex]*(.577350269f*(age<options.LifetimeSeconds?options.Radius:0));
                error=Math.Max(error,Vector3.Distance(point,actual));
                error=Math.Max(error,Math.Abs(vertices[index+6]-age/options.LifetimeSeconds));
                bounds&=actual.X>=envelope.Minimum.X&&actual.Y>=envelope.Minimum.Y&&actual.Z>=envelope.Minimum.Z
                    &&actual.X<=envelope.Maximum.X&&actual.Y<=envelope.Maximum.Y&&actual.Z<=envelope.Maximum.Z;
            }
        }
        Check(name,generations&&bounds&&births.All(float.IsFinite)&&velocities.All(float.IsFinite)&&vertices.All(float.IsFinite)&&error<.0003,
            "Independent finite-event enumeration matches birth origin/time, velocity, generation and ballistic vertices; max="+error);
    }
    private static void VfxEmitterOracleCheck(string name,PipelineDevelopmentSession session,VfxEmitterFixture fixture,GpuParticleEmitterFrame frame)
    {
        var composition=fixture.Composition!;
        VfxEmitterOracleCheck(name,fixture.Options,frame,session.ReadPipelineTensor(composition.Births.ResourceId),
            session.ReadPipelineTensor(composition.Velocities.ResourceId),session.ReadPipelineTensor(composition.Vertices.ResourceId));
    }

    private static void VfxEmitterGpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(192,128,192,128);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var fixture=new VfxEmitterFixture(report.BuildHash,VfxEmitterOptions());var controller=new GpuParticleEmitterController(fixture.Options);
        var input=fixture.Source.ToForwardFrameInput();using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,fixture.Source,"world",settings,effects,c=>fixture.Compose(c,controller.Frame()),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied,report);Check("emitter-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var composition=fixture.Composition!;
            void Update()=>job.SetParameters(session,session.Revision,composition.PassId,composition.WithFrame(controller.Frame()));
            session.Capture(input);VfxEmitterOracleCheck("emitter-gpu-empty-cold",session,fixture,controller.Frame());
            int cooks=cooker.CookCount;long created=session.Resources().Created;bool noTransfer=true;
            for(int step=1;step<=4;step++)
            {controller.Seek(step*.125f);Update();var draw=session.Draw(input);noTransfer&=draw.ColorRgba.Length==0
                &&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&cooker.CookCount==cooks&&session.Resources().Created==created;}
            Check("emitter-normal-no-transfer",noTransfer,"Rate and numerical packet updates reuse Cook/native resources without ordinary image or particle transfer.");
            VfxEmitterOracleCheck("emitter-rate-births",session,fixture,controller.Frame());
            var previous=session.ReadPipelineTensor(composition.Births.ResourceId);var previousV=session.ReadPipelineTensor(composition.Velocities.ResourceId);
            var generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();controller.Pause();controller.Advance(.125f);Update();session.Draw(input);session.Capture(input);
            Check("emitter-pause-same-clock",controller.Time==.5f&&SameBits(previous,session.ReadPipelineTensor(composition.Births.ResourceId))
                &&SameBits(previousV,session.ReadPipelineTensor(composition.Velocities.ResourceId))&&generations.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation)),
                "Pause and repeated same-clock input preserve both state records and all numerical History generations.");
            controller.Step(.125f);Update();session.Draw(input);controller.Stop(controller.Time);controller.Step(.125f);Update();session.Draw(input);
            VfxEmitterOracleCheck("emitter-step-and-stop-survival",session,fixture,controller.Frame());
            previous=session.ReadPipelineTensor(composition.Births.ResourceId);previousV=session.ReadPipelineTensor(composition.Velocities.ResourceId);
            controller.Burst(controller.Time,11,80);Update();session.Draw(input);
            Check("emitter-same-clock-new-event-hold",SameBits(previous,session.ReadPipelineTensor(composition.Births.ResourceId))
                &&SameBits(previousV,session.ReadPipelineTensor(composition.Velocities.ResourceId))&&generations.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation)),
                "A new same-epoch event packet waits for the next clock advance without clearing accepted particles.");
            controller.Step(.125f);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-ring-replace-oldest",session,fixture,controller.Frame());
            var ring=session.Capture(input);SaveCompositionCapture("emitter-recycling",ring,report,output);
            controller.Kill(controller.Time);controller.Step(.125f);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-kill",session,fixture,controller.Frame());
            controller.Burst(controller.Time,12,12);controller.Step(.125f);Update();session.Draw(input);
            controller.Move(controller.Time,new(.4f,1,0));controller.Burst(1.25f,13,20);controller.Seek(1.375f);Update();session.Draw(input);
            VfxEmitterOracleCheck("emitter-post-kill-moving-origin",session,fixture,controller.Frame());
            var warm=session.Capture(input);SaveCompositionCapture("emitter-active",warm,report,output);
            byte[] saved=job.SaveCurrent(session);string snapshot=controller.Save();File.WriteAllBytes(Path.Combine(output,"emitter.dpv"),saved);
            File.WriteAllText(Path.Combine(output,"emitter-input.json"),snapshot);var restoredController=GpuParticleEmitterController.Restore(snapshot);
            var owned=DevelopmentPipelinePackage.Load(saved);using(var restored=owned.CreateRenderer())
            {
                try
                {
                    restored.DrawComposition(fixture.Source,"world");
                    VfxEmitterOracleCheck("emitter-owned-fresh-reconstruction",fixture.Options,restoredController.Frame(),
                        restored.ReadPipelineTensor(composition.Births.ResourceId),restored.ReadPipelineTensor(composition.Velocities.ResourceId),restored.ReadPipelineTensor(composition.Vertices.ResourceId));
                }
                finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
            }
            controller.Seek(.5f);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-rewind-timeline",session,fixture,controller.Frame());
            controller.Seek(4);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-gap-timeline",session,fixture,controller.Frame());
            controller.Seek(1.375f);Update();session.Draw(input);
            var invalid=new GpuParticleEmitterFrame(float.NaN,1,-86400,0,fixture.Options.Origin,[]);
            Check("emitter-invalid-frame-old-product",VfxEmitterRejected(()=>composition.WithFrame(invalid))&&job.SaveCurrent(session).SequenceEqual(saved),
                "Invalid finite packet edits cannot mutate the accepted declaration or its saved current values.");
            long revision=session.Revision;var invalidCandidate=job.TryApply(session,revision,fixture.Source,"world",settings,effects,c=>
            {
                var builder=new RenderShaderBuilder(RenderShaderKind.Compute);var vertices=c.Resources.StorageBuffer("invalid",fixture.Options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
                c.Compute("invalid",vertices,builder.Build("zeroVertices",builder.Graph.Constant(Vector4.Zero)));c.Resources.GeometryVertices("sparks",vertices,fixture.Options.Bounds);
                c.Material("sparkSurface",fixture.Material);return c.Forward("scene","world","view").Color;
            },RenderTargetProfile.WindowsLight);AtmosphereTeardowns(invalidCandidate,report);
            Check("emitter-failed-candidate-old-pixels",!invalidCandidate.Applied&&invalidCandidate.Diagnostics.Any(d=>d.Message.Contains("RENDER_GEOMETRY_GPU_INVALID"))
                &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved)&&session.Capture(input).ColorRgba.SequenceEqual(warm.ColorRgba),
                "GPU guard rejection preserves the accepted revision, saved packet and actual old pixels.");
            // A new epoch with reused ordinal IDs must be accepted even at the same GPU clock.
            controller.Reset(1.25f,false);controller.Move(1.25f,new(-.4f,1,0));controller.Burst(1.25f,1,8);controller.Seek(1.375f);Update();session.Draw(input);
            VfxEmitterOracleCheck("emitter-new-epoch-same-clock",session,fixture,controller.Frame());
            controller.Kill(1.5f);controller.Burst(1.75f,2,8);controller.Kill(2);controller.Seek(2.125f);Update();session.Draw(input);
            controller.Seek(1.625f);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-multiple-kill-rewind",session,fixture,controller.Frame());
            controller.Seek(1.875f);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-between-kills-new-births",session,fixture,controller.Frame());
            controller.Seek(2.125f);Update();session.Draw(input);VfxEmitterOracleCheck("emitter-second-kill",session,fixture,controller.Frame());
            VfxEmitterUniformRoleGpu(job,paths,settings,effects,fixture,report,false);
            VfxEmitterUniformRoleGpu(job,paths,settings,effects,fixture,report,true);
            AppearancePreservationRepro(job,paths,settings,effects,fixture,report);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("emitter-native-reclaimed",report.Teardowns.All(value=>value.Created==value.Destroyed&&value.Live==0&&value.AllocationBytes==0),
            "Accepted, rejected, restored and generic numerical-input owners reclaim every tracked native resource.");
    }

    private static void AppearancePreservationRepro(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects,VfxEmitterFixture fixture,PipelineReport report)
    {
        using var session=job.CreateSession(paths,settings,effects);RenderShaderDefinition? trigger=null;RenderShaderParameter<ShaderFloat4>? parameter=null;
        try
        {
            var applied=job.TryApply(session,session.Revision,fixture.Source,"world",settings,effects,c=>
            {
                var shared=c.Resources.NumericHistory("shared",new RenderBufferExtent(8,8));
                var kept=c.Resources.NumericHistory("kept",new RenderBufferExtent(8,8));
                c.Resources.HistoryResetScope(kept,RenderHistoryResetScope.PreserveAppearance);
                foreach(var pair in new[]{("shared",shared),("kept",kept)})
                {
                    var target=c.Resources.StorageBuffer(pair.Item1,new(8,8));var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;
                    var old=g.Sample(shader.NumericHistory("previous",pair.Item2,TextureFilter.Nearest),g.Input<ShaderFloat2>("uv"),g.Constant(0f));
                    c.Compute(pair.Item1,target,shader.Build("advance"+pair.Item1,g.Add(old,g.Constant(Vector4.One))));c.Resources.StoreHistory(pair.Item2,target);
                }
                var change=c.Resources.StorageBuffer("trigger",new(8,8));var b=new RenderShaderBuilder(RenderShaderKind.Compute);
                parameter=b.Uniform("changing",Vector4.One);trigger=b.Build("appearanceTrigger",parameter.Expression);c.Compute("trigger",change,trigger);
                c.Material("sparkSurface",fixture.Material);var color=c.Forward("scene","world","view").Color;
                var colorHistory=c.Resources.History("color");c.Resources.StoreHistory(colorHistory,color);return color;
            },RenderTargetProfile.WindowsLight);AtmosphereTeardowns(applied,report);
            if(!applied.Applied)throw new RenderContractException("APPEARANCE_REPRO: "+string.Join(';',applied.Diagnostics.Select(d=>d.Message)));
            var plan=session.ExportColorPipeline();var saved=job.SaveCurrent(session);var restored=DevelopmentPipelinePackage.Load(saved).ColorPipeline!;
            Check("appearance-preserved-owned-save",restored.InspectHistory().Single(h=>h.Id=="kept").ResetScope==RenderHistoryResetScope.PreserveAppearance
                &&ColorPipelineJson.Write(plan).Contains("\"schemaVersion\": 37",StringComparison.Ordinal)
                &&!plan.CheckTarget("webgpu").CanExecute,"Explicit policy survives owned save and is rejected by WebGPU preflight.");
            var input=fixture.Source.ToForwardFrameInput();session.ResetTemporalHistory("repro-cold");session.Draw(input);
            for(int frame=1;frame<=30;frame++)
            {
                job.SetParameters(session,session.Revision,"user-trigger",trigger!.WithParameter(parameter!,new Vector4(frame+1)));
                session.Draw(input);
                var states=session.InspectColorHistory();var shared=states.Single(h=>h.Id=="shared");var kept=states.Single(h=>h.Id=="kept");var color=states.Single(h=>h.Id=="color");
                var sharedValues=session.ReadColorHistory("shared");var keptValues=session.ReadColorHistory("kept");
                Check("appearance-preserved-repro-"+frame,shared.Frames==1&&color.Frames==1&&kept.Frames==frame+1
                    &&shared.ResetReason=="appearance-change"&&color.ResetReason=="appearance-change"
                    &&sharedValues.All(v=>v==1)&&keptValues.All(v=>v==frame+1),$"The ordinary pass Uniform resets Shared/color while independent opt-in state advances. shared={shared.Frames}/{shared.ResetReason} [{string.Join(',',sharedValues.Distinct())}], kept={kept.Frames}/{kept.ResetReason} [{string.Join(',',keptValues.Distinct())}], color={color.Frames}/{color.ResetReason}.");
            }
            var diagnostic=session.InspectAppearanceReset();Check("appearance-preserved-diagnostic",diagnostic is {ConsecutiveFrames:30,Warning:not null}
                &&diagnostic.Causes.Contains("pass user-trigger uniform changing")&&diagnostic.Warning.Contains("NumericHistoryInputUniform")&&diagnostic.Warning.Contains("View")&&diagnostic.Warning.Contains("PreserveAppearance"),"Inspect reports the exact cause and actionable repeated-reset warning.");
            foreach(var changed in new[]{input with{Binding=input.Binding with{RunId="new-run"}},input with{Binding=input.Binding with{SimEpoch=input.Binding.SimEpoch+1}},input with{Binding=input.Binding with{RenderEpoch=input.Binding.RenderEpoch+1}}})
            {session.Draw(changed);Check("appearance-preserved-discontinuity-"+changed.Binding.RunId+"-"+changed.Binding.SimEpoch+"-"+changed.Binding.RenderEpoch,session.InspectColorHistory().All(h=>h.Frames==1),"Identity and simulation changes reset all histories.");}
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static void VfxEmitterUniformRoleGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects,VfxEmitterFixture fixture,PipelineReport report,bool preserve)
    {
        using var session=job.CreateSession(paths,settings,effects);RenderShaderDefinition? shader=null;RenderShaderParameter<ShaderFloat4>? parameter=null;
        try
        {
            var applied=job.TryApply(session,session.Revision,fixture.Source,"world",settings,effects,c=>
            {
                var history=c.Resources.NumericHistory("counter",new RenderBufferExtent(8,8));var output=c.Resources.StorageBuffer("counter",new(8,8));
                var builder=new RenderShaderBuilder(RenderShaderKind.Compute);var graph=builder.Graph;var uv=graph.Input<ShaderFloat2>("uv");
                parameter=preserve?builder.NumericHistoryInputUniform("increment",Vector4.One):builder.Uniform("increment",Vector4.One);
                var old=graph.Sample(builder.NumericHistory("previous",history,TextureFilter.Nearest),uv,graph.Constant(0f));
                shader=builder.Build("counterUpdate",graph.Add(old,parameter.Expression));c.Compute("counter",output,shader);c.Resources.StoreHistory(history,output);
                c.Material("sparkSurface",fixture.Material);return c.Forward("scene","world","view").Color;
            },RenderTargetProfile.WindowsLight);AtmosphereTeardowns(applied,report);
            if(!applied.Applied)throw new RenderContractException("EMITTER_ROLE_FIXTURE: "+string.Join(';',applied.Diagnostics.Select(d=>d.Message)));
            session.Capture(fixture.Source.ToForwardFrameInput());var before=session.ReadPipelineTensor("user-buffer-counter");var generation=session.InspectColorHistory().Single().Generation;
            job.SetParameters(session,session.Revision,"user-counter",shader!.WithParameter(parameter!,new Vector4(2)));
            session.Draw(fixture.Source.ToForwardFrameInput());var after=session.ReadPipelineTensor("user-buffer-counter");long next=session.InspectColorHistory().Single().Generation;
            Check(preserve?"emitter-generic-role-keeps-history":"emitter-ordinary-uniform-resets-history",
                preserve?next==generation&&after.Zip(before,(a,b)=>a==b+2).All(value=>value):next>generation&&after.All(value=>value==2),
                preserve?"Explicit numerical input values preserve state without pretending to be clocks.":"Unmarked ordinary Uniform changes keep the original appearance-discontinuity reset contract.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static void VfxEmitterOwnedRestore(string pipelinePath,string snapshotPath,string output,PipelineReport report)
    {
        var snapshot=GpuParticleEmitterSnapshotJson.Parse(File.ReadAllText(snapshotPath));var fixture=new VfxEmitterFixture(report.BuildHash,snapshot.Options);
        var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(pipelinePath));using var renderer=owned.CreateRenderer();report.Device=renderer.DeviceInfo;
        try
        {
            var capture=renderer.CaptureComposition(fixture.Source,"world");SaveCompositionCapture("emitter-restored",capture,report,output);
            VfxEmitterOracleCheck("emitter-separate-process-owned-replay",snapshot.Options,snapshot.Frame,renderer.ReadPipelineTensor("user-buffer-emitter-births"),
                renderer.ReadPipelineTensor("user-buffer-emitter-velocities"),renderer.ReadPipelineTensor("user-buffer-emitter-vertices"));
            report.GpuStatus="passed";
        }
        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        Check("emitter-restored-native-reclaimed",report.Teardowns.All(value=>value.Created==value.Destroyed&&value.Live==0&&value.AllocationBytes==0),
            "Owned restart needs no Cooker/source shader files and reclaims its native owner; ProcessId is recorded for independent-run verification.");
    }
}
