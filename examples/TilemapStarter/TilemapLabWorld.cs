using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal sealed class TilemapLabWorld
{
    public SpriteAtlas Atlas {get;}=TilemapSamples.Atlas();
    public TilemapMap Map {get;private set;}
    public TilemapCollisionBake Bake {get;private set;}
    public Physics2DScene Physics {get;private set;}
    public SpriteScene Hero {get;}=new();
    private readonly RenderSceneBuilder background=new();
    public TilemapLabWorld()
    {
        Map=TilemapSamples.Map(TilemapSamples.Tiles(Atlas));Bake=Map.BakeCollision(TilemapSamples.Scope);Physics=Physics2DScene.Create([TilemapSamples.Character(),..Bake.Colliders]);
        var pixels=new byte[16*32*4];for(int y=0;y<32;y++)for(int x=0;x<16;x++)
        {
            var p=new Vector2((x+.5f)/32-.25f,(y+.5f)/32-.5f);if(new Vector2(p.X,Math.Max(0,Math.Abs(p.Y)-.25f)).LengthSquared()>.0625f)continue;
            int at=(y*16+x)*4;byte c=(byte)(y is 7 or 8&&x is 4 or 5 or 10 or 11?16:255);pixels[at]=pixels[at+1]=pixels[at+2]=c;pixels[at+3]=255;
        }
        var heroAtlas=new SpriteAtlas(new Texture2DAsset(16,32,pixels),[new("hero",new(0,0,16,32),new(.5f),32)]);
        Hero.Create("hero",new(heroAtlas.Get("hero")){ColorLinear=new(0,1,1,1)});Apply();
        background.AddCamera("main",ForwardCamera.Patch);var mesh=background.CreateGeometry(PrimitiveFactory.Plane("backdrop",Fix64.Parse("256"),Fix64.Parse("128")).Mesh);
        var material=background.CreateMaterial(new("backdrop",new(.01f,.02f,.04f,1),0,1,[255,255,255,255],new string('0',64),"TilemapLabWorld"));
        background.CreateInstance("backdrop",mesh,material,Matrix4x4.CreateRotationX(MathF.PI/2)*Matrix4x4.CreateTranslation(0,0,-2),1,false);
    }
    public void Apply()=>Physics.ApplySprite(Physics.Character,Hero,Hero.Resolve("hero"),Vector2.One);
    public Physics2DStep Advance(long horizontal,bool jump){Physics.SetInput(Physics.Character,new(horizontal,jump));var step=Physics.Step();Apply();return step;}
    public void Rebake()
    {
        var bake=Map.BakeCollision(TilemapSamples.Scope);var physics=Physics2DScene.Create([TilemapSamples.Character(),..bake.Colliders]);Bake=bake;Physics=physics;Apply();
    }
    public void Restore(string mapJson,byte[] physicsBytes)
    {
        var map=TilemapMap.FromJson(mapJson,[Atlas]);var bake=map.BakeCollision(TilemapSamples.Scope);var physics=Physics2DScene.Load(physicsBytes);
        if(physics.Character.Entity!=TilemapSamples.Actor||physics.Bodies.Count!=bake.Colliders.Count+1)throw new GameException("TILEMAP_CHECKPOINT_PHYSICS");
        var actor=physics.Get(physics.Character);var authored=TilemapSamples.Character();
        if(actor.Shape.Kind!=authored.Shape.Kind||actor.Shape.Dimensions!=authored.Shape.Dimensions||actor.Rotation!=authored.Rotation||actor.Layer!=authored.Layer||actor.Mask!=authored.Mask||actor.IsTrigger!=authored.IsTrigger||physics.Settings!=new CharacterController2DSettings())throw new GameException("TILEMAP_CHECKPOINT_PHYSICS");
        foreach(var expected in bake.Colliders)
        {
            var actual=physics.Get(physics.Resolve(expected.Entity));
            if(actual.Mode!=Physics2DBodyMode.Static||actual.Position!=expected.Position||actual.Shape.Kind!=expected.Shape.Kind||actual.Shape.Dimensions!=expected.Shape.Dimensions||actual.Rotation!=expected.Rotation||actual.IsTrigger!=expected.IsTrigger||actual.Layer!=expected.Layer||actual.Mask!=expected.Mask)throw new GameException("TILEMAP_CHECKPOINT_PHYSICS");
        }
        Map=map;Bake=bake;Physics=physics;Apply();
    }
    public RenderSceneFrame Background(Camera2D camera,int width,int height,int frame)
    {
        background.SetCamera("main",camera.Apply(ForwardCamera.Patch with{Ambient=1,LightIntensity=0},width/(float)height));string state="{\"tick\":"+Physics.Tick+"}",hash=GameFormat.Hash(state);
        return background.BuildFrame(new("tilemap",hash,state,hash,hash,frame,1,1),"main",shadowEnabled:false);
    }
}
