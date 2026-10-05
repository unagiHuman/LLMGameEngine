using System.Numerics;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    private static RigidStaticMesh MeshFloor(bool otherDiagonal=false)
    {
        PhysicsVector3 a=new(-8*S,0,-8*S),b=new(-8*S,0,8*S),c=new(8*S,0,8*S),d=new(8*S,0,-8*S);
        return RigidStaticMesh.Cook(otherDiagonal?[new(1,a,b,d),new(2,b,c,d)]:[new(1,a,b,c),new(2,a,c,d)],RigidMeshSidedness.FrontOnly);
    }
    private static RigidDynamicsWorld MeshFixture(bool reverse=false)
    {
        ContactBody[] bodies=[ShapeBody(1,RigidGeometry.Sphere(S/4),new(0,S/4,0)),ShapeBody(2,RigidGeometry.Capsule(S/4,0),new(S/2,S/4,0)),ShapeBody(3,RigidGeometry.Box(new(S/4,S/4,S/4)),new(3*S,S/4,0))];
        var joint=new JointDefinition(7,JointKind.BallSocket,1,2,new(S/4,0,0),new(-S/4,0,0),default,default,default,default);
        return new(reverse?bodies.Reverse():bodies,settings:new(new(0,-8*S,0),0,S/2,true),joints:[joint],sleep:new(QuietTicks:16),meshes:[new(100,MeshFloor(),default)]);
    }
    private static void RecordMesh(string name,RigidDynamicsWorld w,DynamicsStepResult result)
        => Payload.Add("mesh\t"+name+"\t"+w.Tick+"\t"+Convert.ToHexStringLower(SHA256.HashData(w.Save()))+"\t"+string.Join(';',result.Events.Select(e=>$"{e.Substep},{C(e.Contact)},{e.NormalImpulseRaw},{V(e.TangentImpulse)}")));
    private static DynamicsStepResult MeshResumeInput(RigidDynamicsWorld w)
    {var result=w.Tick==24?w.Step(impulses:[new(1,new(0,S/4,0),default)]):w.Step();RecordMesh("resume",w,result);return result;}

    // Independent exact closest finite triangle: enumerate edge projections and
    // an interior barycentric plane projection, compare rational squared lengths.
    private readonly record struct MeshOraclePoint(BigInteger X,BigInteger Y,BigInteger Z,BigInteger D);
    private static MeshOraclePoint MeshClosestOracle(PhysicsVector3 p,RigidMeshTriangle t)
    {
        BigInteger[] P=[p.XRaw,p.YRaw,p.ZRaw],A=[t.A.XRaw,t.A.YRaw,t.A.ZRaw],B=[t.B.XRaw,t.B.YRaw,t.B.ZRaw],C0=[t.C.XRaw,t.C.YRaw,t.C.ZRaw];
        static BigInteger[] Sub(BigInteger[] a,BigInteger[] b)=>a.Zip(b,(x,y)=>x-y).ToArray();
        static BigInteger Dot(BigInteger[] a,BigInteger[] b)=>a.Zip(b,(x,y)=>x*y).Aggregate(BigInteger.Zero,(x,y)=>x+y);
        var ab=Sub(B,A);var ac=Sub(C0,A);var ap=Sub(P,A);var candidates=new List<MeshOraclePoint>();
        foreach(var edge in new[]{(A,B),(B,C0),(C0,A)})
        {
            var e=Sub(edge.Item2,edge.Item1);var d=Dot(e,e);var n=BigInteger.Clamp(Dot(Sub(P,edge.Item1),e),0,d);
            candidates.Add(new(edge.Item1[0]*d+e[0]*n,edge.Item1[1]*d+e[1]*n,edge.Item1[2]*d+e[2]*n,d));
        }
        var aa=Dot(ab,ab);var bb=Dot(ab,ac);var cc=Dot(ac,ac);var pa=Dot(ap,ab);var pc=Dot(ap,ac);var den=aa*cc-bb*bb;
        var u=pa*cc-pc*bb;var v=pc*aa-pa*bb;
        if(u>=0&&v>=0&&u+v<=den)candidates.Add(new(A[0]*den+ab[0]*u+ac[0]*v,A[1]*den+ab[1]*u+ac[1]*v,A[2]*den+ab[2]*u+ac[2]*v,den));
        BigInteger Square(MeshOraclePoint q)=>(P[0]*q.D-q.X)*(P[0]*q.D-q.X)+(P[1]*q.D-q.Y)*(P[1]*q.D-q.Y)+(P[2]*q.D-q.Z)*(P[2]*q.D-q.Z);
        var best=candidates[0];foreach(var q in candidates.Skip(1))if(Square(q)*best.D*best.D<Square(best)*q.D*q.D)best=q;return best;
    }
    private static bool MeshAabbOverlap(PhysicsAabb a,PhysicsAabb b)=>a.Min.XRaw<=b.Max.XRaw&&b.Min.XRaw<=a.Max.XRaw&&a.Min.YRaw<=b.Max.YRaw&&b.Min.YRaw<=a.Max.YRaw&&a.Min.ZRaw<=b.Max.ZRaw&&b.Min.ZRaw<=a.Max.ZRaw;
    private static PhysicsAabb MeshTriangleBounds(RigidMeshTriangle t)
    {PhysicsVector3[] v=[t.A,t.B,t.C];return new(new(v.Min(x=>x.XRaw),v.Min(x=>x.YRaw),v.Min(x=>x.ZRaw)),new(v.Max(x=>x.XRaw),v.Max(x=>x.YRaw),v.Max(x=>x.ZRaw)));}
    private static bool MeshBoxSatOracle(ContactBody body,RigidMeshTriangle triangle)
    {
        var m=MatrixOracle(body.State.Orientation);var d=body.State.Definition.Dimensions;var corners=new List<PhysicsVector3>();
        for(int bits=0;bits<8;bits++)corners.Add(body.State.Position+MatrixVectorOracle(m,new((bits&1)==0?-d.XRaw:d.XRaw,(bits&2)==0?-d.YRaw:d.YRaw,(bits&4)==0?-d.ZRaw:d.ZRaw)));
        BigInteger[] A(PhysicsVector3 p)=>[p.XRaw,p.YRaw,p.ZRaw];
        BigInteger[] Cross(BigInteger[] a,BigInteger[] b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
        BigInteger Dot(BigInteger[] a,BigInteger[] b)=>a.Zip(b,(x,y)=>x*y).Aggregate(BigInteger.Zero,(x,y)=>x+y);
        PhysicsVector3[] points=[triangle.A,triangle.B,triangle.C];
        BigInteger[][] basis=[A(new(m.M11Raw,m.M21Raw,m.M31Raw)),A(new(m.M12Raw,m.M22Raw,m.M32Raw)),A(new(m.M13Raw,m.M23Raw,m.M33Raw))];
        var axes=new List<BigInteger[]>(basis){Cross(A(triangle.B-triangle.A),A(triangle.C-triangle.A))};
        for(int e=0;e<3;e++)foreach(var b in basis)axes.Add(Cross(A(points[(e+1)%3]-points[e]),b));
        foreach(var axis in axes)
        {
            if(axis.All(x=>x.IsZero))continue;var box=corners.Select(v=>Dot(A(v),axis)).ToArray();var tri=points.Select(v=>Dot(A(v),axis)).ToArray();
            if(box.Max()<tri.Min()||tri.Max()<box.Min())return false;
        }
        return true;
    }
    private static void StaticMeshSuite(string output)
    {
        long grid=S/65536;
        var seed=new[]{new RigidMeshTriangle(7,new(grid/2,0,0),new(0,0,S),new(S,0,0)),new RigidMeshTriangle(uint.MaxValue,new(-3*grid/2,0,-S),new(-S,0,-S),new(-S,0,0))};
        var cooked=RigidStaticMesh.Cook(seed);var bytes=cooked.Save();
        Check("mesh-cook-input-order",bytes.AsSpan().SequenceEqual(RigidStaticMesh.Cook(seed.Reverse()).Save()));
        Check("mesh-cook-cyclic-order",bytes.AsSpan().SequenceEqual(RigidStaticMesh.Cook(seed.Select(t=>new RigidMeshTriangle(t.Id,t.B,t.C,t.A))).Save()));
        Check("mesh-cook-rne-even",cooked.Triangles.Single(t=>t.Id==7).A.XRaw%grid==0&&cooked.Triangles.SelectMany(t=>new[]{t.A,t.B,t.C}).Any(v=>v.XRaw==-2*grid));
        var originalHash=cooked.AssetHash;seed[0]=seed[0] with{Id=8};var exposed=cooked.Triangles;exposed[0]=default;
        Check("mesh-cook-owned-immutable",cooked.AssetHash==originalHash&&cooked.Triangles[0].Id==7&&bytes.AsSpan().SequenceEqual(cooked.Save()));
        Check("mesh-cook-full-load",bytes.AsSpan().SequenceEqual(RigidStaticMesh.Load(bytes).Save())&&cooked.Equals(RigidStaticMesh.Load(bytes)));
        ShapeRejected("mesh-cook-zero-count",()=>RigidStaticMesh.Cook([]));ShapeRejected("mesh-cook-zero-id",()=>RigidStaticMesh.Cook([new(0,default,new(S,0,0),new(0,0,S))]));
        ShapeRejected("mesh-cook-duplicate-id",()=>RigidStaticMesh.Cook([cooked.Triangles[0],cooked.Triangles[0]]));
        ShapeRejected("mesh-cook-quantized-collapse",()=>RigidStaticMesh.Cook([new(1,default,new(grid/4,0,0),new(0,0,S))]));
        ShapeRejected("mesh-cook-skinny-altitude",()=>RigidStaticMesh.Cook([new(1,default,new(S,0,0),new(S,0,grid))]));
        ShapeRejected("mesh-cook-local-bound",()=>RigidStaticMesh.Cook([new(1,new(65*S,0,0),new(65*S,0,S),new(64*S,0,0))]));
        ShapeRejected("mesh-cook-count-cap",()=>RigidStaticMesh.Cook(Enumerable.Range(1,1025).Select(i=>new RigidMeshTriangle((uint)i,default,new(0,0,S),new(S,0,0)))));
        var corrupt=(byte[])bytes.Clone();corrupt[50]^=1;ShapeRejected("mesh-asset-hash",()=>RigidStaticMesh.Load(corrupt));ShapeRejected("mesh-asset-truncated",()=>RigidStaticMesh.Load(bytes.AsSpan(0,bytes.Length-1)));
        var triangles=Enumerable.Range(0,64).Select(i=>new RigidMeshTriangle((uint)i+1,new((i%8-4)*S,0,(i/8-4)*S),new((i%8-4)*S,0,(i/8-4)*S+S/2),new((i%8-4)*S+S/2,0,(i/8-4)*S))).ToArray();
        var bvh=RigidStaticMesh.Cook(triangles);Check("mesh-bvh-node-count",bvh.BvhNodeCount>1&&bvh.BvhNodeCount<=127);
        for(int i=0;i<128;i++)
        {
            long x=((i*17)%96-48)*S/8,z=((i*23)%96-48)*S/8;var bounds=new PhysicsAabb(new(x,-1,z),new(x+S/2,1,z+S/2));
            var brute=triangles.Where(t=>MeshAabbOverlap(bounds,MeshTriangleBounds(t))).Select(t=>t.Id).Order().ToArray();
            var actual=bvh.CandidateTriangleIds(bounds);Check("mesh-bvh-bruteforce-"+i,actual.SequenceEqual(brute));Payload.Add("mesh-bvh\t"+i+"\t"+string.Join(',',actual));
        }
        var tri=new RigidMeshTriangle(9,default,new(0,0,4*S),new(4*S,0,0));var single=RigidStaticMesh.Cook([tri]);var target=new RigidStaticMeshCollider(1,single,default);
        for(int i=0;i<192;i++)
        {
            var p=new PhysicsVector3(((i*13)%36-4)*S/8,(i%3==0?-1:1)*S/8,((i*19)%36-4)*S/8);var reference=MeshClosestOracle(p,tri);
            var q=new PhysicsVector3(QuantizeRational(reference.X,reference.D),QuantizeRational(reference.Y,reference.D),QuantizeRational(reference.Z,reference.D));long distance=LengthOracle(q-p);
            var contacts=RigidMeshCollision.AgainstMesh(ShapeBody(10,RigidGeometry.Sphere(S/4),p),target);
            Check("mesh-sphere-finite-oracle-hit-"+i,(distance<=S/4+64)==(contacts.Length>0));
            if(contacts.Length>0)
            {
                var c=contacts.Single();var delta=q-p;var n=new PhysicsVector3(QuantizeRational((BigInteger)delta.XRaw*S,distance),QuantizeRational((BigInteger)delta.YRaw*S,distance),QuantizeRational((BigInteger)delta.ZRaw*S,distance));
                Check("mesh-sphere-finite-oracle-depth-"+i,Math.Abs(c.PenetrationRaw-Math.Max(0,S/4-distance))<=512);
                Check("mesh-sphere-finite-oracle-normal-"+i,LengthOracle(c.Normal-n)<=512&&c.BodyA==10&&c.BodyB==1&&c.ChildB==0&&(uint)c.FeatureId==9);
            }
            Payload.Add("mesh-oracle\t"+i+"\t"+ShapeContacts(contacts));
        }
        var floor=MeshFloor();var mesh=new RigidStaticMeshCollider(100,floor,default);
        for(int i=0;i<128;i++)
        {
            var box=ShapeBody(10,RigidGeometry.Box(new(S/4,S/3,S/5)),new(((i*17)%40-4)*S/8,(i%7-3)*S/8,((i*11)%40-4)*S/8),q:FixtureQuaternion(.13*(i%5),.11*(i%3),.09*(i%7),.9));
            var contacts=RigidMeshCollision.AgainstMesh(box,target);Check("mesh-box-independent-sat13-"+i,MeshBoxSatOracle(box,tri)==(contacts.Length>0));Payload.Add("mesh-box-sat\t"+i+"\t"+ShapeContacts(contacts));
        }
        foreach(var g in new[]{RigidGeometry.Sphere(S/2),RigidGeometry.Box(new(S/2,S/2,S/2)),RigidGeometry.Capsule(S/8,S/2)})
        {
            var body=ShapeBody(1,g,new(-S,S/4,0));var actual=RigidMeshCollision.AgainstMesh(body,mesh);var plane=RigidShapeCollision.AgainstPlane(body,new(100,PhysicsVector3.UnitY,0));
            Check("mesh-largeface-plane-depth-"+g.ShapeKind,actual.Length>0&&Math.Abs(actual.Max(c=>c.PenetrationRaw)-plane.Max(c=>c.PenetrationRaw))<=512&&actual.All(c=>c.Normal==new PhysicsVector3(0,-S,0)));
        }
        var longCapsule=ShapeBody(1,RigidGeometry.Capsule(S/8,3*S),new(S,S/16,S),q:new PhysicsQuaternion(0,0,3037000500,3037000500).Canonicalize());
        Check("mesh-capsule-interior-crossing-endpoints-outside",RigidMeshCollision.AgainstMesh(longCapsule,new(100,single,default)).Length>0);
        PhysicsVector3 ca=new(-S/2,-S/2,0),cb=new(S/2,-S/2,0),cc=new(0,S/2,0);
        var internalFace=RigidStaticMesh.Cook([new(1,ca,cb,cc),new(2,cb,ca,new(0,-2*S,0)),new(3,cc,cb,new(2*S,S,0)),new(4,ca,cc,new(-2*S,S,0))]);
        var spanning=RigidMeshCollision.AgainstMesh(ShapeBody(1,RigidGeometry.Capsule(S/8,2*S)),new(100,internalFace,default));
        Check("mesh-coplanar-capsule-all-internal-face",spanning.Length>0&&spanning.All(c=>c.Normal==new PhysicsVector3(0,0,-S)&&c.PenetrationRaw==S/8));
        var diagonalCapsule=ShapeBody(1,RigidGeometry.Capsule(S/8,R("0.4242640687")),new(-S/4,S/5,0),q:FixtureQuaternion(0,0,.3826834323650898,.9238795325112867));
        var diagonalContacts=RigidMeshCollision.AgainstMesh(diagonalCapsule,new(100,MeshFloor(),default));var diagonalPlane=RigidShapeCollision.AgainstPlane(diagonalCapsule,new(100,PhysicsVector3.UnitY,0));
        Check("mesh-angled-capsule-seam-plane",diagonalContacts.Length>0&&diagonalContacts.All(c=>c.Normal==new PhysicsVector3(0,-S,0))&&Math.Abs(diagonalContacts.Max(c=>c.PenetrationRaw)-diagonalPlane.Max(c=>c.PenetrationRaw))<=512);
        var boundaryTriangle=new RigidMeshTriangle(1,default,new(0,0,2*S),new(2*S,0,0));var edgeCapsule=ShapeBody(1,RigidGeometry.Capsule(S/8,4*S),new(0,0,S));
        foreach(var sidedness in new[]{RigidMeshSidedness.TwoSided,RigidMeshSidedness.FrontOnly})
        {
            var edgeMesh=new RigidStaticMeshCollider(100,RigidStaticMesh.Cook([boundaryTriangle],sidedness),default);var edgeContacts=RigidMeshCollision.AgainstMesh(edgeCapsule,edgeMesh);
            Check("mesh-capsule-zero-side-facet-"+sidedness,edgeContacts.Length>0&&edgeContacts.All(c=>c.Normal==PhysicsVector3.UnitX&&c.PenetrationRaw==S/8));
            var edgeWorld=new RigidDynamicsWorld([edgeCapsule],meshes:[edgeMesh]);_=edgeWorld.Step();Check("mesh-capsule-zero-side-resolve-"+sidedness,edgeWorld.Bodies[0].State.Position.XRaw<0&&edgeWorld.Contacts.All(c=>c.PenetrationRaw<=S/2048));
        }
        foreach(var g in new[]{RigidGeometry.Sphere(S/8),RigidGeometry.Capsule(S/8,S/4)})
        {
            var body=ShapeBody(1,g,new(S/100,S/8- S/1000,0),q:g.ShapeKind==RigidGeometryKind.Capsule?new PhysicsQuaternion(0,0,3037000500,3037000500).Canonicalize():null);
            foreach(bool diagonal in new[]{false,true})Check("mesh-coplanar-seam-normal-"+g.ShapeKind+"-"+diagonal,RigidMeshCollision.AgainstMesh(body,new(100,MeshFloor(diagonal),default)).All(c=>c.Normal.XRaw==0&&c.Normal.ZRaw==0));
        }
        var front=RigidStaticMesh.Cook([tri],RigidMeshSidedness.FrontOnly);
        Check("mesh-front-reject-face-edge-vertex",new[]{new PhysicsVector3(S,-S/8,S),new PhysicsVector3(-S/16,-S/8,S),new PhysicsVector3(-S/16,-S/8,-S/16)}.All(p=>RigidMeshCollision.AgainstMesh(ShapeBody(10,RigidGeometry.Sphere(S/4),p),new(1,front,default)).Length==0));
        var zeroTie=RigidMeshCollision.AgainstMesh(ShapeBody(10,RigidGeometry.Sphere(S/4),new(S,0,S)),new(1,front,default));Check("mesh-front-zero-tie",zeroTie.Length>0&&zeroTie.All(c=>c.Normal.YRaw<0));
        var compound=RigidGeometry.Compound([new(7,RigidGeometry.Sphere(S/4),new(-S/2,0,0),PhysicsQuaternion.Identity,S),new(19,RigidGeometry.Box(new(S/4,S/4,S/4)),new(S/2,0,0),PhysicsQuaternion.Identity,S)]);
        Check("mesh-compound-stable-child",RigidMeshCollision.AgainstMesh(ShapeBody(1,compound,new(0,S/8,0)),mesh).Select(c=>c.ChildA).Distinct().Order().SequenceEqual(new uint[]{7,19}));
        MeshWorldSuite(output,mesh);
    }
    private static void MeshWorldSuite(string output,RigidStaticMeshCollider mesh)
    {
        var world=MeshFixture();var reordered=MeshFixture(true);Check("mesh-static-does-not-bridge",world.Islands.Length==2);
        for(int i=0;i<4;i++){var step=world.Step();var other=reordered.Step();RecordMesh("warm",world,step);Check("mesh-world-order-"+i,world.Save().AsSpan().SequenceEqual(reordered.Save())&&step.Events.SequenceEqual(other.Events));}
        var checkpoint=world.Save();Check("mesh-full-warm-save",world.ContactCache.Any(p=>p.NormalImpulseRaw>0)&&checkpoint.AsSpan(0,8).SequenceEqual("PHYMESH6"u8)&&checkpoint.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(checkpoint).Save()));
        File.WriteAllBytes(Path.Combine(output,"mesh-resume-snapshot.bin"),checkpoint);var replay=RigidDynamicsWorld.Load(checkpoint);int start=Payload.Count;
        for(int i=0;i<128;i++)
        {
            var result=MeshResumeInput(world);var other=replay.Tick==24?replay.Step(impulses:[new(1,new(0,S/4,0),default)]):replay.Step();
            Check("mesh-full-replay-"+i,world.Save().AsSpan().SequenceEqual(replay.Save())&&result.Events.SequenceEqual(other.Events));
            Check("mesh-residual-joint-budget-"+i,world.Contacts.All(c=>c.PenetrationRaw<=S/2048)&&world.JointDiagnostics.All(j=>j.AnchorErrorRaw<=S/1024&&j.AxisErrorRaw<=S/1024));
            if(world.Tick==24)Check("mesh-sleep-full-save",world.SleepStates.All(s=>s.IsSleeping)&&world.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(world.Save()).Save()));
            if(world.Tick==25)Check("mesh-wake-linked-only",!world.SleepStates[0].IsSleeping&&!world.SleepStates[1].IsSleeping&&world.SleepStates[2].IsSleeping);
        }
        File.WriteAllText(Path.Combine(output,"mesh-resume-expected.tsv"),string.Join('\n',Payload.Skip(start))+"\n",new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(output,"mesh-resume-final.bin"),world.Save());
        var before=world.Save();ShapeRejected("mesh-input-atomic-reject",()=>world.Step(impulses:[new(1,new(32*S,0,0),new(0,16*S,0))]));Check("mesh-input-full-state-retained",before.AsSpan().SequenceEqual(world.Save()));
        var changed=new RigidDynamicsWorld(world.Bodies,settings:world.Settings,joints:world.Joints,sleep:world.SleepConfiguration,meshes:[mesh with{Position=new(0,-S,0)}]);
        ShapeRejected("mesh-foreign-placement-restore",()=>world.Restore(changed.Save()));Check("mesh-foreign-restore-atomic",before.AsSpan().SequenceEqual(world.Save()));
        var meshCcd=new RigidDynamicsWorld(world.Bodies,continuousBodies:[1],meshes:[mesh]);Check("mesh-ccd-admitted-full-save",meshCcd.MeshCcdProfile&&meshCcd.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(meshCcd.Save()).Save()));ShapeRejected("mesh-body-id-collision",()=>new RigidDynamicsWorld(world.Bodies,meshes:[mesh with{Id=1}]));
        ShapeRejected("mesh-collider-placement-bound",()=>new RigidDynamicsWorld(world.Bodies,meshes:[mesh with{Position=new(1024*S,0,0)}]));
        var corrupt=(byte[])checkpoint.Clone();corrupt[60]^=1;ShapeRejected("mesh-world-hash",()=>RigidDynamicsWorld.Load(corrupt));ShapeRejected("mesh-world-truncated",()=>RigidDynamicsWorld.Load(checkpoint.AsSpan(0,checkpoint.Length-1)));
        // A valid SHA cannot turn an unknown Triangle feature into a valid cache.
        var unknown=(byte[])checkpoint.Clone();int assetLength=BinaryPrimitives.ReadInt32LittleEndian(unknown.AsSpan(80)), outerNested=84+assetLength;
        int activityLength=BinaryPrimitives.ReadInt32LittleEndian(unknown.AsSpan(48)), shapeLength=BinaryPrimitives.ReadInt32LittleEndian(unknown.AsSpan(outerNested+44)), shapeStart=outerNested+52;
        int cacheStart=shapeStart+shapeLength-32-128*RigidDynamicsWorld.Load(checkpoint).ContactCache.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(unknown.AsSpan(cacheStart+8),9999);
        SHA256.HashData(unknown.AsSpan(shapeStart,shapeLength-32)).CopyTo(unknown,shapeStart+shapeLength-32);
        SHA256.HashData(unknown.AsSpan(outerNested,activityLength-32)).CopyTo(unknown,outerNested+activityLength-32);
        SHA256.HashData(unknown.AsSpan(0,unknown.Length-32)).CopyTo(unknown,unknown.Length-32);
        ShapeRejected("mesh-rehashed-unknown-triangle-cache",()=>RigidDynamicsWorld.Load(unknown));
        foreach(var g in new[]{RigidGeometry.Sphere(S/4),RigidGeometry.Box(new(S/4,S/4,S/4)),RigidGeometry.Capsule(S/8,S/4)})
        {
            var drop=new RigidDynamicsWorld([ShapeBody(1,g,new(-2*S,S,0))],settings:new(new(0,-8*S,0),0,S/2,true),meshes:[mesh]);
            for(int i=0;i<96;i++){var step=drop.Step();Check("mesh-drop-budget-"+g.ShapeKind+"-"+i,drop.Contacts.All(c=>c.PenetrationRaw<=S/2048));if(i%8==0)RecordMesh("drop-"+g.ShapeKind,drop,step);}
            Payload.Add("mesh-drop-state\t"+g.ShapeKind+"\t"+V(drop.Bodies[0].State.Position)+"\t"+V(drop.Bodies[0].State.Velocity)+"\t"+Q(drop.Bodies[0].State.Orientation)+"\t"+ShapeContacts(drop.Contacts)+"\tcache="+drop.ContactCache.Length);
            Check("mesh-drop-rest-"+g.ShapeKind,drop.ContactCache.Length>0&&drop.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(drop.Save()).Save()));
        }
        // Old Geometry=null Box also needs angular pose projection on a finite face.
        var legacy=new ContactBody(new(new(1,RigidShape.Box,2*S,new(S/4,S/4,S/4)),new(-2*S,S,0),default,FixtureQuaternion(0,0,.1,.99),default));
        var old=new RigidDynamicsWorld([legacy],settings:new(new(0,-8*S,0),0,S/2,true),meshes:[mesh]);for(int i=0;i<64;i++)_=old.Step();
        Check("mesh-legacy-box-full-save",old.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(old.Save()).Save())&&old.Contacts.All(c=>c.PenetrationRaw<=S/2048)&&old.Bodies[0].State.Velocity.LengthRaw()<S/8);
        foreach(bool diagonal in new[]{false,true})foreach(var geometry in new[]{RigidGeometry.Sphere(S/4),RigidGeometry.Box(new(S/4,S/4,S/4)),RigidGeometry.Capsule(S/8,S/4)})
        {
            var sliding=new RigidDynamicsWorld([ShapeBody(1,geometry,new(-S,geometry.ShapeKind==RigidGeometryKind.Capsule?S/8:S/4,0),q:geometry.ShapeKind==RigidGeometryKind.Capsule?new PhysicsQuaternion(0,0,3037000500,3037000500).Canonicalize():null,velocity:new(S,0,0))],settings:new(new(0,-8*S,0),0,0,true),meshes:[new(100,MeshFloor(diagonal),default)]);
            for(int i=0;i<128;i++){_=sliding.Step();bool flat=sliding.Bodies[0].State.Velocity.XRaw==S&&sliding.Bodies[0].State.Velocity.ZRaw==0&&sliding.Contacts.All(c=>c.Normal.XRaw==0&&c.Normal.ZRaw==0);if(!flat)Payload.Add("mesh-seam-state\t"+geometry.ShapeKind+"-"+diagonal+"-"+i+"\t"+V(sliding.Bodies[0].State.Position)+"\t"+V(sliding.Bodies[0].State.Velocity)+"\t"+Q(sliding.Bodies[0].State.Orientation)+"\t"+ShapeContacts(sliding.Contacts));Check("mesh-frictionless-seam-slide-"+geometry.ShapeKind+"-"+diagonal+"-"+i,flat);}
        }
        var slopeMesh=RigidStaticMesh.Cook([new(1,new(-4*S,-S/2,-4*S),new(-4*S,-S/2,4*S),new(4*S,S/2,4*S)),new(2,new(-4*S,-S/2,-4*S),new(4*S,S/2,4*S),new(4*S,S/2,-4*S))],RigidMeshSidedness.FrontOnly);
        var slope=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/4),new(0,S,0))],settings:new(new(0,-8*S,0),0,0,true),meshes:[new(100,slopeMesh,default)]);
        for(int i=0;i<96;i++){var step=slope.Step();if(i%8==0)RecordMesh("slope",slope,step);Check("mesh-slope-budget-"+i,slope.Contacts.All(c=>c.PenetrationRaw<=S/2048));}
        Check("mesh-slope-slides-downhill",slope.Bodies[0].State.Position.XRaw<0&&slope.Bodies[0].State.Velocity.XRaw<0);
        var gapMesh=RigidStaticMesh.Cook([new(1,new(-4*S,0,-2*S),new(-4*S,0,2*S),new(-S,0,2*S)),new(2,new(-4*S,0,-2*S),new(-S,0,2*S),new(-S,0,-2*S)),new(3,new(S,0,-2*S),new(S,0,2*S),new(4*S,0,2*S)),new(4,new(S,0,-2*S),new(4*S,0,2*S),new(4*S,0,-2*S))],RigidMeshSidedness.FrontOnly);
        var gap=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/4),new(0,S,0))],settings:new(new(0,-8*S,0)),meshes:[new(100,gapMesh,default)]);for(int i=0;i<48;i++)_=gap.Step();
        Check("mesh-finite-gap-falls-through",gap.Bodies[0].State.Position.YRaw<0&&gap.ContactCache.Length==0&&gap.Contacts.Length==0);
        var finitePatch=RigidStaticMesh.Cook([new(1,new(-S,0,-S),new(-S,0,S),new(S,0,S)),new(2,new(-S,0,-S),new(S,0,S),new(S,0,-S))],RigidMeshSidedness.FrontOnly);
        var rotatingOverhang=ShapeBody(1,RigidGeometry.Capsule(S/8,R("3.4")),new(R("-2.35"),R("0.4"),0),q:new PhysicsQuaternion(0,0,3037000500,3037000500).Canonicalize());
        rotatingOverhang=rotatingOverhang with{State=rotatingOverhang.State with{AngularMomentum=RigidShapeMassProperties.BodyInertia(rotatingOverhang).Transform(new(0,0,R("-15.5")))}};
        var patchWorld=new RigidDynamicsWorld([rotatingOverhang],meshes:[new(100,finitePatch,default)]);var patchStep=patchWorld.Step();RecordMesh("capsule-certified-overhang",patchWorld,patchStep);
        Check("mesh-capsule-certified-patch-step",patchWorld.Tick==1&&patchWorld.Contacts.All(c=>c.PenetrationRaw<=RigidContactWorld.MaximumResidualRaw));Check("mesh-capsule-certified-patch-save",patchWorld.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(patchWorld.Save()).Save()));
        var crowdedAsset=RigidStaticMesh.Cook(Enumerable.Range(1,1024).Select(i=>new RigidMeshTriangle((uint)i,new(-S,0,-S),new(-S,0,S),new(S,0,0))));
        ShapeRejected("mesh-world-initial-contact-cap",()=>new RigidDynamicsWorld(Enumerable.Range(1,9).Select(i=>ShapeBody((uint)i,RigidGeometry.Sphere(S/4),new(0,S/4,0))),meshes:[new(100,crowdedAsset,default)]));
        var maximumAssets=new RigidDynamicsWorld([ShapeBody(1,RigidGeometry.Sphere(S/4),new(0,2*S,0))],meshes:Enumerable.Range(100,16).Select(i=>new RigidStaticMeshCollider((uint)i,crowdedAsset,default)));
        Check("mesh-max-cooked-assets-full-save",maximumAssets.Save().Length<RigidDynamicsWorld.MaximumMeshSnapshotBytes&&maximumAssets.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(maximumAssets.Save()).Save()));
    }
}
