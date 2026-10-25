using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal sealed class FlipbookLabWorld
{
    public SpriteAtlas Atlas {get;}=FlipbookSamples.Atlas();
    public SpriteFlipbookClip Variable {get;}
    public SpriteFlipbookClip Uniform {get;}
    public SpriteScene Sprites {get;}=new();
    private readonly RenderSceneBuilder background=new();
    public FlipbookLabWorld()
    {
        Variable=FlipbookSamples.Variable(Atlas);Uniform=FlipbookSamples.Uniform(Atlas);
        Sprites.Create("walk",new(Atlas.Get("walk0")){Transform=Matrix3x2.CreateTranslation(-2,-1)});
        Sprites.Create("ping",new(Atlas.Get("walk0")){Transform=Matrix3x2.CreateTranslation(2,-1),ColorLinear=new(.7f,1,.8f,1)});
        Sprites.Create("reverse",new(Atlas.Get("walk3")){Transform=Matrix3x2.CreateTranslation(0,1.5f),ColorLinear=new(1,.8f,.8f,1)});
        background.AddCamera("main",ForwardCamera.Patch);var mesh=background.CreateGeometry(PrimitiveFactory.Plane("backdrop",Fix64.Parse("40"),Fix64.Parse("30")).Mesh);
        var material=background.CreateMaterial(new("backdrop",new(.02f,.035f,.07f,1),0,1,[255,255,255,255],new string('0',64),"FlipbookLabWorld"));
        background.CreateInstance("backdrop",mesh,material,Matrix4x4.CreateRotationX(MathF.PI/2)*Matrix4x4.CreateTranslation(0,0,-2),1,false);
    }
    public void Apply(SpriteFlipbookPlayer main,SpriteFlipbookPlayer ping,SpriteFlipbookPlayer reverse)
    {main.Apply(Sprites,Sprites.Resolve("walk"));ping.Apply(Sprites,Sprites.Resolve("ping"));reverse.Apply(Sprites,Sprites.Resolve("reverse"));}
    public void Flip(){var h=Sprites.Resolve("walk");var value=Sprites.Get(h).Description;Sprites.Update(h,value with{FlipX=!value.FlipX});}
    public RenderSceneFrame Background(Camera2D camera,int width,int height,int tick)
    {
        background.SetCamera("main",camera.Apply(ForwardCamera.Patch with{Ambient=1,LightIntensity=0},width/(float)height));
        string state="{\"tick\":"+tick+"}",hash=GameFormat.Hash(state);return background.BuildFrame(new("sprite-flipbook",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);
    }
}
