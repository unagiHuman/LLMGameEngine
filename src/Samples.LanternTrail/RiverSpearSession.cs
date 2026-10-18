using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Samples.LanternTrail;

public sealed partial class RiverSpearSession : CodeGameSession
{
    public override string GameId=>"river-spear";
    public override string Title=>"RIVER SPEAR";
    public override string Description=>"流れと岩陰を観察し、三匹の鮎から次の獲物を選ぼう。マウス照準・左クリックで直線にモリを発射。いつでも引き上げられます。";
    public override int SaveSchema=>3;
    public override bool UsesPointer=>true;
    public override string[] AppearanceNames=>["水面あり", "観察用：水面なし"];
    public override float[] AppearanceTint(int index)=>[1,1,1,1];
    public SpearWorld World {get;private set;}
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
    public RiverSpearSession(string sourceHash,int population=3)
    {
        if(population is <1 or >3)throw new ArgumentException("RIVER_SCENE_POPULATION");
        this.sourceHash=sourceHash;this.population=population;World=CreateWorld();Event("start");
        Scene.AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Sphere());
        Scene.AddMesh(RiverModels.Body).AddMesh(RiverModels.Tail);
        foreach(var mesh in RiverModels.Stones)Scene.AddMesh(mesh);
        Scene.AddTexture("ayu",RiverModels.AyuTexture).AddTexture("stones",RiverModels.StoneTexture).AddTexture("ayu-feature",RiverSpecimenAppearance.ShoulderBand);
        for(int i=0;i<population;i++)Scene.AddOpaqueMaterial("ayu"+i,Vector4.One,metallic:.40f,roughness:.31f,textureId:i==2?"ayu-feature":"ayu");
        Scene.AddOpaqueMaterial("stone",Vector4.One,roughness:.44f,textureId:"stones");
        void Mat(string id,Vector4 color,float rough=.65f,float metal=0)
        {Scene.AddOpaqueMaterial(id,color,metallic:metal,roughness:rough);}
        Scene.AddTexture("gravel",RiverBed.Texture);Scene.AddOpaqueMaterial("bed",Vector4.One,roughness:.65f,textureId:"gravel");Mat("bank",new(.26f,.34f,.17f,1));
        Mat("wood",new(.30f,.14f,.055f,1),.45f);Mat("steel",new(.68f,.78f,.82f,1),.20f,.75f);Mat("aim",new(1,.82f,.3f,1),.4f);
        Mat("food",new(.90f,.53f,.12f,1),.38f);Mat("reed",new(.14f,.25f,.08f,1));
        Add("bed","cube","bed",new(3.25f,.22f,4.5f),new(0,-1.12f,.5f));
        for(int side=-1;side<=1;side+=2)
        {
            Add("bank"+side,"sphere","bank",new(.72f,.55f,4.8f),new(side*3.55f,-.30f,.5f));
            for(int i=0;i<5;i++)Add($"reed-{side}-{i}","cube","reed",new(.025f,.29f+(i%3)*.1f,.025f),new(side*(3.13f+.10f*(i%2)),-.04f,-2.4f+i*1.2f));
        }
        for(int i=0;i<World.Rocks.Length;i++)Add("rock"+i,"stone-granite","stone",World.Rocks[i].Radius.Metres,World.Rocks[i].Center.Metres);
        for(int i=0;i<46;i++)
        {float x=-2.8f+(i*1.3781f)%5.6f,z=-2.9f+(i*.7973f)%6.4f,r=.09f+(i*17%11)*.018f;
            var mesh=RiverModels.Stones[i%4];var size=new Vector3(r,.06f+(i%4)*.028f,r*(.8f+(i%3)*.2f));
            float bottom=mesh.Vertices.Min(v=>v.Position.Y)*size.Y;
            Add("pebble"+i,mesh.Id,"stone",size,new(x,-.90f-bottom,z));
            Scene.SetTransform("pebble"+i,Matrix4x4.CreateScale(size)*Matrix4x4.CreateRotationY(i*2.39996f)*Matrix4x4.CreateTranslation(x,-.90f-bottom,z));}
        for(int i=0;i<population;i++)
        {
            Add("fish"+i,"ayu-body","ayu"+i,Vector3.One,World.FishStates[i].Position.Metres);
            Add("tail"+i,"ayu-tail","ayu"+i,Vector3.One,World.FishStates[i].Position.Metres);
        }
        for(int i=0;i<8;i++)Add("food"+i,"sphere","food",new(.035f,.022f,.045f),new(0,-3,0));
        Add("shaft","cube","wood",new(.018f,.018f,1.1f),SpearWorld.Hand.Metres);Add("tip","sphere","steel",new(.025f,.025f,.12f),World.Tip.Metres);
        Mat("ripple",new(.42f,.51f,.43f,1),.4f);
        for(int i=0;i<8;i++)Add("current-cue"+i,"sphere","ripple",new(.016f,.001f,.026f),new(0,-3,0));
        Scene.AddCamera("camera",Camera());
    }
    private void Add(string id,string mesh,string mat,Vector3 scale,Vector3 at)=>Scene.AddInstance(id,mesh,mat,Matrix4x4.CreateScale(scale)*Matrix4x4.CreateTranslation(at),nextId++,castShadow:id.StartsWith("rock")||id.StartsWith("bank"));
    public override QuantizedAim Aim(PointerSample pointer)=>PointerInput.AlongRay(InputCamera,pointer,1.0f,SpearWorld.Reach/1000f);
    public override void PointerTick(QuantizedAim aim,PrimaryAction? primary)
    {
        if(Ended)return;
        int landed=World.LandedMask,shots=World.Shots,misses=World.Misses,phase=World.Phase;
        World.Step(aim,primary);UpdateTrial(landed,shots,misses,phase);
    }
    public override void Tick(int x,int z,bool dash){if(x is <-1 or >1||z is <-1 or >1)throw new ArgumentOutOfRangeException();PointerTick(new(World.Aim.X,World.Aim.Y,World.Aim.Z),null);}
    protected override void Direction(int x,int z,bool dash)=>Tick(0,0,false);
    public override void SetLook(int index)=>appearance=index==0?0:1;
    public override string State()
    {
        using var stream=new MemoryStream();using var w=new Utf8JsonWriter(stream);
        w.WriteStartObject();TrialState(w);w.WriteNumber("tick",World.Tick);w.WriteBoolean("won",World.Won);w.WriteNumber("count",World.Count);w.WriteNumber("phase",World.Phase);w.WriteNumber("lastSequence",World.LastSequence);w.WriteNumber("shots",World.Shots);w.WriteNumber("misses",World.Misses);w.WriteString("result",World.Result);w.WriteBoolean("inRange",World.InRange);
        w.WriteString("summary",$"獲得 {World.Count} / {population} · {World.Shots}突き · {(Ended?EndReason=="all-caught"?"三匹を獲得。次の配置へ":EndReason=="milestone"?"一匹の節目。釣果を振り返ろう":"今回の釣果":World.Phase==1?"発射":World.Phase==2?"引き戻し":World.Count>0?"次はどの鮎を狙う？":"流れと餌を観察しよう")}");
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
            float angle=-MathF.Atan2(f.Heading.Z,f.Heading.X);
            float swing=MathF.Sin(f.TailPhase*MathF.Tau/65536)*(.12f+RiverMath.Length(f.SwimVelocity)/140f);
            var pose=Matrix4x4.CreateScale(RiverTrial.Scale(i))*Matrix4x4.CreateRotationY(angle)*Matrix4x4.CreateTranslation(p);
            Scene.SetTransform("fish"+i,pose);
            Scene.SetTransform("tail"+i,Matrix4x4.CreateRotationY(swing)*Matrix4x4.CreateTranslation(-.252f,0,0)*pose);
        }
        for(int i=0;i<World.Habitat.Food.Length;i++){var food=World.Habitat.Food[i];Scene.SetTransform("food"+i,Matrix4x4.CreateScale(new Vector3(.035f,.022f,.045f)*(Trial.ClearerFood?1.8f:1))*Matrix4x4.CreateTranslation(food.Active?food.Position.Metres:new(0,-3,0)));}
        for(int i=0;i<8;i++)
        {var p=World.Habitat.SurfaceDrift[i*4].Metres;Scene.SetTransform("current-cue"+i,Matrix4x4.CreateScale(.016f,.001f,.026f)*Matrix4x4.CreateTranslation(p.X,.001f,p.Z));}
        Vector3 origin=(World.Phase==0?World.AimingOrigin:World.ShotOrigin).Metres;
        Vector3 tip=World.Tip.Metres;var direction=Vector3.Normalize((World.Phase==0?World.Aim.Metres:World.End.Metres)-origin);
        if(World.Phase==0)tip=origin+direction*.18f;var rotation=Matrix4x4.CreateWorld(Vector3.Zero,-direction,Vector3.UnitY);
        Scene.SetTransform("shaft",Matrix4x4.CreateScale(.018f,.018f,1.15f)*rotation*Matrix4x4.CreateTranslation(tip-direction*1.15f));Scene.SetTransform("tip",Matrix4x4.CreateScale(.025f,.025f,.12f)*rotation*Matrix4x4.CreateTranslation(tip));
        Scene.SetCamera("camera",InputCamera);string canonical="{\"saveSha256\":\""+Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(Save())))+"\"}";
        return Scene.BuildFrame(new ForwardBinding(GameId,sourceHash,canonical,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))),sourceHash,checked((int)World.Tick),1,1),"camera",shadowEnabled:true,instanced:true).ToForwardFrameInput() with{ColorUniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>{{"water",RiverSurface.Values(World,appearance==0)},{"reticle",RiverReticle.Values(World,InputCamera,Ended)}}};
    }
    public override RenderAuthoringPlan Plan(bool portable)
    {
        var b=new RenderAuthoringBuilder();
        var water=b.Shader("water",b.SceneColor,RiverSurface.Program(),RiverSurface.Values(World,appearance==0),samples:new Dictionary<string,RenderAuthoringSample>{{"riverBackground",RenderAuthoringSample.Color(b.SceneColor)},{"riverDepth",RenderAuthoringSample.Depth()}});
        var grade=new ShaderGraphBuilder();var look=b.Shader("look",water,grade.Build("riverGrade",grade.Multiply(grade.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),grade.Uniform<ShaderFloat4>("tint"))),new Dictionary<string,float[]>{{"tint",AppearanceTint(appearance)}});
        var tone=b.ToneMap("tone",look);var image=portable?tone:b.Fxaa("antialias",tone);
        return b.Build(b.Shader("reticle",image,RiverReticle.Program(),RiverReticle.Values(World,InputCamera,Ended)));
    }
}
