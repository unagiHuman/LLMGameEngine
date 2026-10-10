using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderTargetProfile VfxTemporalProfile()=>new("windows-vfx-temporal",1,"windows",["forward-v1"],
        requiredFeatures:["forward-premultiplied-hdr-v1",ColorPipelinePlan.ForwardMaterialFieldCapability,
            ColorPipelinePlan.ScopedHistoryCapability,MaterialShaderAuthoring.TransparentTemporalCapability]);
    private static RenderDeviceCapabilities VfxTemporalFacts(uint colorAttachments=8,bool temporal=true)=>new(
        "declared transparent fixture","1.3",true,true,true,true,true,colorAttachments,128u*1024*1024,1024,256,"D32_SFLOAT",false,
        features:temporal?["forward-premultiplied-hdr-v1",MaterialShaderAuthoring.TransparentTemporalCapability]:["forward-premultiplied-hdr-v1"]);
    private static GpuBillboardParticleOptions VfxTemporalOptions()=>new()
    {
        InterpolatedAppearance=true,TemporalAppearance=true,AtlasColumns=2,AtlasRows=1,
        Emitter=new(){Capacity=8,Rate=0,Seed=17,PackStateHistory=true,LifetimeSeconds=4,Radius=.65f,
            Origin=Vector3.Zero,OriginMinimum=new(-2,-2,-2),OriginMaximum=new(2,2,2),SpawnExtent=Vector3.Zero,
            Velocity=new(.25f,.1f,0),VelocitySpread=Vector3.Zero,Gravity=Vector3.Zero}
    };

    private sealed class VfxTemporalFixture
    {
        private readonly string identity;private readonly RenderSceneBuilder scene;
        public GpuBillboardParticleOptions Options {get;}
        public GpuParticleEmitterController Controller {get;}
        public GpuBillboardParticleComposition? Particles {get;private set;}
        public RenderForwardOutputs? View {get;private set;}
        public TemporalSurfaceHistoryComposition? Temporal {get;private set;}
        public RenderShaderDefinition Material {get;private set;}
        private readonly RenderShaderDefinition backdrop;private readonly Vector3 tint;
        public bool DirectLayer {get;}
        public VfxTemporalFixture(string identity,GpuBillboardParticleOptions? options=null,Vector3? tint=null,bool directLayer=false)
        {
            DirectLayer=directLayer;
            this.identity=identity;this.tint=tint??new Vector3(.65f,.75f,.9f);Options=options??VfxTemporalOptions();Options.Validate();Controller=new(Options.Emitter,running:false);
            var r=new ColorPipelineBuilder();Material=Surface(r.StorageBuffer("temporal-smoke-centers",Options.Emitter.StateExtent),
                r.StorageBuffer("temporal-smoke-sorted-slots",Options.Emitter.StateExtent),r.StorageBuffer("temporal-smoke-previous-shape",Options.Emitter.StateExtent),
                r.StorageBuffer("temporal-smoke-correspondence",Options.Emitter.StateExtent));
            var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
            g.RegisterNative(new("temporalBackdrop",ShaderValueType.Float3,ShaderSemantic.LinearColor,[new("uv",ShaderValueType.Float2)],
                "float3(uv.x,0.15,uv.y)",[ShaderStage.Fragment],["float32"]));
            var color=g.Call<ShaderFloat3>("temporalBackdrop",new("<VfxBillboardTemporalChecks>"),ShaderValue.From(uv));
            backdrop=b.BuildSurface("temporalBackdropMain",new(g.Compose(color,g.Constant(1f)),g.Constant(0f),g.Constant(1f),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor),
                g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)){LightingRadiance=color});
            scene=new RenderSceneBuilder().AddMesh(GpuBillboardParticleAuthoring.CreateMesh("temporal-sprite",Options)).AddMesh(ForwardGeometry.Quad("temporal-backdrop"))
                .AddMaterial(new("temporal-sprite-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"VfxBillboardTemporalChecks")
                    {Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=Material.MaterialBinding("temporalSpriteSurface")})
                .AddMaterial(new("temporal-backdrop-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"VfxBillboardTemporalChecks")
                    {ProgramBinding=backdrop.MaterialBinding("temporalBackdropSurface")})
                .AddInstance("temporal-sprite-object","temporal-sprite","temporal-sprite-material",Matrix4x4.Identity,3,false)
                .AddInstance("temporal-backdrop-object","temporal-backdrop","temporal-backdrop-material",Matrix4x4.CreateScale(4)*Matrix4x4.CreateTranslation(0,0,-3),1,false)
                .AddCamera("view",ForwardCamera.Game);
        }
        private RenderShaderDefinition Surface(RenderStorageBuffer centers,RenderStorageBuffer order,RenderStorageBuffer shape,RenderStorageBuffer correspondence)
        {
            const int width=8,height=4;byte[] rgba=new byte[width*height*4];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                int i=(y*width+x)*4,local=x%4;
                rgba[i]=(byte)(x<4?32+223*local/3:255-223*local/3);
                rgba[i+1]=(byte)(64+191*y/3);rgba[i+2]=(byte)(x<4?64+128*local/3:128+127*y/3);rgba[i+3]=255;
            }
            var atlas=new Texture2DAsset(width,height,rgba,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,generateMips:false);
            return GpuBillboardParticleAuthoring.SpriteMaterial(atlas,tint,Options,centers,order,.4f,.025f,shape,correspondence);
        }
        public RenderSceneFrame Frame(ForwardCamera camera)
        {scene.SetCamera("view",camera);return scene.BuildFrame(Input(identity).Binding,"view",shadowEnabled:false,instanced:true);}
        public RenderColor Compose(RenderAuthoringComposer c)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
            Particles=GpuBillboardParticleAuthoring.BuildEmitter(c,"temporal-smoke","temporal-sprite",Options,Controller.Frame());
            Material=Surface(Particles.Centers,Particles.SortedSlots,Particles.PreviousShape!,Particles.Correspondence!);
            c.Material("temporalSpriteSurface",Material);c.Material("temporalBackdropSurface",backdrop);
            View=c.Forward("scene","world","view");Temporal=DirectLayer
                ?TransparentTemporalHistoryAuthoring.BuildFromImage(c,View,View.Color,"sprite-temporal")
                :TransparentTemporalHistoryAuthoring.Build(c,View,View.Color,"sprite-temporal");return Temporal.Color;
        }
    }

    private static ForwardCamera VfxTemporalCamera(float yaw,float roll,int width,int height)
    {
        var eye=new Vector3(6*MathF.Sin(yaw),.6f,6*MathF.Cos(yaw));var forward=Vector3.Normalize(-eye);
        var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(forward,roll));
        var camera=ForwardCamera.Create(eye,Vector3.Zero,new(3,6,4),Vector3.Zero);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,(float)width/height,.1f,30);projection.M22=-projection.M22;
        return camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,Vector3.Zero,up)*projection,Ambient=.1f,Exposure=1};
    }
    private static Vector3 VfxTemporalUnproject(ForwardCamera camera,Vector2 uv,float depth)
    {
        if(!Matrix4x4.Invert(camera.ViewProjection,out var inverse))throw new RenderContractException("VERIFY_TEMPORAL_CAMERA_INVERSE");
        var h=Vector4.Transform(new Vector4(uv*2-Vector2.One,depth,1),inverse);return new(h.X/h.W,h.Y/h.W,h.Z/h.W);
    }
    private static (Vector3 Right,Vector3 Up) VfxTemporalBasis(ForwardCamera camera)
    {
        var center=VfxTemporalUnproject(camera,new(.5f),.5f);
        var right=Vector3.Normalize(VfxTemporalUnproject(camera,new(.75f,.5f),.5f)-center);
        var up=VfxTemporalUnproject(camera,new(.5f,.25f),.5f)-center;
        return(right,Vector3.Normalize(up-right*Vector3.Dot(up,right)));
    }
    private static (Vector3 Center,float Radius) VfxTemporalShape(GpuBillboardParticleOptions options,VfxEmitterBirth birth,float time)
    {
        float elapsed=Math.Clamp(time-birth.Time,0,options.Emitter.LifetimeSeconds),age=elapsed/options.Emitter.LifetimeSeconds;
        return(birth.Origin+birth.Velocity*elapsed+options.Emitter.Gravity*(.5f*elapsed*elapsed),
            options.Emitter.Radius/MathF.Sqrt(2)*(options.InitialSizeFraction+(1-options.InitialSizeFraction)*age));
    }

    private static void VfxBillboardTemporalCpuChecks(RenderAuthoringJob job)
    {
        var options=VfxTemporalOptions();Reject("sprite-temporal-packed-required",()=>(options with{Emitter=options.Emitter with{PackStateHistory=false}}).Validate());
        Reject("sprite-temporal-continuous-required",()=>(options with{InterpolatedAppearance=false}).Validate());
        var fixture=new VfxTemporalFixture(new string('a',64));fixture.Controller.Burst(0,1,1);fixture.Controller.Seek(.5f);
        Reject("sprite-temporal-seven-attachments-required",()=>RenderTargetCatalog.ValidateCompilation(VfxTemporalProfile(),VfxTemporalFacts(6)));
        Reject("sprite-temporal-explicit-feature-required",()=>RenderTargetCatalog.ValidateCompilation(VfxTemporalProfile(),VfxTemporalFacts(8,false)));
        var built=job.Build(c=>fixture.Compose(c),VfxTemporalProfile(),VfxTemporalFacts());
        Check("sprite-temporal-public-cook",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));var plan=built.RequirePlan();
        var histories=plan.InspectHistory();string json=ColorPipelineJson.Write(plan);using var parsed=JsonDocument.Parse(json);
        Check("sprite-temporal-four-history-policy",histories.Length==4&&histories.Count(h=>h.ResetScope==RenderHistoryResetScope.Shared)==2
            &&histories.Count(h=>h.ResetScope==RenderHistoryResetScope.View)==2&&histories.Single(h=>h.Space==ShaderSemantic.LinearColor).ResetScope==RenderHistoryResetScope.View
            &&parsed.RootElement.GetProperty("schemaVersion").GetInt32()==27&&fixture.Material.Program.IrSchemaVersion==26,
            "Two particle Histories and two explicitly View-scoped transparent caches fit the unchanged four-History budget; only the new path uses Plan27/IR26.");
        Check("sprite-temporal-public-planes",fixture.View!.TransparentMotion.Format==RenderImageFormat.Rgba32Float
            &&fixture.View.TransparentGuide.Format==RenderImageFormat.Rgba32Float&&fixture.View.TransparentCoverage.Format==RenderImageFormat.R32Float
            &&fixture.View.TransparentColor.Format==RenderImageFormat.Rgba32Float&&fixture.View.TransparentColor.Semantic==ShaderSemantic.LinearColor
            &&fixture.Temporal!.CurrentLayer is not null&&fixture.Temporal.ResolvedLayer is not null,
            "Motion, nearest guide, summed coverage and independent premultiplied layer expose distinct native planes; the helper exposes current/resolved layer colors.");
        var processed=job.Build(c=>
        {
            var view=c.Forward("scene","world","view");var b=new RenderShaderBuilder();
            var graded=c.Color("graded",view.Color,b.Build("temporalGradedMain",b.Graph.Constant(new Vector4(.25f,.25f,.25f,1),ShaderSemantic.LinearColor)));
            return TransparentTemporalHistoryAuthoring.Build(c,view,graded,"graded-temporal").Color;
        },VfxTemporalProfile(),VfxTemporalFacts());
        Check("sprite-temporal-processed-input-rejected",!processed.Succeeded&&processed.Diagnostics.Any(d=>d.Code=="TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED"
            ||d.Message.Contains("TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED",StringComparison.Ordinal)),
            "A same-owner graded Color cannot be combined with raw native transparent layer subtraction.");
    }

    private static void VfxTemporalMotionOracle(string name,VfxTemporalFixture fixture,GpuParticleEmitterFrame previousFrame,GpuParticleEmitterFrame currentFrame,
        ForwardCamera previousCamera,ForwardCamera currentCamera,int width,int height,Func<string,float[]> readImage)
    {
        var previous=VfxEmitterReference(fixture.Options.Emitter,previousFrame);var current=VfxEmitterReference(fixture.Options.Emitter,currentFrame);
        var oldBasis=VfxTemporalBasis(previousCamera);var basis=VfxTemporalBasis(currentCamera);
        var motion=readImage(fixture.View!.TransparentMotion.ResourceId);var guide=readImage(fixture.View.TransparentGuide.ResourceId);
        int checkedPixels=0;double uvError=0,depthError=0;bool identities=true;
        for(int pixel=0;pixel<width*height;pixel++)
        {
            int i=pixel*4;if(motion[i+3]!=1||guide[i+2]<.01f)continue;
            int ordinal=(int)guide[i+1]-1,slot=ordinal%fixture.Options.Emitter.Capacity;
            if(ordinal<0||current[slot] is not{} now||previous[slot] is not{} before||now.Ordinal!=ordinal||before.Ordinal!=ordinal){identities=false;continue;}
            var shape=VfxTemporalShape(fixture.Options,now,currentFrame.Time);var oldShape=VfxTemporalShape(fixture.Options,before,previousFrame.Time);
            var uv=new Vector2((pixel%width+.5f)/width,(pixel/width+.5f)/height);var point=VfxTemporalUnproject(currentCamera,uv,guide[i]);
            var local=point-shape.Center;
            var oldPoint=oldShape.Center+(oldBasis.Right*Vector3.Dot(local,basis.Right)+oldBasis.Up*Vector3.Dot(local,basis.Up))*(oldShape.Radius/shape.Radius);
            var clip=Vector4.Transform(new Vector4(oldPoint,1),previousCamera.ViewProjection);var expected=new Vector2(clip.X/clip.W,clip.Y/clip.W)*.5f+new Vector2(.5f);
            uvError=Math.Max(uvError,Vector2.Distance(expected,new(motion[i],motion[i+1])));depthError=Math.Max(depthError,Math.Abs(clip.Z/clip.W-motion[i+2]));checkedPixels++;
        }
        Check(name,identities&&checkedPixels>=8&&uvError<.002&&depthError<.0001,
            "Independent current-depth unprojection and old Camera basis reconstruct actual prior points by original birth ordinal; pixels="+checkedPixels+" uv="+uvError+" depth="+depthError);
    }

    private static void VfxTemporalResolveOracle(VfxTemporalFixture fixture,PipelineDevelopmentSession session,int width,int height,
        float[] oldSurface,float[] oldColor)
    {
        var temporal=fixture.Temporal!;var view=fixture.View!;var motion=session.ReadPipelineImage(view.TransparentMotion.ResourceId);
        var surface=session.ReadPipelineTensor(temporal.PackedSurface.ResourceId);var current=VfxTemporalCurrentLayer(fixture,session);
        var full=session.ReadPipelineTensor(view.Color.ResourceId);var actual=session.ReadPipelineTensor(temporal.ResolvedLayer!.ResourceId);
        var final=session.ReadPipelineTensor(temporal.Color.ResourceId);int accepted=0,distinct=0;double error=0,finalError=0;
        for(int pixel=0;pixel<width*height;pixel++)
        {
            int i=pixel*4,x=Math.Clamp((int)(motion[i]*width),0,width-1),y=Math.Clamp((int)(motion[i+1]*height),0,height-1),old=(y*width+x)*4;
            bool donor=motion[i+3]==1&&motion[i]>=0&&motion[i]<=1&&motion[i+1]>=0&&motion[i+1]<=1&&motion[i+2]>=0&&motion[i+2]<1
                &&surface[i+1]>=1&&surface[i+1]==oldSurface[old+1]&&surface[i+2]>0&&oldSurface[old+2]>0
                &&MathF.Abs(surface[i+2]-oldSurface[old+2])<=.05f&&surface[i+3]>=0&&surface[i+3]<1&&oldSurface[old+3]>=0&&oldSurface[old+3]<1
                &&MathF.Abs(motion[i+2]-oldSurface[old])<=temporal.Options.DeviceDepthTolerance;
            float weight=donor?temporal.Options.HistoryWeight*(1-MathF.Max(surface[i+3],oldSurface[old+3])):0;bool changed=false;
            if(donor)accepted++;
            for(int channel=0;channel<3;channel++)
            {
                float low=current[i+channel],high=low;
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                {
                    int neighbor=(Math.Clamp(pixel/width+dy,0,height-1)*width+Math.Clamp(pixel%width+dx,0,width-1))*4;
                    low=MathF.Min(low,current[neighbor+channel]);high=MathF.Max(high,current[neighbor+channel]);
                }
                float value=current[i+channel]+(Math.Clamp(oldColor[old+channel],low,high)-current[i+channel])*weight;
                error=Math.Max(error,Math.Abs(value-actual[i+channel]));changed|=donor&&MathF.Abs(value-current[i+channel])>.0001f;
                finalError=Math.Max(finalError,Math.Abs(full[i+channel]+value-current[i+channel]-final[i+channel]));
            }
            if(changed)distinct++;error=Math.Max(error,Math.Abs(current[i+3]-actual[i+3]));finalError=Math.Max(finalError,Math.Abs(full[i+3]-final[i+3]));
        }
        Check("sprite-temporal-independent-hdr-resolve",accepted>=8&&distinct>=4&&error<.00005&&finalError<.00005,
            "Independent donor decision, reactive weight and clamped layer RGB predict smoke-only resolve and currentFull+resolvedLayer-currentLayer; accepted="+accepted+" changed="+distinct+" layerError="+error+" finalError="+finalError);
    }

    private static void VfxBillboardTemporalGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects,string output,PipelineReport report,bool directLayer=false)
    {
        int width=settings.RenderWidth,height=settings.RenderHeight;var fixture=new VfxTemporalFixture(report.BuildHash,directLayer:directLayer);
        fixture.Controller.Burst(0,1,1);fixture.Controller.Seek(.5f);
        var oldCamera=VfxTemporalCamera(0,-.28f,width,height);var camera=VfxTemporalCamera(.15f,.34f,width,height);
        var source=fixture.Frame(oldCamera);using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>fixture.Compose(c),VfxTemporalProfile());AtmosphereTeardowns(applied,report);
            Check("sprite-temporal-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var p=fixture.Particles!;var view=fixture.View!;
            void Update()=>job.SetParameters(session,session.Revision,p.Emitter.PassId,p.WithFrame(fixture.Controller.Frame()));
            ForwardFrameInput InputFor(ForwardCamera c)=>fixture.Frame(c).ToForwardFrameInput();
            int MotionCount()
            {
                var motion=session.ReadPipelineImage(view.TransparentMotion.ResourceId);var guide=session.ReadPipelineImage(view.TransparentGuide.ResourceId);
                return Enumerable.Range(0,width*height).Count(pixel=>guide[pixel*4+2]>.01f&&motion[pixel*4+3]==1);
            }
            void Invalid(string name)
            {
                var correspondence=session.ReadPipelineTensor(p.Correspondence!.ResourceId);
                Check(name,Enumerable.Range(0,fixture.Options.Emitter.Capacity).All(slot=>correspondence[slot*4]==0)&&MotionCount()==0,
                    "Invalid birth/generation, clock or epoch cannot become a valid representative transparent prior point.");
            }
            // Candidate checks may already draw. Explicit all-scope cold reset makes the first fixture baseline unambiguous.
            session.ResetTemporalHistory("focused-transparent-cold");session.Draw(source.ToForwardFrameInput());
            var coldGuide=session.ReadPipelineImage(view.TransparentGuide.ResourceId);
            Check("sprite-temporal-cold-invalid",coldGuide.Where((_,index)=>index%4==2).Any(value=>value>.01f)&&MotionCount()==0
                &&session.InspectColorHistory().Length==4,"Covered cold particles have no valid old Camera/state; total History stays four.");
            var previousFrame=fixture.Controller.Frame();fixture.Controller.Seek(.625f);Update();session.Draw(InputFor(camera));
            Check("sprite-temporal-warm-valid",MotionCount()>=8,"A second accepted frame exposes valid transparent prior points.");
            VfxTemporalMotionOracle("sprite-temporal-old-roll-point",fixture,previousFrame,fixture.Controller.Frame(),oldCamera,camera,width,height,session.ReadPipelineImage);
            var oldSurface=session.ReadPipelineTensor(fixture.Temporal!.PackedSurface.ResourceId);var oldColor=session.ReadPipelineTensor(fixture.Temporal.ResolvedLayer!.ResourceId);
            fixture.Controller.Seek(.75f);Update();session.Draw(InputFor(camera));VfxTemporalResolveOracle(fixture,session,width,height,oldSurface,oldColor);

            var shared=session.InspectColorHistory().Where(h=>h.Id.StartsWith("temporal-smoke-",StringComparison.Ordinal)).ToArray();
            var sharedBits=shared.ToDictionary(h=>h.Id,h=>session.ReadColorHistory(h.Id));
            var viewBefore=session.InspectColorHistory().Where(h=>!h.Id.StartsWith("temporal-smoke-",StringComparison.Ordinal)).ToArray();
            session.ResetViewHistory("focused-camera-cut");var reset=session.InspectColorHistory();
            Check("sprite-temporal-cut-preserves-particles",shared.Length==2&&shared.All(old=>reset.Single(h=>h.Id==old.Id) is var now
                &&now.Generation==old.Generation&&now.Frames==old.Frames&&now.Valid==old.Valid&&SameBits(sharedBits[old.Id],session.ReadColorHistory(now.Id)))
                &&viewBefore.All(old=>reset.Single(h=>h.Id==old.Id) is var now&&now.Generation==old.Generation+1&&!now.Valid&&now.Frames==0),
                "Camera cut clears only both View caches and keeps exact completed packet/state bits, validity, frames and generations.");
            session.Draw(InputFor(camera));Check("sprite-temporal-cut-first-invalid",MotionCount()==0,"The first cut frame cannot use the old Camera even though particle histories survive.");
            session.Draw(InputFor(camera));Check("sprite-temporal-cut-next-valid",MotionCount()>=8,"The next same-clock frame establishes a new Camera baseline without resetting particle state.");

            fixture.Controller.Burst(.75f,2,fixture.Options.Emitter.Capacity);fixture.Controller.Seek(.875f);Update();session.Draw(InputFor(camera));Invalid("sprite-temporal-slot-replacement-invalid");
            fixture.Controller.Kill(.875f);fixture.Controller.Seek(1f);Update();session.Draw(InputFor(camera));Invalid("sprite-temporal-kill-invalid");
            fixture.Controller.Seek(.625f);Update();session.Draw(InputFor(camera));Invalid("sprite-temporal-rewind-invalid");
            fixture.Controller.Seek(1.5f);Update();session.Draw(InputFor(camera));Invalid("sprite-temporal-gap-invalid");
            fixture.Controller.Reset(1.5f,false);fixture.Controller.Burst(1.5f,1,1);Update();session.Draw(InputFor(camera));Invalid("sprite-temporal-epoch-invalid");
            fixture.Controller.Seek(1.625f);Update();session.Draw(InputFor(camera));Check("sprite-temporal-after-epoch-valid",MotionCount()>=8,"A replacement epoch establishes correspondence only after its first accepted frame.");

            byte[] saved=job.SaveCurrent(session);long revision=session.Revision;var buffers=session.InspectColorHistory().Select(h=>(h.Id,h.ReadBuffer,h.WriteBuffer)).ToArray();
            var rejected=job.TryApply(session,revision,fixture.Frame(camera),"world",settings,effects,c=>
            {var color=fixture.Compose(c);_=c.Resources.NumericHistory("illegal-fifth-history");return color;},VfxTemporalProfile());AtmosphereTeardowns(rejected,report);
            Check("sprite-temporal-failed-candidate-keeps-owner-source",!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="COLOR_HISTORY_CAPACITY"||d.Message.Contains("COLOR_HISTORY_CAPACITY",StringComparison.Ordinal))
                &&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved)&&buffers.SequenceEqual(session.InspectColorHistory().Select(h=>(h.Id,h.ReadBuffer,h.WriteBuffer))),
                "A real fifth-History candidate failure preserves the accepted revision, complete source/product bytes and native History buffers.");
            var ordinary=session.Draw(InputFor(camera));Check("sprite-temporal-normal-no-readback",ordinary.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},
                "Normal MRT, transparent resolve and History advance transfer no pixels or particle records to the CPU.");
            var warmState=session.ReadPipelineTensor(p.Emitter.PackedState!.ResourceId);File.WriteAllBytes(Path.Combine(output,"transparent-temporal.dpv"),saved);
            File.WriteAllText(Path.Combine(output,"transparent-temporal-input.json"),fixture.Controller.Save());
            using(var restored=DevelopmentPipelinePackage.Load(saved).CreateRenderer())
            {
                try
                {
                    Check("sprite-temporal-owned-fresh-invalid",restored.InspectColorHistory().Length==4&&restored.InspectColorHistory().All(h=>!h.Valid),
                        "Owned data restores declarations and finite inputs rather than cached GPU pixels or a previous Camera checkpoint.");
                    restored.DrawComposition(fixture.Frame(camera),"world");var motion=restored.ReadPipelineImage(view.TransparentMotion.ResourceId);
                    Check("sprite-temporal-owned-cold-state",SameBits(warmState,restored.ReadPipelineTensor(p.Emitter.PackedState!.ResourceId))
                        &&Enumerable.Range(0,width*height).All(pixel=>motion[pixel*4+3]==0),
                        "Cold replay reconstructs exact accepted particle records and leaves previous Camera correspondence invalid.");
                }
                finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
            }
            var domainBefore=session.InspectColorHistory();var epochInput=InputFor(camera);
            epochInput=epochInput with{Binding=epochInput.Binding with{SimEpoch=epochInput.Binding.SimEpoch+1},TemporalResetReason="camera-cut"};
            session.Draw(epochInput);var domainAfter=session.InspectColorHistory();
            Check("sprite-temporal-domain-reset-precedes-camera-cut",domainBefore.Length==4&&domainBefore.All(old=>domainAfter.Single(h=>h.Id==old.Id).Generation==old.Generation+1)
                &&MotionCount()==0,"A simultaneous manual cut and new SimEpoch resets both Shared particle and both View histories before the accepted cold frame.");
            var projectionBefore=session.InspectColorHistory();var particleBits=projectionBefore.Where(h=>h.Id.StartsWith("temporal-smoke-",StringComparison.Ordinal))
                .ToDictionary(h=>h.Id,h=>session.ReadColorHistory(h.Id));
            var orthographic=Matrix4x4.CreateOrthographic(8f*width/height,8f,.1f,30);orthographic.M22=-orthographic.M22;
            var orthoCamera=camera with{Orthographic=true,ViewProjection=Matrix4x4.CreateLookAt(camera.Eye,Vector3.Zero,VfxTemporalBasis(camera).Up)*orthographic};
            var orthoInput=InputFor(orthoCamera) with{Binding=epochInput.Binding};session.Draw(orthoInput);var projectionAfter=session.InspectColorHistory();
            Check("sprite-temporal-projection-cut-preserves-particles",projectionBefore.All(old=>projectionAfter.Single(h=>h.Id==old.Id) is var now
                &&(particleBits.ContainsKey(old.Id)?now.Generation==old.Generation&&SameBits(particleBits[old.Id],session.ReadColorHistory(old.Id))
                    :now.Generation==old.Generation+1))&&MotionCount()==0,
                "An actual same-clock Perspective-to-Orthographic Camera change preserves exact particle bits/generations, resets only both View caches and invalidates old Camera motion.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        VfxTemporalReorderGpu(job,paths,settings,effects,report,directLayer);
        VfxTemporalOverlapGpu(job,paths,settings,effects,report,directLayer);
        VfxTemporalZeroTintGpu(job,paths,settings,effects,report,directLayer);
        Check("sprite-temporal-owners-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),
            "All accepted, rejected and owned-cold transparent owners reclaim tracked native allocations.");
    }

    private static void VfxTemporalReorderGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report,bool directLayer=false)
    {
        var options=VfxTemporalOptions();options=options with{Emitter=options.Emitter with{SpawnExtent=new(1.1f,.2f,1.1f),VelocitySpread=Vector3.Zero}};
        var f=new VfxTemporalFixture(report.BuildHash,options,directLayer:directLayer);f.Controller.Burst(0,1,4);f.Controller.Seek(.5f);
        int width=settings.RenderWidth,height=settings.RenderHeight;var oldCamera=VfxTemporalCamera(.65f,-.3f,width,height);var camera=VfxTemporalCamera(-1.15f,.3f,width,height);
        using var session=job.CreateSession(paths,settings,effects);
        try
        {
            var source=f.Frame(oldCamera);var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>f.Compose(c),VfxTemporalProfile());AtmosphereTeardowns(applied,report);
            Check("sprite-temporal-reorder-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var particles=f.Particles!;session.ResetTemporalHistory("focused-reorder-cold");session.Draw(source.ToForwardFrameInput());var order=session.ReadPipelineTensor(particles.SortedSlots.ResourceId);
            var previous=f.Controller.Frame();f.Controller.Seek(.625f);job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(f.Controller.Frame()));
            session.Draw(f.Frame(camera).ToForwardFrameInput());var next=session.ReadPipelineTensor(particles.SortedSlots.ResourceId);var correspondence=session.ReadPipelineTensor(particles.Correspondence!.ResourceId);
            var expected=VfxEmitterReference(f.Options.Emitter,f.Controller.Frame());
            Check("sprite-temporal-reorder-stable-birth-identity",Enumerable.Range(0,4).Any(rank=>order[rank*4]!=next[rank*4])
                &&Enumerable.Range(0,4).All(slot=>correspondence[slot*4]==1&&correspondence[slot*4+1]==expected[slot]!.Value.Ordinal+1),
                "A deliberate Camera change reorders ranks while numerical correspondence retains each original slot and birth ordinal.");
            VfxTemporalMotionOracle("sprite-temporal-reordered-old-point",f,previous,f.Controller.Frame(),oldCamera,camera,width,height,session.ReadPipelineImage);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static void VfxTemporalOverlapGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report,bool directLayer=false)
    {
        var f=new VfxTemporalFixture(report.BuildHash,VfxTemporalOptions() with{Emitter=VfxTemporalOptions().Emitter with{Velocity=new(.6f,0,0)}},directLayer:directLayer);
        f.Controller.Burst(0,1,2);f.Controller.Seek(.5f);int width=settings.RenderWidth,height=settings.RenderHeight;
        var camera=VfxTemporalCamera(0,0,width,height);var source=f.Frame(camera);using var session=job.CreateSession(paths,settings,effects);
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>f.Compose(c),VfxTemporalProfile());AtmosphereTeardowns(applied,report);
            Check("sprite-temporal-overlap-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var particles=f.Particles!;var view=f.View!;var temporal=f.Temporal!;session.ResetTemporalHistory("focused-overlap-cold");session.Draw(source.ToForwardFrameInput());
            f.Controller.Seek(.625f);job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(f.Controller.Frame()));session.Draw(source.ToForwardFrameInput());
            var oldColor=session.ReadPipelineTensor(temporal.ResolvedLayer!.ResourceId);
            f.Controller.Seek(.75f);job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(f.Controller.Frame()));session.Draw(source.ToForwardFrameInput());
            var motion=session.ReadPipelineImage(view.TransparentMotion.ResourceId);var guide=session.ReadPipelineImage(view.TransparentGuide.ResourceId);
            var sum=session.ReadPipelineImage(view.TransparentCoverage.ResourceId);var current=VfxTemporalCurrentLayer(f,session);var resolved=session.ReadPipelineTensor(temporal.ResolvedLayer!.ResourceId);
            int overlap=0,distinctDonors=0;double error=0;
            for(int pixel=0;pixel<width*height;pixel++)
            {
                int i=pixel*4;if(guide[i+2]<=.05f||guide[i+3]>=1||sum[pixel]<=guide[i+2]+.0001f||motion[i+3]!=1)continue;overlap++;
                int x=Math.Clamp((int)(motion[i]*width),0,width-1),y=Math.Clamp((int)(motion[i+1]*height),0,height-1);double difference=0;
                for(int channel=0;channel<3;channel++)
                {error=Math.Max(error,Math.Abs(resolved[i+channel]-current[i+channel]));difference=Math.Max(difference,Math.Abs(oldColor[(y*width+x)*4+channel]-current[i+channel]));}
                if(difference>.0002)distinctDonors++;
            }
            Check("sprite-temporal-overlap-rejects-donor",overlap>=8&&distinctDonors>=4&&error<.00005,
                "A warm moving overlap with authored reactive<1 resolves to current layer; a varying atlas supplies distinct old layer donors. pixels="+overlap+" distinct="+distinctDonors+" error="+error);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static void VfxTemporalZeroTintGpu(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report,bool directLayer=false)
    {
        var f=new VfxTemporalFixture(report.BuildHash,VfxTemporalOptions() with{Emitter=VfxTemporalOptions().Emitter with{Velocity=new(.6f,0,0)}},Vector3.Zero,directLayer);
        f.Controller.Burst(0,1,1);f.Controller.Seek(.5f);int width=settings.RenderWidth,height=settings.RenderHeight;
        var camera=VfxTemporalCamera(0,0,width,height);var source=f.Frame(camera);using var session=job.CreateSession(paths,settings,effects);
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>f.Compose(c),VfxTemporalProfile());AtmosphereTeardowns(applied,report);
            Check("sprite-temporal-zero-tint-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var particles=f.Particles!;var view=f.View!;var temporal=f.Temporal!;
            session.ResetTemporalHistory("focused-zero-tint-cold");session.Draw(source.ToForwardFrameInput());
            f.Controller.Seek(.625f);job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(f.Controller.Frame()));session.Draw(source.ToForwardFrameInput());
            var oldFull=session.ReadPipelineTensor(view.Color.ResourceId);var oldGuide=session.ReadPipelineImage(view.TransparentGuide.ResourceId);
            f.Controller.Seek(.75f);job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(f.Controller.Frame()));session.Draw(source.ToForwardFrameInput());
            var motion=session.ReadPipelineImage(view.TransparentMotion.ResourceId);var guide=session.ReadPipelineImage(view.TransparentGuide.ResourceId);
            var layer=VfxTemporalCurrentLayer(f,session);var resolved=session.ReadPipelineTensor(temporal.ResolvedLayer!.ResourceId);
            var full=session.ReadPipelineTensor(view.Color.ResourceId);var final=session.ReadPipelineTensor(temporal.Color.ResourceId);
            int eligible=0,distinctBackground=0;double layerMaximum=0,error=0;
            for(int pixel=0;pixel<width*height;pixel++)
            {
                int i=pixel*4;for(int channel=0;channel<3;channel++)
                {layerMaximum=Math.Max(layerMaximum,Math.Max(Math.Abs(layer[i+channel]),Math.Abs(resolved[i+channel])));error=Math.Max(error,Math.Abs(final[i+channel]-full[i+channel]));}
                if(motion[i+3]!=1||guide[i+2]<=.05f||guide[i+3]>=1)continue;
                int x=Math.Clamp((int)(motion[i]*width),0,width-1),y=Math.Clamp((int)(motion[i+1]*height),0,height-1),old=(y*width+x)*4;
                if(oldGuide[old+1]!=guide[i+1]||oldGuide[old+2]<=0||oldGuide[old+3]>=1
                    ||MathF.Abs(oldGuide[old+2]-guide[i+2])>.05f||MathF.Abs(oldGuide[old]-motion[i+2])>temporal.Options.DeviceDepthTolerance)continue;
                eligible++;if(Enumerable.Range(0,3).Any(channel=>MathF.Abs(oldFull[old+channel]-full[i+channel])>.0002f))distinctBackground++;
            }
            Check("sprite-temporal-zero-tint-background-is-current",eligible>=8&&distinctBackground>=4&&layerMaximum<.000001&&error<.00001,
                "Fixed Camera and moving zero-RGB smoke preserve current attenuated opaque pattern even where its old motion donor differs; eligible="+eligible+" distinctBackground="+distinctBackground+" layer="+layerMaximum+" finalError="+error);
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }

    private static float[] VfxTemporalCurrentLayer(VfxTemporalFixture fixture,PipelineDevelopmentSession session)
        =>fixture.Temporal!.CurrentLayerImage is {} image?session.ReadPipelineImage(image.ResourceId)
            :session.ReadPipelineTensor(fixture.Temporal.CurrentLayer!.ResourceId);
}
