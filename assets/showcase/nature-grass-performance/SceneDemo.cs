using System.Numerics;
using Engine.Rendering;
namespace Samples.BrowserSurface;
public sealed class SceneDemo
{
    private static readonly string EmptyHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
    public TerrainHeightfield Terrain {get;}=SurfaceRecipe.Terrain();
    public VegetationPlant[] Trees {get;}=TreesOn(SurfaceRecipe.Terrain());
    public RenderGrassPopulation Population {get;}=PopulationOn(SurfaceRecipe.Terrain());
    public static RenderGrassPopulation PopulationOn(TerrainHeightfield t)=>new(t,0x47121,96,500,0,0,700,700,Enumerable.Range(0,t.Depth).Select(z=>(int)Math.Round(-12000-Math.Sin((t.OriginZmm+z*t.SpacingMm)*.000055)*9000)).ToArray(),2600,[new("grass-coarse","grass"),new("grass-detail","grass-detail"),new("grass-far","grass-retained"),new("grass-far-detail","grass-detail-retained")],6);
    public static VegetationPlant[] TreesOn(TerrainHeightfield t)=>VegetationPlacement.Scatter(t,0x2c1791,8,24000,0,0,9500,6000,ExcludePath);
    private static bool ExcludePath(int x,int z)=>Math.Abs(x*.001+12+Math.Sin(z*.000055)*9)>3.6;
    private long windTick=-1;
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
            Builder.AddInstance(id,id,"ground",Matrix4x4.Identity,(uint)(1+z*4+x),true);groups.Add(new(id,[id,id+"-coarse"],[115],5));
        }
        foreach(string name in new[]{"pine","pine-detail","grass","grass-detail","grass-retained","grass-detail-retained"}){
            bool grass=name.StartsWith("grass"),detail=name.Contains("detail"),retained=name.Contains("retained");
            Builder.AddMaterial(new ForwardMaterial(name,grass?new(.16f,.30f,.030f,1):new(.10f,.21f,.045f,1),0,.88f,[255,255,255,255],Terrain.Sha256,"owned nested foliage"){ProgramBinding=SurfaceRecipe.FoliageBinding(grass,detail,retained)});
        }
        Builder.AddMaterial(new ForwardMaterial("bark",new(.19f,.105f,.045f,1),0,.95f,[255,255,255,255],Terrain.Sha256,"owned bark"){ProgramBinding=new("bark")});
        Builder.AddMesh(VegetationMeshBuilder.CardSubset("pine-coarse",5,[0,3],.27f,.15f));Builder.AddMesh(VegetationMeshBuilder.CardSubset("pine-detail",5,[1,2,4],.27f,.15f));Builder.AddMesh(VegetationMeshBuilder.Trunk("trunk"));
        Builder.AddMesh(VegetationMeshBuilder.GrassClump("grass-coarse",[0],0x8a371,true));Builder.AddMesh(VegetationMeshBuilder.GrassClump("grass-detail",[1],0x8a371,true));
        Builder.AddMesh(VegetationMeshBuilder.GrassMeadowCover("grass-far",0));Builder.AddMesh(VegetationMeshBuilder.GrassMeadow("grass-far-detail",1));
        foreach(var plant in Trees){var matrix=VegetationPlacement.WindTransform(plant,0);Builder.AddInstance("tree-"+plant.Id,"pine-coarse","pine",matrix,2000+plant.Id,true);Builder.AddInstance("tree-detail-"+plant.Id,"pine-detail","pine-detail",matrix,4000+plant.Id,true);Builder.AddInstance("trunk-"+plant.Id,"trunk","bark",matrix,1000+plant.Id,true);}
        LodGroups=groups.ToArray();Builder.AddCamera("main",Camera(new(-12,10,8),.45f,-.16f,16f/9));
        Web=new(GpuScene(Frame(new(-12,10,8),.45f,-.16f,16f/9,0).ToForwardFrameInput().Scene,0),Plan,SurfaceRecipe.SceneId);
    }
    public RenderLighting LightValues(long tick,RenderLighting? basis=null)=>basis??SurfaceRecipe.Lights();
    public void SetLightBasis(RenderLighting lighting){if(lighting.ToJson()!=SurfaceRecipe.Lights().ToJson())throw new RenderContractException("NATURE_FIXED_SUN");}
    public RenderSceneFrame Frame(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {if(tick!=windTick){
        foreach(var plant in Trees){var matrix=VegetationPlacement.WindTransform(plant,tick);Builder.SetTransform("tree-"+plant.Id,matrix);Builder.SetTransform("tree-detail-"+plant.Id,matrix);Builder.SetTransform("trunk-"+plant.Id,matrix);}
        windTick=tick;
    }Builder.SetCamera("main",Camera(eye,yaw,pitch,aspect));return Builder.BuildFrame(new("nature-vegetation",Terrain.Sha256,"{}",EmptyHash,Terrain.Sha256,checked((int)tick),1,1),"main",shadowEnabled:true);}
    public ForwardFrameInput Input(RenderSceneFrame frame)
    {
        var input=frame.ToForwardFrameInput();input=input with{Scene=GpuScene(input.Scene,frame.Binding.Tick),Instanced=true};if(ForceDetail)return input;
        // Instance transforms are identity (world-space mesh); calculate patch-centre distance explicitly.
        var scene=input.Scene;var eye=scene.Camera.Eye;
        var instances=scene.Instances.Select(i=>{
            if(i.ObjectId>=1000)return i;
            int ordinal=(int)i.ObjectId-1,x=ordinal%4,z=ordinal/4;float cx=-96+x*64,cz=-96+z*64;
            bool walkingPatch=eye.X>=cx-36&&eye.X<=cx+36&&eye.Z>=cz-36&&eye.Z<=cz+36;
            string id=$"patch-{x}-{z}";bool coarse=!walkingPatch&&Vector2.Distance(new(eye.X,eye.Z),new(cx,cz))>115;
            return i with{MeshIndex=Array.FindIndex(scene.Meshes,m=>m.Id==id+(coarse?"-coarse":""))};
        }).Where(i=>{
            if(i.ObjectId<3000)return true;
            // Cull only beyond the complete fade plus a conservative horizontal radius of every wind/card vertex.
            float distance=Vector2.Distance(new(eye.X,eye.Z),new(i.World.M41,i.World.M43));
            float radius=MathF.Sqrt(i.World.M11*i.World.M11+i.World.M13*i.World.M13)*.6f;
            if(i.ObjectId<4000)return distance<=(i.ObjectId%4==0?90:64)+radius;
            if(i.ObjectId<5000)return distance<=108+radius;
            return distance<=34+radius;
        }).ToArray();return input with{Scene=scene with{Instances=instances}};
    }
    private ForwardScene GpuScene(ForwardScene scene,long tick)=>scene with{GpuGrassWindTick=tick,GpuGrassPopulation=Population,Instances=scene.Instances.OrderBy(i=>i.MaterialIndex).ThenBy(i=>i.MeshIndex).ThenBy(i=>i.ObjectId).ToArray()};
    public string Capture(Vector3 eye,float yaw,float pitch,float aspect,long tick){Web.Update(Input(Frame(eye,yaw,pitch,aspect,tick)).Scene);return Web.FrameJson;}
    private static ForwardCamera Camera(Vector3 eye,float yaw,float pitch,float aspect)
    {
        var d=new Vector3(MathF.Sin(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),-MathF.Cos(yaw)*MathF.Cos(pitch));var p=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,aspect,.1f,650);p.M22=-p.M22;
        return ForwardCamera.Game with{ViewProjection=Matrix4x4.CreateLookAt(eye,eye+d,Vector3.UnitY)*p,Eye=eye,ViewDirection=-d,DirectionToLight=SurfaceRecipe.Sun().DirectionToLight,Ambient=.24f,LightIntensity=3,Exposure=1};
    }
}
