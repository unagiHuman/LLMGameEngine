using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
namespace Engine.Rendering;

/// <summary>Owned unit-height prototype meshes. Shared across seeded plant instances.</summary>
public static class VegetationMeshBuilder
{
    public static ForwardMesh Cards(string id,int planes,float halfWidth,float bottom=0)
    {
        if(planes is <1 or >8||!float.IsFinite(halfWidth)||halfWidth is <=0 or >1||!float.IsFinite(bottom)||bottom is <0 or >=1)
            throw new RenderContractException("VEGETATION_MESH_RANGE");
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        for(int k=0;k<planes;k++){
            float angle=k*MathF.PI/planes;var right=new Vector3(MathF.Cos(angle),0,MathF.Sin(angle))*halfWidth;
            var normal=Vector3.Normalize(Vector3.Cross(right,Vector3.UnitY));uint first=(uint)vertices.Count;
            vertices.Add(new(-right+Vector3.UnitY*bottom,normal,new(0,0)));vertices.Add(new(right+Vector3.UnitY*bottom,normal,new(1,0)));
            vertices.Add(new(right+Vector3.UnitY,normal,new(1,1)));vertices.Add(new(-right+Vector3.UnitY,normal,new(0,1)));
            indices.AddRange([first,first+1,first+2,first,first+2,first+3]);
        }
        return Mesh(id,vertices.ToArray(),indices.ToArray());
    }
    public static ForwardMesh Trunk(string id)
    {
        var cube=ForwardGeometry.Cube(id);return Mesh(id,cube.Vertices.Select(v=>v with{Position=new(v.Position.X*.013f,(v.Position.Y+1)*.39f,v.Position.Z*.013f)}).ToArray(),cube.Indices);
    }
    /// <summary>Five tapered blades per selected plane, four curved segments per blade, plus explicit
    /// unused bounds corners enclosing maximum GPU bending. No CPU vertex updates are needed.</summary>
    public static ForwardMesh GrassBlades(string id,ReadOnlySpan<int> selected)
    {
        if(selected.Length is <1 or >3||selected.ToArray().Distinct().Count()!=selected.Length||selected.ToArray().Any(i=>i<0||i>2))throw new RenderContractException("GRASS_BLADE_PLANES");
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        foreach(int plane in selected){float angle=plane*MathF.PI/3;var right=new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));var normal=Vector3.Normalize(Vector3.Cross(right,Vector3.UnitY));
            for(int blade=0;blade<5;blade++){uint first=(uint)vertices.Count;float center=(blade-2)*.17f,height=.72f+.28f*((blade*7+plane*3)%5)/4;
                for(int segment=0;segment<=4;segment++){float y=segment/4f,width=.023f*(1-y)+.001f;foreach(int side in new[]{-1,1})vertices.Add(new(right*(center+side*width)+Vector3.UnitY*(y*height),normal,new((blade+(side+1)*.5f)/5,y)));}
                for(uint s=0;s<4;s++){uint a=first+s*2;indices.AddRange([a,a+1,a+3,a,a+3,a+2]);}
            }
        }
        vertices.Add(new(new(-.65f,0,-.65f),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(.65f,1,.65f),Vector3.UnitY,Vector2.One));
        return Mesh(id,vertices.ToArray(),indices.ToArray());
    }
    /// <summary>Deterministic disjoint 16-blade groups. Owned baked mesh, with radial roots,
    /// curved tapered leaves and their analytic rest normals. Bounds include maximum v1 wind.</summary>
    public static ForwardMesh GrassClump(string id,ReadOnlySpan<int> selected,uint seed=0x8a371)=>GrassClump(id,selected,seed,false);
    public static ForwardMesh GrassClump(string id,ReadOnlySpan<int> selected,uint seed,bool wideBase)
    {
        if(selected.Length is <1 or >3||selected.ToArray().Distinct().Count()!=selected.Length||selected.ToArray().Any(i=>i<0||i>2))throw new RenderContractException("GRASS_BLADE_PLANES");
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        foreach(int group in selected)for(int blade=0;blade<16;blade++){
            uint h=VegetationPlacement.Hash(seed^(uint)(group*16+blade+1));
            float Unit(int shift)=>((h>>shift)&255)/255f;
            float angle=Unit(0)*MathF.Tau;var right=new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));
            var forward=new Vector3(-right.Z,0,right.X);float radius=.025f+.075f*Unit(8);
            float rootAngle=Unit(16)*MathF.Tau;var origin=new Vector3(MathF.Cos(rootAngle),0,MathF.Sin(rootAngle))*radius;
            float height=.48f+.52f*Unit(24),lean=.15f+.13f*Unit(8),width=(wideBase&&group==0?.016f:.009f)+.009f*Unit(16);uint first=(uint)vertices.Count;
            for(int segment=0;segment<=4;segment++){
                float t=segment/4f;var center=origin+Vector3.UnitY*(t*height)+forward*(lean*t*t);
                var normal=Vector3.Normalize(Vector3.Cross(right,Vector3.UnitY*height+forward*(2*lean*t)));
                float half=width*(1-t)*(.85f+.6f*t)+.0003f;
                foreach(int side in new[]{-1,1})vertices.Add(new(center+right*(half*side),normal,new((group*16+blade+(side+1)*.5f)/48,t)));
            }
            for(uint k=0;k<4;k++){uint a=first+k*2;indices.AddRange([a,a+1,a+3,a,a+3,a+2]);}
        }
        vertices.Add(new(new(-.33f,0,-.25f),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(.33f,1,.25f),Vector3.UnitY,Vector2.One));
        vertices.Add(new(new(-.57f,0,0),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(.57f,0,0),Vector3.UnitY,Vector2.Zero));
        vertices.Add(new(new(0,0,-.49f),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(0,0,.49f),Vector3.UnitY,Vector2.Zero));
        return Mesh(id,vertices.ToArray(),indices.ToArray());
    }
    /// <summary>Nested detail and retained cards share exactly the same source planes, UVs and normals.</summary>
    public static ForwardMesh GrassMeadow(string id,int group)
    {
        if(group is <0 or >1)throw new RenderContractException("GRASS_BLADE_PLANES");
        var source=GrassClump(id,[group],0x51b739,true);
        // Eight separated blades per batch; the two batches form a sixteen-blade distant tuft.
        uint[] indices=Enumerable.Range(0,8).SelectMany(n=>source.Indices.Skip(n*2*24).Take(24)).ToArray();
        return Mesh(id,source.Vertices,indices);
    }
    /// <summary>Twenty-four interleaved leaves cover the meadow cell rather than one central tuft.</summary>
    public static ForwardMesh GrassMeadowCover(string id,int group)
    {
        if(group is <0 or >1)throw new RenderContractException("GRASS_BLADE_PLANES");
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        for(int blade=0;blade<12;blade++){
            int ordinal=blade*2+group;uint hash=VegetationPlacement.Hash(0x51b739u^(uint)(ordinal+1));
            float angle=(hash&65535)/65535f*MathF.Tau;
            var forward=new Vector3(MathF.Cos(angle),0,MathF.Sin(angle));var right=new Vector3(-forward.Z,0,forward.X);
            var origin=new Vector3((ordinal%6-2.5f)*.102f+(((hash>>8)&255)/255f-.5f)*.035f,0,(ordinal/6-1.5f)*.16f+(((hash>>16)&255)/255f-.5f)*.035f);
            float height=.52f+.24f*((hash>>16)&255)/255f,lean=.10f,width=.025f+.020f*((hash>>24)&255)/255f;uint first=(uint)vertices.Count;
            for(int segment=0;segment<=2;segment++){
                float t=segment/2f;var center=origin+Vector3.UnitY*(height*t)+forward*(lean*t*t);
                var normal=Vector3.Normalize(Vector3.Cross(right,Vector3.UnitY*height+forward*(2*lean*t)));
                float half=width*(1-t)+.001f;
                foreach(int side in new[]{-1,1})vertices.Add(new(center+right*(half*side),normal,new((ordinal+(side+1)*.5f)/24,t)));
            }
            for(uint segment=0;segment<2;segment++){uint a=first+segment*2;indices.AddRange([a,a+1,a+3,a,a+3,a+2]);}
        }
        vertices.Add(new(new(-.33f,0,-.25f),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(.33f,1,.25f),Vector3.UnitY,Vector2.One));
        vertices.Add(new(new(-.57f,0,0),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(.57f,0,0),Vector3.UnitY,Vector2.Zero));
        vertices.Add(new(new(0,0,-.49f),Vector3.UnitY,Vector2.Zero));vertices.Add(new(new(0,0,.49f),Vector3.UnitY,Vector2.Zero));
        return Mesh(id,vertices.ToArray(),indices.ToArray());
    }
    /// <summary>Nested detail and retained cards share exactly the same source planes, UVs and normals.</summary>
    public static ForwardMesh CardSubset(string id,int sourcePlanes,ReadOnlySpan<int> selected,float halfWidth,float bottom=0)
    {
        var source=Cards(id,sourcePlanes,halfWidth,bottom);
        if(selected.Length<1||selected.Length>sourcePlanes||selected.ToArray().Distinct().Count()!=selected.Length||selected.ToArray().Any(i=>i<0||i>=sourcePlanes))
            throw new RenderContractException("VEGETATION_CARD_SUBSET");
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        foreach(int index in selected){uint first=(uint)vertices.Count;vertices.AddRange(source.Vertices.AsSpan(index*4,4).ToArray());indices.AddRange([first,first+1,first+2,first,first+2,first+3]);}
        return Mesh(id,vertices.ToArray(),indices.ToArray());
    }
    private static ForwardMesh Mesh(string id,ForwardVertex[] vertices,uint[] indices)
    {byte[] bytes=[..MemoryMarshal.AsBytes(vertices.AsSpan()),..MemoryMarshal.AsBytes(indices.AsSpan())];return new(id,vertices,indices,Convert.ToHexStringLower(SHA256.HashData(bytes)),"VegetationMeshBuilder");}
}
