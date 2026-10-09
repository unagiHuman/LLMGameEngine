using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxFire;

/// <summary>Game-side flame recipe using a finite emitter, owned flipbook, public appearance and transparent Temporal.</summary>
public sealed class FireLabScene
{
    public const int AtlasTileSize=64,AtlasColumns=4,AtlasRows=4;
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    public GpuBillboardParticleOptions Options {get;}
    public GpuBillboardAppearanceOptions Appearance {get;}
    public Texture2DAsset Atlas {get;}
    public GpuParticleEmitterController Controller {get;}
    public RenderShaderDefinition Material {get;private set;}
    public GpuBillboardParticleComposition? Particles {get;private set;}
    public TemporalSurfaceHistoryComposition? Temporal {get;private set;}
    public RenderForwardOutputs? View {get;private set;}
    public bool BloomEnabled {get;}

    public FireLabScene(string identity,GpuBillboardParticleOptions? options=null,
        GpuBillboardAppearanceOptions? appearance=null,bool scheduleDemo=true,bool bloom=true)
    {
        this.identity=identity;Options=options??CreateOptions();Options.Validate();
        if(!Options.InterpolatedAppearance||!Options.TemporalAppearance||!Options.Emitter.PackStateHistory)
            throw new RenderContractException("FIRE_LAB_TEMPORAL_OPTIONS");
        Appearance=appearance??CreateAppearance();Appearance.Validate();Atlas=CreateAtlas();BloomEnabled=bloom;
        var intent=new ColorPipelineBuilder();
        Material=CreateMaterial(intent.StorageBuffer("fire-centers",Options.Emitter.StateExtent),
            intent.StorageBuffer("fire-sorted-slots",Options.Emitter.StateExtent),
            intent.StorageBuffer("fire-previous-shape",Options.Emitter.StateExtent),
            intent.StorageBuffer("fire-correspondence",Options.Emitter.StateExtent));
        Controller=new(Options.Emitter,running:false);
        if(scheduleDemo)
        {
            Controller.Start(0);Controller.Stop(4);Controller.Start(4.35f);
            Controller.Move(6,new(.18f,.16f,0));Controller.Kill(8);Controller.Start(8.25f);
        }
        scene=new RenderSceneBuilder().AddMesh(GpuBillboardParticleAuthoring.CreateMesh("fire",Options))
            .AddMesh(ForwardGeometry.Ground("floor")).AddMesh(ForwardGeometry.Cube("box"))
            .AddMaterial(new ForwardMaterial("fire-material",new(0,0,0,1),0,1,[0,0,0,255],identity,"FireLabScene")
                {Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=Material.MaterialBinding("fireSurface")})
            .AddOpaqueMaterial("floor-material",new(.014f,.018f,.025f,1),0,.9f)
            .AddOpaqueMaterial("backdrop-material",new(.009f,.012f,.020f,1),0,.9f)
            .AddOpaqueMaterial("occluder-material",new(.075f,.040f,.025f,1),0,.85f)
            .AddInstance("fire-object","fire","fire-material",Matrix4x4.Identity,4,false)
            .AddInstance("floor-object","floor","floor-material",Matrix4x4.Identity,1,false)
            .AddInstance("backdrop","box","backdrop-material",Matrix4x4.CreateScale(2.3f,1.6f,.08f)*Matrix4x4.CreateTranslation(0,1.4f,-1.1f),2,false)
            .AddInstance("occluder","box","occluder-material",Matrix4x4.CreateScale(.12f,.20f,.10f)*Matrix4x4.CreateTranslation(.65f,.20f,.30f),3,false)
            .AddCamera("view",ForwardCamera.Game);
    }

