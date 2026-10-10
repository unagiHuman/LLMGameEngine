using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>A bounded, owned, closed convex solid. Cook uses exact integer predicates and volume integration.</summary>
public sealed class RigidConvexHull : IEquatable<RigidConvexHull>
{
    public const string ContractId = "physics-convex32-exactplanes-polygons-com64-volume-tensor-rne-v29";
    public const int MaximumVertices = 32;
    public const int MaximumSnapshotBytes = 816;
    private const long S = Fix64.Scale;
    private readonly PhysicsVector3[] _vertices;
    private readonly int[][] _faces;
    private readonly (int A, int B)[] _edges;
    public PhysicsVector3[] Vertices => (PhysicsVector3[])_vertices.Clone();
    public RigidMeshTriangle[] Triangles => _faces.SelectMany(f => Enumerable.Range(1, f.Length-2)
        .Select(i => (_vertices[f[0]], _vertices[f[i]], _vertices[f[i+1]])))
        .Select((t,i) => new RigidMeshTriangle((uint)i+1,t.Item1,t.Item2,t.Item3)).ToArray();
    /// <summary>The offset subtracted from the input vertices. Body.Position is the centre of mass.</summary>
    public PhysicsVector3 SourceCenterOfMass { get; }
    internal PhysicsVector3[] VertexData => _vertices;
    internal int[][] FaceData => _faces;
    internal (int A,int B)[] EdgeData => _edges;
    internal long RadiusRaw { get; }
    internal PhysicsMatrix3 UnitInertia { get; }
    private readonly record struct Plane(BigInteger X,BigInteger Y,BigInteger Z,BigInteger D);

