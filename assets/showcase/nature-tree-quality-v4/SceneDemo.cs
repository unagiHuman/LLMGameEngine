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
            Builder.AddMaterial(new ForwardMaterial(name,grass?new(.16f,.30f,.030f,1):new(.052f,.125f,.088f,1),0,.88f,[255,255,255,255],Terrain.Sha256,"owned nested foliage"){ProgramBinding=SurfaceRecipe.FoliageBinding(grass,detail,retained)});
        }
        Builder.AddMaterial(new ForwardMaterial("bark",new(.22f,.195f,.165f,1),0,.95f,[255,255,255,255],Terrain.Sha256,"owned bark"){ProgramBinding=new("bark")});
        for(int variant=0;variant<3;variant++){
            string suffix=variant==0?"":"-v"+variant;
            Builder.AddMesh(PineMeshV3.Canopy("pine-coarse"+suffix,false,(uint)(0x31517+variant*131)));
            Builder.AddMesh(PineMeshV3.Canopy("pine-detail"+suffix,true,(uint)(0x31517+variant*131)));
        }
        // Palette is chosen independently per tree, without modifying its population record.
        for(int color=1;color<3;color++)foreach(bool detail in new[]{false,true}){
            string name=(detail?"pine-detail-p":"pine-p")+color;
            float value=.88f+.11f*color, hue=(color-1)*.05f;
            var tint=new Vector4(.052f*value*(1+hue),.125f*value,.088f*value*(1-hue),1);
            Builder.AddMaterial(new ForwardMaterial(name,tint,0,.88f,[255,255,255,255],Terrain.Sha256,"seeded individual crown palette"){ProgramBinding=SurfaceRecipe.FoliageBinding(false,detail)});
        }
        Builder.AddMesh(PineMeshV3.Trunk("trunk"));
        Builder.AddMesh(VegetationMeshBuilder.GrassClump("grass-coarse",[0],0x8a371,true));Builder.AddMesh(VegetationMeshBuilder.GrassClump("grass-detail",[1],0x8a371,true));
        Builder.AddMesh(VegetationMeshBuilder.GrassMeadowCover("grass-far",0));Builder.AddMesh(VegetationMeshBuilder.GrassMeadow("grass-far-detail",1));
        foreach(var plant in Trees){
            var matrix=TreeTransform(plant,0);int variant=(int)(VegetationPlacement.Hash(plant.Id)%3);string suffix=variant==0?"":"-v"+variant;
            int color=(int)(VegetationPlacement.Hash(plant.Id^0x45a19u)%3);string palette=color==0?"":"-p"+color;
            Builder.AddInstance("tree-"+plant.Id,"pine-coarse"+suffix,"pine"+palette,matrix,2000+plant.Id,true);
            Builder.AddInstance("tree-detail-"+plant.Id,"pine-detail"+suffix,"pine-detail"+palette,matrix,4000+plant.Id,true);
            Builder.AddInstance("trunk-"+plant.Id,"trunk","bark",matrix,1000+plant.Id,true);
        }
        LodGroups=groups.ToArray();Builder.AddCamera("main",Camera(new(-12,10,8),.45f,-.16f,16f/9));
        Web=new(GpuScene(Frame(new(-12,10,8),.45f,-.16f,16f/9,0).ToForwardFrameInput().Scene,0),Plan,SurfaceRecipe.SceneId);
    }
    // Root remains fixed. Population v6 IDs, positions, heights and yaw are not rewritten.
    public static Matrix4x4 TreeTransform(VegetationPlant plant,long tick){
        uint h=VegetationPlacement.Hash(plant.Id^0x6a931u);
        float girth=.91f+.18f*(h&255)/255f, height=.94f+.12f*((h>>8)&255)/255f;
        float tiltX=(((h>>16)&255)/255f-.5f)*.10472f, tiltZ=(((h>>24)&255)/255f-.5f)*.10472f;
        return Matrix4x4.CreateScale(girth,height,girth)*Matrix4x4.CreateRotationX(tiltX)*Matrix4x4.CreateRotationZ(tiltZ)*VegetationPlacement.WindTransform(plant,tick);
    }
    public RenderLighting LightValues(long tick,RenderLighting? basis=null)=>basis??SurfaceRecipe.Lights();
    public void SetLightBasis(RenderLighting lighting){if(lighting.ToJson()!=SurfaceRecipe.Lights().ToJson())throw new RenderContractException("NATURE_FIXED_SUN");}
    public RenderSceneFrame Frame(Vector3 eye,float yaw,float pitch,float aspect,long tick)
    {if(tick!=windTick){
        foreach(var plant in Trees){var matrix=TreeTransform(plant,tick);Builder.SetTransform("tree-"+plant.Id,matrix);Builder.SetTransform("tree-detail-"+plant.Id,matrix);Builder.SetTransform("trunk-"+plant.Id,matrix);}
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

/// <summary>Author-owned pine prototype. Seeded main limbs carry six tapered, drooping twig sprays.
/// One extra limb per layer fades; packed UVs carry a constant layer tag for simple author AO.</summary>
public static class PineMeshV3
{
    public static ForwardMesh Canopy(string id,bool detail,uint seed)
    {
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        void Twig(Vector3 anchor,Vector3 end,Vector3 across,Vector3 normal,int layer,float bend){
            if(!detail){
                // Retained LOD uses a twisted two-triangle card; near-only detail keeps the central bend.
                uint i=(uint)vertices.Count;
                vertices.Add(new(anchor-across*.65f,normal,new(layer*2,0)));
                vertices.Add(new(anchor+across*.65f,normal,new(layer*2+1,0)));
                vertices.Add(new(end+across*.72f+Vector3.UnitY*bend,normal,new(layer*2+1,1)));
                vertices.Add(new(end-across*.72f-Vector3.UnitY*bend,normal,new(layer*2,1)));
                indices.AddRange([i,i+1,i+2,i,i+2,i+3]);
                return;
            }
            // Two connected facets bend the short spray; the end narrows instead of a long pointed blade.
            var middle=Vector3.Lerp(anchor,end,.52f)+Vector3.UnitY*bend;
            uint first=(uint)vertices.Count;
            vertices.Add(new(anchor-across*.65f,normal,new(layer*2,0)));
            vertices.Add(new(anchor+across*.65f,normal,new(layer*2+1,0)));
            vertices.Add(new(middle-across,normal,new(layer*2,.52f)));
            vertices.Add(new(middle+across,normal,new(layer*2+1,.52f)));
            vertices.Add(new(end-across*.55f,normal,new(layer*2,1)));
            vertices.Add(new(end+across*.55f,normal,new(layer*2+1,1)));
            indices.AddRange([first,first+1,first+3,first,first+3,first+2,first+2,first+3,first+5,first+2,first+5,first+4]);
        }
        for(int layer=0;layer<9;layer++){
            uint h=VegetationPlacement.Hash(seed^(uint)(layer+1));
            float y=.22f+layer*.085f+((h&255)/255f-.5f)*.060f;
            float radius=.245f*(1-y)/.78f*(.89f+.21f*((h>>8)&255)/255f);
            int count=detail?1:4+(int)((h>>16)%3);
            for(int branch=0;branch<count;branch++){
                uint b=VegetationPlacement.Hash(h^(uint)(branch+1+ (detail?128:0)));
                float angle=branch*MathF.Tau/count+layer*2.399963f+((b&255)/255f-.5f)*.85f+(detail?.38f:0);
                var radial=new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));var side=new Vector3(-radial.Z,0,radial.X);
                float length=radius*(.82f+.34f*((b>>8)&255)/255f)*(detail?.82f:1);
                float offset=(((b>>20)&255)/255f-.5f)*.115f*(1-y)/.78f;
                var root=radial*.012f+Vector3.UnitY*(y+.035f+offset);
                var tip=radial*length+Vector3.UnitY*(y-.060f+offset+((b>>24)&255)/255f*.084f);
                // Six independently seeded twig sprays grow from the curved main limb.
                // Their attachment advances outwards and their span tapers towards the tip.
                for(int twig=0;twig<6;twig++){
                    uint t=VegetationPlacement.Hash(b^(uint)(twig+0x721));
                    float along=.12f+twig*.13f, sign=(twig%2==0?-1f:1f);
                    var anchor=Vector3.Lerp(root,tip,along)+Vector3.UnitY*(length*.10f*MathF.Sin(along*MathF.PI));
                    float span=length*(.48f-along*.20f)*(.86f+.28f*(t&255)/255f);
                    float forward=length*(.10f+.08f*((t>>8)&255)/255f);
                    float drop=length*(.26f+along*.22f)*(.8f+.4f*((t>>16)&255)/255f);
                    var end=anchor+side*(sign*span)+radial*forward-Vector3.UnitY*drop;
                    var across=Vector3.Normalize(radial+side*(sign*.25f))*length*(.36f-along*.09f);
                    var n=Vector3.Normalize(Vector3.UnitY*.78f+radial*.17f+side*(sign*.20f));
                    Twig(anchor,end,across,n,layer,length*(.045f+.025f*((t>>24)&255)/255f));
                }
            }
            // Persistent interior clusters conceal the trunk intermittently at every whorl.
            if(!detail)for(int k=0;k<8;k++){
                uint q=VegetationPlacement.Hash(h^(uint)(0x912+k));
                float a=k*MathF.Tau/8+layer*.73f+((q&255)/255f-.5f)*.38f;
                var radial=new Vector3(MathF.Cos(a),0,MathF.Sin(a));var side=new Vector3(-radial.Z,0,radial.X);
                float span=MathF.Max(.026f,radius*(.72f+.15f*((q>>8)&255)/255f));
                var anchor=Vector3.UnitY*MathF.Min(.985f,y+.050f)+radial*.008f;
                var end=Vector3.UnitY*MathF.Max(.065f,y-.068f)+radial*span;
                Twig(anchor,end,side*span*.80f,Vector3.Normalize(Vector3.UnitY*.75f+radial*.40f),layer,span*.08f);
            }
        }
        // Short, tapered clusters wrap the leader; no detail-only disappearing apex.
        if(!detail){
            for(int ring=0;ring<3;ring++)for(int k=0;k<5;k++){
                float y=.88f+ring*.035f,a=k*MathF.Tau/5+ring*.7f;
                var radial=new Vector3(MathF.Cos(a),0,MathF.Sin(a));var side=new Vector3(-radial.Z,0,radial.X);
                float span=.044f-ring*.012f;
                Twig(Vector3.UnitY*(y+.025f),radial*span+Vector3.UnitY*y,side*span*.55f,Vector3.Normalize(Vector3.UnitY*.9f+radial*.3f),8,span*.10f);
            }
        }
        return Mesh(id,vertices,indices);
    }
    public static ForwardMesh Trunk(string id)
    {
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        float[] heights=[0,.025f,.12f,.42f,.72f,.98f],radii=[.037f,.026f,.021f,.015f,.008f,.0015f];
        for(int ring=0;ring<heights.Length;ring++)for(int side=0;side<=10;side++){
            uint h=VegetationPlacement.Hash((uint)(side%10)+0x3917u);
            float angle=(side%10)*MathF.Tau/10+MathF.Sin(ring*1.7f)*.035f;
            float flare=ring==0?1.02f+.27f*(h&255)/255f:1+(.5f-(h&255)/255f)*.14f;
            var n=new Vector3(MathF.Cos(angle),ring<2?.24f:.035f,MathF.Sin(angle));
            var ridge=Vector3.Normalize(n+new Vector3(-n.Z,0,n.X)*(((h>>8)&255)/255f-.5f)*.23f);
            vertices.Add(new(new(n.X*radii[ring]*flare,heights[ring],n.Z*radii[ring]*flare),ridge,new(side/10f,heights[ring])));
        }
        for(uint ring=0;ring<5;ring++)for(uint side=0;side<10;side++){
            uint a=ring*11+side;indices.AddRange([a,a+11,a+12,a,a+12,a+1]);
        }
        return Mesh(id,vertices,indices);
    }
    private static ForwardMesh Mesh(string id,List<ForwardVertex> vertices,List<uint> indices)
    {
        var v=vertices.ToArray();var i=indices.ToArray();
        // Bake a fixed dyadic grid after procedural construction. CoreCLR/AOT vector arithmetic can
        // differ by one ULP; those differences must not create different owned assets or cutout edges.
        for(int k=0;k<v.Length;k++){
            var p=v[k].Position;float radius=MathF.Sqrt(p.X*p.X+p.Z*p.Z);
            if(radius>.298f){float scale=.298f/radius;p.X*=scale;p.Z*=scale;}
            v[k].Position=new(MathF.Round(p.X*8192)/8192,MathF.Round(p.Y*8192)/8192,MathF.Round(p.Z*8192)/8192);
            int nx=(int)MathF.Round(v[k].Normal.X*4096),ny=(int)MathF.Round(v[k].Normal.Y*4096),nz=(int)MathF.Round(v[k].Normal.Z*4096);
            double length=Math.Sqrt((double)nx*nx+(double)ny*ny+(double)nz*nz);
            v[k].Normal=new((float)(nx/length),(float)(ny/length),(float)(nz/length));
        }
        byte[] bytes=[..System.Runtime.InteropServices.MemoryMarshal.AsBytes(v.AsSpan()),..System.Runtime.InteropServices.MemoryMarshal.AsBytes(i.AsSpan())];
        return new(id,v,i,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),"PineMeshV3 author-owned seed mesh");
    }
}
