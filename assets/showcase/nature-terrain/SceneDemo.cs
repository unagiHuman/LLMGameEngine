using System.Numerics;
using Engine.Rendering;
namespace Samples.BrowserSurface;
public sealed class SceneDemo
{
    private static readonly string EmptyHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
    public TerrainHeightfield Terrain {get;}=SurfaceRecipe.Terrain();
    public RenderSceneBuilder Builder {get;}=new();
    public RenderAuthoringPlan Plan {get;}=SurfaceRecipe.Plan();
    public RenderWebScene Web {get;}
    public bool CastShadows {get;set;}=true;public bool Polished {get;set;}=true;public bool LocalLights {get;set;}=true;public bool ForceDetail {get;set;}
    public bool CrossfadeLod {get;set;} public long LodTimestampMicroseconds {get;set;}
    public RenderSceneLodState LodState {get;}=new();public RenderSceneLodCrossfadeState CrossfadeState {get;}=new();
    public RenderSceneLodGroup[] LodGroups {get;}
    public SceneDemo()
    {
        var groups=new List<RenderSceneLodGroup>();
        Builder.AddMaterial(new ForwardMaterial("ground",Vector4.One,0,.92f,[255,255,255,255],Terrain.Sha256,"N0 owned procedural ground layers"){ProgramBinding=SurfaceRecipe.Binding()});
        for(int z=0;z<4;z++)for(int x=0;x<4;x++){
            string id=$"patch-{x}-{z}";Builder.AddMesh(TerrainMeshBuilder.Patch(Terrain,id,x*16,z*16,16));Builder.AddMesh(TerrainMeshBuilder.Patch(Terrain,id+"-coarse",x*16,z*16,16,1));
            Builder.AddInstance(id,id,"ground",Matrix4x4.Identity,(uint)(1+z*4+x),false);groups.Add(new(id,[id,id+"-coarse"],[115],5));
        }
        LodGroups=groups.ToArray();Builder.AddCamera("main",Camera(new(-12,10,8),.45f,-.16f,16f/9));
        Web=new(Input(Frame(new(-12,10,8),.45f,-.16f,16f/9,0)).Scene,Plan);
    }
    public RenderLighting LightValues(long tick,RenderLighting? basis=null)=>basis??SurfaceRecipe.Lights();
    public void SetLightBasis(RenderLighting lighting){if(lighting.ToJson()!=SurfaceRecipe.Lights().ToJson())throw new RenderContractException("NATURE_FIXED_SUN");}
    public RenderSceneFrame Frame(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {Builder.SetCamera("main",Camera(eye,yaw,pitch,aspect));return Builder.BuildFrame(new("nature-terrain",Terrain.Sha256,"{}",EmptyHash,Terrain.Sha256,checked((int)tick),1,1),"main",shadowEnabled:false);}
    public ForwardFrameInput Input(RenderSceneFrame frame)
    {
        var input=frame.ToForwardFrameInput();if(ForceDetail)return input;
        // Instance transforms are identity (world-space mesh); calculate patch-centre distance explicitly.
        var scene=input.Scene;var eye=scene.Camera.Eye;
        var instances=scene.Instances.Select(i=>{
            int ordinal=(int)i.ObjectId-1,x=ordinal%4,z=ordinal/4;float cx=-96+x*64,cz=-96+z*64;
            bool walkingPatch=eye.X>=cx-36&&eye.X<=cx+36&&eye.Z>=cz-36&&eye.Z<=cz+36;
            string id=$"patch-{x}-{z}";bool coarse=!walkingPatch&&Vector2.Distance(new(eye.X,eye.Z),new(cx,cz))>115;
            return i with{MeshIndex=Array.FindIndex(scene.Meshes,m=>m.Id==id+(coarse?"-coarse":""))};
        }).ToArray();return input with{Scene=scene with{Instances=instances}};
    }
    public string Capture(Vector3 eye,float yaw,float pitch,float aspect,long tick){Web.Update(Input(Frame(eye,yaw,pitch,aspect,tick)).Scene);return Web.FrameJson;}
    private static ForwardCamera Camera(Vector3 eye,float yaw,float pitch,float aspect)
    {
        var d=new Vector3(MathF.Sin(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),-MathF.Cos(yaw)*MathF.Cos(pitch));var p=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,aspect,.1f,650);p.M22=-p.M22;
        return ForwardCamera.Game with{ViewProjection=Matrix4x4.CreateLookAt(eye,eye+d,Vector3.UnitY)*p,Eye=eye,ViewDirection=-d,DirectionToLight=SurfaceRecipe.Sun().DirectionToLight,Ambient=.24f,LightIntensity=3,Exposure=1};
    }
}