    private RigidConvexHull(PhysicsVector3[] vertices,int[][] faces,PhysicsVector3 sourceCenter)
    {
        _vertices=vertices; _faces=faces; SourceCenterOfMass=sourceCenter;
        foreach(var v in vertices)if(Int128.Abs(v.XRaw)>4*(Int128)S||Int128.Abs(v.YRaw)>4*(Int128)S||Int128.Abs(v.ZRaw)>4*(Int128)S)
            throw new RigidBodyException("HULL_CENTERED_BOUNDS");
        var incidences=new SortedDictionary<(int,int),List<int>>();
        foreach(var f in faces) for(int i=0;i<f.Length;i++)
        {
            int a=f[i],b=f[(i+1)%f.Length]; var key=(Math.Min(a,b),Math.Max(a,b));
            if(!incidences.TryGetValue(key,out var signs)) incidences.Add(key,signs=[]);
            signs.Add(a<b?1:-1);
        }
        if(incidences.Values.Any(s=>s.Count!=2||s[0]+s[1]!=0)||vertices.Length-incidences.Count+faces.Length!=2)
            throw new RigidBodyException("HULL_CLOSED_TOPOLOGY");
        _edges=incidences.Keys.Select(k=>(k.Item1,k.Item2)).ToArray();
        RadiusRaw=vertices.Max(RigidShapeGeometry.LengthCeiling);
        if(RadiusRaw>8*S)throw new RigidBodyException("HULL_RADIAL_BOUNDS");
        var mass=Integrate(vertices,faces);
        if(Int128.Abs(mass.Center.XRaw)>64||Int128.Abs(mass.Center.YRaw)>64||Int128.Abs(mass.Center.ZRaw)>64)
            throw new RigidBodyException("HULL_CANONICAL_CENTROID");
        UnitInertia=mass.Inertia;
        _=RigidShapeMassProperties.Inverse(UnitInertia);
    }
    public static RigidConvexHull Cook(IEnumerable<PhysicsVector3> vertices)
    {
        var source=Read(vertices); var first=Build(source); var center=Integrate(first.Vertices,first.Faces).Center;
        var shifted=first.Vertices.Select(v=>v-center).ToArray(); var cooked=Build(shifted);
        return new(cooked.Vertices,cooked.Faces,center);
    }
    /// <summary>Restore centred canonical vertices without applying a second centroid rounding.</summary>
    public static RigidConvexHull FromCanonicalVertices(IEnumerable<PhysicsVector3> vertices)
    {
        var input=Read(vertices);var built=Build(input);
        if(!input.AsSpan().SequenceEqual(built.Vertices))throw new RigidBodyException("HULL_CANONICAL_VERTICES");
        return new(built.Vertices,built.Faces,default);
    }
    /// <summary>Canonical centred solid. The authoring-origin offset is deliberately not part of the physical asset.</summary>
    public byte[] Save()
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write("PHYCVXA1"u8);writer.Write(1u);
        writer.Write(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ContractId)));
        writer.Write(_vertices.Length);foreach(var v in _vertices){writer.Write(v.XRaw);writer.Write(v.YRaw);writer.Write(v.ZRaw);}
        return stream.ToArray();
    }
    public static RigidConvexHull Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<48||bytes.Length>MaximumSnapshotBytes)throw new RigidBodyException("HULL_SNAPSHOT_SIZE");
        using var stream=new MemoryStream(bytes.ToArray(),false);using var reader=new BinaryReader(stream);
        if(!reader.ReadBytes(8).AsSpan().SequenceEqual("PHYCVXA1"u8)||reader.ReadUInt32()!=1
            ||!reader.ReadBytes(32).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ContractId))))
            throw new RigidBodyException("HULL_SNAPSHOT_CONTRACT");
        int count=reader.ReadInt32();if(count is <4 or >MaximumVertices||bytes.Length!=48+24*count)throw new RigidBodyException("HULL_SNAPSHOT_SIZE");
        var vertices=new PhysicsVector3[count];for(int i=0;i<count;i++)vertices[i]=new(reader.ReadInt64(),reader.ReadInt64(),reader.ReadInt64());
        var hull=FromCanonicalVertices(vertices);if(!hull.Save().AsSpan().SequenceEqual(bytes))throw new RigidBodyException("HULL_SNAPSHOT_CANONICAL");return hull;
    }
    private static PhysicsVector3[] Read(IEnumerable<PhysicsVector3> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);var array=vertices.Take(MaximumVertices+1).ToArray();
        if(array.Length is <4 or >MaximumVertices)throw new RigidBodyException("HULL_VERTEX_COUNT");
        foreach(var v in array)if(Int128.Abs(v.XRaw)>4*(Int128)S||Int128.Abs(v.YRaw)>4*(Int128)S||Int128.Abs(v.ZRaw)>4*(Int128)S)
            throw new RigidBodyException("HULL_VERTEX_BOUNDS");
        return array;
    }
    private static (PhysicsVector3[] Vertices,int[][] Faces) Build(PhysicsVector3[] input)
    {
        var v=input.Distinct().OrderBy(p=>p.XRaw).ThenBy(p=>p.YRaw).ThenBy(p=>p.ZRaw).ToArray();
        if(v.Length<4)throw new RigidBodyException("HULL_VOLUME");
        var planes=new HashSet<Plane>();
        for(int a=0;a<v.Length-2;a++)for(int b=a+1;b<v.Length-1;b++)for(int c=b+1;c<v.Length;c++)
        {
            var ab=v[b]-v[a];var ac=v[c]-v[a];
            BigInteger x=(BigInteger)ab.YRaw*ac.ZRaw-(BigInteger)ab.ZRaw*ac.YRaw;
            BigInteger y=(BigInteger)ab.ZRaw*ac.XRaw-(BigInteger)ab.XRaw*ac.ZRaw;
            BigInteger z=(BigInteger)ab.XRaw*ac.YRaw-(BigInteger)ab.YRaw*ac.XRaw;
            if(x.IsZero&&y.IsZero&&z.IsZero)continue;
            BigInteger d=x*v[a].XRaw+y*v[a].YRaw+z*v[a].ZRaw;int side=0;bool supporting=true;
            foreach(var p in v){int s=(x*p.XRaw+y*p.YRaw+z*p.ZRaw-d).Sign;if(s==0)continue;if(side!=0&&side!=s){supporting=false;break;}side=s;}
            if(!supporting||side==0)continue;
            if(side>0){x=-x;y=-y;z=-z;d=-d;}
            var gcd=BigInteger.GreatestCommonDivisor(BigInteger.Abs(x),BigInteger.GreatestCommonDivisor(BigInteger.Abs(y),BigInteger.Abs(z)));
            planes.Add(new(x/gcd,y/gcd,z/gcd,d/gcd));
        }
        if(planes.Count<4)throw new RigidBodyException("HULL_VOLUME");
        var faces=new List<int[]>();
        foreach(var p in planes.OrderBy(p=>p.X).ThenBy(p=>p.Y).ThenBy(p=>p.Z).ThenBy(p=>p.D))
        {
            int drop=BigInteger.Abs(p.X)>=BigInteger.Abs(p.Y)&&BigInteger.Abs(p.X)>=BigInteger.Abs(p.Z)?0:BigInteger.Abs(p.Y)>=BigInteger.Abs(p.Z)?1:2;
            (long X,long Y) Project(int i)=>drop switch{0=>(v[i].YRaw,v[i].ZRaw),1=>(v[i].XRaw,v[i].ZRaw),_=>(v[i].XRaw,v[i].YRaw)};
            var points=Enumerable.Range(0,v.Length).Where(i=>p.X*v[i].XRaw+p.Y*v[i].YRaw+p.Z*v[i].ZRaw==p.D).OrderBy(i=>Project(i).X).ThenBy(i=>Project(i).Y).ToArray();
            BigInteger Turn(int a,int b,int c){var x=Project(a);var y=Project(b);var z=Project(c);return (BigInteger)(y.X-x.X)*(z.Y-x.Y)-(BigInteger)(y.Y-x.Y)*(z.X-x.X);}
            var lower=new List<int>();foreach(int i in points){while(lower.Count>=2&&Turn(lower[^2],lower[^1],i)<=0)lower.RemoveAt(lower.Count-1);lower.Add(i);}
            var upper=new List<int>();foreach(int i in points.Reverse()){while(upper.Count>=2&&Turn(upper[^2],upper[^1],i)<=0)upper.RemoveAt(upper.Count-1);upper.Add(i);}
            var loop=lower.Take(lower.Count-1).Concat(upper.Take(upper.Count-1)).ToArray();
            var u=v[loop[1]]-v[loop[0]];var w=v[loop[2]]-v[loop[0]];
            BigInteger dot=((BigInteger)u.YRaw*w.ZRaw-(BigInteger)u.ZRaw*w.YRaw)*p.X+((BigInteger)u.ZRaw*w.XRaw-(BigInteger)u.XRaw*w.ZRaw)*p.Y+((BigInteger)u.XRaw*w.YRaw-(BigInteger)u.YRaw*w.XRaw)*p.Z;
            if(dot<0)Array.Reverse(loop);
            int start=Array.IndexOf(loop,loop.Min());faces.Add(Enumerable.Range(0,loop.Length).Select(i=>loop[(i+start)%loop.Length]).ToArray());
        }
        var used=faces.SelectMany(f=>f).Distinct().Order().ToArray();var index=used.Select((i,k)=>(i,k)).ToDictionary(t=>t.i,t=>t.k);
        var result=faces.Select(f=>f.Select(i=>index[i]).ToArray()).OrderBy(f=>string.Join(",",f.Select(i=>i.ToString("D2",System.Globalization.CultureInfo.InvariantCulture))),StringComparer.Ordinal).ToArray();
        return (used.Select(i=>v[i]).ToArray(),result);
    }
    private static (PhysicsVector3 Center,PhysicsMatrix3 Inertia) Integrate(PhysicsVector3[] vertices,int[][] faces)
    {
        BigInteger volume=0;var first=new BigInteger[3];var second=new BigInteger[6];
        foreach(var f in faces)for(int k=1;k<f.Length-1;k++)
        {
            var a=vertices[f[0]];var b=vertices[f[k]];var c=vertices[f[k+1]];
            BigInteger d=(BigInteger)a.XRaw*((BigInteger)b.YRaw*c.ZRaw-(BigInteger)b.ZRaw*c.YRaw)-(BigInteger)a.YRaw*((BigInteger)b.XRaw*c.ZRaw-(BigInteger)b.ZRaw*c.XRaw)+(BigInteger)a.ZRaw*((BigInteger)b.XRaw*c.YRaw-(BigInteger)b.YRaw*c.XRaw);
            volume+=d;long[][] q=[[a.XRaw,a.YRaw,a.ZRaw],[b.XRaw,b.YRaw,b.ZRaw],[c.XRaw,c.YRaw,c.ZRaw]];
            for(int i=0;i<3;i++)first[i]+=d*((BigInteger)q[0][i]+q[1][i]+q[2][i]);
            int n=0;for(int i=0;i<3;i++)for(int j=i;j<3;j++)
            {BigInteger sum=0;for(int t=0;t<3;t++)for(int u=0;u<3;u++)sum+=(t==u?2:1)*(BigInteger)q[t][i]*q[u][j];second[n++]+=d*sum;}
        }
        if(volume<=0)throw new RigidBodyException("HULL_VOLUME");
        long R(BigInteger n,BigInteger d)=>RigidShapeGeometry.Round(n,d);
        var center=new PhysicsVector3(R(first[0],4*volume),R(first[1],4*volume),R(first[2],4*volume));
        // Central moments: E[x_i*x_j] - E[x_i]*E[x_j], with a single final rounding.
        var central=new BigInteger[6];int at=0;for(int i=0;i<3;i++)for(int j=i;j<3;j++)central[at]=4*volume*second[at++]-5*first[i]*first[j];
        BigInteger denominator=80*volume*volume*S;
        long xx=R(central[3]+central[5],denominator),yy=R(central[0]+central[5],denominator),zz=R(central[0]+central[3],denominator);
        long xy=R(-central[1],denominator),xz=R(-central[2],denominator),yz=R(-central[4],denominator);
        return(center,new(xx,xy,xz,xy,yy,yz,xz,yz,zz));
    }
    public bool Equals(RigidConvexHull? other)=>ReferenceEquals(this,other)||other is not null&&_vertices.AsSpan().SequenceEqual(other._vertices);
    public override bool Equals(object? obj)=>obj is RigidConvexHull h&&Equals(h);
    public override int GetHashCode(){uint h=2166136261;foreach(var v in _vertices)foreach(long x in new[]{v.XRaw,v.YRaw,v.ZRaw}){h=unchecked((h^(uint)x)*16777619);h=unchecked((h^(uint)(x>>32))*16777619);}return unchecked((int)h);}
}
