using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // 109 header + 64*(145 state/flag + 1 geometry flag + 800 geometry)
    // + 16*36 planes + 64*262 joints/state + 8192*128 cache + 32 SHA.
    public const int MaximumShapeSnapshotBytes = 1126605;
    private static byte[] ShapeFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ShapeContractId + "|" + ShapeVelocityPhaseContractId + "|" + RigidJointSolver.ShapeVelocityContractId + "|" + RigidShapePositionSolver.ContractId + "|" + RigidShapeJointProjection.ContractId + "|" + RigidGeometry.ContractId + "|" + RigidShapeMassProperties.ContractId + "|" + RigidShapeCollision.ContractId + "|" + ContractId + "|" + RigidContactWorld.ContractId + "|" + RigidContactSolver.ContractId + "|" + RigidCollision.ContractId + "|" + FreeRigidBodyWorld.ContractId + "|" + RigidFrictionSolver.ContractId + "|" + RigidJointSolver.ContractId + "|" + PhysicsQuaternion.ContractId + "|" + PhysicsMath.ContractId + "|" + Fix64.ContractId));
    private static byte[] ConvexFingerprint => SHA256.HashData([..ShapeFingerprint,
        ..Encoding.UTF8.GetBytes(RigidConvexHull.ContractId + "|" + RigidShapeCollision.ConvexHullContractId
            + "|" + ConvexHullQueryContractId + "|" + ConvexHullSweepContractId)]);
    private static byte[] CompoundHullFingerprint => SHA256.HashData([..ConvexFingerprint,..Encoding.UTF8.GetBytes(CompoundHullContractId)]);
    private byte[] SaveShapes()
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        bool convex = _bodies.Any(b => b.Geometry?.ShapeKind == RigidGeometryKind.ConvexHull);
        bool compoundHull=CompoundHullProfileEnabled;
        w.Write(compoundHull ? "PHYCVX30"u8 : convex ? "PHYCVX29"u8 : "PHYSHAP2"u8); w.Write(compoundHull ? 30u : convex ? 29u : 2u);
        w.Write(compoundHull ? CompoundHullFingerprint : convex ? ConvexFingerprint : ShapeFingerprint); w.Write(Tick);
        Write(w, _settings.Gravity); w.Write(_settings.RestitutionRaw); w.Write(_settings.FrictionRaw); w.Write(_settings.WarmStart ? (byte)1 : (byte)0);
        w.Write(_bodies.Length); w.Write(_planes.Length); w.Write(_joints.Length); w.Write(_cache.Length);
        foreach (var b in _bodies)
        {
            var s = b.State; var d = s.Definition;
            w.Write(d.Id); w.Write((uint)d.Shape); w.Write(d.MassRaw); Write(w, d.Dimensions);
            Write(w, s.Position); Write(w, s.Velocity); Write(w, s.Orientation); Write(w, s.AngularMomentum); w.Write(b.IsStatic ? (byte)1 : (byte)0);
            w.Write(b.Geometry is null ? (byte)0 : (byte)1); if (b.Geometry is { } g) WriteGeometry(w, g,compoundHull);
        }
        foreach (var p in _planes) { w.Write(p.Id); Write(w, p.Normal); w.Write(p.OffsetRaw); }
        foreach (var j in _joints)
        {
            w.Write(j.Id); w.Write((uint)j.Kind); w.Write(j.BodyA); w.Write(j.BodyB);
            Write(w,j.LocalAnchorA); Write(w,j.LocalAnchorB); Write(w,j.LocalAxisA); Write(w,j.LocalAxisB); Write(w,j.LocalReferenceA); Write(w,j.LocalReferenceB);
            w.Write(j.LowerAngleRaw); w.Write(j.UpperAngleRaw); w.Write(j.MotorSpeedRaw); w.Write(j.MaximumMotorTorqueRaw);
            w.Write(j.LimitEnabled ? (byte)1 : (byte)0); w.Write(j.MotorEnabled ? (byte)1 : (byte)0);
        }
        foreach (var s in _jointStates) { w.Write(s.JointId); Write(w,s.LinearImpulse); Write(w,s.AlignmentImpulse); w.Write(s.LimitImpulseRaw); w.Write(s.MotorImpulseRaw); }
        foreach (var p in _cache)
        {
            w.Write(p.BodyA); w.Write(p.BodyB); w.Write(p.FeatureId); Write(w,p.LocalAnchorA); Write(w,p.LocalAnchorB); Write(w,p.Normal);
            w.Write(p.NormalImpulseRaw); Write(w,p.TangentImpulse); w.Write(p.ChildA); w.Write(p.ChildB);
        }
        w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > (compoundHull?MaximumCompoundHullSnapshotBytes:MaximumShapeSnapshotBytes)) throw new RigidBodyException("SHAPE_SNAPSHOT_LENGTH");
        return [..payload, ..SHA256.HashData(payload)];
    }
    private static void Write(BinaryWriter w, PhysicsQuaternion q) { w.Write(q.XRaw); w.Write(q.YRaw); w.Write(q.ZRaw); w.Write(q.WRaw); }
    private static void WriteGeometry(BinaryWriter w, RigidGeometry g,bool compoundHull=false)
    {
        if (g.Hull is { } hull)
        {
            w.Write((uint)g.ShapeKind); Write(w, g.Dimensions); var vertices = hull.Vertices;
            w.Write(vertices.Length); foreach (var vertex in vertices) Write(w, vertex); return;
        }
        w.Write((uint)g.ShapeKind); Write(w,g.Dimensions); var children = g.Children; w.Write(children.Length);
        foreach (var c in children)
        {
            w.Write(c.Id); w.Write((uint)c.Geometry.ShapeKind); Write(w,c.Geometry.Dimensions);
            if(c.Geometry.Hull is {} childHull)
            {
                if(!compoundHull)throw new RigidBodyException("COMPOUND_HULL_SNAPSHOT_PROFILE");
                var vertices=childHull.VertexData;w.Write(vertices.Length);foreach(var vertex in vertices)Write(w,vertex);
            }
            Write(w,c.LocalPosition); Write(w,c.LocalOrientation); w.Write(c.WeightRaw);
        }
    }
    private static PhysicsQuaternion ReadQuaternion(ref DynamicsReader r)
    {
        var q = new PhysicsQuaternion(r.Raw(),r.Raw(),r.Raw(),r.Raw());
        try { _ = q.ToMatrix3(); if (q != q.Canonicalize()) throw new RigidBodyException("SHAPE_SNAPSHOT_ORIENTATION"); }
        catch (ArgumentException) { throw new RigidBodyException("SHAPE_SNAPSHOT_ORIENTATION"); }
        catch (OverflowException) { throw new RigidBodyException("SHAPE_SNAPSHOT_ORIENTATION"); }
        return q;
    }
    private static RigidGeometry ReadGeometry(ref DynamicsReader r, bool convex,bool compoundHull=false)
    {
        var kind = (RigidGeometryKind)r.UInt(); var dimensions = r.Vector();
        if (kind == RigidGeometryKind.ConvexHull)
        {
            if (!convex || dimensions != default) throw new RigidBodyException("CONVEX_SNAPSHOT_GEOMETRY");
            int vertexCount = r.Count(32); var vertices = new PhysicsVector3[vertexCount];
            for (int i = 0; i < vertexCount; i++) vertices[i] = r.Vector();
            return RigidGeometry.ConvexHull(RigidConvexHull.FromCanonicalVertices(vertices));
        }
        int count = r.Count(8);
        var children = new RigidShapeChild[count]; uint previous = 0;
        for (int i = 0; i < count; i++)
        {
            uint id = r.UInt(); if (id <= previous) throw new RigidBodyException("SHAPE_SNAPSHOT_ORDER"); previous = id;
            var childKind = (RigidGeometryKind)r.UInt(); var childDimensions = r.Vector();
            if (childKind == RigidGeometryKind.Compound) throw new RigidBodyException("SHAPE_NESTING");
            RigidGeometry childGeometry;
            if(childKind==RigidGeometryKind.ConvexHull)
            {
                if(!compoundHull||childDimensions!=default)throw new RigidBodyException("COMPOUND_HULL_SNAPSHOT_PROFILE");
                int vertexCount=r.Count(RigidConvexHull.MaximumVertices);var vertices=new PhysicsVector3[vertexCount];
                for(int v=0;v<vertexCount;v++)vertices[v]=r.Vector();
                childGeometry=RigidGeometry.ConvexHull(RigidConvexHull.FromCanonicalVertices(vertices));
            }
            else childGeometry=new RigidGeometry(childKind,childDimensions);
            var localPosition = r.Vector(); var q = ReadQuaternion(ref r); long weight = r.Raw();
            children[i] = new(id,childGeometry,localPosition,q,weight);
        }
        return new(kind,dimensions,children);
    }
    private static RigidDynamicsWorld LoadShapes(ReadOnlySpan<byte> bytes, RigidStaticMeshCollider[]? meshContext = null, RigidCollisionConfiguration? collision = null,KinematicBodyMode[]? kinematics=null)
    {
        if (bytes.Length < 141 || bytes.Length > MaximumCompoundHullSnapshotBytes) throw new RigidBodyException("SHAPE_SNAPSHOT_LENGTH");
        Span<byte> digest = stackalloc byte[32]; SHA256.HashData(bytes[..^32],digest);
        if (!digest.SequenceEqual(bytes[^32..])) throw new RigidBodyException("SHAPE_SNAPSHOT_HASH");
        var r = new DynamicsReader(bytes[..^32]);
        var magic = r.Bytes(8);bool compoundHull=magic.SequenceEqual("PHYCVX30"u8); bool convex = compoundHull||magic.SequenceEqual("PHYCVX29"u8);
        if(bytes.Length>(compoundHull?MaximumCompoundHullSnapshotBytes:MaximumShapeSnapshotBytes))throw new RigidBodyException("SHAPE_SNAPSHOT_LENGTH");
        if (!convex && !magic.SequenceEqual("PHYSHAP2"u8) || r.UInt() != (compoundHull?30u:convex ? 29u : 2u)
            || !r.Bytes(32).SequenceEqual(compoundHull?CompoundHullFingerprint:convex ? ConvexFingerprint : ShapeFingerprint)) throw new RigidBodyException("SHAPE_SNAPSHOT_FORMAT");
        long tick = r.Raw(); var settings = new DynamicsSettings(r.Vector(),r.Raw(),r.Raw(),r.Flag());
        if (tick < 0) throw new RigidBodyException("DYNAMICS_TICK");
        int bodyCount = r.Count(64), planeCount = r.Count(16), jointCount = r.Count(MaximumJoints), cacheCount = r.Count(MaximumCache);
        var bodies = new ContactBody[bodyCount]; uint previous = 0; bool anyGeometry = false;
        for (int i = 0; i < bodyCount; i++)
        {
            uint id = r.UInt(); if (id <= previous) throw new RigidBodyException("SHAPE_SNAPSHOT_ORDER"); previous = id;
            var definition = new RigidBodyDefinition(id,(RigidShape)r.UInt(),r.Raw(),r.Vector());
            var position = r.Vector(); var velocity = r.Vector(); var q = ReadQuaternion(ref r); var momentum = r.Vector(); bool isStatic = r.Flag();
            RigidGeometry? geometry = r.Flag() ? ReadGeometry(ref r, convex,compoundHull) : null; anyGeometry |= geometry is not null;
            bodies[i] = ApplyKinematicContext(new(new(definition,position,velocity,q,momentum),isStatic,geometry),kinematics); RigidContactSolver.Validate(bodies[i]);
        }
        if (!anyGeometry) throw new RigidBodyException("SHAPE_SNAPSHOT_EMPTY_GEOMETRY");
        if (convex && !bodies.Any(b => b.Geometry?.ContainsConvexHull==true)) throw new RigidBodyException("CONVEX_SNAPSHOT_EMPTY");
        if(compoundHull&&!bodies.Any(b=>b.Geometry is {ShapeKind:RigidGeometryKind.Compound,ContainsConvexHull:true}))throw new RigidBodyException("COMPOUND_HULL_SNAPSHOT_EMPTY");
        // Each remaining region has a fixed stride; reject before further allocation.
        if (r.Remaining != 36 * planeCount + 262 * jointCount + 128 * cacheCount) throw new RigidBodyException("SHAPE_SNAPSHOT_LENGTH");
        var planes = new RigidPlane[planeCount]; previous = 0;
        for (int i=0;i<planeCount;i++) { uint id=r.UInt(); if(id<=previous) throw new RigidBodyException("SHAPE_SNAPSHOT_ORDER"); previous=id; planes[i]=new(id,r.Vector(),r.Raw()); }
        var joints = new JointDefinition[jointCount]; previous = 0;
        for (int i=0;i<jointCount;i++)
        {
            uint id=r.UInt(); if(id<=previous) throw new RigidBodyException("SHAPE_SNAPSHOT_ORDER"); previous=id;
            joints[i]=new(id,(JointKind)r.UInt(),r.UInt(),r.UInt(),r.Vector(),r.Vector(),r.Vector(),r.Vector(),r.Vector(),r.Vector(),r.Raw(),r.Raw(),r.Raw(),r.Raw(),r.Flag(),r.Flag());
        }
        var states=new JointState[jointCount];
        for(int i=0;i<jointCount;i++) states[i]=new(r.UInt(),r.Vector(),r.Vector(),r.Raw(),r.Raw());
        var cache=new PersistentContact[cacheCount];
        for(int i=0;i<cacheCount;i++) cache[i]=new(r.UInt(),r.UInt(),(ulong)r.Raw(),r.Vector(),r.Vector(),r.Vector(),r.Raw(),r.Vector(),r.UInt(),r.UInt());
        if(r.Remaining!=0) throw new RigidBodyException("SHAPE_SNAPSHOT_LENGTH");
        var world=new RigidDynamicsWorld(bodies,planes,settings,joints,meshes:meshContext,collision:collision,kinematicBodies:kinematics?.Select(m=>m.Id));
        world.ValidateState(world._bodies,cache,states); world._cache=cache; world._jointStates=states; world.Tick=tick;
        if (!world.SaveWithoutMesh().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("SHAPE_SNAPSHOT_CANONICAL");
        return world;
    }
}
