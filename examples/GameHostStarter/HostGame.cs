using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Platform.Windows;

/// <summary>The game owns simulation/checkpoints; the host owns timing and callback lifetime.</summary>
internal sealed class HostGame:IGameHostClient
{
    private readonly GameWindow window;private readonly string output;private readonly bool test;
    private readonly RenderSceneBuilder builder=new();private readonly PrimitiveRenderBinding binding;
    private readonly ForwardRenderer renderer;private readonly ForwardWindowPresenter presenter;
    private readonly TextAssetCache text=new();private readonly UiDocument ui=new();private readonly UiWidgetHandle label;
    private readonly ForwardCamera authored=ForwardCamera.Create(new(5,4,8),new(0,1,0),new(-4,8,6),Vector3.Zero)with{Ambient=.45f};
    private long sizeRevision;private string lastLabel="";private long epoch=-1;private bool disposed;
    public PrimitiveScene Scene {get;}=CreateScene();public FreeCameraController Camera=new(new(5,4,8),new(0,1,0));
    public int Score,Updates,Shots,ZeroFrames,MultiFrames,PausedFrames,MovementFrames;public long Tick=>Scene.Session.Tick;
    public int DisplayFrame;public string? Capture;public readonly List<string> Trace=[];public readonly HashSet<string> Cameras=[];
    public HostGame(GameWindow window,string shaders,string output,bool test)
    {
        this.window=window;this.output=output;this.test=test;sizeRevision=window.SizeRevision;
        builder.AddCamera("main",authored);binding=Scene.Bind(builder,"host");
        string S(string f)=>Path.Combine(shaders,f);
        renderer=new(new(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"))
        {MaterialPackage=MaterialShaderPackage.Load(S("material-default/package.json")),OverlayShaders=new(S("ui-overlay.vert.spv"),S("ui-overlay.frag.spv"))},null,null,gpuPresentation:true);
        try{presenter=renderer.CreateWindowPresenter(window.Handle);}catch{renderer.Dispose();binding.Dispose();throw;}
        var panel=ui.AddPanel("panel",UiRectTransform.Fixed(20,20,580,170),new(.015f,.025f,.04f,.95f));label=ui.AddImage("text",UiRectTransform.Fixed(12,10,556,150),Texture("準備中"),panel);
    }
    public void FixedUpdate(GameHostStep step)
    {
        if(step.Tick!=Tick+1||step.DeltaTime.Raw!=Fix64.Scale/64)throw new Exception("HOST_GAME_TICK");
        if(epoch!=step.Epoch)epoch=step.Epoch; // Games with pointer capture cancel it here on a new epoch.
        int taps=step.Inputs.Count(i=>i.Actions["fire"].Pressed);
        Scene.Session.Step(impulses:taps==0?null:[new(2,P(0,taps,0),default)]);
        Score+=taps;Shots+=taps;Updates++;
    }
    public void Present(GameHostFrame f)
    {
        if(f.Tick!=Tick)throw new Exception("HOST_GAME_CLOCKS");
        if(f.Steps==0)ZeroFrames++;if(f.Steps>1)MultiFrames++;if(f.Paused)PausedFrames++;
        if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        Vector3 before=Camera.Position,lookBefore=Camera.Direction;Camera.Update(f.Input.Actions,test?.05f:(float)Math.Clamp(f.ElapsedSeconds,0,.1));if(before!=Camera.Position)MovementFrames++;
        if(test&&DisplayFrame is >=111 and <=118&&lookBefore==Camera.Direction)throw new Exception("MOUSE_LOOK_DID_NOT_ROTATE");
        var direction=Camera.Direction;var camera=new CameraLens(Far:100).Apply(authored,new(Camera.Position,direction,Vector3.Normalize(Vector3.UnitY-direction*Vector3.Dot(Vector3.UnitY,direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);
        Cameras.Add(Camera.Position+"/"+direction);binding.Synchronize();builder.SetCamera("main",camera);
        string status=$"G7 共通 Game Host / 固定更新64Hz\nSpace: 球を跳ね上げる / P: Pause\nF5: 保存 / F9: 復元 / F10: 終了\n右drag: 視点 / WASD・QE: 移動\nTick {Tick} / Score {Score} / 今回{f.Steps}更新\n{(f.Paused?"停止中":"実行中")} / 補間率{f.InterpolationAlpha:F2}";
        if(status!=lastLabel){ui.SetImage(label,Texture(status));lastLabel=status;}
        string state="{\"tick\":"+Tick+",\"score\":"+Score+"}",hash=Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(state)));
        var frame=builder.BuildFrame(new("game-host",hash,state,hash,hash,checked((int)Tick),1,1),"main",shadowEnabled:false);
        var presented=presenter.Present(frame.ToForwardFrameInput()with{Overlay=ui.Layout(window.Width,window.Height).Draw(new UiInteraction())},Capture is not null);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");
        Trace.Add($"{DisplayFrame}:{Tick}:{f.Steps}:{f.Paused}:{f.Epoch}:{Score}:{f.PendingInputFrames}:{f.DiscardedElapsedSeconds:R}");
        if(Capture is not null){Png.Write(Path.Combine(output,Capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);File.WriteAllBytes(Path.Combine(output,Capture+"-state.bin"),Save());}
    }
    private Texture2DAsset Texture(string s)=>text.GetOrCook(s,new(FontSize:18,Width:556,Height:150,Padding:0)).Texture;
    public byte[] Save()
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write("HOSTLAB1"u8);w.Write(Score);byte[] physics=Scene.Session.Save();w.Write(physics.Length);w.Write(physics);w.Flush();byte[] payload=s.ToArray();return [..payload,..SHA256.HashData(payload)];
    }
    public void Restore(byte[] bytes)
    {
        if(bytes.Length<49||bytes.Length>1_048_576||!bytes.AsSpan(0,8).SequenceEqual("HOSTLAB1"u8)||!SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length-32)))throw new Exception("HOST_LAB_SAVE");
        using var r=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-32,false));r.ReadBytes(8);int score=r.ReadInt32(),n=r.ReadInt32();if(score<0||n!=r.BaseStream.Length-r.BaseStream.Position)throw new Exception("HOST_LAB_SAVE");
        byte[] physics=r.ReadBytes(n);var candidate=CreateScene();candidate.Session.Restore(physics); // Validate every domain before publishing to the bound session.
        Scene.Session.Restore(physics);Score=score;
    }
    public void Dispose(){if(disposed)return;disposed=true;presenter.Dispose();renderer.Dispose();binding.Dispose();}
    public void WriteResult(bool exact,int failed,int pauses,int loads,int focusStops,int rateFrames)
    {
        var a=renderer.Resources();var b=presenter.Resources();if(a.Live!=0||a.AllocationBytes!=0||b.Live!=0||b.AllocationBytes!=0||b.NtHandlesOpened!=b.NtHandlesClosed)throw new Exception("RESOURCE_RETAINED");
        File.WriteAllBytes(Path.Combine(output,"final.bin"),Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',Trace));
        if(test&&(b.PresentCount!=180||Shots!=4||Score!=4||!exact||failed!=1||pauses!=2||loads!=1||focusStops!=1||rateFrames<1||ZeroFrames<20||MultiFrames<20||Cameras.Count<8||MovementFrames<6||Tick<100))throw new Exception($"HOST_SELF_TEST frames={b.PresentCount};shots={Shots};score={Score};zero={ZeroFrames};multi={MultiFrames};camera={Cameras.Count};moves={MovementFrames};tick={Tick};focus={focusStops}");
        using var s=File.Create(Path.Combine(output,"host.json"));using var w=new System.Text.Json.Utf8JsonWriter(s,new(){Indented=true});w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",b.PresentCount);w.WriteNumber("tick",Tick);w.WriteNumber("updates",Updates);w.WriteNumber("shots",Shots);w.WriteNumber("score",Score);w.WriteNumber("zeroStepFrames",ZeroFrames);w.WriteNumber("multipleStepFrames",MultiFrames);w.WriteNumber("pausedFrames",PausedFrames);w.WriteBoolean("restoredExactly",exact);w.WriteNumber("failedCandidates",failed);w.WriteNumber("focusStops",focusStops);w.WriteNumber("cappedFrames",rateFrames);w.WriteNumber("cameraCount",Cameras.Count);w.WriteNumber("movementFrames",MovementFrames);w.WriteNumber("rendererCreated",a.Created);w.WriteNumber("rendererDestroyed",a.Destroyed);w.WriteNumber("presenterCreated",b.Created);w.WriteNumber("presenterDestroyed",b.Destroyed);w.WriteNumber("handlesOpened",b.NtHandlesOpened);w.WriteNumber("handlesClosed",b.NtHandlesClosed);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
        Console.WriteLine($"GameHost: {b.PresentCount} Present / {Updates} updates; tick {Tick}; shots {Shots}; zero {ZeroFrames}; multi {MultiFrames}; renderer {a.Created}/{a.Destroyed}.");
    }
    private static PhysicsVector3 P(long x,long y,long z)=>new(x*Fix64.Scale,y*Fix64.Scale,z*Fix64.Scale);
    private static PrimitiveScene CreateScene()
    {
        PrimitiveSceneObject Body(int id,string name,PrimitiveAsset shape,Vector4 color,PhysicsVector3 p,bool fixedBody=false)=>new(new(Engine.Contracts.EntityId.Parse("00000000-0000-0000-0000-"+id.ToString("D12")),name,[]),shape,new(name,color,.05f,.45f,[255,255,255,255],new string('0',64),"HostLab"),p,isStatic:fixedBody);
        return PrimitiveScene.Create([
            Body(1,"box",PrimitiveFactory.Box("box",Fix64.FromInt64(1),Fix64.FromInt64(1),Fix64.FromInt64(1)),new(.92f,.22f,.07f,1),P(-2,3,0)),
            Body(2,"sphere",PrimitiveFactory.Sphere("sphere",Fix64.Parse("0.5")),new(.08f,.45f,.95f,1),P(0,3,0)),
            Body(3,"capsule",PrimitiveFactory.Capsule("capsule",Fix64.Parse("0.5"),Fix64.FromInt64(2)),new(.16f,.75f,.3f,1),P(2,3,0)),
            Body(4,"floor",PrimitiveFactory.Plane("floor",Fix64.FromInt64(12),Fix64.FromInt64(9)),new(.22f,.27f,.32f,1),default,true)
        ],new(P(0,-10,0),FrictionRaw:Fix64.Parse("0.5").Raw));
    }
}

