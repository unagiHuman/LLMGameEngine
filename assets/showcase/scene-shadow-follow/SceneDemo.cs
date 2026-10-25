using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;

namespace Samples.ShadowFollow;

/// <summary>Public C# example: opaque occluders, overlapping straight-alpha panes and an additive pane.</summary>
public sealed class SceneDemo
{
    public RenderAuthoringPlan Plan {get;}=SurfaceRecipe.Plan();
    private RenderLighting? lightBasis;
    public void SetLightBasis(RenderLighting basis){lightBasis=basis;}
    public RenderLighting LightValues(long tick)=>lightBasis??SurfaceRecipe.Lights();
    public bool FollowShadows {get;set;}
    public RenderDirectionalShadow? ShadowValues {get;private set;}
    public bool ForceDetail {get;set;}=true;
    public bool LocalLights {get;set;}=true;
    public bool CastShadows {get;set;}=true;
    public bool Polished {get;set;}=true;
    public ForwardFrameInput Input(RenderSceneFrame frame)=>frame.ToForwardFrameInput();
    public SceneGraph Graph {get;}=new();
    public RenderSceneBuilder Builder {get;}=new();
    public RenderWebScene Web {get;}
    public int CascadeBoundary {get;set;}
    public bool ShowTransparency {get;set;}=true;
    public bool ShowAdditive {get;set;}=true;
    private static readonly string Hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
    public SceneDemo()
    {
        PrimitiveAsset[] shapes=[PrimitiveFactory.Box("box",F(2),F(2),F(2)),PrimitiveFactory.Sphere("sphere",F(1),24,12),
            PrimitiveFactory.Capsule("capsule",F(.7),F(3),24,6),PrimitiveFactory.Plane("floor",F(24),F(24)),PrimitiveFactory.Plane("pane",F(4),F(3))];
        foreach(var shape in shapes)Builder.AddMesh(shape.Mesh);
        Vector4[] colors=[new(.85f,.19f,.08f,1),new(.06f,.43f,.8f,1),new(.2f,.65f,.22f,1),new(.28f,.32f,.38f,1)];
        Vector3[] places=[new(-1,4,3.4f),new(0,1,0),new(3,1.5f,0),Vector3.Zero];
        Graph.Create("group",Matrix4x4.Identity);
        for(int i=0;i<4;i++)
        {
            string id=shapes[i].Id;Graph.Create(id,Matrix4x4.CreateTranslation(places[i]),"group");
            Builder.AddMaterial(new ForwardMaterial(id+"-material",colors[i],i==1?.85f:0,.35f,[255,255,255,255],Hash,"SurfaceRecipe"){ProgramBinding=SurfaceRecipe.Binding()});
            Builder.AddInstance(id,id,id+"-material",Graph.Get(id).WorldTransform,(uint)i+1,true);
        }
        Builder.AddTexture("coverage",new Texture2DAsset(2,2,[255,32,16,255,16,64,255,64,16,255,64,64,255,192,16,255],filter:TextureFilter.Linear));
        Builder.AddTransparentMaterial("red",new(.9f,.06f,.02f,.45f));
        Builder.AddTransparentMaterial("cyan",new(.02f,.65f,.9f,.55f),textureId:"coverage");
        Builder.AddTransparentMaterial("glow",new(1,.32f,.02f,.6f),additive:true);
        string[] names=["red","cyan","glow"];Vector3[] panes=[new(-.8f,2,2.1f),new(.4f,2,.5f),new(1.8f,2,2.8f)];
        for(int i=0;i<3;i++)
        {
            var world=Matrix4x4.CreateRotationX(MathF.PI/2)*Matrix4x4.CreateTranslation(panes[i]);Graph.Create(names[i],world,"group");
            Builder.AddInstance(names[i],"pane",names[i],Graph.Get(names[i]).WorldTransform,(uint)i+5,false);
        }
        Builder.AddCamera("main",Camera(new(6,4,8),-.55f,-.3f,16f/9));
        foreach(var id in names)Builder.SetMaterial(id,new ForwardMaterial(id,id=="red"?new(.9f,.06f,.02f,.45f):id=="cyan"?new(.02f,.65f,.9f,.55f):new(1,.32f,.02f,.6f),0,.5f,[255,255,255,255],Hash,"AlphaBinding"){Blend=id=="glow"?ForwardMaterialBlend.AlphaAdditive:ForwardMaterialBlend.AlphaBlend,ProgramBinding=SurfaceRecipe.AlphaBinding()});
        Web=new(Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene,Plan,SurfaceRecipe.SceneId);
    }
    private static Fix64 F(double value)=>Fix64.FromRaw((long)(value*Fix64.Scale));
    public RenderSceneFrame Frame(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {
        if(!float.IsFinite(aspect)||aspect is <.05f or >20)throw new ArgumentException("SCENE_ASPECT");
        Graph.SetLocalTransform("red",Matrix4x4.CreateRotationX(MathF.PI/2)*Matrix4x4.CreateTranslation(-.8f,2,CascadeBoundary==1?2.5f:CascadeBoundary==2?1:2.1f));
        Graph.SetLocalTransform("box",Matrix4x4.CreateTranslation(-1,4+(tick%128)/256f,3.4f));
        foreach(string id in new[]{"box","sphere","capsule","floor","red","cyan","glow"})Builder.SetTransform(id,Graph.Get(id).WorldTransform);
        Builder.SetMaterialValues("red",new(.9f,.06f,.02f,ShowTransparency ? .45f : 0),0,.5f);
        Builder.SetMaterialValues("cyan",new(.02f,.65f,.9f,ShowTransparency ? .55f : 0),0,.5f);
        Builder.SetMaterialValues("glow",new(1,.32f,.02f,ShowTransparency && ShowAdditive ? .6f : 0),0,.5f);
        foreach(var id in new[]{"box","sphere","capsule","floor"})Builder.SetCastShadow(id,CastShadows);
        Builder.SetCamera("main",Camera(eye,yaw,pitch,aspect));
        var result=Builder.BuildFrame(new("scene-transparency",Hash,"{}",Hash,Hash,checked((int)tick),1,1),"main",shadowEnabled:true,directionalShadowSelectionCamera:FollowShadows?null:SurfaceRecipe.SelectionCamera());
        if(!FollowShadows)return result;
        var camera=result.Camera with{ViewDirection=-result.Camera.ViewDirection};
        result=result.WithCamera(camera);ShadowValues=SurfaceRecipe.Shadow().Refit(camera,16);
        return result.WithDirectionalShadowValues(ShadowValues);
    }
    public string Capture(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {var scene=Frame(eye,yaw,pitch,aspect,tick).ToForwardFrameInput().Scene;if(FollowShadows)Web.Update(scene,ShadowValues!);else Web.Update(scene);return Web.FrameJson;}
    public static ForwardCamera Camera(Vector3 eye,float yaw,float pitch,float aspect)
    {
        var direction=new Vector3(MathF.Sin(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),-MathF.Cos(yaw)*MathF.Cos(pitch));
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,aspect,.1f,120);projection.M22=-projection.M22;
        return ForwardCamera.Game with{ViewProjection=Matrix4x4.CreateLookAt(eye,eye+direction,Vector3.UnitY)*projection,Eye=eye,ViewDirection=direction,Ambient=.24f,LightIntensity=2,Exposure=1};
    }
}
