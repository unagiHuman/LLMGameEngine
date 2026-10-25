using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

internal sealed class TweenLabWorld
{
    public SceneGraph Graph { get; } = new();
    private readonly RenderSceneBuilder builder = new();
    private readonly Dictionary<string,RenderInstanceHandle> handles = new();
    private readonly TweenTransform from = new(new(-3,.6f,0),Quaternion.Identity,Vector3.One);
    private readonly TweenTransform to = new(new(3,.9f,0),Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI*.75f),new(1.3f,1.7f,.8f));
    private readonly ScalarAnimationCurve height = new([new(0,.5f,CurveInterpolation.CubicHermite,OutTangent:3),new(1,2.2f,CurveInterpolation.CubicHermite),new(2,.5f,InTangent:-3)]);
    public float CurveHeight { get; private set; }
    public TweenLabWorld()
    {
        Fix64 F(string n)=>Fix64.Parse(n);
        ForwardMaterial Material(string id,Vector4 color)=>new(id,color,0,.5f,[255,255,255,255],new string('0',64),"TweenLabWorld");
        void Add(string id,ForwardMesh mesh,Vector4 color,Matrix4x4 transform,string? parent=null)
        {
            Graph.Create(id,transform,parent);var geometry=builder.CreateGeometry(mesh);var material=builder.CreateMaterial(Material(id,color));
            handles.Add(id,builder.CreateInstance(id,geometry,material,Graph.Get(id).WorldTransform,(uint)handles.Count+1,false));
        }
        builder.AddCamera("main",ForwardCamera.Patch);
        Add("floor",PrimitiveFactory.Plane("floor",F("16"),F("16")).Mesh,new(.22f,.27f,.3f,1),Matrix4x4.Identity);
        Graph.Create("carrier",Matrix4x4.CreateTranslation(0,0,-1));
        Add("moving",PrimitiveFactory.Box("moving",F("1"),F("1"),F("1")).Mesh,new(.035f,.28f,.85f,1),from.ToMatrix(),"carrier");
        Add("rotating",PrimitiveFactory.Box("rotating",F("3"),F("0.25"),F("0.25")).Mesh,new(.1f,.65f,.25f,1),Matrix4x4.CreateTranslation(0,.3f,2));
        Add("curve",PrimitiveFactory.Sphere("curve",F("0.45")).Mesh,new(.9f,.32f,.045f,1),Matrix4x4.CreateTranslation(0,.5f,-2.5f));
    }
    public void Apply(TweenFrame frame)
    {
        TweenInterpolation.ApplyLocal(Graph,"moving",from,to,frame.Value);
        var q=TweenInterpolation.Rotation(Quaternion.Identity,Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI*.9f),frame.Value);
        Graph.SetLocalTransform("rotating",SceneTransform.Trs(new(0,.3f,2),q,Vector3.One));
        CurveHeight=height.Evaluate(frame.NormalizedTime*2);Graph.SetLocalTransform("curve",Matrix4x4.CreateTranslation(0,CurveHeight,-2.5f));
        foreach(var pair in handles)builder.SetTransform(pair.Value,Graph.Get(pair.Key).WorldTransform);
    }
    public RenderSceneFrame Frame(ForwardCamera camera,int tick)
    {
        builder.SetCamera("main",camera);string state="{\"tick\":"+tick+"}",hash=GameFormat.Hash(state);
        return builder.BuildFrame(new("tween-rigs",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);
    }
}
