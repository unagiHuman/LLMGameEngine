using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.VfxEmitters;

public enum EmitterExample { Sparks,Rain,Dust }

/// <summary>All effect differences are public game-side C# declarations.</summary>
public sealed class EmitterLabScene
{
    private readonly string identity;
    private readonly RenderSceneBuilder scene;
    public EmitterExample Example {get;}
    public GpuParticleEmitterOptions Options {get;}
    public GpuParticleEmitterController Controller {get;}
    public RenderShaderDefinition Material {get;}
    public GpuParticleEmitterComposition? Emitter {get;private set;}
    public EmitterLabScene(string identity,EmitterExample example=EmitterExample.Sparks)
    {
        this.identity=identity;Example=example;
        Options=example switch
        {
            EmitterExample.Rain=>new(){Capacity=2048,Rate=800,Origin=new(0,3.5f,0),SpawnExtent=new(2.5f,.1f,2.5f),
                Velocity=new(0,-3,0),VelocitySpread=new(.1f,.4f,.1f),Gravity=new(0,-.3f,0),LifetimeSeconds=1.4f,Radius=.014f},
            EmitterExample.Dust=>new(){Capacity=512,Rate=100,Origin=new(0,.5f,0),SpawnExtent=new(1,.2f,1),
                Velocity=new(0,.15f,0),VelocitySpread=new(.1f,.1f,.1f),Gravity=Vector3.Zero,LifetimeSeconds=3.5f,Radius=.022f},
            _=>new(){Capacity=1024,Rate=220,Origin=new(0,1.1f,0),Radius=.024f,LifetimeSeconds=2}
        };
        Material=GpuParticleAuthoring.EmissiveMaterial(example switch{EmitterExample.Rain=>new(1,2,5),EmitterExample.Dust=>new(.8f,.5f,.2f),_=>new(8,2,.1f)});
        Controller=new(Options,running:false);
        // A finite authored timeline: rate emission, stop/resume, a moved world birth origin,
        // identified burst, kill and restart. Each is a controller command, not an engine sample branch.
        Controller.Burst(0,1,example==EmitterExample.Sparks?128:32);Controller.Start(0);Controller.Stop(2);
        Controller.Start(3);Controller.Move(3.5f,new(.5f,Options.Origin.Y,0));Controller.Burst(4,2,64);
        Controller.Kill(5);Controller.Start(5.5f);Controller.Stop(8);
        scene=new RenderSceneBuilder().AddMesh(GpuParticleEmitterAuthoring.CreateMesh("particles",Options))
            .AddMesh(ForwardGeometry.Ground("floor")).AddMesh(ForwardGeometry.Cube("box"));
        scene.AddMaterial(new ForwardMaterial("particles-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"EmitterLabScene")
            {Blend=ForwardMaterialBlend.Additive,ProgramBinding=Material.MaterialBinding("particleSurface")});
        scene.AddOpaqueMaterial("floor-material",new(.025f,.032f,.045f,1),0,.7f)
            .AddOpaqueMaterial("box-material",new(.12f,.16f,.2f,1),0,.4f);
        scene.AddInstance("emitter","particles","particles-material",Matrix4x4.Identity,3,false)
            .AddInstance("floor-object","floor","floor-material",Matrix4x4.Identity,1,false)
            .AddInstance("occluder","box","box-material",Matrix4x4.CreateScale(.42f,.6f,.3f)*Matrix4x4.CreateTranslation(.6f,.6f,.7f),2,false)
            .AddCamera("view",ForwardCamera.Game);
    }
    public GpuParticleEmitterFrame Input(float elapsed)
    {
        // Demonstrate pause for half a host second; the particle clock resumes continuously.
        float time=elapsed<2.5f?elapsed:elapsed<3?2.5f:elapsed-.5f;
        Controller.Seek(time);if(elapsed is >=2.5f and <3)Controller.Pause();else Controller.Resume();return Controller.Frame();
    }
    public RenderSceneFrame Frame(float elapsed,int width=1920,int height=1080)
    {
        var eye=new Vector3(3.6f+MathF.Sin(elapsed*.3f)*.7f,2.4f,5);var camera=ForwardCamera.Create(eye,new(0,1,0),new(-3,6,4),Vector3.Zero);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,(float)width/height,.1f,40);projection.M22=-projection.M22;
        camera=camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,new(0,1,0),Vector3.UnitY)*projection,Ambient=.06f,Exposure=1};scene.SetCamera("view",camera);
        const string state="{}";string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return scene.BuildFrame(new("vfx-emitter-lab",identity,state,hash,identity,(int)(elapsed*60),1,1),"view",shadowEnabled:false,instanced:true);
    }
    public RenderColor Compose(RenderAuthoringComposer composer)
    {
        Emitter=GpuParticleEmitterAuthoring.BuildEmitter(composer,"particles","particles",Options,Input(0));
        composer.Material("particleSurface",Material);return composer.Forward("scene","world","view").Color;
    }
}