    public static GpuBillboardParticleOptions CreateOptions()=>new()
    {
        InterpolatedAppearance=true,TemporalAppearance=true,AtlasColumns=AtlasColumns,AtlasRows=AtlasRows,
        FadeInFraction=.035f,FadeOutFraction=.25f,
        Emitter=new(){Capacity=64,Seed=73,Rate=18,LifetimeSeconds=1.05f,Radius=.27f,PackStateHistory=true,
            Origin=new(0,.16f,0),OriginMinimum=new(-.20f,.11f,-.20f),OriginMaximum=new(.30f,.21f,.20f),
            SpawnExtent=new(.135f,.035f,.09f),Velocity=new(0,.74f,0),VelocitySpread=new(.20f,.32f,.12f),Gravity=new(0,.20f,0)},
        Shape=new(){Aspect=new(1.15f,2.05f),SizeOverLife=new(new(0,.45f),new(.12f,1),new(.58f,.72f),new(1,.12f)),
            InitialRotationRadians=0,RotationSpreadRadians=.45f,AngularVelocityRadians=.08f,AngularVelocitySpreadRadians=.45f,
            SwayAmplitude=new(.085f,.015f,.04f),SwayFrequencyHz=2.1f}
    };

    private static GpuBillboardAppearanceOptions CreateAppearance()=>new()
    {
        ColorOverLife=new(new(0,new(1,.94f,.65f)),new(.12f,new(1,.72f,.22f)),new(.65f,new(1,.44f,.045f)),new(1,new(.30f,.02f,.002f))),
        OpacityOverLife=new(new(0,.80f),new(.20f,.65f),new(.65f,.38f),new(1,0)),
        RadianceOverLife=new(new(0,.90f),new(.20f,1),new(.65f,.55f),new(1,0)),
        RadianceScale=6,Opacity=.45f,SoftDistanceMetres=.055f
    };

    /// <summary>Imported artistic life-sequence atlas. The generated image and exact import are preserved with the verification artifacts.</summary>
    public static Texture2DAsset CreateAtlas()=>FireAtlasData.Create();

    public GpuParticleEmitterFrame Input(float elapsed)
    {Controller.Seek(elapsed);return Controller.Frame();}

    public RenderSceneFrame Frame(float elapsed,int width=1920,int height=1080)
    {
        if(!float.IsFinite(elapsed)||elapsed<0||width<=0||height<=0)throw new RenderContractException("FIRE_LAB_FRAME");
        var target=new Vector3(0,.56f,0);var eye=new Vector3(.95f+MathF.Sin(elapsed*.20f)*.25f,.95f,2.55f+MathF.Cos(elapsed*.20f)*.18f);
        var direction=Vector3.Normalize(target-eye);
        var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(direction,MathF.Sin(elapsed*.31f)*.10f));
        var camera=ForwardCamera.Create(eye,target,new(-3,6,4),Vector3.Zero);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,(float)width/height,.1f,30);projection.M22=-projection.M22;
        return Frame(camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,up)*projection,Ambient=.055f,Exposure=.85f},elapsed);
    }

    /// <summary>Use the caller's exact Camera for numerical fixtures; elapsed still identifies the presentation Binding.</summary>
    public RenderSceneFrame Frame(ForwardCamera camera,float elapsed=0)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!float.IsFinite(elapsed)||elapsed<0||elapsed>86400)throw new RenderContractException("FIRE_LAB_FRAME");
        scene.SetCamera("view",camera);
        const string state="{}";string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-fire-lab",identity,state,hash,identity,(int)(elapsed*60),1,1),"view",shadowEnabled:false,instanced:true);
    }

    public RenderColor Compose(RenderAuthoringComposer composer)
    {
        composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        // Preserve the caller's staged Burst/Seek input; Compose must not reset a fixture clock to zero.
        Particles=GpuBillboardParticleAuthoring.BuildEmitter(composer,"fire","fire",Options,Controller.Frame());
        Material=CreateMaterial(Particles.Centers,Particles.SortedSlots,Particles.PreviousShape!,Particles.Correspondence!);
        composer.Material("fireSurface",Material);View=composer.Forward("scene","world","view");
        Temporal=TransparentTemporalHistoryAuthoring.BuildFromImage(composer,View,View.Color,"fire-view",new(){HistoryWeight=.25f});
        return BloomEnabled?composer.Resources.Bloom("fire-bloom",Temporal.Color):Temporal.Color;
    }

    private RenderShaderDefinition CreateMaterial(RenderStorageBuffer centers,RenderStorageBuffer order,
        RenderStorageBuffer previousShape,RenderStorageBuffer correspondence)
        =>GpuBillboardAppearanceAuthoring.Material(Atlas,Options,Appearance,centers,order,previousShape,correspondence);
}
