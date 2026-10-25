using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal sealed class SpriteLabWorld
{
    public SpriteAtlas Atlas {get;}=SpriteSamples.Create();
    public SpriteScene Sprites {get;}=new();
    private readonly RenderSceneBuilder background=new();
    public SpriteLabWorld()
    {
        Sprites.Create("quad",new(Atlas.Get("quad")){Transform=Matrix3x2.CreateTranslation(-2,0)});
        Sprites.Create("coin",new(Atlas.Get("coin")){Transform=Matrix3x2.CreateTranslation(0,2)});
        Sprites.Create("red",new(Atlas.Get("red")){Transform=Matrix3x2.CreateTranslation(2,0)});
        Sprites.Create("blue",new(Atlas.Get("blue")){Transform=Matrix3x2.CreateTranslation(2,0),Order=1});
        // A real opaque backdrop in the shared Forward host; the XY sprite layer is unlit and independently ordered.
        background.AddCamera("main",ForwardCamera.Patch);
        var geometry=background.CreateGeometry(PrimitiveFactory.Plane("backdrop",Fix64.Parse("40"),Fix64.Parse("30")).Mesh);
        var material=background.CreateMaterial(new("backdrop",new(.02f,.035f,.07f,1),0,1,[255,255,255,255],new string('0',64),"SpriteLabWorld"));
        background.CreateInstance("backdrop",geometry,material,Matrix4x4.CreateRotationX(MathF.PI/2)*Matrix4x4.CreateTranslation(0,0,-2),1,false);
    }
    public SpriteDescription Get(string id)=>Sprites.Get(Sprites.Resolve(id)).Description;
    public void Set(string id,SpriteDescription value)=>Sprites.Update(Sprites.Resolve(id),value);
    public void Animate(TweenFrame frame)=>Set("quad",Get("quad") with{Transform=SpriteTransform.Trs(new(-2+frame.Value,0),frame.Value*.8f,new(1+frame.Value*.2f))});
    public void SwapOrder(){bool redFront=Get("red").Order>Get("blue").Order;Set("red",Get("red") with{Order=redFront?0:1});Set("blue",Get("blue") with{Order=redFront?1:0});}
    public void SwapFrame()=>Set("coin",Get("coin") with{Sprite=Get("coin").Sprite.Name=="coin"?Atlas.Get("quad"):Atlas.Get("coin")});
    public RenderSceneFrame Background(Camera2D camera,int width,int height,int tick)
    {
        var authored=ForwardCamera.Patch with{Ambient=1,LightIntensity=0};background.SetCamera("main",camera.Apply(authored,width/(float)height));
        string state="{\"tick\":"+tick+"}",hash=GameFormat.Hash(state);return background.BuildFrame(new("sprite-scene",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);
    }
}
