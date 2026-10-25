using System.Numerics;
namespace Engine.Rendering;

public static class TerrainMeshBuilder
{
    /// <summary>Two levels; full-resolution boundary knots stay identical at every neighbouring patch/LOD.
    /// Coarse interiors approximate height; the active walking patch must use level 0.</summary>
    public static ForwardMesh Patch(TerrainHeightfield t,string id,int startX,int startZ,int cells,int level=0)
    {
        ArgumentNullException.ThrowIfNull(t);
        if(cells is <2 or >32||cells%2!=0||startX<0||startZ<0||startX+cells>=t.Width||startZ+cells>=t.Depth||level is <0 or >1)throw new RenderContractException("TERRAIN_PATCH");
        var v=new List<ForwardVertex>();var idx=new List<uint>();var map=new Dictionary<(int,int),uint>();
        uint Vertex(int x,int z){if(map.TryGetValue((x,z),out var found))return found;int gx=startX+x,gz=startZ+z;float h=t.Knot(gx,gz)*.001f;float nx=(t.Knot(Math.Max(0,gx-1),gz)-t.Knot(Math.Min(t.Width-1,gx+1),gz))/(float)((Math.Min(t.Width-1,gx+1)-Math.Max(0,gx-1))*t.SpacingMm),nz=(t.Knot(gx,Math.Max(0,gz-1))-t.Knot(gx,Math.Min(t.Depth-1,gz+1)))/(float)((Math.Min(t.Depth-1,gz+1)-Math.Max(0,gz-1))*t.SpacingMm);uint n=(uint)v.Count;map.Add((x,z),n);float wx=(t.OriginXmm+gx*t.SpacingMm)*.001f,wz=(t.OriginZmm+gz*t.SpacingMm)*.001f;v.Add(new(new(wx,h,wz),Vector3.Normalize(new(nx,1,nz)),new(wx*.25f,wz*.25f)));return n;}
        void Tri((int,int) a,(int,int) b,(int,int) c){idx.Add(Vertex(a.Item1,a.Item2));idx.Add(Vertex(b.Item1,b.Item2));idx.Add(Vertex(c.Item1,c.Item2));}
        int step=level==0?1:2;
        for(int z=0;z<cells;z+=step)for(int x=0;x<cells;x+=step){
            if(step==1){Tri((x,z),(x,z+1),(x+1,z));Tri((x+1,z),(x,z+1),(x+1,z+1));continue;}
            // Upward wound fan. Boundary sides retain their midpoint; interior edges agree at stride 2.
            var ring=new List<(int,int)>{(x,z)};if(x==0)ring.Add((x,z+1));ring.Add((x,z+2));if(z+2==cells)ring.Add((x+1,z+2));ring.Add((x+2,z+2));if(x+2==cells)ring.Add((x+2,z+1));ring.Add((x+2,z));if(z==0)ring.Add((x+1,z));
            for(int i=0;i<ring.Count;i++)Tri((x+1,z+1),ring[i],ring[(i+1)%ring.Count]);
        }
        return new(id,v.ToArray(),idx.ToArray(),t.Sha256,"TerrainHeightfield / global normal / retained boundary");
    }
}
