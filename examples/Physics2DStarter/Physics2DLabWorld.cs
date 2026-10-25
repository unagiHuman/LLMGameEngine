using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal sealed class Physics2DLabWorld
{
    public Physics2DScene Physics {get;}=Physics2DSamples.Create();
    public SpriteAtlas Atlas {get;}
    public SpriteScene Sprites {get;}=new();
    private readonly RenderSceneBuilder background=new();
    public Physics2DLabWorld()
    {
        var rgba=new byte[512*128*4];var frames=new List<SpriteFrameDefinition>();int x=0,y=0,row=0;
        foreach(var body in Physics.Bodies)
        {
            var d=body.Shape.Dimensions.ToVector2();Vector2 size=body.Shape.Kind switch{Physics2DShapeKind.Circle=>new(2*d.X),Physics2DShapeKind.Box=>2*d,_=>new(2*d.X,2*(d.X+d.Y))};
            int w=(int)MathF.Round(size.X*32),h=(int)MathF.Round(size.Y*32);if(x+w>512){x=0;y+=row;row=0;}row=Math.Max(row,h);
            for(int py=0;py<h;py++)for(int px=0;px<w;px++)
            {
                var p=new Vector2((px+.5f)/32-size.X/2,(py+.5f)/32-size.Y/2);bool inside=body.Shape.Kind switch
                {Physics2DShapeKind.Circle=>p.LengthSquared()<=d.X*d.X,Physics2DShapeKind.Capsule=>new Vector2(p.X,Math.Max(0,Math.Abs(p.Y)-d.Y)).LengthSquared()<=d.X*d.X,_=>true};
                if(!inside)continue;int at=((y+py)*512+x+px)*4;byte shade=body.Shape.Kind==Physics2DShapeKind.Box&&(px==0||py==0||px==w-1||py==h-1)?(byte)160:(byte)255;
                if(body.Mode==Physics2DBodyMode.Character&&py is 7 or 8&&(px is 4 or 5 or 10 or 11))shade=16;
                rgba[at]=rgba[at+1]=rgba[at+2]=shade;rgba[at+3]=255;
            }
            frames.Add(new("body"+body.Handle.ColliderId,new(x,y,w,h),new(.5f),32));x+=w+2;
        }
        Atlas=new(new Texture2DAsset(512,128,rgba),frames);
        foreach(var b in Physics.Bodies)
        {
            Vector4 color=b.Handle.ColliderId switch{1=>new(0,1,1,1),2=>new(.08f,.13f,.22f,1),3=>new(.1f,.4f,1,1),4=>new(1,.7f,.05f,.35f),5=>new(1,.18f,.12f,1),6=>new(.6f,.2f,1,1),_=>new(.15f,1,.35f,.35f)};
            Sprites.Create("body"+b.Handle.ColliderId,new(Atlas.Get("body"+b.Handle.ColliderId)){ColorLinear=color,Order=b.Mode==Physics2DBodyMode.Character?100:b.IsTrigger?10:0});
        }
        Apply();background.AddCamera("main",ForwardCamera.Patch);
        var mesh=background.CreateGeometry(PrimitiveFactory.Plane("backdrop",Fix64.Parse("40"),Fix64.Parse("30")).Mesh);
        var material=background.CreateMaterial(new("backdrop",new(.012f,.02f,.04f,1),0,1,[255,255,255,255],new string('0',64),"Physics2DLabWorld"));
        background.CreateInstance("backdrop",mesh,material,Matrix4x4.CreateRotationX(MathF.PI/2)*Matrix4x4.CreateTranslation(0,0,-2),1,false);
    }
    public void Apply()
    {foreach(var b in Physics.Bodies)Physics.ApplySprite(b.Handle,Sprites,Sprites.Resolve("body"+b.Handle.ColliderId),Vector2.One);}
    public void Advance(long horizontal,bool jump,Action<Physics2DStep> observe)
    {
        long tick=Physics.Tick+1,phase=tick%128,offset=Math.Min(phase,128-phase)*Physics2DSamples.S/1024;
        Physics.SetKinematicTargets([new(Physics.Resolve(Physics2DSamples.Id(3)),new(-5*Physics2DSamples.S/2+offset,Physics2DSamples.S/8))]);
        Physics.SetInput(Physics.Character,new(horizontal,jump));observe(Physics.Step());Apply();
    }
    public RenderSceneFrame Background(Camera2D camera,int width,int height,int frame)
    {
        background.SetCamera("main",camera.Apply(ForwardCamera.Patch with{Ambient=1,LightIntensity=0},width/(float)height));
        string state="{\"tick\":"+Physics.Tick+"}",hash=GameFormat.Hash(state);return background.BuildFrame(new("physics2d",hash,state,hash,hash,frame,1,1),"main",shadowEnabled:false);
    }
}
