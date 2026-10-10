using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxSmoke;

/// <summary>Smoke authored with public Compute, numeric History, sprite atlas and Material APIs.</summary>
public sealed class SmokeLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    public GpuBillboardParticleOptions Options {get;}
    public GpuParticleEmitterController Controller {get;}
    public RenderShaderDefinition Material {get;private set;}
    public GpuBillboardParticleComposition? Particles {get;private set;}
    public TemporalSurfaceHistoryComposition? Temporal {get;private set;}
    public bool DirectTemporalLayer {get;}
    public SmokeLabScene(string identity,GpuBillboardParticleOptions? options=null,bool directTemporalLayer=false)
    {
        this.identity=identity;Options=options??new();Options.Validate();
        DirectTemporalLayer=directTemporalLayer;
        if(DirectTemporalLayer&&!Options.TemporalAppearance)throw new RenderContractException("SMOKE_DIRECT_LAYER_REQUIRES_TEMPORAL");
        // The initial Scene binding declares stable resource IDs. Compose rebuilds this exact IR with
        // the accepted composer's same-owner producers before registering any fragment field reads.
        var intent=new ColorPipelineBuilder();
        Material=CreateMaterial(Options.InterpolatedAppearance?intent.StorageBuffer("smoke-centers",Options.Emitter.StateExtent):null,
            Options.InterpolatedAppearance?intent.StorageBuffer("smoke-sorted-slots",Options.Emitter.StateExtent):null,
            Options.TemporalAppearance?intent.StorageBuffer("smoke-previous-shape",Options.Emitter.StateExtent):null,
            Options.TemporalAppearance?intent.StorageBuffer("smoke-correspondence",Options.Emitter.StateExtent):null);
        Controller=new(Options.Emitter,running:false);Controller.Burst(0,1,8);Controller.Start(0);Controller.Stop(4);
        Controller.Start(5);Controller.Move(6,new(.65f,.15f,0));Controller.Kill(8);Controller.Start(8.5f);Controller.Stop(11);
        scene=new RenderSceneBuilder().AddMesh(GpuBillboardParticleAuthoring.CreateMesh("smoke",Options))
            .AddMesh(ForwardGeometry.Ground("floor")).AddMesh(ForwardGeometry.Cube("box"))
            .AddMaterial(new ForwardMaterial("smoke-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"SmokeLabScene")
                {Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=Material.MaterialBinding("smokeSurface")})
            .AddOpaqueMaterial("floor-material",new(.035f,.045f,.055f,1),0,.7f)
            .AddOpaqueMaterial("box-material",new(.22f,.095f,.045f,1),0,.65f)
            .AddInstance("smoke-object","smoke","smoke-material",Matrix4x4.Identity,3,false)
            .AddInstance("floor-object","floor","floor-material",Matrix4x4.Identity,1,false)
            .AddInstance("occluder","box","box-material",Matrix4x4.CreateScale(.48f,.7f,.48f)*Matrix4x4.CreateTranslation(.45f,.7f,0),2,false)
            .AddCamera("view",ForwardCamera.Game);
    }
    public static Texture2DAsset CreateAtlas()
    {
        const int tile=32,side=128;byte[] pixels=new byte[side*side*4];
        for(int y=0;y<side;y++)for(int x=0;x<side;x++)
        {
            int frame=x/tile+(y/tile)*4;float u=((x%tile+.5f)/tile-.5f)*2,v=((y%tile+.5f)/tile-.5f)*2;
            float angle=frame*.29f,shift=MathF.Sin(angle)*.09f;
            float r=MathF.Sqrt((u-shift)*(u-shift)+v*v);
            float edge=Math.Clamp((.91f-r)/.4f,0,1);edge=edge*edge*(3-2*edge);
            float detail=.75f+.25f*MathF.Sin(u*8+angle)*MathF.Cos(v*7-angle);
            float density=edge*detail*(.7f+.3f*MathF.Sin((float)frame/15*MathF.PI));
            int i=(y*side+x)*4;pixels[i]=pixels[i+1]=pixels[i+2]=255;pixels[i+3]=(byte)Math.Clamp((int)(density*255),0,255);
        }
        return new(side,side,pixels,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,generateMips:false);
    }
    public GpuParticleEmitterFrame Input(float elapsed)
    {
        float time=elapsed<3?elapsed:elapsed<3.5f?3:elapsed-.5f;
        Controller.Seek(time);if(elapsed is >=3 and <3.5f)Controller.Pause();else Controller.Resume();return Controller.Frame();
    }
    public RenderSceneFrame Frame(float elapsed,int width=1920,int height=1080)
    {
        var target=new Vector3(0,1.1f,0);var eye=new Vector3(3.5f*MathF.Cos(elapsed*.18f),2.6f,4.2f*MathF.Sin(elapsed*.18f)+2.8f);
        var forward=Vector3.Normalize(target-eye);var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(forward,MathF.Sin(elapsed*.35f)*.22f));
        var camera=ForwardCamera.Create(eye,target,new(-3,6,4),Vector3.Zero);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,(float)width/height,.1f,40);projection.M22=-projection.M22;
        camera=camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,up)*projection,Ambient=.1f,Exposure=1};scene.SetCamera("view",camera);
        const string state="{}";string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-smoke-lab",identity,state,hash,identity,(int)(elapsed*60),1,1),"view",shadowEnabled:false,instanced:true);
    }
    public RenderColor Compose(RenderAuthoringComposer composer)
    {
        if(Options.TemporalAppearance)composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        Particles=GpuBillboardParticleAuthoring.BuildEmitter(composer,"smoke","smoke",Options,Input(0));
        if(Options.InterpolatedAppearance)Material=CreateMaterial(Particles.Centers,Particles.SortedSlots,Particles.PreviousShape,Particles.Correspondence);
        composer.Material("smokeSurface",Material);var view=composer.Forward("scene","world","view");
        if(!Options.TemporalAppearance)return view.Color;
        Temporal=DirectTemporalLayer
            ?TransparentTemporalHistoryAuthoring.BuildFromImage(composer,view,view.Color,"smoke-view")
            :TransparentTemporalHistoryAuthoring.Build(composer,view,view.Color,"smoke-view");return Temporal.Color;
    }
    private RenderShaderDefinition CreateMaterial(RenderStorageBuffer? centers,RenderStorageBuffer? order,RenderStorageBuffer? previousShape=null,RenderStorageBuffer? correspondence=null)
        =>Options.InterpolatedAppearance
            ?GpuBillboardParticleAuthoring.SpriteMaterial(CreateAtlas(),new(.62f,.69f,.78f),Options,centers!,order!,.28f,.15f,previousShape,correspondence)
            :GpuBillboardParticleAuthoring.SpriteMaterial(CreateAtlas(),new(.62f,.69f,.78f),.28f,.003f);
}
