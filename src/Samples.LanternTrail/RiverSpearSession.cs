using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Samples.LanternTrail;

// Third game, on the same CodeGameSession/scene/ABI/player path as the first two.
public sealed class RiverSpearSession : CodeGameSession
{
    public override string GameId=>"river-spear";
    public override string Title=>"RIVER SPEAR";
    public override string Description=>"泳ぐ魚の少し先を狙ってクリック。モリが届くまで魚は動き続けます。4匹を引き上げよう。";
    public override int SaveSchema=>1;
    public override bool UsesPointer=>true;
    public override string[] AppearanceNames=>["浅瀬の色", "水の色を外す"];
    public override float[] AppearanceTint(int index)=>index==0?[.91f,1.04f,1.06f,1]:[1,1,1,1];
    public SpearWorld World {get;}=new();
    public RenderSceneBuilder Scene {get;}=new();
    private readonly string sourceHash;
    private int appearance;
    private uint nextId=1;
    public override Vector3 PlayerPosition=>SpearWorld.Hand.Metres;
    protected override ForwardCamera InputCamera=>Camera(CloseCamera);
    public static ForwardCamera Camera(bool close=false)=>Camera(close?1f:0f);
    public static ForwardCamera Camera(float proximity)
    {
        var eye=Vector3.Lerp(new(0,5.8f,-7.2f),new(0,3.5f,-4.6f),Math.Clamp(proximity,0,1));
        var target=new Vector3(0,-.35f,.25f);
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(.70f,16f/9,.1f,40);projection.M22*=-1;
        var sun=new Vector3(-3,8,-2);var lp=Matrix4x4.CreateOrthographic(12,12,.1f,30);lp.M22*=-1;
        return new(Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,eye,Vector3.Normalize(eye-target),false,
            Matrix4x4.CreateLookAt(sun,Vector3.Zero,Vector3.UnitY)*lp,Vector3.Normalize(sun),new(1,.91f,.72f),2,.26f,1);
    }
    public RiverSpearSession(string sourceHash)
    {
        this.sourceHash=sourceHash;Scene.AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Sphere());
        void Mat(string id,Vector4 color,float rough=.65f,float metal=0)=>Scene.AddOpaqueMaterial(id,color,metallic:metal,roughness:rough);
        Mat("bed",new(.22f,.39f,.34f,1));Mat("bank",new(.31f,.39f,.19f,1));Mat("stone",new(.26f,.32f,.31f,1));
        Mat("fish",new(.55f,.83f,.74f,1),.25f,.25f);Mat("fin",new(.18f,.4f,.36f,1),.5f);Mat("eye",new(.015f,.03f,.03f,1),.15f);
        Mat("wood",new(.30f,.14f,.055f,1),.45f);Mat("steel",new(.68f,.78f,.82f,1),.20f,.75f);Mat("aim",new(1,.82f,.3f,1),.4f);
        Mat("ripple",new(.37f,.64f,.61f,1),.25f);Mat("reed",new(.16f,.29f,.10f,1));
        Add("bed","cube","bed",new(3.25f,.22f,3.7f),new(0,-1.12f,.2f));
        for(int side=-1;side<=1;side+=2)
        {
            Add("bank"+side,"cube","bank",new(.6f,.6f,3.8f),new(side*3.6f,-.6f,.2f));
            for(int i=0;i<7;i++)Add($"reed-{side}-{i}","cube","reed",new(.035f,.23f+(i%3)*.1f,.035f),new(side*(3.15f+.12f*(i%2)),-.05f,-2.6f+i*.9f));
        }
        for(int i=0;i<World.Rocks.Length;i++)Add("rock"+i,"sphere","stone",World.Rocks[i].Radius.Metres,World.Rocks[i].Center.Metres);
        for(int i=0;i<14;i++)Add("pebble"+i,"sphere","stone",new(.09f+(i%3)*.04f,.06f,.13f),new(-2.7f+(i*1.37f)%5.4f,-.86f,-2.5f+(i*.79f)%5.8f));
        for(int i=0;i<6;i++)
        {
            Add("fish"+i,"sphere","fish",new(.31f,.13f,.125f),World.Fish[i].At(0).Metres);
            Add("tail-a"+i,"cube","fin",new(.12f,.02f,.075f),Vector3.Zero);
            Add("tail-b"+i,"cube","fin",new(.12f,.02f,.075f),Vector3.Zero);
            Add("eye"+i,"sphere","eye",new(.028f),Vector3.Zero);
        }
        Add("shaft","cube","wood",new(.018f,.018f,1.1f),SpearWorld.Hand.Metres);
        Add("tip","sphere","steel",new(.025f,.025f,.12f),World.Tip.Metres);
        for(int i=0;i<4;i++)Add("reticle"+i,"cube","aim",new(.07f,.007f,.012f),Vector3.Zero);
        // Explicit, portable first-prototype water proxy: weak current glints and water-tinted bed.
        // No opaque surface hides fish, and no refraction shifts visual aim. Full WaterSurface is Vulkan-only.
        for(int i=0;i<8;i++)Add("glint"+i,"cube","ripple",new(.22f,.003f,.009f),new(-2.5f+(i%4)*1.6f,.005f,-1.9f+(i/4)*3.2f));
        Scene.AddCamera("camera",Camera());
    }
    private void Add(string id,string mesh,string mat,Vector3 scale,Vector3 at)=>Scene.AddInstance(id,mesh,mat,Matrix4x4.CreateScale(scale)*Matrix4x4.CreateTranslation(at),nextId++,castShadow:id.StartsWith("rock")||id.StartsWith("bank"));
    public override QuantizedAim Aim(PointerSample pointer)=>PointerInput.OnPlane(InputCamera,pointer,-.35f);
    public override void PointerTick(QuantizedAim aim,PrimaryAction? primary)=>World.Step(aim,primary);
    public override void Tick(int x,int z,bool dash){if(x is <-1 or >1||z is <-1 or >1)throw new ArgumentOutOfRangeException();PointerTick(new(World.Aim.X,World.Aim.Y,World.Aim.Z),null);}
    protected override void Direction(int x,int z,bool dash)=>Tick(0,0,false);
    public override void SetLook(int index)=>appearance=index==0?0:1;
    public override string Save()=>Convert.ToBase64String(World.Save());
    public override void Restore(string text)=>World.Restore(Convert.FromBase64String(text));
    public override string State()=>$"{{\"tick\":{World.Tick},\"won\":{World.Won.ToString().ToLowerInvariant()},\"count\":{World.Count},\"phase\":{World.Phase},\"lastSequence\":{World.LastSequence},\"shots\":{World.Shots},\"misses\":{World.Misses},\"result\":\"{World.Result}\",\"inRange\":{World.InRange.ToString().ToLowerInvariant()},\"summary\":\"獲得 {World.Count} / {World.Goal} · {World.Shots}突き · {(World.Phase==1?"突き出し":World.Phase==2?"引き戻し":World.InRange?"狙ってクリック":"射程外")}\"}}";
    public override ForwardFrameInput Render()
    {
        for(int i=0;i<6;i++)
        {
            bool landed=(World.LandedMask&(1<<i))!=0;Vector3 p=World.Attached==i?World.Tip.Metres:World.Fish[i].At(World.Tick).Metres;
            if(landed)p=new(-2.7f+i*.45f,.35f,-2.7f); // A visible bank-side catch rack.
            bool right=World.Fish[i].At(World.Tick+1).X>=World.Fish[i].At(World.Tick).X;
            float angle=right?0:MathF.PI,tail=MathF.Sin(World.Tick*.28f+i)*.4f;
            Matrix4x4 Pose(Vector3 size,Vector3 offset,float yaw=0)=>Matrix4x4.CreateScale(size)*Matrix4x4.CreateRotationY(yaw)*Matrix4x4.CreateTranslation(offset)*Matrix4x4.CreateRotationY(angle)*Matrix4x4.CreateTranslation(p);
            Scene.SetTransform("fish"+i,Pose(new(.31f,.13f,.125f),Vector3.Zero));
            Scene.SetTransform("tail-a"+i,Pose(new(.12f,.018f,.05f),new(-.34f,0,.06f),tail+.5f));
            Scene.SetTransform("tail-b"+i,Pose(new(.12f,.018f,.05f),new(-.34f,0,-.06f),tail-.5f));
            Scene.SetTransform("eye"+i,Pose(new(.025f),new(.19f,.105f,-.045f)));
        }
        Vector3 tip=World.Tip.Metres;
        var direction=World.Phase==0?Vector3.Normalize(World.Aim.Metres-SpearWorld.Hand.Metres):Vector3.Normalize(tip-SpearWorld.Hand.Metres);
        if(World.Phase==0)tip=SpearWorld.Hand.Metres+direction*.65f;
        var rotation=Matrix4x4.CreateWorld(Vector3.Zero,-direction,Vector3.UnitY);
        // A held shaft extends back toward the hand, translating with its tip.
        Scene.SetTransform("shaft",Matrix4x4.CreateScale(.018f,.018f,1.15f)*rotation*Matrix4x4.CreateTranslation(tip-direction*1.15f));
        Scene.SetTransform("tip",Matrix4x4.CreateScale(.025f,.025f,.12f)*rotation*Matrix4x4.CreateTranslation(tip));
        var aim=World.Aim.Metres;
        Scene.SetMaterialValues("aim",World.InRange?new(1,.82f,.3f,1):new(1,.15f,.08f,1),0,.4f);
        for(int i=0;i<4;i++)Scene.SetTransform("reticle"+i,Matrix4x4.CreateScale(.065f,.006f,.012f)*Matrix4x4.CreateRotationY(i*MathF.PI/2)*Matrix4x4.CreateTranslation(aim+new Vector3(MathF.Cos(i*MathF.PI/2)*.13f,.015f,MathF.Sin(i*MathF.PI/2)*.13f)));
        Scene.SetMaterialValues("bed",appearance==0?new(.22f,.39f,.34f,1):new(.43f,.36f,.23f,1),0,.85f);
        for(int i=0;i<8;i++)Scene.SetTransform("glint"+i,Matrix4x4.CreateScale(.12f+.06f*MathF.Sin(World.Tick*.025f+i),.003f,.007f)*Matrix4x4.CreateTranslation(-2.5f+(i%4)*1.6f,appearance==0?.005f:-1.2f,-1.9f+(i/4)*3.2f+(World.Tick%128)/640f));
        Scene.SetCamera("camera",InputCamera);
        string canonical="{\"saveSha256\":\""+Convert.ToHexStringLower(SHA256.HashData(World.Save()))+"\"}";
        return Scene.BuildFrame(new ForwardBinding(GameId,sourceHash,canonical,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))),sourceHash,checked((int)World.Tick),1,1),"camera",shadowEnabled:true,instanced:true).ToForwardFrameInput();
    }
    public override RenderAuthoringPlan Plan(bool portable)
    {
        var b=new RenderAuthoringBuilder();var g=new ShaderGraphBuilder();
        var output=b.Shader("look",b.SceneColor,g.Build("riverGrade",g.Multiply(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat4>("tint"))),new Dictionary<string,float[]>{{"tint",AppearanceTint(appearance)}});
        return portable?b.Build(b.ToneMap("tone",output)):b.Build(b.Fxaa("antialias",b.ToneMap("tone",output)));
    }
}
