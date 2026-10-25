using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public sealed record RenderGrassBatch(string MeshId,string MaterialId);
public sealed record RenderGrassRoot(uint Id,int Xmm,int Ymm,int Zmm,int HeightMm,int Orientation,bool Active)
{ public uint Variation {get;init;} }

/// <summary>Owned seeded GPU placement. Four batches: ordinary base/detail, retained base/detail.
/// Heights and the authored path centre line are input data; no CPU plant table is uploaded.</summary>
public sealed class RenderGrassPopulation
{
    public const int ParameterBytes=384;
    private readonly RenderGrassBatch[] batches;
    private readonly int[] path;
    public TerrainHeightfield Terrain {get;}
    public uint Seed {get;}
    public int Version {get;}
    public int Columns {get;} public int SpacingMm {get;} public int CenterXmm {get;} public int CenterZmm {get;}
    public int MinimumHeightMm {get;} public int HeightVariationMm {get;} public int PathHalfWidthMm {get;}
    public int Capacity=>Columns*Columns*(Version>=3?2:1);
    public int ReservedIds=>Version==1?1024:Version>=3?0x02000000:Capacity;
    public RenderGrassBatch[] Batches=>batches.ToArray();
    public int[] PathCentersXmm=>path.ToArray();
    public long GpuBytes=>ParameterBytes+(long)(Terrain.Width*Terrain.Depth+Terrain.Depth)*4+Capacity*32L+Capacity*8L*160+8*20;
    public string CanonicalJson {get;} public string Sha256 {get;}
    public static bool IsMaterial(ShaderProgram p)=>p.EntryPoint.StartsWith(RenderGrassWind.MaterialEntryPoint("indirect_"),StringComparison.Ordinal);
    private static readonly string IdentityVertexHash=MaterialShaderAuthoring.Vertex().IrSha256;
    public static bool IsIdentityVertex(ShaderProgram p)=>p.IrSha256==IdentityVertexHash;
    public RenderGrassPopulation(TerrainHeightfield terrain,uint seed,int columns,int spacingMm,int centerXmm,int centerZmm,
        int minimumHeightMm,int heightVariationMm,IReadOnlyList<int> pathCentersXmm,int pathHalfWidthMm,IReadOnlyList<RenderGrassBatch> groups)
        :this(terrain,seed,columns,spacingMm,centerXmm,centerZmm,minimumHeightMm,heightVariationMm,pathCentersXmm,pathHalfWidthMm,groups,1) {}
    public RenderGrassPopulation(TerrainHeightfield terrain,uint seed,int columns,int spacingMm,int centerXmm,int centerZmm,
        int minimumHeightMm,int heightVariationMm,IReadOnlyList<int> pathCentersXmm,int pathHalfWidthMm,IReadOnlyList<RenderGrassBatch> groups,int version)
    {
        ArgumentNullException.ThrowIfNull(terrain);ArgumentNullException.ThrowIfNull(pathCentersXmm);ArgumentNullException.ThrowIfNull(groups);
        if(version is <1 or >6||columns<1||columns>(version==1?32:version==2?56:96)||spacingMm is <500 or >32000||version>=3&&(spacingMm>8000||centerXmm!=0||centerZmm!=0)||Math.Abs((long)centerXmm)>1000000||Math.Abs((long)centerZmm)>1000000
            ||minimumHeightMm is <100 or >30000||heightVariationMm is <0 or >10000||minimumHeightMm+heightVariationMm>40000
            ||pathHalfWidthMm is <0 or >32000||pathCentersXmm.Count!=terrain.Depth||groups.Count!=4)
            throw new RenderContractException("GRASS_POPULATION_DOMAIN");
        // Leave the entire maximally scaled/bent plant outside the fade before a window slot enters/exits.
        long maximumPlantHeight=minimumHeightMm+(long)heightVariationMm;
        if(version>=3&&(maximumPlantHeight*(version>=4?2287:1105)+spacingMm*1000L>columns*(long)spacingMm*(version>=4?7500:9000)/96
            ||(version>=4?Math.Max(maximumPlantHeight*1210,3880000):maximumPlantHeight*2100)+spacingMm*4000L>columns*(long)spacingMm*250))throw new RenderContractException("GRASS_POPULATION_WINDOW_MARGIN");
        path=pathCentersXmm.ToArray();batches=groups.ToArray();
        if(path.Any(x=>Math.Abs((long)x)>1000000)||path.Zip(path.Skip(1)).Any(p=>Math.Abs((long)p.First-p.Second)>100000)
            ||batches.Any(b=>b is null||string.IsNullOrEmpty(b.MeshId)||string.IsNullOrEmpty(b.MaterialId))||batches.Distinct().Count()!=4)
            throw new RenderContractException("GRASS_POPULATION_DOMAIN");
        // Portable signed 32-bit arithmetic, including floor division, without optional GPU int64.
        for(int z=0;z<terrain.Depth;z++)for(int x=0;x<terrain.Width;x++){
            int h=terrain.Knot(x,z);if(Math.Abs((long)h)>40000||x>0&&Math.Abs((long)h-terrain.Knot(x-1,z))>10000||z>0&&Math.Abs((long)h-terrain.Knot(x,z-1))>10000)throw new RenderContractException("GRASS_POPULATION_TERRAIN");
        }
        Version=version;Terrain=terrain;Seed=seed;Columns=columns;SpacingMm=spacingMm;CenterXmm=centerXmm;CenterZmm=centerZmm;
        MinimumHeightMm=minimumHeightMm;HeightVariationMm=heightVariationMm;PathHalfWidthMm=pathHalfWidthMm;
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream)){
            w.WriteStartObject();w.WriteNumber("version",version);w.WriteString("terrain",Convert.ToBase64String(terrain.Save()));w.WriteNumber("seed",seed);
            w.WriteNumber("columns",columns);w.WriteNumber("spacingMm",spacingMm);w.WriteNumber("centerXmm",centerXmm);w.WriteNumber("centerZmm",centerZmm);
            w.WriteNumber("minimumHeightMm",minimumHeightMm);w.WriteNumber("heightVariationMm",heightVariationMm);w.WriteNumber("pathHalfWidthMm",pathHalfWidthMm);
            w.WriteStartArray("pathCentersXmm");foreach(int x in path)w.WriteNumberValue(x);w.WriteEndArray();w.WriteStartArray("batches");foreach(var b in batches){w.WriteStartObject();w.WriteString("meshId",b.MeshId);w.WriteString("materialId",b.MaterialId);w.WriteEndObject();}w.WriteEndArray();w.WriteEndObject();
        }
        CanonicalJson=Encoding.UTF8.GetString(stream.ToArray());Sha256=Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }
    public static RenderGrassPopulation Parse(string json)
    {
        if(Encoding.UTF8.GetByteCount(json)>131072)throw new RenderContractException("GRASS_POPULATION_JSON");
        using var d=JsonDocument.Parse(json);var r=d.RootElement;
        string[] names=["version","terrain","seed","columns","spacingMm","centerXmm","centerZmm","minimumHeightMm","heightVariationMm","pathHalfWidthMm","pathCentersXmm","batches"];
        if(r.EnumerateObject().Count()!=names.Length||r.EnumerateObject().Any(p=>!names.Contains(p.Name))||r.GetProperty("version").GetInt32() is <1 or >6)throw new RenderContractException("GRASS_POPULATION_JSON");
        var groups=r.GetProperty("batches").EnumerateArray().Select(b=>{if(b.EnumerateObject().Count()!=2)throw new RenderContractException("GRASS_POPULATION_JSON");return new RenderGrassBatch(b.GetProperty("meshId").GetString()!,b.GetProperty("materialId").GetString()!);}).ToArray();
        return new(TerrainHeightfield.Load(r.GetProperty("terrain").GetBytesFromBase64()),r.GetProperty("seed").GetUInt32(),r.GetProperty("columns").GetInt32(),r.GetProperty("spacingMm").GetInt32(),r.GetProperty("centerXmm").GetInt32(),r.GetProperty("centerZmm").GetInt32(),r.GetProperty("minimumHeightMm").GetInt32(),r.GetProperty("heightVariationMm").GetInt32(),r.GetProperty("pathCentersXmm").EnumerateArray().Select(x=>x.GetInt32()).ToArray(),r.GetProperty("pathHalfWidthMm").GetInt32(),groups,r.GetProperty("version").GetInt32());
    }
    public int[] GroundData(){var h=new int[Terrain.Width*Terrain.Depth+Terrain.Depth];for(int z=0;z<Terrain.Depth;z++)for(int x=0;x<Terrain.Width;x++)h[z*Terrain.Width+x]=Terrain.Knot(x,z);path.CopyTo(h,Terrain.Width*Terrain.Depth);return h;}
    public RenderGrassRoot[] ReferenceRoots()=>ReferenceRoots(Vector3.Zero);
    public RenderGrassRoot[] ReferenceRoots(Vector3 eye)
    {
        if(Version>=3)return WindowRoots(eye);
        var result=new RenderGrassRoot[Capacity];for(int n=0;n<Capacity;n++){
            uint id=(uint)n+1,h=VegetationPlacement.Hash(Seed^id),b=VegetationPlacement.Hash(h);
            int x=CenterXmm+(2*(n%Columns)+1-Columns)*SpacingMm/2+(int)(h%(uint)(SpacingMm/2))-SpacingMm/4;
            int z=CenterZmm+(2*(n/Columns)+1-Columns)*SpacingMm/2+(int)(b%(uint)(SpacingMm/2))-SpacingMm/4;
            bool active=Terrain.Contains(x,z,500);int y=0;
            if(active){int iz=Math.Min((z-Terrain.OriginZmm)/Terrain.SpacingMm,Terrain.Depth-2),tz=z-Terrain.OriginZmm-iz*Terrain.SpacingMm;
                int center=path[iz]+(path[iz+1]-path[iz])*tz/Terrain.SpacingMm;active=Terrain.Walkable(x,z,600)&&(PathHalfWidthMm==0||Math.Abs(x-center)>PathHalfWidthMm);y=Terrain.HeightMm(x,z);}
            result[n]=new(id,x,y,z,MinimumHeightMm+(int)(VegetationPlacement.Hash(b)%(uint)(HeightVariationMm+1)),(int)(VegetationPlacement.Hash(b^Seed)&15),active);
        }return result;
    }
    public void Validate(ForwardScene scene)
    {
        if(Version>=3&&(!float.IsFinite(scene.Camera.Eye.X)||!float.IsFinite(scene.Camera.Eye.Z)||Math.Abs(scene.Camera.Eye.X)>1000000||Math.Abs(scene.Camera.Eye.Z)>1000000))throw new RenderContractException("GRASS_POPULATION_CAMERA");
        int reserved=ReservedIds;
        if(scene.GpuGrassWindTick is null||scene.Instances.Any(i=>i.GpuGrassWind)||scene.Instances.Any(i=>i.ObjectId>0x10000000&&i.ObjectId<=0x10000000+reserved||i.ObjectId>0x20000000&&i.ObjectId<=0x20000000+reserved))throw new RenderContractException("GRASS_POPULATION_SCOPE");
        foreach(var b in batches){var mesh=scene.Meshes.SingleOrDefault(m=>m.Id==b.MeshId);var material=scene.Materials.SingleOrDefault(m=>m.Id==b.MaterialId);
            if(mesh is null||material is null||material.ProgramBinding is null||material.Blend!=ForwardMaterialBlend.Opaque)throw new RenderContractException("GRASS_POPULATION_BINDING");
            foreach(var vertex in Version==1?mesh.Indices.Select(index=>mesh.Vertices[index]):mesh.Vertices){var v=vertex.Position;float x=MathF.Abs(v.X)+.15f*v.Y*v.Y,z=MathF.Abs(v.Z)+.06f*v.Y*v.Y;if(x*x+z*z>.36f)throw new RenderContractException("GRASS_POPULATION_WIND_BOUNDS");}
            var probe=new ForwardInstance(3000,Array.IndexOf(scene.Meshes,mesh),Array.IndexOf(scene.Materials,material),Matrix4x4.Identity,true,"gpu-grass-bounds"){GpuGrassWind=true};
            RenderGrassWind.Validate(scene with{GpuGrassPopulation=null,Instances=[probe]});
        }
    }
    public byte[] Parameters(ForwardScene scene,Matrix4x4 light,uint[] indexCounts,bool cull=true)
    {
        var bytes=new byte[ParameterBytes];var f=MemoryMarshal.Cast<byte,float>(bytes.AsSpan());var u=MemoryMarshal.Cast<byte,uint>(bytes.AsSpan());var ints=MemoryMarshal.Cast<byte,int>(bytes.AsSpan());
        static void Matrix(Span<float> p,int i,Matrix4x4 m){float[] a=[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];a.CopyTo(p[i..]);}
        Matrix(f,0,scene.Camera.ViewProjection);Matrix(f,16,light);f[32]=scene.Camera.Eye.X;f[33]=scene.Camera.Eye.Y;f[34]=scene.Camera.Eye.Z;u[35]=cull?1u:0;
        u[36]=(uint)Columns;u[37]=Seed;ints[38]=SpacingMm;ints[39]=CenterXmm;ints[40]=CenterZmm;ints[41]=MinimumHeightMm;ints[42]=HeightVariationMm;u[43]=(uint)Capacity;
        ints[44]=Terrain.Width;ints[45]=Terrain.Depth;ints[46]=Terrain.OriginXmm;ints[47]=Terrain.OriginZmm;ints[48]=Terrain.SpacingMm;ints[49]=PathHalfWidthMm;
        if(Version>=3){u[50]=(uint)Version;float unit=Columns*SpacingMm*.001f/32;float[] bands=Version>=4?[8*unit,12*unit,12*unit,13.5f*unit,48*unit,56*unit,(20f/3)*unit,12*unit]:[6*unit,10*unit,10*unit,13*unit,48*unit,56*unit,8*unit,12*unit];bands.CopyTo(f[72..]);}
        if(Version>=4){float unit=Columns*SpacingMm*.001f/32;f[51]=(100f/3)*unit;f[72]=6*unit;f[73]=(28f/3)*unit;}
        for(int n=0;n<4;n++){var m=scene.Materials.Single(m=>m.Id==batches[n].MaterialId);var c=m.BaseColorLinear;f[52+n*4]=c.X;f[53+n*4]=c.Y;f[54+n*4]=c.Z;f[55+n*4]=c.W;u[68+n]=indexCounts[n];f[80+n*4]=m.Metallic;f[81+n*4]=m.Roughness;f[82+n*4]=m.BaseTexture?.Sampler.FilterCode??0;f[83+n*4]=m.BaseTexture?.Sampler.AddressCode??0;}
        return bytes;
    }

    // V3 uses integer world-cell keys. Window slots never participate in plant identity or variation.
    public static int FloorCell(int value,int spacing)=>value>=0?value/spacing:-checked((-value+spacing-1)/spacing);
    private static uint CellHash(int x,int z,uint seed)=>VegetationPlacement.Hash(unchecked((uint)x)*0x9e3779b9u^unchecked((uint)z)*0x85ebca6bu^seed);
    private static int Noise(int x,int z,uint seed)
    {
        int ix=FloorCell(x,8000),iz=FloorCell(z,8000),tx=x-ix*8000,tz=z-iz*8000;
        int a=(int)(CellHash(ix,iz,seed)&255),b=(int)(CellHash(ix+1,iz,seed)&255),c=(int)(CellHash(ix,iz+1,seed)&255),d=(int)(CellHash(ix+1,iz+1,seed)&255);
        int u=a+(b-a)*tx/8000,v=c+(d-c)*tx/8000;return u+(v-u)*tz/8000;
    }
    private RenderGrassRoot[] WindowRoots(Vector3 eye)
    {
        if(!float.IsFinite(eye.X)||!float.IsFinite(eye.Z)||Math.Abs(eye.X)>1000000||Math.Abs(eye.Z)>1000000)throw new RenderContractException("GRASS_POPULATION_CAMERA");
        var result=new RenderGrassRoot[Capacity];
        for(int n=0;n<Capacity;n++){
            int band=n/(Columns*Columns),local=n%(Columns*Columns),s=SpacingMm*(band==0?1:4);
            int cx=(int)MathF.Floor(eye.X/(s*.001f))-Columns/2+local%Columns,cz=(int)MathF.Floor(eye.Z/(s*.001f))-Columns/2+local/Columns;
            uint h=CellHash(cx,cz,Seed),b=VegetationPlacement.Hash(h);
            int x=cx*s+s/40+(int)(h%(uint)(s-s/20)),z=cz*s+s/40+(int)(b%(uint)(s-s/20));
            int ix=cx-FloorCell(Terrain.OriginXmm,s),iz=cz-FloorCell(Terrain.OriginZmm,s);
            uint id=ix is >=0 and <4096&&iz is >=0 and <4096?(uint)(band*0x01000000+iz*4096+ix+1):0;
            int density=Noise(x,z,Seed^0x9173),tall=Noise(x,z,Seed^0xa713),dry=Noise(x,z,Seed^0xc371),edge=Version>=4?800:1400,y=0,region=0;
            bool active=Terrain.Contains(x,z,500);
            if(active){int row=Math.Min((z-Terrain.OriginZmm)/Terrain.SpacingMm,Terrain.Depth-2),tz=z-Terrain.OriginZmm-row*Terrain.SpacingMm;
                int center=path[row]+(path[row+1]-path[row])*tz/Terrain.SpacingMm;
                if(PathHalfWidthMm!=0)edge=Math.Clamp(Math.Abs(x-center)-PathHalfWidthMm+(Noise(x,z,Seed^0x5631)-128)*(Version>=4?5:12),0,Version>=4?800:1400);
                if(Version>=5)region=RenderGrassRegion.DrynessPermille(Terrain,x,z);
                active=Terrain.Walkable(x,z,600)&&(int)(VegetationPlacement.Hash(b)&255)<(Version>=4?218+density*38/255:80+density*3/4)*edge/(Version>=4?800:1400)*(Version>=5?1000-region*9/10:1000)/1000;y=Terrain.HeightMm(x,z);
            }
            int height=(MinimumHeightMm+(int)(VegetationPlacement.Hash(b)%(uint)(HeightVariationMm+1)))*(550+tall*3)/1000;
            height=height*(Version>=4?800+edge*200/800:450+edge*550/1400)/1000;
            if(Version>=5){height=height*(1000-region*7/10)/1000;dry=Math.Max(dry*2/5,region*255/1000);}
            uint variation=(uint)((Version>=4?700:500)+(VegetationPlacement.Hash(h^0x7713)&1023)*(Version>=4?700:900)/1023)|(uint)dry<<16;
            result[n]=new(id,x,y,z,height,(int)(VegetationPlacement.Hash(b^Seed)&63),active){Variation=variation};
        }return result;
    }
}
