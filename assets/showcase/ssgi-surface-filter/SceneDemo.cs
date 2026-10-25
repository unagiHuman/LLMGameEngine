using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;

namespace Samples.BrowserSurface;

/// <summary>The same SceneGraph, PrimitiveFactory and RenderSceneBuilder feed Windows and WebGPU.</summary>
public sealed class SceneDemo
{
    public SceneGraph Graph { get; } = new();
    public RenderSceneBuilder Builder { get; } = new();
    public RenderWebScene Web { get; }
    public bool CastShadows {get;set;}=true;
    public bool Polished {get;set;}=true;
    public bool LocalLights {get;set;}=true;
    public bool AnimateLights {get;set;}
    public bool ForceDetail {get;set;}
    private RenderLighting? lightBasis;
    public void SetLightBasis(RenderLighting lighting){ArgumentNullException.ThrowIfNull(lighting);lightBasis=lighting;}
    public RenderSceneLodGroup[] LodGroups {get;}=[new("sphere",["sphere","sphere-medium","sphere-low"],[15,25],1f)];
    public RenderSceneLodState LodState {get;}=new();
    public RenderSceneLodCrossfadeState CrossfadeState {get;}=new();
    public bool CrossfadeLod {get;set;}=true;
    public long LodTimestampMicroseconds {get;set;}
    public RenderLighting LightValues(long tick,RenderLighting? basis=null)
    {
        Graph.SetLocalTransform("fill-node",Matrix4x4.CreateTranslation(AnimateLights?(tick%128)/64f:0,0,0));
        Graph.SetLocalTransform("spot-node",Matrix4x4.Identity);
        return RenderSceneLight.Resolve((basis??lightBasis??SurfaceRecipe.Lights()).Lights.Select(l=>new RenderSceneLight(l,
            l.Id=="fill"?Graph.Get("fill-node").WorldTransform:l.Id=="spot"?Graph.Get("spot-node").WorldTransform:Matrix4x4.Identity,
            l.Type==RenderLightType.Directional||LocalLights)));
    }
    public RenderAuthoringPlan Plan {get;}=SurfaceRecipe.Plan();
    private static readonly string Hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
    public SceneDemo()
    {
        PrimitiveAsset[] shapes=[PrimitiveFactory.Box("box",F(2),F(2),F(2)),PrimitiveFactory.Sphere("sphere",F(1),24,12),
            PrimitiveFactory.Capsule("capsule",F(.7),F(3),24,6),PrimitiveFactory.Plane("floor",F(24),F(24)),
            PrimitiveFactory.Sphere("emitter",F(SurfaceRecipe.EmitterRadius),24,12),PrimitiveFactory.Box("offscreen-wall",F(SurfaceRecipe.WallSize.X),F(SurfaceRecipe.WallSize.Y),F(SurfaceRecipe.WallSize.Z))];
        Vector4[] colors=[new(.85f,.19f,.08f,1),new(.06f,.43f,.8f,1),new(.2f,.65f,.22f,1),new(.28f,.32f,.38f,1),Vector4.One,new(.22f,.25f,.3f,1)];
        Vector3[] places=[new(-3,1,0),new(0,1,0),new(3,1.5f,0),Vector3.Zero,SurfaceRecipe.EmitterCenter,SurfaceRecipe.WallCenter];
        Builder.AddTexture("checker",new Texture2DAsset(2,2,[230,230,230,255,90,120,155,255,90,120,155,255,230,230,230,255],filter:TextureFilter.Linear,address:TextureAddress.Repeat,generateMips:true));
        Graph.Create("group",Matrix4x4.Identity);
        Graph.Create("fill-node",Matrix4x4.Identity,"group");Graph.Create("spot-node",Matrix4x4.Identity,"group");
        for(int i=0;i<shapes.Length;i++)
        {
            string id=shapes[i].Id;Graph.Create(id,Matrix4x4.CreateTranslation(places[i]),"group");
            Builder.AddMesh(i==4?SurfaceRecipe.EmitterMesh():i==5?SurfaceRecipe.WallMesh():shapes[i].Mesh).AddMaterial(new ForwardMaterial(id+"-material",colors[i],i==1?.85f:0,.35f,[255,255,255,255],Hash,"SurfaceRecipe")
                {ProgramBinding=i==4?new MaterialProgramBinding("emitter",textures:new Dictionary<string,Texture2DAsset>{{"normalMap",SurfaceRecipe.NormalMap()}}):SurfaceRecipe.Binding()},i==3?"checker":null);
            Builder.AddInstance(id,id,id+"-material",Graph.Get(id).WorldTransform,(uint)i+1,i<3||i==5);
        }
        Builder.AddMesh(PrimitiveFactory.Sphere("sphere-medium",F(1),12,6).Mesh)
            .AddMesh(PrimitiveFactory.Sphere("sphere-low",F(1),6,3).Mesh);
        Builder.AddCamera("main",Camera(new(6,4,8),-.55f,-.3f,16f/9));
        Web=new(Input(Frame(new(6,4,8),-.55f,-.3f,16f/9,0)),Plan,SurfaceRecipe.SceneId);
    }
    private static Fix64 F(double value)=>Fix64.FromRaw((long)(value*Fix64.Scale));
    public RenderSceneFrame Frame(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {
        if(!float.IsFinite(aspect)||aspect is <.05f or >20)throw new ArgumentException("SCENE_ASPECT");
        // A child transform is evaluated through the existing hierarchy, not reconstructed in JS.
        Graph.SetLocalTransform("box",Matrix4x4.CreateTranslation(-3,1+(tick%128)/256f,0));
        foreach(string id in new[]{"box","sphere","capsule","floor","emitter","offscreen-wall"}){Builder.SetTransform(id,Graph.Get(id).WorldTransform);Builder.SetCastShadow(id,CastShadows&&id!="floor"&&id!="box"&&id!="emitter");}
        Builder.SetCamera("main",Camera(eye,yaw,pitch,aspect));
        Builder.SetMaterialValues("sphere-material",new(.06f,.43f,.8f,1),Polished?.85f:0,Polished?.18f:.95f);
        var frame=Builder.BuildFrame(new("browser-surface",Hash,"{}",Hash,Hash,checked((int)tick),1,1),"main",shadowEnabled:false);
        return frame;
    }
    public ForwardFrameInput Input(RenderSceneFrame frame)
    {var input=frame.ToForwardFrameInput();var scene=input.Scene with{LodCrossfadeEnabled=true};return input with{Scene=ForceDetail?scene:CrossfadeLod?CrossfadeState.Apply(scene,LodGroups,LodTimestampMicroseconds):LodState.Apply(scene,LodGroups)};}
    public string Capture(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {Web.Update(Input(Frame(eye,yaw,pitch,aspect,tick)));return Web.FrameJson;}
    private static ForwardCamera Camera(Vector3 eye,float yaw,float pitch,float aspect)
    {
        var direction=new Vector3(MathF.Sin(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),-MathF.Cos(yaw)*MathF.Cos(pitch));
        var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,aspect,.1f,120);projection.M22=-projection.M22;
        return ForwardCamera.Game with{ViewProjection=Matrix4x4.CreateLookAt(eye,eye+direction,Vector3.UnitY)*projection,Eye=eye,ViewDirection=-direction,DirectionToLight=SurfaceRecipe.Sun().DirectionToLight,Ambient=.18f,LightIntensity=3,Exposure=1};
    }
}

/// <summary>Immutable CPU side of one complete Cook generation. GPU preparation belongs to the host.</summary>
public sealed class SceneReloadCandidate
{
    public string Root {get;}
    public string Generation {get;}
    public RenderAuthoringPlan Plan {get;}
    public RenderSceneDocument Document {get;}
    private readonly ForwardScene source;
    private readonly byte[] pipeline;
    public byte[] PipelinePayload()=>pipeline.ToArray();
    private SceneReloadCandidate(string root,string generation,RenderAuthoringPlan plan,RenderSceneDocument document,byte[] pipeline)
    {Root=root;Generation=generation;Plan=plan;Document=document;source=document.ToForwardScene();this.pipeline=pipeline;}
    public static SceneReloadCandidate Load(string directory)
    {
        string root=Path.GetFullPath(directory);
        string receiptPath=Path.Combine(root,"reload.json");if(new FileInfo(receiptPath).Length>1_048_576)throw new Exception("RELOAD_BOUNDS");
        using var receipt=System.Text.Json.JsonDocument.Parse(File.ReadAllText(receiptPath));
        var r=receipt.RootElement;
        if(r.GetProperty("schemaVersion").GetInt32()!=1||r.GetProperty("contract").GetString()!="game-render-reload-v1")throw new Exception("RELOAD_SCHEMA");
        var entries=r.GetProperty("files").EnumerateArray().ToArray();
        if(entries.Length is <4 or >512)throw new Exception("RELOAD_BOUNDS");
        var lines=new List<string>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var owned=new Dictionary<string,byte[]>(StringComparer.Ordinal);long total=0;
        foreach(var entry in entries)
        {
            string name=entry.GetProperty("path").GetString()!;
            if(string.IsNullOrEmpty(name)||name.Contains('\\')||name.Split('/').Any(p=>p is "" or "." or "..")||!names.Add(name))throw new Exception("RELOAD_PATH");
            string path=Path.GetFullPath(Path.Combine(root,name));
            if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("RELOAD_PATH");
            for(string? part=path;part is not null&&part.Length>=root.Length;part=Path.GetDirectoryName(part))if((File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new Exception("RELOAD_PATH");
            long length=entry.GetProperty("bytes").GetInt64();total=checked(total+length);
            if(length<0||total>128L*1024*1024||new FileInfo(path).Length!=length)throw new Exception("RELOAD_BOUNDS");
            byte[] bytes=File.ReadAllBytes(path);string hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
            if(hash!=entry.GetProperty("sha256").GetString())throw new Exception("RELOAD_HASH");
            lines.Add($"{name}|{length}|{hash}");
            if(name is "plan.json" or "scene.json" or "native/surface.dpv")owned.Add(name,bytes);
        }
        if(!new[]{"plan.json","scene.json","packet.json","native/surface.dpv","web/plan/authoring.manifest.json"}.All(names.Contains))throw new Exception("RELOAD_FILES");
        string generation=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",lines))));
        if(generation!=r.GetProperty("generation").GetString())throw new Exception("RELOAD_GENERATION");
        var plan=RenderAuthoringPlanJson.Parse(System.Text.Encoding.UTF8.GetString(owned["plan.json"]));var document=RenderSceneDocumentJson.Parse(System.Text.Encoding.UTF8.GetString(owned["scene.json"]));
        if(plan.Sha256!=r.GetProperty("planSha256").GetString()||document.Sha256!=r.GetProperty("sceneSha256").GetString())throw new Exception("RELOAD_DOCUMENT_HASH");
        if(!document.Check(plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute)throw new Exception("RELOAD_SCENE");
        return new(root,generation,plan,document,owned["native/surface.dpv"]);
    }
    public ForwardFrameInput Frame(ForwardFrameInput live,long tick,bool shadows=true,bool polished=true)
    {
        var instances=source.Instances.Select(i=>i with{World=i.SourceEntityId=="box"?i.World*Matrix4x4.CreateTranslation(0,(tick%128)/256f,0):i.World,CastShadow=i.CastShadow&&shadows}).ToArray();
        var selected=live.Scene.Instances.Single(i=>i.SourceEntityId=="sphere");
        string mesh=live.Scene.Meshes[selected.MeshIndex].Id;int meshIndex=Array.FindIndex(source.Meshes,m=>m.Id==mesh);
        RenderLodCrossfade? fade=null;
        if(selected.LodCrossfade is{} f){int previous=Array.FindIndex(source.Meshes,m=>m.Id==live.Scene.Meshes[f.PreviousMeshIndex].Id);if(previous<0)throw new Exception("RELOAD_LOD_MESH");fade=f with{PreviousMeshIndex=previous};}
        if(source.LodCrossfadeEnabled!=live.Scene.LodCrossfadeEnabled)throw new Exception("RELOAD_LOD_CAPABILITY");
        if(meshIndex>=0)instances=instances.Select(i=>i.SourceEntityId=="sphere"?i with{MeshIndex=meshIndex,LodCrossfade=fade}:i).ToArray();
        var materials=source.Materials.Select(m=>m.Id=="sphere-material"&&!polished?m with{Metallic=0,Roughness=.95f}:m).ToArray();
        instances=instances.Select(i=>i with{MotionIdentity=live.Scene.Instances.FirstOrDefault(j=>j.ObjectId==i.ObjectId&&j.SourceEntityId==i.SourceEntityId)?.MotionIdentity??i.MotionIdentity}).ToArray();
        return live with{Scene=source with{Camera=live.Scene.Camera,Instances=instances,Materials=materials}};
    }
}
