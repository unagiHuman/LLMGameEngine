using System.Numerics;

namespace Samples.SoftMeat;

public sealed partial class SoftMeatModel
{
    private readonly record struct SurfaceFace(int A,int B,int C,int Opposite,byte Tag);
    private long surfaceRevision=-1;
    private SurfaceFace[] surfaceFaces=[];
    private D[] surfaceFaceNormals=[];
    private bool[] surfaceReversed=[];
    private SurfaceData surfaceWorking=new([],[],[],[]) {RestPositions=[]};

    // Borrowed until the next call; never exposed by the public snapshot API.
    internal SurfaceData UpdateSurface()
    {
        if(surfaceRevision!=TopologyRevision)
        {
            var faces=new List<SurfaceFace>();
            foreach(var t in tets)for(int f=0;f<4;f++)if(t.Tags[f]!=0)
            {
                // Same opposite-face order as Face(), including its winding.
                var ids=FaceVertices(t.V,f);
                faces.Add(new(ids.A,ids.B,ids.C,t.V[f],t.Tags[f]));
            }
            surfaceFaces=faces.ToArray();surfaceFaceNormals=new D[faces.Count];surfaceReversed=new bool[faces.Count];
            surfaceRevision=TopologyRevision;
        }
        int outerCount=0,cutCount=0;
        for(int i=0;i<surfaceFaces.Length;i++)
        {
            var f=surfaceFaces[i];var a=nodes[f.A].P;
            var n=D.Cross(nodes[f.B].P-a,nodes[f.C].P-a);
            bool reversed=D.Dot(n,nodes[f.Opposite].P-a)>0;
            if(reversed)n=-n;
            surfaceFaceNormals[i]=n;surfaceReversed[i]=reversed;
            if(n.Squared<1e-20)continue;
            if(f.Tag==1)outerCount+=3;else cutCount+=3;
        }
        int count=nodes.Count+cutCount;
        if(surfaceWorking.Positions.Length!=count||surfaceWorking.Indices.Length!=outerCount||surfaceWorking.CutIndices.Length!=cutCount)
            surfaceWorking=new(new Vector3[count],new Vector3[count],new int[outerCount],new int[cutCount]) {RestPositions=new Vector3[count]};
        var p=surfaceWorking.Positions;var normals=surfaceWorking.Normals;var rest=surfaceWorking.RestPositions;
        var outer=surfaceWorking.Indices;var cut=surfaceWorking.CutIndices;
        Array.Clear(normals);
        for(int i=0;i<nodes.Count;i++){p[i]=nodes[i].P.Float;rest[i]=nodes[i].Rest.Float;}
        int outerIndex=0,cutIndex=0,vertex=nodes.Count;
        for(int i=0;i<surfaceFaces.Length;i++)
        {
            var f=surfaceFaces[i];var n=surfaceFaceNormals[i];if(n.Squared<1e-20)continue;
            int b=surfaceReversed[i]?f.C:f.B,c=surfaceReversed[i]?f.B:f.C;
            if(f.Tag==1)
            {
                outer[outerIndex++]=f.A;outer[outerIndex++]=b;outer[outerIndex++]=c;
                var normal=n.Float;normals[f.A]+=normal;normals[b]+=normal;normals[c]+=normal;
            }
            else
            {
                var normal=n.Normalized.Float;
                for(int corner=0;corner<3;corner++)
                {int id=corner==0?f.A:corner==1?b:c;cut[cutIndex++]=vertex;p[vertex]=nodes[id].P.Float;normals[vertex]=normal;rest[vertex++]=nodes[id].Rest.Float;}
            }
        }
        for(int i=0;i<normals.Length;i++)normals[i]=normals[i].LengthSquared()>1e-16f?Vector3.Normalize(normals[i]):Vector3.UnitY;
        return surfaceWorking;
    }
}
