using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Samples.LanternTrail;

public sealed class RiverSpearSession : CodeGameSession
{
    public override string GameId=>"river-spear";
    public override string Title=>"RIVER SPEAR";
    public override string Description=>"岩の横で餌を待つ一匹。流れてくる餌と、魚が姿を見せる切れ目を観察しよう。左クリックでモリを突きます。";
    public override int SaveSchema=>2;
    public override bool UsesPointer=>true;
    public override string[] AppearanceNames=>["水面あり", "観察用：水面なし"];
    public override float[] AppearanceTint(int index)=>[1,1,1,1];
    public SpearWorld World {get;}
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
        var sun=new Vector3(-2,6,7);var lp=Matrix4x4.CreateOrthographic(12,12,.1f,30);lp.M22*=-1;
        return new(Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,eye,Vector3.Normalize(eye-target),false,
            Matrix4x4.CreateLookAt(sun,Vector3.Zero,Vector3.UnitY)*lp,Vector3.Normalize(sun),new(1,.91f,.72f),2.1f,.25f,1);
    }
    public RiverSpearSession(string sourceHash,int population=1)
    {
        if(population is <1 or >3)throw new ArgumentException("RIVER_SCENE_POPULATION");
        this.sourceHash=sourceHash;World=new(population==1?null:SpearWorld.Population(population),goal:population);
        Scene.AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Sphere());
        void Mat(string id,Vector4 color,float rough=.65f,float metal=0)
        {Scene.AddOpaqueMaterial(id,color,metallic:metal,roughness:rough);}
        Scene.AddTexture("gravel",RiverBed.Texture);Scene.AddOpaqueMaterial("bed",Vector4.One,roughness:.65f,textureId:"gravel");Mat("bank",new(.26f,.34f,.17f,1));Mat("stone",new(.27f,.28f,.23f,1));
        for(int i=0;i<5;i++)Mat("pebble-"+i,new(.16f+i*.04f,.15f+i*.034f,.11f+i*.026f,1),.38f);
        for(int i=0;i<population;i++)Mat("fish-material"+i,new(.38f,.64f,.56f,1),.25f,.22f);
        Mat("fin",new(.12f,.31f,.27f,1),.48f);Mat("eye",new(.012f,.025f,.025f,1),.18f);
        Mat("wood",new(.30f,.14f,.055f,1),.45f);Mat("steel",new(.68f,.78f,.82f,1),.20f,.75f);Mat("aim",new(1,.82f,.3f,1),.4f);
        Mat("food",new(.90f,.53f,.12f,1),.38f);Mat("reed",new(.14f,.25f,.08f,1));
        Add("bed","cube","bed",new(3.25f,.22f,4.5f),new(0,-1.12f,.5f));
        for(int side=-1;side<=1;side+=2)
        {
            Add("bank"+side,"sphere","bank",new(.72f,.55f,4.8f),new(side*3.55f,-.30f,.5f));
            for(int i=0;i<5;i++)Add($"reed-{side}-{i}","cube","reed",new(.025f,.29f+(i%3)*.1f,.025f),new(side*(3.13f+.10f*(i%2)),-.04f,-2.4f+i*1.2f));
        }
        for(int i=0;i<World.Rocks.Length;i++)Add("rock"+i,"sphere","stone",World.Rocks[i].Radius.Metres,World.Rocks[i].Center.Metres);
        for(int i=0;i<46;i++)
        {float x=-2.8f+(i*1.3781f)%5.6f,z=-2.9f+(i*.7973f)%6.4f,r=.09f+(i*17%11)*.018f;
            Add("pebble"+i,"sphere","pebble-"+(i%5),new(r,.04f+(i%4)*.022f,r*(.8f+(i%3)*.2f)),new(x,-.86f,z));}
        for(int i=0;i<population;i++)
        {
            foreach(string part in new[]{"fish","head","rear"})Add(part+i,"sphere","fish-material"+i,new(.2f,.12f,.12f),World.FishStates[i].Position.Metres);
            Add("tail"+i,"cube","fin",new(.10f,.10f,.025f),Vector3.Zero);
            Add("dorsal"+i,"cube","fin",new(.08f,.07f,.015f),Vector3.Zero);
            Add("eye-a"+i,"sphere","eye",new(.021f),Vector3.Zero);Add("eye-b"+i,"sphere","eye",new(.021f),Vector3.Zero);
        }
        for(int i=0;i<8;i++)Add("food"+i,"sphere","food",new(.035f,.022f,.045f),new(0,-3,0));
        Add("shaft","cube","wood",new(.018f,.018f,1.1f),SpearWorld.Hand.Metres);Add("tip","sphere","steel",new(.025f,.025f,.12f),World.Tip.Metres);
        for(int i=0;i<4;i++)Add("reticle"+i,"cube","aim",new(.07f,.007f,.012f),Vector3.Zero);
        Mat("ripple",new(.42f,.51f,.43f,1),.4f);
        for(int i=0;i<8;i++)Add("current-cue"+i,"sphere","ripple",new(.016f,.001f,.026f),new(0,-3,0));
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
    public override string State()
    {
        using var stream=new MemoryStream();using var w=new Utf8JsonWriter(stream);
        w.WriteStartObject();w.WriteNumber("tick",World.Tick);w.WriteBoolean("won",World.Won);w.WriteNumber("count",World.Count);w.WriteNumber("phase",World.Phase);w.WriteNumber("lastSequence",World.LastSequence);w.WriteNumber("shots",World.Shots);w.WriteNumber("misses",World.Misses);w.WriteString("result",World.Result);w.WriteBoolean("inRange",World.InRange);
        w.WriteString("summary",$"獲得 {World.Count} / {World.Goal} · {World.Shots}突き · {(World.Phase==1?"突き出し":World.Phase==2?"引き戻し":World.InRange?"流れる餌を観察しよう":"射程外")}");
        w.WriteStartArray("fish");
        for(int i=0;i<World.FishStates.Length;i++)
        {
            var f=World.FishStates[i];w.WriteStartObject();w.WriteString("id","fish-"+i);w.WriteString("behavior",f.Behavior.ToString());w.WriteString("reason",f.Reason);
            foreach(var item in new[]{("x",f.Position.X),("y",f.Position.Y),("z",f.Position.Z),("headingX",f.Heading.X),("headingZ",f.Heading.Z),("hunger",f.Hunger),("alert",f.Alert),("fatigue",f.Fatigue),("targetFood",f.TargetFood),("homeX",f.Home.X),("homeZ",f.Home.Z),("homeVersion",f.HomeVersion),("meals",f.Meals)})w.WriteNumber(item.Item1,item.Item2);
            w.WriteNumber("randomState",f.RandomState);w.WriteEndObject();
        }
        w.WriteEndArray();w.WriteNumber("environmentRandomState",World.Habitat.RandomState);w.WriteNumber("foodSerial",World.Habitat.FoodSerial);w.WriteNumber("disturbanceSerial",World.Habitat.DisturbanceSerial);w.WriteEndObject();w.Flush();return Encoding.UTF8.GetString(stream.ToArray());
    }
    public override ForwardFrameInput Render()
    {
        for(int i=0;i<World.Fish.Length;i++)
        {
            var f=World.FishStates[i];Vector3 p=World.Attached==i?World.Tip.Metres:f.Position.Metres;
            if((World.LandedMask&(1<<i))!=0)p=new(-2.7f+i*.45f,.2f,-2.7f);
            float angle=-MathF.Atan2(f.Heading.Z,f.Heading.X),bend=(f.PreviousHeading.X*f.Heading.Z-f.PreviousHeading.Z*f.Heading.X)/1048576f*2.5f;
            float tail=MathF.Sin(f.TailPhase*MathF.Tau/65536)*(.12f+RiverMath.Length(f.SwimVelocity)/140f);
            Matrix4x4 Pose(Vector3 size,Vector3 offset,float yaw=0)=>Matrix4x4.CreateScale(size)*Matrix4x4.CreateRotationY(yaw)*Matrix4x4.CreateTranslation(offset)*Matrix4x4.CreateRotationY(angle)*Matrix4x4.CreateTranslation(p);
            Scene.SetTransform("fish"+i,Pose(new(.23f,.12f,.12f),Vector3.Zero));Scene.SetTransform("head"+i,Pose(new(.17f,.115f,.11f),new(.16f,0,0),-bend*.4f));
            Scene.SetTransform("rear"+i,Pose(new(.17f,.085f,.08f),new(-.19f,0,bend*.05f),bend));
            Scene.SetTransform("tail"+i,Pose(new(.085f,.12f,.015f),new(-.39f,0,bend*.10f),tail+bend));Scene.SetTransform("dorsal"+i,Pose(new(.07f,.07f,.012f),new(-.04f,.12f,0),bend*.2f));
            Scene.SetTransform("eye-a"+i,Pose(new(.019f),new(.23f,.05f,-.082f)));Scene.SetTransform("eye-b"+i,Pose(new(.019f),new(.23f,.05f,.082f)));
            float depth=Math.Clamp((-p.Y-.2f)/.5f,0,1);Scene.SetMaterialValues("fish-material"+i,new(.44f-depth*.15f,.69f-depth*.22f,.59f-depth*.14f,1),.22f,.25f);
        }
        for(int i=0;i<World.Habitat.Food.Length;i++){var food=World.Habitat.Food[i];Scene.SetTransform("food"+i,Matrix4x4.CreateScale(.035f,.022f,.045f)*Matrix4x4.CreateTranslation(food.Active?food.Position.Metres:new(0,-3,0)));}
        for(int i=0;i<8;i++)
        {var p=World.Habitat.SurfaceDrift[i*4].Metres;Scene.SetTransform("current-cue"+i,Matrix4x4.CreateScale(.016f,.001f,.026f)*Matrix4x4.CreateTranslation(p.X,.001f,p.Z));}
        Vector3 tip=World.Tip.Metres;var direction=World.Phase==0?Vector3.Normalize(World.Aim.Metres-SpearWorld.Hand.Metres):Vector3.Normalize(tip-SpearWorld.Hand.Metres);
        if(World.Phase==0)tip=SpearWorld.Hand.Metres+direction*.65f;var rotation=Matrix4x4.CreateWorld(Vector3.Zero,-direction,Vector3.UnitY);
        Scene.SetTransform("shaft",Matrix4x4.CreateScale(.018f,.018f,1.15f)*rotation*Matrix4x4.CreateTranslation(tip-direction*1.15f));Scene.SetTransform("tip",Matrix4x4.CreateScale(.025f,.025f,.12f)*rotation*Matrix4x4.CreateTranslation(tip));
        var aim=World.Aim.Metres;Scene.SetMaterialValues("aim",World.InRange?new(1,.82f,.3f,1):new(1,.15f,.08f,1),0,.4f);
        for(int i=0;i<4;i++)Scene.SetTransform("reticle"+i,Matrix4x4.CreateScale(.05f,.005f,.01f)*Matrix4x4.CreateRotationY(i*MathF.PI/2)*Matrix4x4.CreateTranslation(aim+new Vector3(MathF.Cos(i*MathF.PI/2)*.11f,.015f,MathF.Sin(i*MathF.PI/2)*.11f)));
        Scene.SetCamera("camera",InputCamera);string canonical="{\"saveSha256\":\""+Convert.ToHexStringLower(SHA256.HashData(World.Save()))+"\"}";
        return Scene.BuildFrame(new ForwardBinding(GameId,sourceHash,canonical,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))),sourceHash,checked((int)World.Tick),1,1),"camera",shadowEnabled:true,instanced:true).ToForwardFrameInput() with{ColorUniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"water",RiverSurface.Values(World,appearance==0)}}};
    }
    public override RenderAuthoringPlan Plan(bool portable)
    {
        var b=new RenderAuthoringBuilder();
        var water=b.Shader("water",b.SceneColor,RiverSurface.Program(),RiverSurface.Values(World,appearance==0),samples:new Dictionary<string,RenderAuthoringSample>{{"riverBackground",RenderAuthoringSample.Color(b.SceneColor)},{"riverDepth",RenderAuthoringSample.Depth()}});
        var grade=new ShaderGraphBuilder();var look=b.Shader("look",water,grade.Build("riverGrade",grade.Multiply(grade.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),grade.Uniform<ShaderFloat4>("tint"))),new Dictionary<string,float[]>{{"tint",AppearanceTint(appearance)}});
        return portable?b.Build(b.ToneMap("tone",look)):b.Build(b.Fxaa("antialias",b.ToneMap("tone",look)));
    }
}
