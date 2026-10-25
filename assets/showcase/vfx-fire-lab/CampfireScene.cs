using System;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxFire;

/// <summary>A shared GPU fire/smoke/ember effect with scene-light PBR fuel, wide Bloom and bounded heat distortion.</summary>
public sealed class CampfireLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    private readonly RenderShaderDefinition opaque;
    private readonly (ForwardMaterial Material, float Kind)[] opaqueMaterials;
    public GpuParticleEffectOptions Options { get; }
    public GpuParticleEffectController Controller { get; }
    public GpuParticleEffectComposition? Particles { get; private set; }
    public RenderShaderDefinition Material { get; private set; }
    public RenderForwardOutputs? View { get; private set; }
    public TemporalSurfaceHistoryComposition? Temporal { get; private set; }
    public HeatDistortionComposition? Heat { get; private set; }
    public MultiScaleBloomComposition? Bloom { get; private set; }
    public BoundedVolumeComposition? Volume { get; private set; }
    public bool HeatEnabled { get; }
    public bool BloomEnabled { get; }
    public bool VolumeEnabled { get; }
    public bool FlowEnabled { get; }
    public int VolumeSteps { get; init; } = 16;
    public CampfireLabScene(string identity, bool scheduleDemo = true, bool bloom = true, bool heat = true,
        bool volume = false, bool flow = false)
    {
        this.identity = identity; BloomEnabled = bloom; HeatEnabled = heat; VolumeEnabled = volume; FlowEnabled = flow;
        Options = CreateOptions(volume, flow); Controller = new(Options, running: false);
        if (scheduleDemo)
        {
            Controller.Start("flame", 0); Controller.Start("embers", 0); Controller.Start("smoke", .25f);
            Controller.Stop("flame", 4); Controller.Stop("embers", 4); Controller.Stop("smoke", 5.2f);
            Controller.Start("flame", 5.8f); Controller.Start("embers", 5.8f); Controller.Start("smoke", 5.8f);
            Controller.Burst("embers", 8, 101, 8); Controller.Seek(0);
        }
        var intent = new ColorPipelineBuilder();
        Material = GpuParticleEffectAuthoring.Material(Options,
            intent.StorageBuffer("camp-centers", Options.StateExtent), intent.StorageBuffer("camp-sorted-slots", Options.StateExtent),
            intent.StorageBuffer("camp-previous-shape", Options.StateExtent), intent.StorageBuffer("camp-correspondence", Options.StateExtent));
        opaque = CampfireAppearance.Opaque();
        ForwardMaterial Solid(string id, Vector4 color, float kind, float roughness = .85f)
            => new(id, color, 0, roughness, [255,255,255,255], identity, "CampfireLabScene")
            { ProgramBinding = CampfireAppearance.Binding(opaque, kind, 0, 0),
                BaseTexture = kind==0?CampfireTextureAssets.Soil():kind is 1 or 5?CampfireTextureAssets.Bark():null };
        opaqueMaterials = [(Solid("camp-floor", new(.60f,.53f,.44f,1), 0),0),
            (Solid("camp-wood", new(.44f,.36f,.28f,1), 1),1),
            (Solid("camp-stone", new(.19f,.16f,.12f,1), 4),4),
            (Solid("camp-coals", new(.018f,.008f,.003f,1), 3),3),
            (Solid("camp-tree", new(.27f,.25f,.24f,1), 5),5),
            (Solid("camp-night", new(.003f,.004f,.006f,1), 6),6)];
        scene = new RenderSceneBuilder().AddMesh(GpuParticleEffectAuthoring.CreateMesh("camp-particles", Options))
            .AddMesh(Ground())
            .AddMaterial(new ForwardMaterial("camp-effect", new(0,0,0,1), 0, 1, [0,0,0,255], identity, "CampfireLabScene")
            { Blend = ForwardMaterialBlend.Premultiplied, ProgramBinding = Material.MaterialBinding("campSurface") });
        foreach (var item in opaqueMaterials) scene.AddMaterial(item.Material);
        scene.AddInstance("camp-particles", "camp-particles", "camp-effect", Matrix4x4.Identity, 8, false)
            .AddInstance("camp-floor", "camp-ground", "camp-floor", Matrix4x4.Identity, 1, false)
            .AddCamera("view", ForwardCamera.Game);
        CampfireEnvironment.Add(scene);
    }
    private static ForwardMesh Ground()
    {
        var vertices=new ForwardVertex[] { new(new(-24,0,-24),Vector3.UnitY,new(0,0)),new(new(24,0,-24),Vector3.UnitY,new(24,0)),
            new(new(24,0,24),Vector3.UnitY,new(24,24)),new(new(-24,0,24),Vector3.UnitY,new(0,24)) };
        uint[] indices=[0,1,2,0,2,3];
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(vertices.AsSpan()));
        hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(indices.AsSpan()));
        return new("camp-ground",vertices,indices,Convert.ToHexStringLower(hash.GetHashAndReset()),"CampfireLabScene.Ground");
    }
    public static GpuParticleEffectOptions CreateOptions()
    {
        var flame = FireLabScene.CreateOptions() with { Emitter = FireLabScene.CreateOptions().Emitter with { Origin = new(0,.17f,0), SpawnExtent = new(.10f,.025f,.07f) } };
        var fireAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife = new(new(0,new(1,.94f,.65f)),new(.12f,new(1,.72f,.22f)),new(.65f,new(1,.44f,.045f)),new(1,new(.30f,.02f,.002f))),
            OpacityOverLife = new(new(0,.75f),new(.2f,.65f),new(.65f,.38f),new(1,0)),
            RadianceOverLife = new(new(0,.9f),new(.2f,1),new(.65f,.55f),new(1,0)), RadianceScale = 6, Opacity = .45f, SoftDistanceMetres = .055f };
        var embers = new GpuBillboardParticleOptions {
            InterpolatedAppearance=true,TemporalAppearance=true,AtlasColumns=1,AtlasRows=1,FadeInFraction=.04f,FadeOutFraction=.22f,
            Emitter=new(){Capacity=32,Seed=151,Rate=8,LifetimeSeconds=2.1f,Radius=.008f,PackStateHistory=true,
                Origin=new(0,.24f,0),OriginMinimum=new(-.20f,.1f,-.20f),OriginMaximum=new(.30f,.5f,.20f),SpawnExtent=new(.12f,.025f,.09f),
                Velocity=new(.035f,1.38f,.02f),VelocitySpread=new(.20f,.42f,.18f),Gravity=new(.025f,-.26f,.008f)},
            Shape=new(){Aspect=new(.32f,4f),SizeOverLife=new(new(0,.8f),new(.18f,1),new(.70f,.6f),new(1,.1f)),
                RotationSpreadRadians=.15f,AngularVelocitySpreadRadians=.22f,SwayAmplitude=new(.05f,.015f,.04f),SwayFrequencyHz=1.6f}};
        var emberAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife=new(new(0,new(1,.85f,.42f)),new(.25f,new(1,.55f,.1f)),new(.7f,new(1,.12f,.01f)),new(1,new(.18f,.008f,0))),
            RadianceOverLife=new(new(0,1),new(.2f,1),new(.7f,.3f),new(1,0)),
            OpacityOverLife=new(new(0,1),new(.2f,1),new(.75f,.75f),new(1,0)),RadianceScale=20,Opacity=.95f,SoftDistanceMetres=.015f};
        var smoke = new GpuBillboardParticleOptions {
            InterpolatedAppearance=true,TemporalAppearance=true,AtlasColumns=4,AtlasRows=4,FadeInFraction=.12f,FadeOutFraction=.3f,
            Emitter=new(){Capacity=32,Seed=311,Rate=6.5f,LifetimeSeconds=2.7f,Radius=.26f,PackStateHistory=true,
                Origin=new(0,.55f,0),OriginMinimum=new(-.20f,.3f,-.20f),OriginMaximum=new(.30f,.75f,.20f),SpawnExtent=new(.10f,.09f,.07f),
                Velocity=new(.095f,.44f,.02f),VelocitySpread=new(.13f,.16f,.10f),Gravity=new(.015f,.035f,.008f)},
            Shape=new(){Aspect=new(1.3f,1.45f),SizeOverLife=new(new(0,.45f),new(.2f,1),new(.65f,1.55f),new(1,1.9f)),
                RotationSpreadRadians=1.8f,AngularVelocitySpreadRadians=.35f,SwayAmplitude=new(.12f,.055f,.07f),SwayFrequencyHz=.31f}};
        var smokeAppearance = new GpuBillboardAppearanceOptions {
            ColorOverLife=new(new(0,new(.58f,.39f,.25f)),new(.25f,new(.34f,.31f,.28f)),new(.65f,new(.23f,.25f,.28f)),new(1,new(.19f,.21f,.24f))),
            RadianceOverLife=new(new(0,1),new(.2f,.8f),new(.7f,.5f),new(1,.4f)),
            OpacityOverLife=new(new(0,0),new(.2f,.65f),new(.7f,.45f),new(1,0)),RadianceScale=.7f,Opacity=.16f,SoftDistanceMetres=.10f};
        return new([new("flame",flame,fireAppearance,FireLabScene.CreateAtlas()),
            new("embers",embers,emberAppearance,CampfireAppearance.Embers()),new("smoke",smoke,smokeAppearance,CampfireAppearance.Smoke())]);
    }
    /// <summary>Explicit volume/flow recipe. The no-argument artwork recipe remains the legacy baseline.</summary>
    public static GpuParticleEffectOptions CreateOptions(bool volume, bool flow)
    {
        var original = CreateOptions();
        if (!volume && !flow) return original;
        var recipes = original.Emitters.ToArray();
        if (volume)
        {
            var flame=recipes[0];
            recipes[0] = flame with {
                Geometry=flame.Geometry with {
                    Emitter=flame.Geometry.Emitter with { Rate=32,LifetimeSeconds=1.1f,Radius=.19f,
                        Origin=new(0,.34f,0),OriginMinimum=new(-.20f,.25f,-.20f),OriginMaximum=new(.30f,.5f,.20f),
                        SpawnExtent=new(.23f,.055f,.18f),Velocity=new(0,.35f,0),VelocitySpread=new(.08f,.12f,.07f),Gravity=new(0,.06f,0) },
                    Shape=flame.Geometry.Shape! with { Aspect=new(.55f,3.0f),
                        SizeOverLife=new(new(0,.38f),new(.15f,1),new(.65f,.75f),new(1,.10f)),
                        RotationSpreadRadians=.15f,AngularVelocitySpreadRadians=.20f,SwayAmplitude=new(.04f,.01f,.035f),SwayFrequencyHz=2.6f } },
                Appearance=flame.Appearance with { Opacity=.72f,RadianceScale=30,
                    ColorOverLife=new(new(0,new(1,.98f,.92f)),new(.3f,new(1,.96f,.85f)),new(.75f,new(1,.84f,.57f)),new(1,new(.6f,.22f,.025f))) },
                Atlas=CampfireAppearance.FlameDetail() };
        }
        if (flow)
        {
            for (int i = 0; i < recipes.Length; i++)
            {
                var geometry = recipes[i].Geometry;
                var wind = i == 0 ? new Vector3(.04f,0,.01f) : new Vector3(.14f,0,.04f);
                var amplitude = i == 0 ? new Vector3(.008f,.016f,.022f) : new Vector3(.012f,.028f,.040f);
                recipes[i] = recipes[i] with { Geometry = geometry with { Shape = geometry.Shape! with {
                    CurlFlow = new() { WindVelocity = wind, CurlAmplitude = amplitude, SpatialFrequencyPerMetre = 10, FrequencyHz = .35f } } } };
            }
        }
        var smoke = recipes[2]; var smokeGeometry = smoke.Geometry;
        recipes[2] = smoke with {
            Geometry = smokeGeometry with {
                Emitter = smokeGeometry.Emitter with { Rate = 9, LifetimeSeconds = 2.5f, Radius = .18f,
                    Origin = new(0,.95f,0), OriginMinimum = new(-.20f,.75f,-.20f), OriginMaximum = new(.30f,1.15f,.20f), SpawnExtent = new(.075f,.045f,.075f),
                    Velocity = new(.03f,.55f,0), VelocitySpread = new(.08f,.12f,.08f), Gravity = new(0,.025f,0) },
                Shape = smokeGeometry.Shape! with { Aspect = new(1.1f,1.75f),
                    SizeOverLife = new(new(0,.45f),new(.18f,.95f),new(.6f,1.25f),new(1,1.45f)),
                    RotationSpreadRadians = .6f, AngularVelocitySpreadRadians = .20f,
                    SwayAmplitude = new(.025f,.010f,.025f), SwayFrequencyHz = 1.3f } },
            Appearance = smoke.Appearance with { Opacity = .13f, RadianceScale = .6f,
                OpacityOverLife = new(new(0,0),new(.18f,.65f),new(.6f,.38f),new(1,0)) },
            Atlas = CampfireAppearance.SmokeWisps() };
        return new(recipes, original.TotalCapacity);
    }
    public GpuParticleEffectFrame Input(float elapsed) {
        if(!float.IsFinite(elapsed)||elapsed is <0 or >86400)throw new RenderContractException("CAMPFIRE_FRAME");
        Controller.Seek(elapsed); return Controller.Frame();
    }
    public float HeatAmount(float elapsed)
    {
        var frame = Input(elapsed).Emitters[0].Frame; var emitter = Options.Emitters[0].Geometry.Emitter;
        int now = frame.Sections.Sum(row => row.CountAt(frame.Time, emitter.Rate));
        int old = frame.Sections.Sum(row => row.CountAt(MathF.Max(0,frame.Time-emitter.LifetimeSeconds), emitter.Rate));
        int alive = Math.Max(0, now - Math.Max(old, frame.KilledBirthCount));
        return Math.Clamp(alive / (emitter.Rate * emitter.LifetimeSeconds), 0, 1);
    }
    public RenderSceneFrame Frame(float elapsed, int width=1920, int height=1080, ForwardCamera? cameraOverride=null)
        => FrameAt(elapsed,elapsed,width,height,cameraOverride);
    /// <summary>Keep particle/medium time fixed while independently moving the Camera, for a volume comparison.</summary>
    public RenderSceneFrame FrameAt(float particleTime, float cameraTime, int width=1920, int height=1080, ForwardCamera? cameraOverride=null)
    {
        if (!float.IsFinite(particleTime)||particleTime is <0 or >86400||!float.IsFinite(cameraTime)||cameraTime is <0 or >86400||width<=0||height<=0)
            throw new RenderContractException("CAMPFIRE_FRAME");
        float heat=HeatAmount(particleTime);
        foreach(var item in opaqueMaterials) scene.SetMaterial(item.Material.Id,item.Material with {ProgramBinding=CampfireAppearance.Binding(opaque,item.Kind,particleTime,heat)});
        var target=new Vector3(.03f,.65f,0);var eye=new Vector3(1.20f+MathF.Sin(cameraTime*.16f)*.28f,1.14f,3.10f+MathF.Cos(cameraTime*.16f)*.20f);
        if (VolumeEnabled)
        {
            float yaw=(-16+32*Math.Clamp(cameraTime/12,0,1))*MathF.PI/180;
            eye=new(target.X+MathF.Sin(yaw)*2.6f,1.12f,target.Z+MathF.Cos(yaw)*2.6f);
        }
        var camera=ForwardCamera.Create(eye,target,new(-3,6,4),Vector3.Zero);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,(float)width/height,.1f,30);projection.M22=-projection.M22;
        scene.SetCamera("view",cameraOverride??(camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,Ambient=.012f,Exposure=.92f}));
        const string state="{}";string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-campfire-lab",identity,state,hash,identity,(int)(particleTime*60),1,1),"view",shadowEnabled:false,instanced:true);
    }
    public RenderColor Compose(RenderAuthoringComposer c)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        if(VolumeEnabled)c.Resources.StorageBudget(128*1024*1024);
        Particles=GpuParticleEffectAuthoring.Build(c,"camp","camp-particles",Options,Controller.Frame());
        Material=GpuParticleEffectAuthoring.Material(Particles);c.Material("campSurface",Material);c.Material("campLit",opaque);
        View=c.Forward("scene","world","view");
        Temporal=TransparentTemporalHistoryAuthoring.BuildFromImage(c,View,View.Color,"camp-view",new(){HistoryWeight=.20f,
            AppearanceScope=RenderHistoryAppearanceScope.TransparentLayer});
        RenderColor color=Temporal.Color;
        if(VolumeEnabled)
        {
            float time=Controller.Frame().Time;
            Volume=BoundedVolumeAuthoring.Build(c,"camp-volume",color,View.Depth,CampfireVolume.Options(VolumeSteps,time,HeatAmount(time)),CampfireVolume.Medium);
            color=Volume.Color;
        }
        if(HeatEnabled){Heat=HeatDistortionAuthoring.Build(c,"camp-heat",color,View.Depth,new(){Center=new(0,1.14f,0),Radii=new(.44f,1.05f,.43f),MaximumOffsetPixels=1.2f});color=Heat.Color;}
        if(BloomEnabled){Bloom=MultiScaleBloomAuthoring.Build(c,"camp-bloom",color,new(){Threshold=.85f,Intensity=.72f,NarrowRadiusPixels=6,WideRadiusPixels=VolumeEnabled?32:64,WideFraction=.40f,DownsampleLevel=3,MaximumPrefilterLevel=1});color=Bloom.Color;}
        return color;
    }
}
