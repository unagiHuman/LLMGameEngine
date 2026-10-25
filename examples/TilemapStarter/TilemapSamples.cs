using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal static class TilemapSamples
{
    internal const long S=Fix64.Scale;
    internal static readonly EntityId Scope=EntityId.Parse("c2140000-0000-4000-8000-000000000001"),Actor=EntityId.Parse("c2140000-0000-4000-8000-000000000002");
    internal static SpriteAtlas Atlas()
    {
        var rgba=new byte[128*32*4];
        for(int tile=0;tile<4;tile++)for(int y=0;y<32;y++)for(int x=0;x<32;x++)
        {
            int at=(y*128+tile*32+x)*4;byte r=255,g=255,b=255,a=255;
            if(tile==0){bool joint=y%8==0||(x+(y/8%2)*8)%16==0;r=joint?(byte)65:(byte)135;g=joint?(byte)45:(byte)90;b=joint?(byte)32:(byte)55;if(y<4){r=55;g=165;b=70;}}
            if(tile==1){bool joint=x%8==0||y%8==0;r=joint?(byte)100:(byte)220;g=joint?(byte)35:(byte)70;b=joint?(byte)30:(byte)60;}
            if(tile==2){r=255;g=210;b=40;a=(byte)(x<3||y<3||x>28||y>28?150:70);}
            if(tile==3)
            {
                bool arrow=(x>=7&&x<=15&&y>=12&&y<=22)||(x>=11&&x<=21&&y>=6&&y<=16&&Math.Abs(x-16)<=y-5);a=arrow?(byte)255:(byte)0;r=0;g=255;b=255;
                if(x<6&&y<6){r=255;g=0;b=0;a=255;}
            }
            rgba[at]=r;rgba[at+1]=g;rgba[at+2]=b;rgba[at+3]=a;
        }
        var texture=new Texture2DAsset(128,32,rgba,TextureColorSpace.Srgb,TextureFilter.Nearest);
        return new(texture,Enumerable.Range(0,4).Select(i=>new SpriteFrameDefinition("frame"+i,new(i*32,0,32,32),i==3?new(.1f,.8f):new(.5f),i==3?19:32)));
    }
    internal static TilemapTileSet Tiles(SpriteAtlas atlas)=>new("terrain",[
        new("grass",atlas.Get("frame0")){Collision=TilemapCollisionKind.Solid,CollisionLayer=8},
        new("brick",atlas.Get("frame1")){Collision=TilemapCollisionKind.Solid,CollisionLayer=8},
        new("sensor",atlas.Get("frame2")){Collision=TilemapCollisionKind.Trigger,CollisionLayer=2,CollisionMask=1},
        new("arrow",atlas.Get("frame3"))
    ]);
    internal static TilemapMap Map(TilemapTileSet tiles)
    {
        var cells=new List<TilemapCellEdit>();for(int x=-10;x<=9;x++)cells.Add(new(new("ground",x,-1),"grass"));
        for(int y=0;y<3;y++)cells.Add(new(new("ground",2,y),"brick"));
        cells.Add(new(new("sensor",-2,0),"sensor"));for(int x=-6;x<=1;x++)cells.Add(new(new("decor",x,2),"arrow",new((x+6)%4,(x&1)!=0)));
        // Off-camera decoration proves that source storage is independent of the visible quad budget.
        for(int x=40;x<72;x++)for(int y=0;y<24;y++)cells.Add(new(new("decor",x,y),"arrow"));
        return new(new(default,new(S,S)),tiles,[new("ground"),new("sensor",10),new("decor",20,CollisionEnabled:false)],cells);
    }
    internal static Physics2DCollider Character(PhysicsVector2? position=null)=>new(Actor,Physics2DShape.Capsule(Fix64.FromRaw(S/4),Fix64.FromRaw(S/4)),position??new(-4*S,S/2+S/4096)){Mode=Physics2DBodyMode.Character};
}
