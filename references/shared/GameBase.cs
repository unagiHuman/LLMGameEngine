using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Platform.Windows;

public record Shape(Vector3 Position,Vector3 Size,Vector4 Color,bool Sphere=false,Quaternion Rotation=default);
public abstract class GameBase : IMiniGame
{
    public long Tick {get;protected set;}
    public bool Won {get;protected set;}
    public bool Lost {get;protected set;}
    public int Score {get;protected set;}
    protected bool Previous;
    public abstract string Title {get;}
    public abstract string Help {get;}
    public abstract string Status {get;}
    public virtual Vector3 Target=>new(0,0,5);
    public virtual Vector3 Eye=>Target+new Vector3(8,9,-12);
    public abstract IEnumerable<Shape> Shapes();
    protected abstract void Update(int x,int z,bool edge,bool primary);
    protected abstract void ResetGame();
    protected abstract void Write(BinaryWriter w);
    protected abstract void Read(BinaryReader r);
    protected abstract void Extra(JsonObject s);
    public void Step(int moveX,int moveZ,bool primary,bool reset)
    {
        Tick++;
        if(reset) {ResetGame();Won=Lost=false;Score=0;Previous=primary;return;}
        if(!Won&&!Lost)Update(Math.Clamp(moveX,-1,1),Math.Clamp(moveZ,-1,1),primary&&!Previous,primary);
        Previous=primary;
    }
    public string Inspect()
    {
        var s=new JsonObject {["tick"]=Tick,["won"]=Won,["lost"]=Lost,["score"]=Score};
        Extra(s);return s.ToJsonString();
    }
    public byte[] Save()
    {
        using var m=new MemoryStream();using var w=new BinaryWriter(m);
        w.Write(Title);w.Write(Tick);w.Write(Won);w.Write(Lost);w.Write(Score);w.Write(Previous);Write(w);return m.ToArray();
    }
    public void Load(byte[] bytes)
    {
        // Validate on a detached candidate before replacing this instance's state.
        var candidate=(GameBase)MiniGameEntry.Create();
        candidate.ReadAll(bytes);
        ReadAll(candidate.Save());
    }
    private void ReadAll(byte[] bytes)
    {
        using var r=new BinaryReader(new MemoryStream(bytes));
        if(r.ReadString()!=Title)throw new Exception("SAVE_GAME");
        Tick=r.ReadInt64();Won=r.ReadBoolean();Lost=r.ReadBoolean();Score=r.ReadInt32();Previous=r.ReadBoolean();Read(r);
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("SAVE_TRAILING");
    }
    public void CapturePpm(string path)
    {
        string shaders=Environment.GetEnvironmentVariable("MINIGAME_SHADERS")??Path.Combine(AppContext.BaseDirectory,"shaders");
        using var view=new GameView(this,shaders,false);
        byte[] rgba=view.Draw(true);
        using var output=File.Create(path);output.Write(Encoding.ASCII.GetBytes("P6\n1920 1080\n255\n"));
        for(int i=0;i<rgba.Length;i+=4)output.Write(rgba,i,3);
    }
    public virtual void Dispose(){}
    protected static Shape Box(float x,float y,float z,float sx,float sy,float sz,Vector4 c)=>new(new(x,y,z),new(sx,sy,sz),c);
    protected static Shape Ball(float x,float y,float z,float radius,Vector4 c)=>new(new(x,y,z),new(radius*2),c,true);
    protected static readonly Vector4 Floor=new(.13f,.2f,.25f,1),Blue=new(.06f,.45f,.95f,1),Gold=new(1,.62f,.04f,1),Green=new(.12f,.7f,.3f,1),Red=new(.8f,.12f,.06f,1);
}
public sealed class GameView:IDisposable
{
    private readonly GameBase game;private readonly GameWindow window;private readonly InputActionMap input;
    private readonly ForwardRenderer renderer;private readonly ForwardWindowPresenter presenter;
    private readonly TextAssetCache text=new();
    public bool IsOpen=>window.IsOpen;
    public GameView(GameBase game,string shaders,bool visible)
    {
        this.game=game;
        input=new(new InputActionBinding[] {new("left",InputSource.Keyboard,"a"),new("right",InputSource.Keyboard,"d"),
            new("front",InputSource.Keyboard,"w"),new("back",InputSource.Keyboard,"s"),new("primary",InputSource.Keyboard,"space"),new("reset",InputSource.Keyboard,"r")});
        window=new(input,new(game.Title+" | "+game.Help,960,540,visible));
        string S(string f)=>Path.Combine(shaders,f);
        renderer=new(new(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"))
            {MaterialPackage=MaterialShaderPackage.Load(S("material-default/package.json")),OverlayShaders=new(S("ui-overlay.vert.spv"),S("ui-overlay.frag.spv"))},null,null,gpuPresentation:true);
        presenter=renderer.CreateWindowPresenter(window.Handle);
    }
    private int selected=1;
    public (int x,int z,bool primary,bool reset) Pump()
    {
        var keys=window.PumpEvents();
        if(game is BbqMarker)
            foreach(var p in window.TakePointerEvents())
                if(p.Kind==PointerEventKind.Down) selected=Enumerable.Range(0,3).MinBy(i=>{
                    var clip=Vector4.Transform(new Vector4((i-1)*1.2f,.15f,0,1),Camera().ViewProjection);
                    return Math.Abs(p.Position.X-(clip.X/clip.W*.5f+.5f)*window.Width);
                });
        int x=game is BbqMarker?selected-1:(keys["right"].Active?1:0)-(keys["left"].Active?1:0);
        return(x,(keys["front"].Active?1:0)-(keys["back"].Active?1:0),keys["primary"].Active||keys["primary"].Pressed,keys["reset"].Active||keys["reset"].Pressed);
    }
    private ForwardCamera Camera()
    {
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/4,1920f/1080,.1f,100);
        projection.M22=-projection.M22;
        return ForwardCamera.Create(game.Eye,game.Target,new(-4,12,-3),game.Target)with{
            Ambient=.5f,ViewProjection=Matrix4x4.CreateLookAt(game.Eye,game.Target,Vector3.UnitY)*projection};
    }
    public byte[] Draw(bool capture=false)
    {
        var builder=new RenderSceneBuilder();
        var camera=Camera();
        builder.AddCamera("main",camera);
        int n=0;
        foreach(var s in game.Shapes())
        {
            string id="shape"+n;
            var primitive=s.Sphere?PrimitiveFactory.Sphere(id,Fix64.Parse("0.5")):PrimitiveFactory.Box(id,Fix64.FromInt64(1),Fix64.FromInt64(1),Fix64.FromInt64(1));
            builder.AddMesh(primitive.Mesh);
            builder.AddOpaqueMaterial(id,s.Color);
            var rot=s.Rotation==default?Quaternion.Identity:s.Rotation;
            builder.AddInstance(id,primitive.Mesh.Id,id,Matrix4x4.CreateScale(s.Size)*Matrix4x4.CreateFromQuaternion(rot)*Matrix4x4.CreateTranslation(s.Position),(uint)++n,false);
        }
        var ui=new UiDocument();
        var panel=ui.AddPanel("panel",UiRectTransform.Fixed(12,12,936,134),new(.015f,.025f,.04f,.94f));
        string message=game.Title+"\n"+game.Help+"\n"+game.Status+(game.Won?"  CLEAR! R: restart":game.Lost?"  FAILED. R: retry":"");
        var texture=text.GetOrCook(message,new(FontSize:20,Width:910,Height:116,Padding:0)).Texture;
        ui.AddImage("text",UiRectTransform.Fixed(10,8,910,116),texture,panel);
        string state=game.Inspect(),hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        var frame=builder.BuildFrame(new("minigame",hash,state,hash,hash,checked((int)game.Tick),1,1),"main",shadowEnabled:false);
        if(window.Width>0&&window.Height>0)
        {
            presenter.Resize((uint)window.Width,(uint)window.Height);
            presenter.Present(frame.ToForwardFrameInput()with{Overlay=ui.Layout(window.Width,window.Height).Draw(new UiInteraction())},capture);
        }
        return capture?presenter.CaptureDiagnosticRgba():[];
    }
    public void Dispose()
    {
        presenter.Dispose();renderer.Dispose();window.Dispose();
        var r=renderer.Resources();var p=presenter.Resources();
        if(r.Live!=0||p.Live!=0||r.AllocationBytes!=0||p.AllocationBytes!=0)throw new Exception("GPU_RESOURCE_LEAK");
    }
}
// Marker avoids routing pointer selection into movement games.
public interface BbqMarker{}


