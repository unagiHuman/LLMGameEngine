namespace MeatVolumePrototype;

public sealed partial class MeatSkin
{
    // 20 mm cells around loose leather. The old path visits each point once
    // per incident triangle, hashing up to 27 neighbours for every new cell.
    // Build the same union once per picture, with one visit per point.
    private sealed class RaisedCells
    {
        private const int MaxSide = 128;
        private byte[] map = [], used = [];
        private int x0,y0,z0,width,height,depth;
        private readonly HashSet<(int,int,int)> sparse = [];
        public bool Any { get; private set; }

        public void Build(ReadOnlySpan<Vector3> points, ReadOnlySpan<(int A,int B,int C)> triangles,
                          ReadOnlySpan<bool> stuck, bool fur)
        {
            Any=false;
            sparse.Clear();
            if (!Lay || points.IsEmpty) return;
            if (used.Length < points.Length) used=new byte[points.Length];
            else Array.Clear(used,0,points.Length);
            foreach (var (a,b,c) in triangles)
            {
                if (fur && stuck[a] && stuck[b] && stuck[c]) continue;
                used[a]=used[b]=used[c]=1;
                Any=true;
            }
            if (!Any) return;

            // Include the one-cell halo. Bound memory even if two pieces
            // of leather are very far apart. Sparse and dense keys use Lump.
            int minX=int.MaxValue,minY=int.MaxValue,minZ=int.MaxValue;
            int maxX=int.MinValue,maxY=int.MinValue,maxZ=int.MinValue;
            for (int i=0;i<points.Length;i++) if (used[i]!=0)
            {
                var (a,b,c)=Lump(points[i]);
                minX=Math.Min(minX,a); maxX=Math.Max(maxX,a);
                minY=Math.Min(minY,b); maxY=Math.Max(maxY,b);
                minZ=Math.Min(minZ,c); maxZ=Math.Max(maxZ,c);
            }
            if ((long)maxX-minX+3>MaxSide || (long)maxY-minY+3>MaxSide || (long)maxZ-minZ+3>MaxSide)
            {
                width=0;
                for (int i=0;i<points.Length;i++) if (used[i]!=0)
                {
                    var (a,b,c)=Lump(points[i]);
                    for (int k=-1;k<=1;k++) for (int j=-1;j<=1;j++) for (int l=-1;l<=1;l++)
                        sparse.Add((a+l,b+j,c+k));
                }
                return;
            }
            x0=minX-1; y0=minY-1; z0=minZ-1;
            width=maxX-minX+3; height=maxY-minY+3; depth=maxZ-minZ+3;
            int plane=width*height, length=plane*depth;
            if (map.Length<length) map=new byte[Math.Min(MaxSide*MaxSide*MaxSide,length+length/2)];
            else Array.Clear(map,0,length);
            for (int i=0;i<points.Length;i++) if (used[i]!=0)
            {
                var (a,b,c)=Lump(points[i]);
                int at=(a-x0)+(b-y0)*width+(c-z0)*plane;
                if (map[at]>=2) continue;
                for (int slice=at-plane;slice<=at+plane;slice+=plane)
                    for (int row=slice-width;row<=slice+width;row+=width)
                    {
                        map[row-1]|=1; map[row]|=1; map[row+1]|=1;
                    }
                map[at]=2;
            }
        }

        public bool Contains((int X,int Y,int Z) cell)
        {
            if (!Any) return false;
            if (width==0) return sparse.Contains(cell);
            int i=cell.X-x0,j=cell.Y-y0,k=cell.Z-z0;
            return (uint)i<(uint)width && (uint)j<(uint)height && (uint)k<(uint)depth &&
                map[(k*height+j)*width+i]!=0;
        }
    }
    private readonly RaisedCells raised = new();
    private Vector3[] peltNormals=[], peltSides=[];
    private int[] packedOffsets=[];
    private static Vector3[] Zeroed(ref Vector3[] array,int count)
    {
        if (array.Length<count) array=new Vector3[count];
        else Array.Clear(array,0,count);
        return array;
    }
}
