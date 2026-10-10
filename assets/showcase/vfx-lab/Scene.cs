using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxLab;

/// <summary>Game-side public C# example: bounded GPU mesh sparks in an opaque scene.</summary>
public sealed class VfxLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    public GpuParticleBurstOptions Options {get;}
    public RenderShaderDefinition Material {get;}=GpuParticleAuthoring.EmissiveMaterial(new(12,3,.25f));
    public GpuParticleBurstComposition? Particles {get;private set;}
    public VfxLabScene(string identity,int capacity=2048)
    {
        this.identity=identity;Options=new(){Capacity=capacity,Origin=new(0,1,0),Radius=.028f,Speed=3,Gravity=new(0,-3,0),LifetimeSeconds=2};
        scene=new RenderSceneBuilder().AddMesh(GpuParticleAuthoring.CreateMesh("sparks",Options))
            .AddMesh(ForwardGeometry.Ground("floor")).AddMesh(ForwardGeometry.Cube("box"));
        scene.AddMaterial(new ForwardMaterial("sparks-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"VfxLabScene")
            {Blend=ForwardMaterialBlend.Additive,ProgramBinding=Material.MaterialBinding("sparkSurface")});
        scene.AddOpaqueMaterial("floor-material",new(.025f,.032f,.045f,1),0,.7f)
            .AddOpaqueMaterial("box-material",new(.12f,.16f,.2f,1),0,.4f);
        // Deliberately register sparks first. The raster contract still draws all opaque objects first.
        scene.AddInstance("burst","sparks","sparks-material",Matrix4x4.Identity,3,false)
            .AddInstance("floor-object","floor","floor-material",Matrix4x4.Identity,1,false)
            .AddInstance("occluder","box","box-material",Matrix4x4.CreateScale(.42f,.6f,.3f)*Matrix4x4.CreateTranslation(.6f,.6f,.7f),2,false);
        scene.AddCamera("view",ForwardCamera.Game);
    }
    public RenderSceneFrame Frame(float elapsed,int width=1920,int height=1080,bool moving=true)
    {
        var eye=new Vector3(3.6f,2.4f,5);if(moving)eye=new(3.6f+MathF.Sin(elapsed*.45f)*1.1f,2.4f,5);
        var camera=ForwardCamera.Create(eye,new(0,.8f,0),new(-3,6,4),Vector3.Zero);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,(float)width/height,.1f,40);projection.M22=-projection.M22;
        camera=camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,new(0,.8f,0),Vector3.UnitY)*projection,Ambient=.06f,Exposure=1};
        scene.SetCamera("view",camera);
        string state="{}";var stateHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-lab",identity,state,stateHash,identity,(int)(elapsed*60),1,1),"view",shadowEnabled:false,instanced:true);
    }
    public RenderColor Compose(RenderAuthoringComposer composer)
    {
        Particles=GpuParticleAuthoring.BuildBurst(composer,"sparks","sparks",Options);
        composer.Material("sparkSurface",Material);
        return composer.Forward("scene","world","view").Color;
    }
}
