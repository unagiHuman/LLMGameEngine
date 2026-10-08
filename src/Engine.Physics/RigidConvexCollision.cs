using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using P = Engine.Physics.RigidQueryGeometry.Point;
using F = Engine.Physics.RigidQueryGeometry.Fraction;
using Poly = Engine.Physics.RigidConvexGeometry.Poly;

namespace Engine.Physics;

internal static class RigidConvexCollision
{
    internal const string ContractId="physics-convex-sat-faces-trueedges-clip4-curveboundary-q32.32-v29";
    private const long S=Fix64.Scale;
    private readonly record struct ClipPoint(P Point,uint Vertices,uint Planes);
    private static F Dot(P a,P b)=>RigidConvexGeometry.Dot(a,b);
    private static P Cross(P a,P b)=>RigidConvexGeometry.DotCross(a,b);
    private static long Raw(F value)=>RigidShapeGeometry.Round(value.N,value.D);
    private static long Gap(P delta,PhysicsVector3 normal)=>Raw(Dot(delta,P.Of(normal))/F.Of(S));
    private static RigidContact Contact(uint a,uint b,ulong feature,P pa,P pb,PhysicsVector3 n,long gap)
        =>new(a,b,feature,((pa+pb)*F.Make(1,2)).Rounded,n,Math.Max(0,-gap));
    internal static RigidContact[] Between(uint a,RigidQueryGeometry.Primitive first,uint b,RigidQueryGeometry.Primitive second,long margin)
    {
        bool ap=first.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull;
        bool bp=second.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull;
        if(ap&&bp)return PolyContacts(a,RigidConvexGeometry.Of(first),b,RigidConvexGeometry.Of(second),margin);
        var contacts=CurveContacts(ap?b:a,ap?second:first,ap?a:b,RigidConvexGeometry.Of(ap?first:second),margin);
        return ap?contacts.Select(c=>c with{BodyA=a,BodyB=b,Normal=-c.Normal}).ToArray():contacts;
    }
    internal static RigidContact[] Plane(uint id,RigidQueryGeometry.Primitive shape,RigidPlane plane,long margin)
    {
        var n=RigidQueryGeometry.Unit(P.Of(plane.Normal));
        long offset=(Fix64.FromRaw(plane.OffsetRaw)/plane.Normal.Length()).Raw;
        var v=RigidQueryGeometry.Vertices(shape);var result=new List<RigidContact>();
        for(int i=0;i<v.Length;i++)
        {long gap=Raw(Dot(v[i],P.Of(n))/F.Of(S))-offset;if(gap>margin)continue;var target=v[i]-P.Of(n)*(F.Of(gap)/F.Of(S));result.Add(Contact(id,plane.Id,(0xE9UL<<56)|(uint)i,v[i],target,-n,gap));}
        return Reduce(result);
    }
    internal static RigidContact[] Mesh(uint id,RigidQueryGeometry.Primitive shape,RigidStaticMeshCollider collider,RigidMeshTriangle triangle,long margin)
    {
        var poly=RigidConvexGeometry.Of(shape);var n=RigidConvexGeometry.Normal(RigidConvexGeometry.Triangle(triangle),0);
        if(collider.Mesh.Sidedness==RigidMeshSidedness.FrontOnly&&Dot(n,P.Of(shape.Position)-P.Of(triangle.A)).N.Sign<0)return [];
        var contacts=PolyContacts(id,poly,collider.Id,RigidConvexGeometry.Triangle(triangle),margin);
        // Mesh cache identity reserves the low 32 bits for the immutable triangle ID.
        return contacts.Select((c,i)=>c with{FeatureId=(0xD5UL<<56)|(5UL<<53)|((ulong)i<<32)|triangle.Id}).ToArray();
    }
    private static RigidContact[] CurveContacts(uint a,RigidQueryGeometry.Primitive curve,uint b,Poly poly,long margin)
    {
        var (start,end)=RigidQueryGeometry.Segment(curve);long r=curve.Dimensions.XRaw;
        if(RigidConvexGeometry.SegmentIntersects(poly,start,end))
        {
            int selected=0;long best=long.MinValue;PhysicsVector3 outward=default;P endpoint=start;
            for(int i=0;i<poly.Faces.Length;i++)
            {
                var n=RigidQueryGeometry.Unit(RigidConvexGeometry.Normal(poly,i));var origin=poly.Vertices[poly.Faces[i][0]];
                long sa=Gap(start-origin,n),sb=Gap(end-origin,n);long side=Math.Min(sa,sb);
                if(side>best){best=side;selected=i;outward=n;endpoint=sa<=sb?start:end;}
            }
            var target=endpoint-P.Of(outward)*(F.Of(best)/F.Of(S));var normal=-outward;
            return [Contact(a,b,(0xE8UL<<56)|(1UL<<48)|(uint)selected,endpoint+P.Of(normal)*(F.Of(r)/F.Of(S)),target,normal,checked(best-r))];
        }
        var pair=RigidConvexGeometry.SegmentBoundary(poly,start,end);var delta=pair.B-pair.A;
        var normalOutside=RigidQueryGeometry.Unit(delta);
        if(normalOutside==default)throw new RigidBodyException("HULL_CURVE_NORMAL");
        long gap=Gap(delta,normalOutside)-r;if(gap>margin)return [];
        return [Contact(a,b,0xE8UL<<56,pair.A+P.Of(normalOutside)*(F.Of(r)/F.Of(S)),pair.B,normalOutside,gap)];
    }
    private static RigidContact[] PolyContacts(uint a,Poly first,uint b,Poly second,long margin)
    {
        long best=long.MinValue;PhysicsVector3 normal=default;int kind=0,ai=0,bi=0;
        foreach(var axis in RigidConvexGeometry.Axes(first,second))
        {
            if(RigidConvexGeometry.Zero(axis.Normal))continue;
            var n=RigidQueryGeometry.Unit(axis.Normal);var pn=P.Of(n);
            var x=first.Vertices.Select(v=>Dot(v,pn)/F.Of(S)).ToArray();var y=second.Vertices.Select(v=>Dot(v,pn)/F.Of(S)).ToArray();
            var forward=y.Min()-x.Max();var reverse=x.Min()-y.Max();bool flip=reverse.CompareTo(forward)>0;
            long gap=Raw(flip?reverse:forward);if(gap>margin)return [];
            if(gap>best){best=gap;normal=flip?-n:n;kind=axis.Kind;ai=axis.A;bi=axis.B;}
        }
        if(normal==default)throw new RigidBodyException("HULL_CONTACT_NORMAL");
        if(kind==2)
        {
            var e=first.Edges[ai];var f=second.Edges[bi];var directionA=first.Vertices[e.B]-first.Vertices[e.A];var directionB=second.Vertices[f.B]-second.Vertices[f.A];
            ai=Enumerable.Range(0,first.Edges.Length).Where(i=>RigidConvexGeometry.Zero(Cross(first.Vertices[first.Edges[i].B]-first.Vertices[first.Edges[i].A],directionA)))
                .OrderByDescending(i=>Dot(first.Vertices[first.Edges[i].A]+first.Vertices[first.Edges[i].B],P.Of(normal))).ThenBy(i=>i).First();
            bi=Enumerable.Range(0,second.Edges.Length).Where(i=>RigidConvexGeometry.Zero(Cross(second.Vertices[second.Edges[i].B]-second.Vertices[second.Edges[i].A],directionB)))
                .OrderBy(i=>Dot(second.Vertices[second.Edges[i].A]+second.Vertices[second.Edges[i].B],P.Of(normal))).ThenBy(i=>i).First();
            e=first.Edges[ai];f=second.Edges[bi];var pair=RigidConvexGeometry.SegmentSegment(first.Vertices[e.A],first.Vertices[e.B],second.Vertices[f.A],second.Vertices[f.B]);
            return [Contact(a,b,(0xE7UL<<56)|(2UL<<48)|(ulong)(uint)ai<<16|(uint)bi,pair.A,pair.B,normal,best)];
        }
        bool swap=kind==1;var reference=swap?second:first;var incident=swap?first:second;var outward=swap?-normal:normal;
        int rf=Enumerable.Range(0,reference.Faces.Length).OrderByDescending(i=>PhysicsVector3.Dot(RigidQueryGeometry.Unit(RigidConvexGeometry.Normal(reference,i)),outward).Raw).ThenBy(i=>i).First();
        int inf=Enumerable.Range(0,incident.Faces.Length).OrderBy(i=>PhysicsVector3.Dot(RigidQueryGeometry.Unit(RigidConvexGeometry.Normal(incident,i)),outward).Raw).ThenBy(i=>i).First();
        var face=reference.Faces[rf];var clip=incident.Faces[inf].Select(i=>new ClipPoint(incident.Vertices[i],1u<<i,0)).ToList();
        var faceNormal=RigidConvexGeometry.Normal(reference,rf);var origin=reference.Vertices[face[0]];
        for(int i=0;i<face.Length;i++)
        {
            var start=reference.Vertices[face[i]];var edge=reference.Vertices[face[(i+1)%face.Length]]-start;var inward=Cross(faceNormal,edge);
            var input=clip;clip=[];if(input.Count==0)break;var previous=input[^1];var previousSide=Dot(inward,previous.Point-start);
            foreach(var current in input)
            {
                var side=Dot(inward,current.Point-start);bool inside=side.N.Sign>=0,oldInside=previousSide.N.Sign>=0;
                if(inside!=oldInside)
                {
                    var t=previousSide/(previousSide-side);
                    // An intersection inherits only boundaries shared by this
                    // segment's endpoints. A prior boundary touched by just one
                    // endpoint is no longer active at the new intersection.
                    clip.Add(new(previous.Point+(current.Point-previous.Point)*t,previous.Vertices|current.Vertices,
                        (previous.Planes&current.Planes)|(1u<<i)));
                }
                if(inside)clip.Add(current);previous=current;previousSide=side;
            }
        }
        var result=new List<RigidContact>();
        foreach(var point in clip)
        {
            var displacement=Dot(faceNormal,point.Point-origin)/Dot(faceNormal,P.Of(outward));var target=point.Point-P.Of(outward)*displacement;
            long gap=Gap(point.Point-target,outward);if(gap>margin)continue;
            ulong key=Feature(point.Vertices,point.Planes);ulong feature=(0xE7UL<<56)|(swap?1UL<<48:0)|(ulong)(uint)rf<<40|(ulong)(uint)inf<<32|key;
            result.Add(swap?Contact(a,b,feature,point.Point,target,normal,gap):Contact(a,b,feature,target,point.Point,normal,gap));
        }
        if(result.Count==0)throw new RigidBodyException("HULL_CONTACT_WITNESS",$"axis={kind};gap={best};face={rf};incident={inf}");
        return Reduce(result);
    }
    private static uint Feature(uint vertices,uint planes)
    {
        int[] v=Enumerable.Range(0,32).Where(i=>(vertices&(1u<<i))!=0).Take(2).ToArray();
        int[] p=Enumerable.Range(0,32).Where(i=>(planes&(1u<<i))!=0).Take(2).ToArray();
        if(p.Length==0)return (uint)v[0];
        if(p.Length==1)return (1u<<30)|(uint)v[0]<<18|(uint)(v.Length>1?v[1]:v[0])<<12|(uint)p[0];
        return (2u<<30)|(uint)p[0]<<6|(uint)p[1];
    }
    private static RigidContact[] Reduce(List<RigidContact> source)
    {
        var points=source.GroupBy(c=>c.Point).Select(g=>g.OrderBy(c=>c.FeatureId).First()).OrderBy(c=>c.FeatureId).ToList();
        if(points.GroupBy(c=>c.FeatureId).Any(g=>g.Count()>1))throw new RigidBodyException("HULL_FEATURE_COLLISION");
        if(points.Count<=4)return points.ToArray();
        var result=new List<RigidContact>{points.OrderByDescending(c=>c.PenetrationRaw).ThenBy(c=>c.FeatureId).First()};points.Remove(result[0]);
        while(result.Count<4)
        {var selected=points.OrderByDescending(c=>result.Min(r=>RigidConvexGeometry.Square(P.Of(c.Point)-P.Of(r.Point)))).ThenBy(c=>c.FeatureId).First();result.Add(selected);points.Remove(selected);}
        return result.OrderBy(c=>c.FeatureId).ToArray();
    }
}
