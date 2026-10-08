using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using P = Engine.Physics.RigidQueryGeometry.Point;
using F = Engine.Physics.RigidQueryGeometry.Fraction;

namespace Engine.Physics;

/// <summary>Exact affine convex-polyhedron predicates shared by hull queries and contact witnesses.</summary>
internal static class RigidConvexGeometry
{
    internal sealed record Poly(P[] Vertices,int[][] Faces,(int A,int B)[] Edges);
    internal readonly record struct Pair(P A,P B,F Square);
    private static readonly int[][] BoxFaces=[[0,4,6,2],[1,3,7,5],[0,1,5,4],[2,6,7,3],[0,2,3,1],[4,5,7,6]];
    internal static P DotCross(P a,P b)=>RigidQueryGeometry.Cross(a,b);
    internal static F Dot(P a,P b)=>RigidQueryGeometry.Dot(a,b);
    internal static F Square(P a)=>Dot(a,a);
    internal static bool Zero(P a)=>a.X.N.IsZero&&a.Y.N.IsZero&&a.Z.N.IsZero;
    internal static Poly Of(RigidQueryGeometry.Primitive p)
    {
        var v=RigidQueryGeometry.Vertices(p);
        var faces=p.Kind==RigidGeometryKind.ConvexHull?p.Hull!.FaceData:BoxFaces;
        var edges=faces.SelectMany(f=>Enumerable.Range(0,f.Length).Select(i=>(A:Math.Min(f[i],f[(i+1)%f.Length]),B:Math.Max(f[i],f[(i+1)%f.Length])))).Distinct().OrderBy(e=>e.A).ThenBy(e=>e.B).ToArray();
        return new(v,faces,edges);
    }
    internal static Poly Triangle(RigidMeshTriangle t)=>new([P.Of(t.A),P.Of(t.B),P.Of(t.C)],[[0,1,2],[2,1,0]],[(0,1),(0,2),(1,2)]);
    internal static P Normal(Poly p,int face){var f=p.Faces[face];return DotCross(p.Vertices[f[1]]-p.Vertices[f[0]],p.Vertices[f[2]]-p.Vertices[f[0]]);}
    internal static bool Inside(Poly p,P point)=>p.Faces.Select((f,i)=>Dot(Normal(p,i),point-p.Vertices[f[0]])).All(d=>d.N.Sign<=0);
    internal static IEnumerable<(P Normal,int Kind,int A,int B)> Axes(Poly a,Poly b)
    {
        for(int i=0;i<a.Faces.Length;i++)yield return(Normal(a,i),0,i,0);
        for(int i=0;i<b.Faces.Length;i++)yield return(Normal(b,i),1,i,0);
        for(int i=0;i<a.Edges.Length;i++)for(int j=0;j<b.Edges.Length;j++)
        {var x=a.Edges[i];var y=b.Edges[j];var n=DotCross(a.Vertices[x.B]-a.Vertices[x.A],b.Vertices[y.B]-b.Vertices[y.A]);if(!Zero(n))yield return(n,2,i,j);}
    }
    internal static bool Intersects(Poly a,Poly b)
    {
        foreach(var axis in Axes(a,b))
        {
            if(Zero(axis.Normal))continue;var pa=a.Vertices.Select(v=>Dot(v,axis.Normal)).ToArray();var pb=b.Vertices.Select(v=>Dot(v,axis.Normal)).ToArray();
            if(pa.Max().CompareTo(pb.Min())<0||pb.Max().CompareTo(pa.Min())<0)return false;
        }
        return true;
    }
    internal static bool SegmentIntersects(Poly p,P a,P b)
    {
        var lo=F.Zero;var hi=F.One;
        foreach(var f in p.Faces.Select((indices,i)=>(indices,i)))
        {
            var n=Normal(p,f.i);var start=Dot(n,a-p.Vertices[f.indices[0]]);var travel=Dot(n,b-a);
            if(travel.N.IsZero){if(start.N.Sign>0)return false;continue;}
            var t=-start/travel;
            if(travel.N.Sign<0){if(t.CompareTo(lo)>0)lo=t;}else if(t.CompareTo(hi)<0)hi=t;
            if(lo.CompareTo(hi)>0)return false;
        }
        return true;
    }
    internal static Pair PointSegment(P p,P a,P b)
    {var d=b-a;var sq=Square(d);var t=sq.N.IsZero?F.Zero:(Dot(p-a,d)/sq).Clamp();var q=a+d*t;return new(p,q,Square(p-q));}
    internal static Pair SegmentSegment(P a,P ae,P b,P be)
    {
        var d=ae-a;var e=be-b;var r=a-b;var dd=Square(d);var ee=Square(e);var de=Dot(d,e);var dr=Dot(d,r);var er=Dot(e,r);var determinant=dd*ee-de*de;
        var candidates=new List<Pair>{PointSegment(a,b,be),PointSegment(ae,b,be)};
        var x=PointSegment(b,a,ae);candidates.Add(new(x.B,x.A,x.Square));x=PointSegment(be,a,ae);candidates.Add(new(x.B,x.A,x.Square));
        if(determinant.N.Sign>0)
        {var t=(de*er-ee*dr)/determinant;var u=(dd*er-de*dr)/determinant;if(t.CompareTo(F.Zero)>=0&&t.CompareTo(F.One)<=0&&u.CompareTo(F.Zero)>=0&&u.CompareTo(F.One)<=0){var p=a+d*t;var q=b+e*u;candidates.Add(new(p,q,Square(p-q)));}}
        return candidates.OrderBy(c=>c.Square).First();
    }
    internal static Pair PointTriangle(P p,P a,P b,P c)
    {
        var ab=b-a;var ac=c-a;var d=p-a;var aa=Square(ab);var cc=Square(ac);var bc=Dot(ab,ac);var determinant=aa*cc-bc*bc;
        var candidates=new List<Pair>{PointSegment(p,a,b),PointSegment(p,b,c),PointSegment(p,c,a)};
        if(determinant.N.Sign>0)
        {var u=(Dot(d,ab)*cc-Dot(d,ac)*bc)/determinant;var v=(Dot(d,ac)*aa-Dot(d,ab)*bc)/determinant;
            if(u.N.Sign>=0&&v.N.Sign>=0&&(u+v).CompareTo(F.One)<=0){var q=a+ab*u+ac*v;candidates.Add(new(p,q,Square(p-q)));}}
        return candidates.OrderBy(x=>x.Square).First();
    }
    internal static Pair SegmentTriangle(P a,P b,P x,P y,P z)
    {
        var n=DotCross(y-x,z-x);var den=Dot(n,b-a);
        if(!den.N.IsZero)
        {var t=Dot(n,x-a)/den;if(t.CompareTo(F.Zero)>=0&&t.CompareTo(F.One)<=0){var p=a+(b-a)*t;if(Dot(DotCross(y-x,p-x),n).N.Sign>=0&&Dot(DotCross(z-y,p-y),n).N.Sign>=0&&Dot(DotCross(x-z,p-z),n).N.Sign>=0)return new(p,p,F.Zero);}}
        return new[]{PointTriangle(a,x,y,z),PointTriangle(b,x,y,z),SegmentSegment(a,b,x,y),SegmentSegment(a,b,y,z),SegmentSegment(a,b,z,x)}.OrderBy(c=>c.Square).First();
    }
    internal static Pair SegmentBoundary(Poly p,P a,P b)
    {
        var candidates=new List<Pair>();foreach(var f in p.Faces)for(int i=1;i<f.Length-1;i++)candidates.Add(SegmentTriangle(a,b,p.Vertices[f[0]],p.Vertices[f[i]],p.Vertices[f[i+1]]));
        return candidates.OrderBy(x=>x.Square).First();
    }
    internal static bool CurveIntersects(Poly p,RigidQueryGeometry.Primitive curve)
    {
        var (a,b)=RigidQueryGeometry.Segment(curve);if(SegmentIntersects(p,a,b))return true;
        var sq=SegmentBoundary(p,a,b).Square;return sq.CompareTo(F.Of(curve.Dimensions.XRaw)*F.Of(curve.Dimensions.XRaw))<=0;
    }
    internal static RigidQueryGeometry.RayResult? Ray(Poly p,PhysicsVector3 origin,PhysicsVector3 translation)
    {
        var o=P.Of(origin);var d=P.Of(translation);var lo=F.Zero;var hi=F.One;bool inside=true;P selected=P.Zero;
        for(int i=0;i<p.Faces.Length;i++)
        {
            var n=Normal(p,i);var start=Dot(n,o-p.Vertices[p.Faces[i][0]]);var travel=Dot(n,d);if(start.N.Sign>0)inside=false;
            if(travel.N.IsZero){if(start.N.Sign>0)return null;continue;}
            var t=-start/travel;if(travel.N.Sign<0){if(t.CompareTo(lo)>0){lo=t;selected=n;}}else if(t.CompareTo(hi)<0)hi=t;
            if(lo.CompareTo(hi)>0)return null;
        }
        return new(inside?F.Zero:lo,inside,inside?default:RigidQueryGeometry.Unit(selected));
    }
}
