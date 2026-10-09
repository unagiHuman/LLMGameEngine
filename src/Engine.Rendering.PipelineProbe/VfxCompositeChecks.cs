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
    private static int VfxCompositeRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        string product=RuntimeFeature.IsDynamicCodeSupported?Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")
            :Environment.ProcessPath??throw new RenderContractException("VERIFY_COMPOSITE_PRODUCT_MISSING");
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,
            HostPath=Environment.ProcessPath!,BuildHash=Hash(File.ReadAllBytes(product))};
        try
        {
            VfxCompositeCpu();
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            VfxCompositeCook(job,cooker,options["--engine-root"],output);
            if(gpu){cooker.BeginJob();VfxCompositeGpu(job,cooker,options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static GpuParticleEffectOptions VfxCompositeOptions(bool ties=false)
    {
        string[] ids=["fire","smoke","sparks"];var emitters=new GpuParticleEffectEmitter[3];
        for(int e=0;e<3;e++)
        {
            var origin=ties?new Vector3(5,0,0):new Vector3(4.1f+.9f*e,0,.35f*(e-1));
            var geometry=new GpuBillboardParticleOptions
            {
                InterpolatedAppearance=true,TemporalAppearance=true,AtlasColumns=e==1?1:2,AtlasRows=e==0?1:2,
                Emitter=new(){Capacity=8,PackStateHistory=true,Seed=17+e,Rate=e==0?3.5f:e==1?8:0,LifetimeSeconds=2+e,Radius=.38f,
                    Origin=origin,OriginMinimum=new(3,-.5f,-2),OriginMaximum=new(7,.5f,2),SpawnExtent=ties?Vector3.Zero:new(.07f,.05f,.16f),
                    Velocity=ties?Vector3.Zero:new(.03f*(e+1),.04f,.01f*(1-e)),VelocitySpread=ties?Vector3.Zero:new(.02f,.01f,.03f),Gravity=Vector3.Zero},
                Shape=new(){Aspect=new(.7f+.15f*e,1.05f-.1f*e),InitialRotationRadians=.13f*e,RotationSpreadRadians=.17f,
                    AngularVelocityRadians=.12f*(1-e),AngularVelocitySpreadRadians=.04f,
                    SwayAmplitude=ties?Vector3.Zero:new(0,.01f,.015f),SwayFrequencyHz=.5f,
                    SizeOverLife=new(new(0,.65f),new(.25f,1),new(.75f,.9f),new(1,.4f))}
            };
            byte[] rgba=new byte[8*4*4];for(int y=0;y<4;y++)for(int x=0;x<8;x++)
            {int p=y*8+x,frame=y/(4/geometry.AtlasRows)*geometry.AtlasColumns+x/(8/geometry.AtlasColumns);rgba[p*4+e]=(byte)(255-51*frame);rgba[p*4+3]=255;}
            var atlas=new Texture2DAsset(8,4,rgba,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,generateMips:false);
            emitters[e]=new(ids[e],geometry,new(){ColorOverLife=RenderColorCurve4.Constant(Vector3.One),RadianceScale=2+e,
                Opacity=.6f,SoftDistanceMetres=.025f,RadianceOverLife=new(new(0,1),new(.25f,.9f),new(.75f,.7f),new(1,.4f))},atlas);
        }
        return new(emitters);
    }
    private static void VfxCompositeCpu()
    {
        var options=VfxCompositeOptions();var external=options.Emitters.ToArray();var copied=new GpuParticleEffectOptions(external);
        external[0]=external[0] with{Id="changed"};
        var mesh=GpuParticleEffectAuthoring.CreateMesh("effect-mesh",options);mesh.Validate();
        Check("composite-immutable-partition-and-abi",copied.Emitters[0].Id=="fire"&&options.TotalCapacity==32
            &&options.SlotOffset(0)==0&&options.SlotOffset(1)==8&&options.SlotOffset(2)==16
            &&options.StateExtent==new RenderBufferExtent(32,1)&&options.PackedStateExtent==new RenderBufferExtent(64,1)
            &&mesh.Vertices.Length==128&&mesh.Indices.Length==192&&Marshal.SizeOf<ForwardVertex>()==32&&options.GeometryBounds.Minimum.X>0,
            "Owned ID order and 8+8+8 partitions leave eight padding slots in one 32-slot 32-byte quad mesh; declared union excludes world origin.");
        Reject("composite-duplicate-id",()=>new GpuParticleEffectOptions([options.Emitters[0],options.Emitters[0]]));
        Reject("composite-four-emitter",()=>new GpuParticleEffectOptions(options.Emitters.Append(options.Emitters[0] with{Id="fourth"})));
        Reject("composite-short-capacity",()=>new GpuParticleEffectOptions(options.Emitters,16));
        Reject("composite-nonpower-capacity",()=>new GpuParticleEffectOptions(options.Emitters,31));
        Reject("composite-atlas-layout-mismatch",()=>new GpuParticleEffectOptions(options.Emitters.Select((e,i)=>i!=1?e:e with
            {Atlas=new Texture2DAsset(7,5,new byte[7*5*4],TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,generateMips:false)})));
        Check("composite-float-global-identity-boundary",options.MaximumBirthCount==5592405
            &&Enumerable.Range(0,3).All(e=>options.GlobalIdentity(e,1)==e+1)
            &&options.GlobalIdentity(2,5592405)==16777215,
            "Equal local generations remain disjoint, including the final exactly representable Float32 global identity.");
        Reject("composite-global-identity-overflow",()=>options.GlobalIdentity(2,5592406));
        Reject("composite-global-identity-zero",()=>options.GlobalIdentity(0,0));
        var controller=new GpuParticleEffectController(options,running:false);controller.Burst("fire",0,1,3);controller.Burst("smoke",0,1,3);controller.Burst("sparks",0,1,3);
        string stable=controller.Save();controller.Burst("fire",0,1,3);
        Check("composite-command-retry-and-all-state-retained",controller.Save()==stable&&VfxEmitterRejected(()=>controller.Burst("fire",0,1,4))
            &&controller.Save()==stable&&VfxEmitterRejected(()=>controller.Move("smoke",0,new(100,0,0)))&&controller.Save()==stable
            &&VfxEmitterRejected(()=>controller.Burst("unknown",0,2,1))&&controller.Save()==stable,
            "Retries are idempotent; event conflicts, out-of-envelope origins and unknown IDs retain the entire shared controller input.");
        var retry=new GpuParticleEffectController(options,running:false);retry.Burst("fire",0,1,3);retry.Move("fire",.5f,new(4.2f,.1f,.2f));
        string movedSave=retry.Save();retry.Burst("fire",0,1,3);
        Check("composite-late-retry-keeps-shared-clock",retry.Save()==movedSave,
            "Retrying an already accepted identified burst after later commands preserves every emitter and the shared playback clock.");
        var bounded=new GpuParticleEffectController(options,running:false);
        for(int i=0;i<8;i++)bounded.Burst("smoke",i*.125f,i+1,1);
        string boundedSave=bounded.Save();
        Check("composite-eight-section-transaction",VfxEmitterRejected(()=>bounded.Burst("smoke",1,9,1))&&bounded.Save()==boundedSave,
            "The ninth section is rejected before committing any candidate controller or shared clock.");
        var boundary=new GpuParticleEffectController(options,running:false);
        foreach(var emitter in options.Emitters)boundary.Burst(emitter.Id,0,1,options.MaximumBirthCount);
        string maxSave=boundary.Save();
        Check("composite-total-birth-counter-independent-of-slots",VfxEmitterRejected(()=>boundary.Burst("smoke",0,2,1))&&boundary.Save()==maxSave,
            "Eight slots never excuse a counter beyond 5,592,405 per emitter; overflow preserves all three accepted timelines.");
        var entries=controller.Frame().Emitters.ToArray();var ownedFrame=new GpuParticleEffectFrame(0,1,entries);entries[0]=entries[0] with{Id="changed"};
        Check("composite-owned-frame-entries",ownedFrame.Emitters[0].Id=="fire","Frame construction copies the caller's ID/frame collection.");
        Reject("composite-frame-order",()=>new GpuParticleEffectFrame(0,1,controller.Frame().Emitters.Reverse()).Validate(options));
        Reject("composite-frame-clock-mismatch",()=>new GpuParticleEffectFrame(.125f,1,controller.Frame().Emitters).Validate(options));
        Reject("composite-frame-partial-emitter-set",()=>new GpuParticleEffectFrame(0,1,controller.Frame().Emitters.Take(2)).Validate(options));
        controller.Pause();controller.Advance(.125f);bool held=controller.Frame().Time==0;
        controller.Step(.125f);bool step=controller.Frame().Time==.125f&&controller.Frame().Paused;
        controller.Resume();controller.Advance(.125f);string playback=controller.Save();
        Check("composite-shared-playback",held&&step&&controller.Frame().Time==.25f
            &&controller.Frame().Emitters.All(e=>e.Frame.Time==.25f)&&VfxEmitterRejected(()=>controller.Advance(float.NaN))&&controller.Save()==playback,
            "Pause/Step/Resume act on one clock; every emitter frame agrees and rejected clock updates retain all input.");
        var before=controller.Frame();controller.ResetEmitter("smoke",.25f,false);var reset=controller.Frame();
        Check("composite-selective-epoch-cpu",reset.Epoch==before.Epoch&&reset.Emitters[1].Frame.Epoch==before.Emitters[1].Frame.Epoch+1
            &&new[]{0,2}.All(e=>reset.Emitters[e].Frame.Epoch==before.Emitters[e].Frame.Epoch)
            &&reset.Emitters.All(e=>e.Frame.Time==reset.Time),"Selective epoch changes one partition while preserving shared time and other epochs.");
        string json=controller.Save();var restored=GpuParticleEffectController.Restore(json);
        using var parsed=JsonDocument.Parse(json);var first=parsed.RootElement.EnumerateObject().First();
        Check("composite-strict-owned-input",restored.Save()==json
            &&VfxEmitterRejected(()=>GpuParticleEffectController.Restore(json.Insert(1,"\"unknown\":0,")))
            &&VfxEmitterRejected(()=>GpuParticleEffectController.Restore(json.Insert(1,"\""+first.Name+"\":"+first.Value.GetRawText()+","))),
            "Finite controls, shape, appearance and atlas bytes round-trip canonically; unknown and duplicate root fields fail strictly.");
    }

    private sealed class VfxCompositeFixture
    {
        private readonly string identity;private readonly RenderSceneBuilder scene;
        public GpuParticleEffectOptions Options {get;} public GpuParticleEffectController Controller {get;}
        public GpuParticleEffectComposition? Particles {get;private set;} public RenderForwardOutputs? View {get;private set;}
        public TemporalSurfaceHistoryComposition? Temporal {get;private set;} public RenderShaderDefinition Material {get;private set;}
        public VfxCompositeFixture(string identity,GpuParticleEffectOptions? options=null)
        {
            this.identity=identity;Options=options??VfxCompositeOptions();Controller=new(Options,running:false);
            var preview=new ColorPipelineBuilder();Material=GpuParticleEffectAuthoring.Material(Options,
                preview.StorageBuffer("effect-centers",Options.StateExtent),preview.StorageBuffer("effect-sorted-slots",Options.StateExtent),
                preview.StorageBuffer("effect-previous-shape",Options.StateExtent),preview.StorageBuffer("effect-correspondence",Options.StateExtent));
            scene=new RenderSceneBuilder().AddMesh(GpuParticleEffectAuthoring.CreateMesh("effect-mesh",Options))
                .AddMaterial(new("effect-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"VfxCompositeChecks")
                    {Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=Material.MaterialBinding("effectSurface")})
                .AddInstance("effect-object","effect-mesh","effect-material",Matrix4x4.Identity,3,false).AddCamera("view",ForwardCamera.Game);
        }
        public RenderSceneFrame Frame(ForwardCamera camera)
        {scene.SetCamera("view",camera);return scene.BuildFrame(Input(identity).Binding,"view",shadowEnabled:false,instanced:true);}
        public RenderColor Compose(RenderAuthoringComposer c)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
            Particles=GpuParticleEffectAuthoring.Build(c,"effect","effect-mesh",Options,Controller.Frame());
            Material=GpuParticleEffectAuthoring.Material(Particles);c.Material("effectSurface",Material);
            View=c.Forward("scene","world","view");Temporal=TransparentTemporalHistoryAuthoring.BuildFromImage(c,View,View.Color,"effect-temporal");
            return c.Resources.Bloom("effect-bloom",Temporal.Color);
        }
    }
    private static ForwardCamera VfxCompositeCamera(float yaw,float roll,int width,int height,bool ortho=false)
    {
        var target=new Vector3(5,.15f,0);var eye=target+new Vector3(6*MathF.Sin(yaw),.6f,6*MathF.Cos(yaw));var forward=Vector3.Normalize(target-eye);
        var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(forward,roll));
        var camera=ForwardCamera.Create(eye,target,new(3,6,4),Vector3.Zero);
        var projection=ortho?Matrix4x4.CreateOrthographic(6f*width/height,6,.1f,30):Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,(float)width/height,.1f,30);
        projection.M22=-projection.M22;return camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,up)*projection,Orthographic=ortho,Ambient=.1f,Exposure=1};
    }

    private static void VfxCompositeCook(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,string engineRoot,string output)
    {
        var fixture=new VfxCompositeFixture(new string('a',64));var built=job.Build(fixture.Compose,VfxTemporalProfile(),VfxTemporalFacts());
        Check("composite-public-cook",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        var plan=built.RequirePlan();string json=ColorPipelineJson.Write(plan);File.WriteAllText(Path.Combine(output,"composite-plan.json"),json);
        var input=plan.Inspect().Single(p=>p.Id==fixture.Particles!.PassId);var histories=plan.InspectHistory();
        Check("composite-budget-and-one-accept-pass",plan.Passes.Count==13&&plan.Inspect().Count(p=>p.Kind=="compute")==9
            &&plan.InspectBuffers().Length==12&&histories.Length==4&&histories.Count(h=>h.ResetScope==RenderHistoryResetScope.Shared)==2
            &&histories.Count(h=>h.ResetScope==RenderHistoryResetScope.View)==2&&plan.InspectMaterialInputs().Length==4
            &&fixture.Particles!.Shader.Program.Parameters.Length==54&&input.HistoryClockUniforms?.Length==1&&input.NumericHistoryInputUniforms?.Length==52,
            "One 54-parameter accept pass, eight particle Computes plus one transparent pack, 12 buffers and four scoped Histories fit existing limits.");
        Check("composite-one-family-material-budget",MaterialShaderAuthoring.IsPremultiplied(fixture.Material.Program)&&MaterialShaderAuthoring.IsTemporal(fixture.Material.Program)
            &&fixture.Material.Program.Resources.Count(r=>r.Kind=="texture2D")==3&&fixture.Material.Program.Resources.Count(r=>r.Kind=="storageBuffer")==4
            &&fixture.Material.Program.Resources.Length==7,
            "A shared premultiplied temporal family selects three atlases from four common fields, within 7/8 sampled resources.");
        string PackageReference(PostShaderPackage p)=>"owned/"+p.Manifest.CacheKey+"/package.json";
        string TextureReference(ColorSampleBinding binding)=>throw new RenderContractException("VERIFY_COMPOSITE_PLAN_NO_TEXTURE");
        var packages=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).GroupBy(PackageReference)
            .ToDictionary(g=>g.Key,g=>g.First().ExportFiles(),StringComparer.Ordinal);
        string owned=ColorPipelineJson.Write(plan,PackageReference,TextureReference);
        var restored=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(owned),output,
            reference=>PostShaderPackage.LoadFiles(packages[reference]));
        Check("composite-owned-plan-resolver-roundtrip",ColorPipelineJson.Write(restored,PackageReference,TextureReference)==owned,
            "Shared layout, all Histories and current finite input values round-trip with owned byte resolvers instead of external Cook paths.");
        var frame=fixture.Frame(VfxCompositeCamera(0,0,192,128)).ToForwardFrameInput();ForwardFrameValidation.Validate(frame);
        Reject("composite-instance-world-identity",()=>ForwardFrameValidation.Validate(frame with{Scene=frame.Scene with
            {Instances=frame.Scene.Instances.Select(i=>i with{World=Matrix4x4.CreateTranslation(1,0,0)}).ToArray()}}));
        string legacy=Path.Combine(engineRoot,"artifacts/vfx-temporal-direct/direct-final/pipeline-revision1.dpv");
        if(File.Exists(legacy))
        {
            cooker.BeginJob();var smoke=new Samples.VfxSmoke.SmokeLabScene(new string('a',64),new(){InterpolatedAppearance=true,TemporalAppearance=true,
                Emitter=new GpuBillboardParticleOptions().Emitter with{PackStateHistory=true}},directTemporalLayer:true);
            var old=job.Build(smoke.Compose,VfxTemporalProfile(),VfxTemporalFacts());var baseline=DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacy)).ColorPipeline!;
            var hashes=baseline.Passes.Where(p=>p.Shader is not null).ToDictionary(p=>p.Shader!.Program.EntryPoint,p=>p.Shader!.Manifest.SourceSha256);
            Check("composite-legacy-source-exact",old.Succeeded&&old.RequirePlan().Passes.Where(p=>p.Shader is not null)
                .All(p=>hashes.TryGetValue(p.Shader!.Program.EntryPoint,out var hash)&&hash==p.Shader.Manifest.SourceSha256),
                "The new explicit Effect path preserves all eleven previously accepted single-emitter generated Sources.");
        }
    }

    private readonly record struct VfxCompositeBirth(int Emitter,int Ordinal,float Time,Vector3 Origin,Vector3 Velocity)
    {public int Identity(int count)=>checked(Ordinal*count+Emitter+1);}
    // Independent timeline enumeration. Never invoke production CountAt, ScheduledBirthCount, random, shape or sort helpers.
    private static VfxCompositeBirth?[] VfxCompositeReference(GpuParticleEffectOptions options,GpuParticleEffectFrame frame)
    {
        var result=new VfxCompositeBirth?[options.TotalCapacity];
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var o=options.Emitters[e].Geometry.Emitter;int offset=options.Emitters.Take(e).Sum(x=>x.Geometry.Emitter.Capacity),killed=0;
            foreach(var section in frame.Emitters[e].Frame.Sections)
            {
                if(frame.Time<section.StartTime)continue;
                if(section.Kill){killed=section.FirstOrdinal;continue;}
                int count=section.BurstCount>0?section.BurstCount:(int)Math.Floor(Math.Max(0,Math.Min(frame.Time,section.EndTime)-section.StartTime)*o.Rate+section.RateFraction);
                // Enumerate the last ringful of a huge identified burst; all older entries of that same row are overwritten.
                for(int local=Math.Max(0,count-o.Capacity);local<count;local++)
                {
                    int ordinal=section.FirstOrdinal+local;float time=section.BurstCount>0?section.StartTime:(float)(section.StartTime+(local+1.0-section.RateFraction)/o.Rate);
                    var origin=section.Origin+(VfxEmitterRandom(ordinal,o.Seed+197)*2-Vector3.One)*o.SpawnExtent;
                    var velocity=o.Velocity+(VfxEmitterRandom(ordinal,o.Seed)*2-Vector3.One)*o.VelocitySpread;
                    result[offset+ordinal%o.Capacity]=new(e,ordinal,time,origin,velocity);
                }
            }
            for(int slot=offset;slot<offset+o.Capacity;slot++)if(result[slot] is{} birth&&birth.Ordinal+1<=killed)result[slot]=null;
        }
        return result;
    }
    private static float[] VfxCompositePacketReference(GpuParticleEffectOptions options,GpuParticleEffectFrame frame)
    {
        var result=new float[128*4];
        void Put(int texel,Vector4 value){result[texel*4]=value.X;result[texel*4+1]=value.Y;result[texel*4+2]=value.Z;result[texel*4+3]=value.W;}
        Put(0,new(frame.Time,frame.Epoch,options.Emitters.Count,1));
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var input=frame.Emitters[e].Frame;var rows=input.Sections;int stripe=(e+1)*32;
            Put(stripe,new(input.Time,input.Epoch,rows.Length,0));Put(stripe+1,new(options.Emitters[e].Geometry.Emitter.Rate,input.KillTime,input.KilledBirthCount,0));
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];Put(stripe+2+i*2,new(row.StartTime,row.EndTime,row.FirstOrdinal,row.Kill?2:row.BurstCount>0?-row.BurstCount:row.RateFraction));
                Put(stripe+3+i*2,new(row.Origin,0));
            }
        }
        return result;
    }
    private static (Vector3 Center,float Radius,float Angle,float Age) VfxCompositeShape(GpuParticleEffectOptions options,VfxCompositeBirth birth,float time)
    {
        var geometry=options.Emitters[birth.Emitter].Geometry;var o=geometry.Emitter;var shape=geometry.Shape!;
        float elapsed=Math.Clamp(time-birth.Time,0,o.LifetimeSeconds),age=elapsed/o.LifetimeSeconds;long generation=birth.Ordinal+1L;
        float u=(generation+17L*o.Seed)%1021/1021f,v=(17*generation+13L*o.Seed)%1031/1031f;
        float angle=shape.InitialRotationRadians+shape.RotationSpreadRadians*(2*u-1)+elapsed*(shape.AngularVelocityRadians+shape.AngularVelocitySpreadRadians*(2*v-1));
        var center=birth.Origin+birth.Velocity*elapsed+o.Gravity*(.5f*elapsed*elapsed);double phase=2*Math.PI*u,wave=2*Math.PI*shape.SwayFrequencyHz*elapsed;
        center+=new Vector3((float)(shape.SwayAmplitude.X*(Math.Sin(wave+phase)-Math.Sin(phase))),
            (float)(shape.SwayAmplitude.Y*(Math.Sin(wave+phase+2.094395102)-Math.Sin(phase+2.094395102))),
            (float)(shape.SwayAmplitude.Z*(Math.Sin(wave+phase+4.188790205)-Math.Sin(phase+4.188790205))));
        return(center,age<1?o.Radius*.707106781f*VfxFireCurve(shape.SizeOverLife,age):0,angle,age);
    }

    private static void VfxCompositeOracle(string name,VfxCompositeFixture fixture,GpuParticleEffectFrame frame,ForwardCamera camera,Func<string,float[]> read)
    {
        var p=fixture.Particles!;var o=fixture.Options;var expected=VfxCompositeReference(o,frame);int n=o.TotalCapacity,m=o.Emitters.Count;
        var births=read(p.Births.ResourceId);var velocities=read(p.Velocities.ResourceId);var packed=read(p.PackedState.ResourceId);
        var centers=read(p.Centers.ResourceId);var keys=read(p.Keys.ResourceId);var ranks=read(p.Ranks.ResourceId);var order=read(p.SortedSlots.ResourceId);var vertices=read(p.Vertices.ResourceId);
        var basis=VfxTemporalBasis(camera);var normal=Vector3.Normalize(Vector3.Cross(basis.Right,basis.Up));
        var midpoint=VfxTemporalUnproject(camera,new(.5f),.5f);if(Vector3.Dot(normal,midpoint-camera.Eye)>=0)normal=-normal;
        bool Alive(int slot)=>expected[slot] is{} b&&frame.Time-b.Time<o.Emitters[b.Emitter].Geometry.Emitter.LifetimeSeconds;
        float Depth(int slot)=>expected[slot] is{} b&&Alive(slot)?Vector3.Dot(VfxCompositeShape(o,b,frame.Time).Center-camera.Eye,-normal):0;
        int[] permutation=Enumerable.Range(0,n).OrderByDescending(Alive).ThenByDescending(Depth).ThenBy(s=>s).ToArray();
        bool packet=SameBits(VfxCompositePacketReference(o,frame),read(p.Packet.ResourceId));
        double stateError=0,geometryError=0;bool identities=true,sorting=true,inBounds=true,packing=true;
        Vector2[] corners=[new(-1,-1),new(1,-1),new(1,1),new(-1,1)];var bounds=o.GeometryBounds;
        for(int slot=0;slot<n;slot++)
        {
            int record=slot*4;var birth=expected[slot];identities&=velocities[record+3]==(birth is{} b?b.Identity(m):0);
            if(birth is{} born)
            {
                stateError=Math.Max(stateError,Vector3.Distance(born.Origin,new(births[record],births[record+1],births[record+2])));
                stateError=Math.Max(stateError,Math.Abs(born.Time-births[record+3]));
                stateError=Math.Max(stateError,Vector3.Distance(born.Velocity,new(velocities[record],velocities[record+1],velocities[record+2])));
                var shape=VfxCompositeShape(o,born,frame.Time);stateError=Math.Max(stateError,Vector3.Distance(shape.Center,new(centers[record],centers[record+1],centers[record+2])));
                stateError=Math.Max(stateError,Math.Abs(shape.Age-centers[record+3]));
            }
            else
            {
                identities&=births[record]==0&&births[record+1]==0&&births[record+2]==0&&births[record+3]==-86400
                    &&velocities[record]==0&&velocities[record+1]==0&&velocities[record+2]==0&&velocities[record+3]==0;
                stateError=Math.Max(stateError,Vector3.Distance(o.DeadPosition,new(centers[record],centers[record+1],centers[record+2])));
                stateError=Math.Max(stateError,Math.Abs(centers[record+3]-1));
            }
            for(int c=0;c<4;c++)packing&=BitConverter.SingleToInt32Bits(packed[slot*8+c])==BitConverter.SingleToInt32Bits(births[record+c])
                &&BitConverter.SingleToInt32Bits(packed[slot*8+4+c])==BitConverter.SingleToInt32Bits(velocities[record+c]);
        }
        for(int rank=0;rank<n;rank++)
        {
            int slot=permutation[rank],record=slot*4,id=expected[slot] is{} b?b.Identity(m):0;float alive=Alive(slot)?1:0;
            sorting&=order[rank*4]==slot&&order[rank*4+1]==id&&order[rank*4+2]==alive&&ranks[record]==rank
                &&keys[record+1]==slot&&keys[record+2]==id&&keys[record+3]==alive;
            if(Alive(slot))stateError=Math.Max(stateError,Math.Abs(keys[record]-Depth(slot)));
            for(int corner=0;corner<4;corner++)
            {
                int index=(rank*4+corner)*8;var point=new Vector3(vertices[index],vertices[index+1],vertices[index+2]);
                inBounds&=point.X>=bounds.Minimum.X&&point.Y>=bounds.Minimum.Y&&point.Z>=bounds.Minimum.Z&&point.X<=bounds.Maximum.X&&point.Y<=bounds.Maximum.Y&&point.Z<=bounds.Maximum.Z;
                if(expected[slot] is{} birth)
                {
                    var shape=VfxCompositeShape(o,birth,frame.Time);var aspect=o.Emitters[birth.Emitter].Geometry.Shape!.Aspect;
                    var local=VfxFireRotate(corners[corner]*aspect,shape.Angle)*shape.Radius;
                    geometryError=Math.Max(geometryError,Vector3.Distance(point,shape.Center+basis.Right*local.X+basis.Up*local.Y));
                }
                else geometryError=Math.Max(geometryError,Vector3.Distance(point,o.DeadPosition));
                geometryError=Math.Max(geometryError,Vector3.Distance(normal,new(vertices[index+3],vertices[index+4],vertices[index+5])));
                geometryError=Math.Max(geometryError,Math.Abs(vertices[index+6]-(rank*2+(corner is 1 or 2?1:0))));
                geometryError=Math.Max(geometryError,Math.Abs(vertices[index+7]-(corner>=2?1:0)));
            }
        }
        Check(name,packet&&identities&&sorting&&packing&&inBounds&&stateError<.0005&&geometryError<.0007
            &&births.All(float.IsFinite)&&velocities.All(float.IsFinite)&&vertices.All(float.IsFinite),
            "Independent finite-event/global-ID/local-generation shape/depth sort/quad oracle; state="+stateError+" geometry="+geometryError
            +" packet="+packet+" identities="+identities+" sorting="+sorting+" packing="+packing+" bounds="+inBounds);
    }

    private static void VfxCompositeMaterialOracle(string name,VfxCompositeFixture fixture,GpuParticleEffectFrame frame,Func<string,float[]> read)
    {
        var guide=read(fixture.View!.TransparentGuide.ResourceId);var coverage=read(fixture.View.TransparentCoverage.ResourceId);var layer=read(fixture.View.TransparentColor.ResourceId);
        var reference=VfxCompositeReference(fixture.Options,frame);int[] counts=new int[3];double error=0;
        for(int pixel=0;pixel<coverage.Length;pixel++)
        {
            int i=pixel*4,id=(int)guide[i+1];if(id<1||guide[i+2]<.1f||Math.Abs(coverage[pixel]-guide[i+2])>.00001f)continue;
            int e=(id-1)%3,ordinal=(id-e-1)/3;var birth=reference.FirstOrDefault(b=>b is{} p&&p.Emitter==e&&p.Ordinal==ordinal);
            if(birth is not{} found)continue;counts[e]++;var appearance=fixture.Options.Emitters[e].Appearance;
            float age=Math.Clamp((frame.Time-found.Time)/fixture.Options.Emitters[e].Geometry.Emitter.LifetimeSeconds,0,1);
            var geometry=fixture.Options.Emitters[e].Geometry;float atlasPhase=age*(geometry.AtlasColumns*geometry.AtlasRows-1);
            int first=(int)MathF.Floor(atlasPhase),last=Math.Min(first+1,geometry.AtlasColumns*geometry.AtlasRows-1);
            float fraction=atlasPhase-first,atlas=(255-51*first+(51*first-51*last)*fraction)/255f;
            float radiance=atlas*appearance.RadianceScale*VfxFireCurve(appearance.RadianceOverLife,age);
            for(int c=0;c<3;c++)error=Math.Max(error,Math.Abs(layer[i+c]-(c==e?guide[i+2]*radiance:0)));
        }
        Check(name,counts.All(n=>n>=4)&&error<.0003&&layer.All(float.IsFinite),
            "Original global identity selects red/green/blue atlas, 2x1/1x2/2x2 layout with edge inset/frame interpolation, and distinct lifetime HDR scale; pixels="+string.Join(',',counts)+" error="+error);
    }

    private static void VfxCompositeMotionOracle(string name,VfxCompositeFixture fixture,GpuParticleEffectFrame previous,GpuParticleEffectFrame current,
        ForwardCamera oldCamera,ForwardCamera camera,int width,int height,Func<string,float[]> read)
    {
        var now=VfxCompositeReference(fixture.Options,current);var old=VfxCompositeReference(fixture.Options,previous);
        var basis=VfxTemporalBasis(camera);var oldBasis=VfxTemporalBasis(oldCamera);
        var motion=read(fixture.View!.TransparentMotion.ResourceId);var guide=read(fixture.View.TransparentGuide.ResourceId);int count=0;double uvError=0,depthError=0;
        for(int pixel=0;pixel<width*height;pixel++)
        {
            int i=pixel*4,id=(int)guide[i+1];if(motion[i+3]!=1||guide[i+2]<.01f||id<1)continue;
            int e=(id-1)%fixture.Options.Emitters.Count,ordinal=(id-e-1)/fixture.Options.Emitters.Count;
            int offset=fixture.Options.Emitters.Take(e).Sum(x=>x.Geometry.Emitter.Capacity),slot=offset+ordinal%fixture.Options.Emitters[e].Geometry.Emitter.Capacity;
            if(now[slot] is not{} birth||old[slot] is not{} prior||birth.Ordinal!=ordinal||prior.Ordinal!=ordinal
                ||current.Epoch!=previous.Epoch||current.Emitters[e].Frame.Epoch!=previous.Emitters[e].Frame.Epoch)continue;
            var shape=VfxCompositeShape(fixture.Options,birth,current.Time);var before=VfxCompositeShape(fixture.Options,prior,previous.Time);
            if(shape.Radius<=0)continue;var aspect=fixture.Options.Emitters[e].Geometry.Shape!.Aspect;
            var uv=new Vector2((pixel%width+.5f)/width,(pixel/width+.5f)/height);var world=VfxTemporalUnproject(camera,uv,guide[i]);var delta=world-shape.Center;
            var plane=new Vector2(Vector3.Dot(delta,basis.Right),Vector3.Dot(delta,basis.Up));var local=VfxFireRotate(plane,-shape.Angle)/(shape.Radius*aspect);
            var oldPlane=VfxFireRotate(local*before.Radius*aspect,before.Angle);var point=before.Center+oldBasis.Right*oldPlane.X+oldBasis.Up*oldPlane.Y;
            var clip=Vector4.Transform(new Vector4(point,1),oldCamera.ViewProjection);var expectedUv=new Vector2(clip.X/clip.W,clip.Y/clip.W)*.5f+new Vector2(.5f);
            uvError=Math.Max(uvError,Vector2.Distance(expectedUv,new(motion[i],motion[i+1])));depthError=Math.Max(depthError,Math.Abs(clip.Z/clip.W-motion[i+2]));count++;
        }
        Check(name,count>=8&&uvError<.002&&depthError<.0001,
            "Independent global-to-local identity, inverse current shape and old per-emitter shape/basis predict transparent prior points; pixels="+count+" uv="+uvError+" depth="+depthError);
    }

    private static void VfxCompositeGpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(192,128,192,128);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var fixture=new VfxCompositeFixture(report.BuildHash);var control=fixture.Controller;
        control.Start("fire",0);control.Start("smoke",0);control.Burst("sparks",0,1,3);
        control.Move("fire",.25f,new(4.1f,.1f,.7f));control.Burst("fire",.25f,2,2);control.Stop("smoke",.25f);control.Burst("sparks",.25f,2,2);control.Seek(.5f);
        var camera=VfxCompositeCamera(0,0,settings.RenderWidth,settings.RenderHeight);var source=fixture.Frame(camera);
        using(var session=job.CreateSession(paths,settings,effects))
        {
            report.Device=session.DeviceInfo;
            try
            {
                var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,fixture.Compose,VfxTemporalProfile());AtmosphereTeardowns(applied,report);
                Check("composite-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var p=fixture.Particles!;
                void Update()=>job.SetParameters(session,session.Revision,p.PassId,p.WithFrame(control.Frame()));
                void Draw()=>session.Draw(fixture.Frame(camera).ToForwardFrameInput());
                void Verify(string name,GpuParticleEffectFrame? accepted=null)=>VfxCompositeOracle(name,fixture,accepted??control.Frame(),camera,session.ReadPipelineTensor);
                int MotionCount()=>session.ReadPipelineImage(fixture.View!.TransparentMotion.ResourceId).Where((_,i)=>i%4==3).Count(v=>v==1);
                session.ResetTemporalHistory("focused-composite-cold");Draw();Verify("composite-fractional-rate-cold-oracle");
                var velocity=session.ReadPipelineTensor(p.Velocities.ResourceId);
                Check("composite-same-local-ordinal-disjoint",velocity[3]==1&&velocity[8*4+3]==2&&velocity[16*4+3]==3,
                    "Independent first births use local ordinal zero in every partition and exact global identities one, two and three.");
                var accepted=control.Frame();var held=session.ReadPipelineTensor(p.PackedState.ResourceId);var packet=session.ReadPipelineTensor(p.Packet.ResourceId);
                control.Burst("fire",.5f,3,2);control.Burst("sparks",.5f,3,2);Update();Draw();
                Check("composite-same-clock-event-hold",SameBits(held,session.ReadPipelineTensor(p.PackedState.ResourceId))&&SameBits(packet,session.ReadPipelineTensor(p.Packet.ResourceId)),
                    "New finite events at the accepted clock hold the entire previous packet and packed state until advance.");
                Verify("composite-held-input-oracle",accepted);
                control.ResetEmitter("smoke",.5f,false);control.Burst("smoke",.5f,1,2);Update();Draw();
                var selective=control.Frame();accepted=new(selective.Time,selective.Epoch,selective.Emitters.Select((entry,e)=>e==1?entry:accepted.Emitters[e]),selective.Paused);
                var resetState=session.ReadPipelineTensor(p.PackedState.ResourceId);var correspondence=session.ReadPipelineTensor(p.Correspondence.ResourceId);
                Check("composite-selective-same-clock-epoch",SameBits(held[..(8*8)],resetState[..(8*8)])&&SameBits(held[(16*8)..],resetState[(16*8)..])
                    &&!SameBits(held[(8*8)..(16*8)],resetState[(8*8)..(16*8)])
                    &&Enumerable.Range(8,8).All(s=>correspondence[s*4]==0),
                    "A smoke epoch immediately accepts only its stripe; fire/sparks pending events stay held and old smoke correspondence is rejected even if IDs repeat.");
                Verify("composite-selective-accepted-oracle",accepted);Draw();
                var previous=accepted;var oldCamera=camera;control.Advance(.125f);Update();camera=VfxCompositeCamera(.14f,.18f,settings.RenderWidth,settings.RenderHeight);Draw();
                Verify("composite-next-advance-global-oracle");VfxCompositeMotionOracle("composite-rolled-camera-prior-point",fixture,previous,control.Frame(),oldCamera,camera,
                    settings.RenderWidth,settings.RenderHeight,session.ReadPipelineImage);
                var births=session.ReadPipelineTensor(p.Births.ResourceId);velocity=session.ReadPipelineTensor(p.Velocities.ResourceId);
                Check("composite-smoke-stop-preserves-existing",births[8*4+3]==.5f&&velocity[8*4+3]==2
                    &&Enumerable.Range(0,8).Any(s=>velocity[s*4+3]>0)&&Enumerable.Range(16,8).Any(s=>velocity[s*4+3]>0),
                    "Stopped smoke retains existing births while fire and sparks remain independently live.");
                var shared=session.InspectColorHistory().Where(h=>h.Id.StartsWith("effect-",StringComparison.Ordinal)&&!h.Id.StartsWith("effect-temporal-",StringComparison.Ordinal)).ToArray();
                var sharedBits=shared.ToDictionary(h=>h.Id,h=>session.ReadColorHistory(h.Id));var view=session.InspectColorHistory().Except(shared).ToArray();
                session.ResetViewHistory("focused-composite-camera-cut");var cut=session.InspectColorHistory();
                Check("composite-camera-cut-shared-state-preserved",shared.Length==2&&shared.All(h=>cut.Single(x=>x.Id==h.Id) is var current
                    &&current.Generation==h.Generation&&current.Frames==h.Frames&&current.Valid==h.Valid&&SameBits(sharedBits[h.Id],session.ReadColorHistory(h.Id)))
                    &&view.All(h=>cut.Single(x=>x.Id==h.Id) is var current&&current.Generation==h.Generation+1&&!current.Valid),
                    "Explicit Camera cut resets only two View caches; both shared histories keep exact completed bits, validity and generations.");
                Draw();Check("composite-camera-cut-motion-invalid",MotionCount()==0,"A Camera cut keeps particles but refuses all old-camera correspondence.");
                var projectionState=session.ReadPipelineTensor(p.PackedState.ResourceId);var projectionShared=session.InspectColorHistory().Where(h=>sharedBits.ContainsKey(h.Id)).ToArray();
                camera=VfxCompositeCamera(-.22f,-.15f,settings.RenderWidth,settings.RenderHeight,true);Draw();Verify("composite-orthographic-global-oracle");
                Check("composite-projection-switch-state-preserved",SameBits(projectionState,session.ReadPipelineTensor(p.PackedState.ResourceId))
                    &&projectionShared.All(h=>session.InspectColorHistory().Single(x=>x.Id==h.Id).Generation==h.Generation)&&MotionCount()==0,
                    "Perspective-to-orthographic changes reset View motion while keeping every packed particle bit and both Shared generations.");
                control.Kill("sparks",.625f);control.Burst("sparks",.75f,4,10);control.Kill("sparks",.875f);control.Burst("sparks",1,5,3);control.Seek(1.125f);Update();Draw();
                Verify("composite-two-kills-and-recycling-oracle");
                control.Seek(.8125f);Update();Draw();Verify("composite-seek-between-kills-oracle");
                control.Seek(.375f);Update();Draw();Verify("composite-seek-before-both-kills-oracle");
                Check("composite-rewind-correspondence-invalid",session.ReadPipelineTensor(p.Correspondence.ResourceId).Where((_,i)=>i%4==0).All(v=>v==0),
                    "Rewind uses recorded Kill rows at the sought time and refuses prior correspondence.");
                control.Seek(3);Update();Draw();Verify("composite-long-gap-timeline-oracle");
                control.Reset(3,false);foreach(var emitter in fixture.Options.Emitters)control.Burst(emitter.Id,3,1,1);Update();Draw();Verify("composite-effect-epoch-cold-oracle");
                Check("composite-effect-epoch-invalidates-all",session.ReadPipelineTensor(p.Correspondence.ResourceId).Where((_,i)=>i%4==0).All(v=>v==0),
                    "An Effect epoch accepts every stripe immediately and invalidates all previous slot identities.");
                previous=control.Frame();oldCamera=camera;control.Seek(3.125f);Update();camera=VfxCompositeCamera(.27f,.23f,settings.RenderWidth,settings.RenderHeight,true);Draw();
                Verify("composite-fresh-three-materials-oracle");VfxCompositeMaterialOracle("composite-ranked-atlas-and-life-selection",fixture,control.Frame(),session.ReadPipelineImage);
                VfxCompositeMotionOracle("composite-ortho-prior-point",fixture,previous,control.Frame(),oldCamera,camera,settings.RenderWidth,settings.RenderHeight,session.ReadPipelineImage);
                var normal=session.Draw(fixture.Frame(camera).ToForwardFrameInput());
                Check("composite-normal-gpu-only",normal.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                    "Ordinary shared update/sort/Geometry/transparent Temporal frames transfer no images or particle records to the CPU.");
                byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"composite.dpv"),saved);File.WriteAllText(Path.Combine(output,"composite-input.json"),control.Save());
                long revision=session.Revision;var buffers=session.InspectColorHistory().Select(h=>(h.Id,h.ReadBuffer,h.WriteBuffer)).ToArray();
                var beforeState=session.ReadPipelineTensor(p.PackedState.ResourceId);var rejected=job.TryApply(session,revision,fixture.Frame(camera),"world",settings,effects,c=>
                    {var color=fixture.Compose(c);_=c.Resources.NumericHistory("illegal-fifth-history");return color;},VfxTemporalProfile());AtmosphereTeardowns(rejected,report);
                Check("composite-failed-candidate-keeps-warm-owner",!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="COLOR_HISTORY_CAPACITY"||d.Message.Contains("COLOR_HISTORY_CAPACITY",StringComparison.Ordinal))
                    &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved)&&buffers.SequenceEqual(session.InspectColorHistory().Select(h=>(h.Id,h.ReadBuffer,h.WriteBuffer))),
                    "A real fifth-History candidate failure preserves accepted revision, saved source/product/defaults and all four native History buffers.");
                Draw();Check("composite-rejected-candidate-retains-state",SameBits(beforeState,session.ReadPipelineTensor(p.PackedState.ResourceId)),
                    "The accepted owner continues drawing the same finite state after candidate rejection.");
                var package=DevelopmentPipelinePackage.Load(saved);var defaults=package.MaterialPrograms?.Defaults;
                Check("composite-owned-three-atlas-defaults",defaults is not null&&defaults.TryGetValue("effect-material",out var binding)&&binding.Textures.Count==3
                    &&fixture.Options.Emitters.All(e=>binding.Textures.Values.Any(t=>t.ContentSha256==e.Atlas.ContentSha256)),
                    "Saved material defaults own every atlas exactly, alongside common field declarations.");
                using(var cold=package.CreateRenderer())
                {
                    try
                    {
                        Check("composite-owned-fresh-four-cold-histories",cold.InspectColorHistory().Length==4&&cold.InspectColorHistory().All(h=>!h.Valid),
                            "A new owner has declarations and finite input rather than GPU checkpoints or previous Camera data.");
                        var input=fixture.Frame(camera).ToForwardFrameInput();input=input with{Scene=input.Scene with{Materials=input.Scene.Materials.Select(m=>m with{ProgramBinding=null}).ToArray()}};
                        cold.DrawPipeline(input);VfxCompositeOracle("composite-owned-cold-defaults-state-oracle",fixture,control.Frame(),camera,cold.ReadPipelineTensor);
                        VfxCompositeMaterialOracle("composite-owned-defaults-only-material-oracle",fixture,control.Frame(),cold.ReadPipelineImage);
                        Check("composite-owned-cold-exact-and-invalid-motion",SameBits(beforeState,cold.ReadPipelineTensor(p.PackedState.ResourceId))
                            &&cold.ReadPipelineImage(fixture.View!.TransparentMotion.ResourceId).Where((_,i)=>i%4==3).All(v=>v==0),
                            "Without game Material ProgramBinding, saved defaults reconstruct exact state and actual colored emission; first old-camera motion is invalid.");
                    }
                    finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
                }
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        cooker.BeginJob();VfxCompositeTieAndBoundaryGpu(job,paths,settings,effects,report);
        Check("composite-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),
            "Every accepted, rejected and owned-cold shared Effect owner reclaims all tracked native resources.");
    }

    private static void VfxCompositeTieAndBoundaryGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report)
    {
        var fixture=new VfxCompositeFixture(report.BuildHash,VfxCompositeOptions(ties:true));
        foreach(var emitter in fixture.Options.Emitters)fixture.Controller.Burst(emitter.Id,0,1,2);fixture.Controller.Seek(.125f);
        var camera=VfxCompositeCamera(0,0,settings.RenderWidth,settings.RenderHeight);var source=fixture.Frame(camera);
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,fixture.Compose,VfxTemporalProfile());AtmosphereTeardowns(applied,report);
                Check("composite-tie-fixture-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                session.Draw(source.ToForwardFrameInput());VfxCompositeOracle("composite-global-depth-tie-oracle",fixture,fixture.Controller.Frame(),camera,session.ReadPipelineTensor);
                Check("composite-depth-tie-original-slot",new[]{0,1,8,9,16,17}.SequenceEqual(session.ReadPipelineTensor(fixture.Particles!.SortedSlots.ResourceId).Where((_,i)=>i%4==0).Take(6).Select(v=>(int)v)),
                    "All six equal-depth live slots precede dead slots and use global original slot as the tie breaker across emitters.");
                var oldLayer=session.ReadPipelineImage(fixture.View!.TransparentColor.ResourceId);fixture.Controller.Seek(.25f);
                job.SetParameters(session,session.Revision,fixture.Particles!.PassId,fixture.Particles.WithFrame(fixture.Controller.Frame()));session.Draw(source.ToForwardFrameInput());
                var coverage=session.ReadPipelineImage(fixture.View.TransparentCoverage.ResourceId);var guide=session.ReadPipelineImage(fixture.View.TransparentGuide.ResourceId);
                var motion=session.ReadPipelineImage(fixture.View.TransparentMotion.ResourceId);var layer=session.ReadPipelineImage(fixture.View.TransparentColor.ResourceId);
                var resolved=session.ReadPipelineTensor(fixture.Temporal!.ResolvedLayer!.ResourceId);int overlap=0,distinct=0;double error=0;
                for(int pixel=0;pixel<coverage.Length;pixel++)
                {
                    int i=pixel*4;if(guide[i+2]<=.05f||guide[i+3]>=1||coverage[pixel]<=guide[i+2]+.0001f||motion[i+3]!=1)continue;overlap++;
                    int x=Math.Clamp((int)(motion[i]*settings.RenderWidth),0,settings.RenderWidth-1),y=Math.Clamp((int)(motion[i+1]*settings.RenderHeight),0,settings.RenderHeight-1);
                    double difference=0;for(int c=0;c<3;c++){error=Math.Max(error,Math.Abs(resolved[i+c]-layer[i+c]));difference=Math.Max(difference,Math.Abs(oldLayer[(y*settings.RenderWidth+x)*4+c]-layer[i+c]));}
                    if(difference>.0002)distinct++;
                }
                Check("composite-overlap-conservatively-rejects-history",overlap>=8&&distinct>=4&&error<.00005,
                    "Overlapping emitters with different atlas/life HDR donors resolve to the current layer; pixels="+overlap+" distinct="+distinct+" error="+error);
                fixture.Controller.Reset(.25f,false);foreach(var emitter in fixture.Options.Emitters)fixture.Controller.Burst(emitter.Id,.25f,1,fixture.Options.MaximumBirthCount);
                job.SetParameters(session,session.Revision,fixture.Particles!.PassId,fixture.Particles.WithFrame(fixture.Controller.Frame()));session.Draw(source.ToForwardFrameInput());
                VfxCompositeOracle("composite-maximum-float-identity-oracle",fixture,fixture.Controller.Frame(),camera,session.ReadPipelineTensor);
                var identities=session.ReadPipelineTensor(fixture.Particles.Velocities.ResourceId).Where((_,i)=>i%4==3).ToArray();
                Check("composite-direct-float-max-and-padding",identities.Max()==16777215&&identities.Skip(24).All(v=>v==0)&&identities.Take(24).Distinct().Count()==24,
                    "The final identity 16,777,215 appears directly in GPU state, all 24 retained IDs remain disjoint and padding identity stays zero.");
                string stable=fixture.Controller.Save();var before=session.ReadPipelineTensor(fixture.Particles.PackedState.ResourceId);
                Check("composite-overflow-keeps-cpu-and-gpu",VfxEmitterRejected(()=>fixture.Controller.Burst("sparks",.25f,2,1))&&fixture.Controller.Save()==stable,
                    "Counter overflow is rejected transactionally before GPU submission.");
                session.Draw(source.ToForwardFrameInput());Check("composite-overflow-keeps-accepted-state",SameBits(before,session.ReadPipelineTensor(fixture.Particles.PackedState.ResourceId)),
                    "An overflow refusal leaves the last accepted GPU records untouched.");
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
    }
}
