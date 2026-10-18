using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Simulation.Authoring;

namespace Samples.LanternTrail;

// A second game: only game rules, scene binding and author-selected appearance. No host/ABI/GPU code.
public sealed class ClockworkSession : CodeGameSession
{
    public override string GameId => "clockwork-crossing";
    public override string Title => "CLOCKWORK CROSSING";
    public override string Description => "往復する3つの障害物を避け、金色のゴールへ。ぶつかるとスタートへ戻ります。";
    public override string[] AppearanceNames=>["昼を試す","夜を試す"];
    public override float[] AppearanceTint(int index){var tint=(index==0?TrailLook.Day:TrailLook.Night).Tint;return [tint.X,tint.Y,tint.Z,1];}
    public override int SaveSchema => 1;
    protected override ForwardCamera InputCamera => TrailScene.Camera(look,CloseCamera);
    private readonly LogicState pose = new("clockwork.pose"), input = new("clockwork.input"), progress = new("clockwork.progress");
    private readonly LogicField<long> x,z,dx,dz,failures,flash;
    private readonly LogicField<bool> dash,won;
    public LogicWorld World { get; }
    public RenderSceneBuilder Scene { get; } = new();
    private readonly string sourceHash;
    private TrailLook look = TrailLook.Day;
    // This game-owned configuration is the movement-change exercise: unequal periods and phase offsets.
    public static long ObstacleX(long tick,int lane) { long period=160+lane*48, t=(tick+lane*43)%period; return -2450+9800*Math.Min(t,period-t)/period; }
    public ClockworkSession(string sourceHash)
    {
        this.sourceHash=sourceHash;
        x=pose.Int64("x",minimum:-4000,maximum:4000);z=pose.Int64("z",initial:-2800,minimum:-4000,maximum:4000);
        dx=input.Int64("x",minimum:-1024,maximum:1024);dz=input.Int64("z",minimum:-1024,maximum:1024);dash=input.Boolean("dash");
        failures=progress.Int64("failures",minimum:0);flash=progress.Int64("flash",minimum:0,maximum:24);won=progress.Boolean("won");
        var recipe=new LogicRecipe(pose,input,progress).Use("crossing",new LogicRule(new("clockwork.crossing",1,reads:[input],writes:[pose,progress],configuration:"triangle-160-208-256;flash24;signal-normal-v1"),f=>
        {
            var p=f.Query(pose,input).Single();var s=f.Query(progress).Single();if(s.Read(won))return;
            s.Write(flash,Math.Max(0,s.Read(flash)-1));long speed=p.Read(dash)?112:70;
            long nextX=Math.Clamp(p.Read(x)+p.Read(dx)*speed/1024,-2800,2800),nextZ=Math.Clamp(p.Read(z)+p.Read(dz)*speed/1024,-3000,3400);
            bool collision=false;
            for(int lane=0;lane<3;lane++) if(Math.Abs(nextZ-(-1400+lane*1600))<430&&Math.Abs(nextX-ObstacleX(f.Tick,lane))<720)collision=true;
            if(collision){nextX=0;nextZ=-2800;s.Write(failures,checked(s.Read(failures)+1));s.Write(flash,24);}
            p.Write(x,nextX);p.Write(z,nextZ);if(nextZ>=3200)s.Write(won,true);
        }));
        World=recipe.Build(73);World.Spawn("player","Runner",pose.Create(),input.Create());World.Spawn("progress","Crossing",progress.Create());
        Scene.AddMesh(ForwardGeometry.Cube()).AddMesh(ForwardGeometry.Sphere());
        Scene.AddOpaqueMaterial("base",new(.055f,.12f,.2f,1),metallic:.55f,roughness:.38f)
            .AddOpaqueMaterial("track",new(.16f,.26f,.34f,1),metallic:.3f,roughness:.5f)
            .AddOpaqueMaterial("rail",new(.11f,.59f,.67f,1),metallic:.6f,roughness:.24f)
            .AddOpaqueMaterial("hazard",new(1,.23f,.08f,1),metallic:.25f,roughness:.32f)
            .AddOpaqueMaterial("runner",new(.55f,.95f,.87f,1),metallic:.3f,roughness:.25f)
            .AddOpaqueMaterial("goal",new(1,.63f,.12f,1),metallic:.5f,roughness:.25f);
        Scene.BindMaterialProgram("hazard",new MaterialProgramBinding("clockworkSignal"));
        uint id=1;
        void Add(string name,string mesh,string mat,Vector3 size,Vector3 at)=>Scene.AddInstance(name,mesh,mat,Matrix4x4.CreateScale(size/2)*Matrix4x4.CreateTranslation(at),id++);
        Add("base","cube","base",new(6.6f,.7f,7.6f),new(0,-.5f,.2f));
        for(int row=0;row<7;row++)for(int col=0;col<5;col++)Add($"tile-{row}-{col}","cube","track",new(1.05f,.12f,.96f),new((col-2)*1.12f,-.09f,-2.8f+row*1.05f));
        for(int side=-1;side<=1;side+=2)Add("rail"+side,"cube","rail",new(.08f,.22f,7),new(side*3,.05f,.2f));
        for(int lane=0;lane<3;lane++)
        {
            Add("lane"+lane,"cube","rail",new(5.8f,.025f,.08f),new(0,.005f,(-1400+lane*1600)/1000f));
            Add("hazard"+lane,"cube","hazard",new(1,.7f,.3f),new(0,.4f,(-1400+lane*1600)/1000f));
        }
        Add("runner","sphere","runner",new(.48f,.64f,.48f),new(0,.35f,-2.8f));
        Add("goal","cube","goal",new(5.7f,.05f,.18f),new(0,.04f,3.3f));
        Scene.AddCamera("camera",TrailScene.Camera(look));
    }
    public override Vector3 PlayerPosition { get { var p=World.Capture().Get("player");return new(p.Read(x)/1000f,0,p.Read(z)/1000f); } }
    public override void Tick(int x,int z,bool dash) { if(x is <-1 or >1||z is <-1 or >1)throw new ArgumentOutOfRangeException();int u=x!=0&&z!=0?724:1024;Direction(x*u,z*u,dash); }
    protected override void Direction(int vx,int vz,bool boost)
    {
        var p=World.Resolve("player");World.Step(World.CreateInput().With(p,dx,(long)vx).With(p,dz,(long)vz).With(p,dash,boost));
    }
    public override void SetLook(int appearance)=>look=appearance==0?TrailLook.Day:TrailLook.Night;
    public override string Save()=>Convert.ToBase64String(World.Save());
    public override void Restore(string text)=>World.Restore(Convert.FromBase64String(text));
    public override string State()
    {
        var p=World.Capture().Get("player");var s=World.Capture().Get("progress");
        return $"{{\"tick\":{World.Tick},\"x\":{p.Read(x)},\"z\":{p.Read(z)},\"failures\":{s.Read(failures)},\"flash\":{s.Read(flash)},\"won\":{s.Read(won).ToString().ToLowerInvariant()},\"summary\":\"接触 {s.Read(failures)} 回 · 金色のラインへ\"}}";
    }
    public override ForwardFrameInput Render()
    {
        var p=PlayerPosition;var s=World.Capture().Get("progress");
        Scene.SetTransform("runner",Matrix4x4.CreateScale(.24f,.32f,.24f)*Matrix4x4.CreateTranslation(p.X,.35f,p.Z));
        // Failure-feedback exercise: game-owned red pulse; no host failure-effect switch.
        Scene.SetMaterialValues("runner",s.Read(flash)>0?new(1,.06f,.12f,1):s.Read(won)?new(1,.8f,.15f,1):new(.55f,.95f,.87f,1),.3f,.25f);
        for(int lane=0;lane<3;lane++)Scene.SetTransform("hazard"+lane,Matrix4x4.CreateScale(.5f,.35f,.15f)*Matrix4x4.CreateTranslation(ObstacleX(World.Tick,lane)/1000f,.4f,(-1400+lane*1600)/1000f));
        Scene.SetCamera("camera",TrailScene.Camera(look,CloseCamera));
        string canonical="{\"saveSha256\":\""+Convert.ToHexStringLower(SHA256.HashData(World.Save()))+"\"}";
        return Scene.BuildFrame(new ForwardBinding(GameId,sourceHash,canonical,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))),sourceHash,checked((int)World.Tick),1,1),"camera",shadowEnabled:true,instanced:true).ToForwardFrameInput();
    }
    public override RenderAuthoringPlan Plan(bool portable)
    {
        var b=new RenderAuthoringBuilder();var g=new ShaderGraphBuilder();
        var normal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var sampled=g.Multiply(g.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        var facing=g.Dot(normal,g.Constant(new Vector3(.3f,.8f,.5f)));
        var glow=g.Scale(g.Rgb(sampled),g.Add(g.Constant(.35f),g.Multiply(facing,facing)));
        b.MaterialProgram("clockworkSignal",g.BuildSurface("clockworkEnamel",new ShaderMaterialSurface(sampled,g.Uniform<ShaderFloat>("metallic"),g.Uniform<ShaderFloat>("roughness"),glow,normal)));
        var tintGraph=new ShaderGraphBuilder();var tint=tintGraph.Build("crossingTint",tintGraph.Multiply(tintGraph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),tintGraph.Uniform<ShaderFloat4>("tint")));
        var output=b.Shader("look",b.SceneColor,tint,new Dictionary<string,float[]>{{"tint",[look.Tint.X,look.Tint.Y,look.Tint.Z,1]}});
        return portable?b.Build(b.ToneMap("tone",output)):b.Build(b.Fxaa("antialias",b.ToneMap("tone",b.Bloom("bloom",output))));
    }
}
