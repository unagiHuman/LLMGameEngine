using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics.SoftStep;

/// <summary>
/// Save format of the SoftStep world: magic "PHYSOFT1" (or "PHYSOFT2", J24b: a world with collision filters or sensors;
/// the plane and body records then end with the filter group, mask and sensor flag), SHA-256 of the contract id, then
/// every value that changes the next tick (settings, tick, planes, bodies with pending
/// forces, persistent broad-phase boxes and sleep state, pairs with remembered impulses). Floats are
/// stored as their bits (little endian). The broad-phase order and the id lookup are
/// rebuilt on Load by a unique sort, so they are not stored.
/// J24c: "PHYSOFT3" when a body is a convex polyhedron: as PHYSOFT2, with the table of convex shapes (vertices and faces as
/// given; Load builds them again) before the bodies, and each body record ending with its shape's index in it (-1 none).
/// J24d: "PHYSOFT4" when the world has a static mesh: as PHYSOFT3, with the table of meshes after the convex shapes (id,
/// kind, first triangle id, pose, material, filter, then the height field's sizes and heights or the triangle mesh's
/// vertices and indices as given; Load builds them again). Its contract is <see cref="SoftSave.ConvexContractId"/>.
/// J24d: "PHYSOFT5" when the world has a joint: as PHYSOFT4 (the mesh table may be empty), with the joint table after the
/// contact list (definitions in id order and each joint's remembered impulses). Same contract as PHYSOFT4.
/// "PHYSOFT6" when the world has a compound body or a cone-twist joint: as PHYSOFT5 (the joint table may be empty), with the table
/// of compound shapes after the convex shapes (a part: kind, half extents, offset, rotation, segments, material class,
/// sensor, convex shape index), each body record ending with its compound's index (-1 none) and its first shape id, and
/// each joint record with its swing and twist limits. Same contract as PHYSOFT4.
/// </summary>
public static class SoftSave
{
    /// <summary>Contract of this solver's numbers and order (changes when the results may change).</summary>
    public const string ContractId = "engine.physics.softstep/v1 s6 float32 2026-12-20";
    /// <summary>S6: older contracts whose saves have the same bytes (PHYSOFT1〜3) and load only with
    /// <see cref="SoftLoadOptions.ContinueOlderContract"/>.</summary>
    public static IReadOnlyList<string> OlderContractIds { get; } = ["engine.physics.softstep/v1 s4 float32 2026-12-19"];
    /// <summary>Contract written into the saves of worlds with a convex polyhedron (PHYSOFT3) or a cylinder (PHYSOFT2). J24d: their
    /// contacts keep loaded points and near-tied faces and axes from tick to tick (piles of them fall asleep), so they continue
    /// differently from the J24c fix ("convex2"); worlds with only boxes and spheres keep <see cref="ContractId"/>, their bits and
    /// their bytes.</summary>
    public const string ConvexContractId = "engine.physics.softstep/v1 s6 hull3 float32 2026-12-20";
    /// <summary>As <see cref="OlderContractIds"/>, for saves of worlds with a convex polyhedron or a cylinder.</summary>
    public static IReadOnlyList<string> OlderConvexContractIds { get; } = ["engine.physics.softstep/v1 s6 convex2 float32 2026-12-20", ContractId, .. OlderContractIds];
    /// <summary>First eight bytes of a SoftStep save.</summary>
    public static ReadOnlySpan<byte> Magic => "PHYSOFT1"u8;
    /// <summary>J24b: first eight bytes of a save of a world with collision filters or sensors (written only then, so a
    /// world without them keeps the PHYSOFT1 bytes that older builds read).</summary>
    public static ReadOnlySpan<byte> MagicFilters => "PHYSOFT2"u8;
    /// <summary>J24c: first eight bytes of a save of a world with a convex polyhedron (written only then).</summary>
    public static ReadOnlySpan<byte> MagicConvex => "PHYSOFT3"u8;
    /// <summary>J24d: first eight bytes of a save of a world with a static mesh (written only then).</summary>
    public static ReadOnlySpan<byte> MagicMesh => "PHYSOFT4"u8;
    /// <summary>J24d: first eight bytes of a save of a world with a joint (written only then).</summary>
    public static ReadOnlySpan<byte> MagicJoint => "PHYSOFT5"u8;
    /// <summary>First eight bytes of a save of a world with a compound body or a cone-twist joint (written only then).</summary>
    public static ReadOnlySpan<byte> MagicCompound => "PHYSOFT6"u8;
    /// <summary>First eight bytes of a RigidDynamicsWorld save (rejected with SOFT_SAVE_OLD_SOLVER).</summary>
    public static ReadOnlySpan<byte> OldSolverMagic => "PHYDYN01"u8;

    /// <summary>SHA-256 of <see cref="ContractId"/>.</summary>
    public static byte[] ContractFingerprint() => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId));

    /// <summary>The contract this build writes: <see cref="ConvexContractId"/> for a world with a convex polyhedron or a cylinder.</summary>
    internal static string Current(bool convex) => convex ? ConvexContractId : ContractId;

    /// <summary>SHA-256 of <see cref="Current"/>.</summary>
    internal static byte[] Fingerprint(bool convex) => SHA256.HashData(Encoding.UTF8.GetBytes(Current(convex)));

    // The contract whose fingerprint this is: this build's, an older one with the same bytes, or null.
    internal static string? ContractOf(ReadOnlySpan<byte> fingerprint, bool convex)
    {
        if (fingerprint.SequenceEqual(Fingerprint(convex))) return Current(convex);
        foreach (string id in convex ? OlderConvexContractIds : OlderContractIds)
            if (fingerprint.SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(id)))) return id;
        return null;
    }
}

public sealed partial class SoftWorld
{
    /// <summary>Saves the accepted state. Saving does not change the world.</summary>
    public byte[] Save()
    {
        if (pairFriction is not null)
            throw new SoftPhysicsException("SOFT_SAVE_PAIR_MATERIALS", "a world with a pair material table (SetPairMaterials) is not saved.");
        var b = bodies;
        var c = contacts;
        int points = c.TotalPoints();
        var shapes = ConvexTable(out var shapeIndex);
        var compounds = CompoundTable(out var compoundIndex);
        bool v6 = compounds.Count > 0;
        for (int i = 0; i < jointCount && !v6; i++) v6 = joints[i].J.Kind == SoftJointKind.ConeTwist;
        bool v5 = jointCount > 0 || v6;   // J24d: joints
        bool v4 = meshes.Length > 0 || v5;   // J24d
        bool v3 = shapes.Count > 0 || v4;
        bool hull = v3;   // J24d: a cylinder also takes the hull contract
        for (int i = 0; i < b.Count && !hull; i++) hull = b.Kind[i] == (byte)SoftShapeKind.Cylinder;
        bool v2 = v3 || UsesFilters();
        int extra = v2 ? FilterRecordBytes : 0, bodyExtra = (v2 ? FilterRecordBytes + 1 : 0) + (v3 ? 4 : 0) + (v6 ? 8 : 0);
        int tableBytes = 0;
        if (v3)
        {
            tableBytes = 4;
            foreach (var sh in shapes)
            {
                tableBytes += 8 + sh.VertexCount * 12;
                for (int f = 0; f < sh.FaceCount; f++) tableBytes += 4 + sh.Face(f).Length * 4;
            }
        }
        if (v6)
        {
            tableBytes += 4;
            foreach (var sh in compounds) tableBytes += 4 + sh.Count * CompoundPartBytes;
        }
        if (v4)
        {
            tableBytes += 4;
            foreach (var mi in meshes)
            {
                var sh = mi.Mesh.Shape;
                tableBytes += MeshRecordBytes + (sh.IsHeightfield ? 12 + sh.Heights.Length * 4 : 8 + sh.VertexCount * 12 + sh.Indices.Length * 4);
            }
        }
        int size = 8 + 32 + 16 * 4 + 9 + 8 + 4 + planes.Length * (32 + extra) + tableBytes + 4 + b.Count * (BodyRecordBytes + bodyExtra)
            + 4 + c.Count * 10 + points * 45 + (v5 ? 4 + jointCount * (JointRecordBytes + (v6 ? 8 : 0)) : 0);
        var w = new Writer(new byte[size]);
        w.Bytes(v6 ? SoftSave.MagicCompound : v5 ? SoftSave.MagicJoint : v4 ? SoftSave.MagicMesh : v3 ? SoftSave.MagicConvex : v2 ? SoftSave.MagicFilters : SoftSave.Magic);
        w.Bytes(SoftSave.Fingerprint(hull));
        var s = settings;
        w.F(s.Gravity.X); w.F(s.Gravity.Y); w.F(s.Gravity.Z);
        w.I(s.TickRate); w.I(s.Substeps);
        w.F(s.ContactHertz); w.F(s.ContactDampingRatio); w.F(s.MaxPushOutSpeed); w.F(s.LinearSlop); w.F(s.SpeculativeDistance);
        w.F(s.AabbMargin); w.F(s.RestitutionThreshold); w.F(s.MaxLinearSpeed); w.F(s.MaxAngularSpeed); w.F(s.WorldHalfExtent);
        w.F(s.ContactRefreshDistance);
        w.B(s.SleepEnabled ? (byte)1 : (byte)0); w.F(s.SleepSpeed); w.F(s.SleepTime);
        w.L(tick);
        w.I(planes.Length);
        foreach (var p in planes)
        {
            w.U(p.Id); w.F(p.Normal.X); w.F(p.Normal.Y); w.F(p.Normal.Z); w.F(p.Offset); w.F(p.Material.Friction); w.F(p.Material.Restitution); w.F(p.Material.RollingResistance);
            if (v2) { w.U(p.FilterGroup); w.U(p.FilterMask); w.B(p.IsSensor ? (byte)1 : (byte)0); }
        }
        if (v3)
        {
            w.I(shapes.Count);
            foreach (var sh in shapes)
            {
                w.I(sh.VertexCount); w.I(sh.FaceCount);
                for (int k = 0; k < sh.VertexCount; k++) { var p = sh.Vertex(k); w.F(p.X); w.F(p.Y); w.F(p.Z); }
                for (int f = 0; f < sh.FaceCount; f++)
                {
                    var face = sh.Face(f);
                    w.I(face.Length);
                    foreach (int x in face) w.I(x);
                }
            }
        }
        if (v6)
        {
            w.I(compounds.Count);
            foreach (var sh in compounds)
            {
                w.I(sh.Count);
                for (int k = 0; k < sh.Count; k++)
                {
                    ref readonly SoftCompoundPart p = ref sh.Part(k);
                    w.B((byte)p.Shape); w.F(p.HalfExtents.X); w.F(p.HalfExtents.Y); w.F(p.HalfExtents.Z);
                    w.F(p.Offset.X); w.F(p.Offset.Y); w.F(p.Offset.Z);
                    w.F(p.Rotation.X); w.F(p.Rotation.Y); w.F(p.Rotation.Z); w.F(p.Rotation.W);
                    w.B(p.Segments); w.B(p.MaterialClass); w.B(p.IsSensor ? (byte)1 : (byte)0);
                    var hullShape = p.Convex;
                    w.I(hullShape is null ? -1 : shapes.FindIndex(x => ReferenceEquals(x, hullShape)));
                }
            }
        }
        if (v4)
        {
            w.I(meshes.Length);
            foreach (var mi in meshes)
            {
                var m = mi.Mesh; var sh = m.Shape;
                w.U(m.Id); w.B(sh.IsHeightfield ? (byte)1 : (byte)0); w.U(mi.First);
                w.F(m.Position.X); w.F(m.Position.Y); w.F(m.Position.Z);
                w.F(m.Rotation.X); w.F(m.Rotation.Y); w.F(m.Rotation.Z); w.F(m.Rotation.W);
                w.F(m.Material.Friction); w.F(m.Material.Restitution); w.F(m.Material.RollingResistance);
                w.U(m.FilterGroup); w.U(m.FilterMask);
                if (sh.IsHeightfield)
                {
                    w.I(sh.SizeX); w.I(sh.SizeY); w.F(sh.ElementSize);
                    foreach (float h in sh.Heights) w.F(h);
                }
                else
                {
                    w.I(sh.VertexCount);
                    for (int k = 0; k < sh.VertexCount; k++) { var p = sh.Vertex(k); w.F(p.X); w.F(p.Y); w.F(p.Z); }
                    w.I(sh.Indices.Length);
                    foreach (int x in sh.Indices) w.I(x);
                }
            }
        }
        w.I(b.Count);
        for (int i = 0; i < b.Count; i++)
        {
            w.U(b.Id[i]); w.B(b.Kind[i]); w.B(b.Static[i]);
            for (int col = 0; col < SoftBodyColumns.FloatColumns; col++) w.F(b.F[col][i]);
            w.B(b.Asleep[i]); w.I(b.Quiet[i]); w.U(b.Island[i]);
            if (v2) { w.U(b.Group[i]); w.U(b.Mask[i]); w.B(b.Sensor[i]); w.B(b.Segments[i]); }
            if (v3) w.I(shapeIndex[i]);
            if (v6) { w.I(compoundIndex[i]); w.U(b.PartFirst[i]); }
        }
        w.I(c.Count);
        for (int k = 0; k < c.Count; k++)
        {
            w.UL(c.Keys[k]);
            int pc = c.PointCount[k];
            w.B((byte)pc);
            w.B(c.Color[k]);
            for (int q = 0; q < pc; q++)
            {
                ref readonly SoftStoredPoint sp = ref c.Points[k * 4 + q];
                w.U(sp.Feature); w.F(sp.NormalImpulse); w.F(sp.FrictionImpulse.X); w.F(sp.FrictionImpulse.Y); w.F(sp.FrictionImpulse.Z);
                w.B(sp.HasAnchor);
                w.F(sp.AnchorA.X); w.F(sp.AnchorA.Y); w.F(sp.AnchorA.Z); w.F(sp.AnchorB.X); w.F(sp.AnchorB.Y); w.F(sp.AnchorB.Z);
            }
        }
        if (v5)
        {
            w.I(jointCount);
            for (int i = 0; i < jointCount; i++)
            {
                var j = joints[i].J;
                w.U(j.Id); w.B((byte)j.Kind); w.U(j.BodyA); w.U(j.BodyB);
                w.F(j.AnchorA.X); w.F(j.AnchorA.Y); w.F(j.AnchorA.Z); w.F(j.AnchorB.X); w.F(j.AnchorB.Y); w.F(j.AnchorB.Z);
                w.F(j.AxisA.X); w.F(j.AxisA.Y); w.F(j.AxisA.Z); w.F(j.AxisB.X); w.F(j.AxisB.Y); w.F(j.AxisB.Z);
                w.F(j.Relative.X); w.F(j.Relative.Y); w.F(j.Relative.Z); w.F(j.Relative.W);
                w.F(j.Distance); w.F(j.MaxForce);
                w.B(j.CollideConnected ? (byte)1 : (byte)0); w.B(j.Enabled ? (byte)1 : (byte)0); w.B(j.MotorEnabled ? (byte)1 : (byte)0);
                w.F(j.MotorSpeed); w.F(j.MotorMaxForce);
                if (v6) { w.F(j.SwingLimit); w.F(j.TwistLimit); }
                for (int k = 0; k < JointSlots; k++) w.F(jointImpulse[i * JointSlots + k]);
            }
        }
        if (w.Position != size) throw new InvalidOperationException("SoftStep save size mismatch.");
        return w.Buffer;
    }

    /// <summary>
    /// Loads a SoftStep save. A RigidDynamicsWorld save (PHYDYN01) stops with SOFT_SAVE_OLD_SOLVER;
    /// another contract stops with SOFT_SAVE_CONTRACT; damaged data with SOFT_SAVE_TRUNCATED or SOFT_SAVE_INVALID.
    /// </summary>
    public static SoftWorld Load(ReadOnlySpan<byte> data) => Load(data, SoftLoadOptions.None);

    /// <summary>
    /// S6: as <see cref="Load(ReadOnlySpan{byte})"/>; with <see cref="SoftLoadOptions.ContinueOlderContract"/> a save of an
    /// older contract with the same bytes also loads and continues with this build's solver (not bit for bit with the
    /// build that wrote it). <see cref="LoadedContract"/> names the contract the save was written under.
    /// </summary>
    public static SoftWorld Load(ReadOnlySpan<byte> data, SoftLoadOptions options)
    {
        if (data.Length >= 8 && data[..8].SequenceEqual(SoftSave.OldSolverMagic))
            throw new SoftPhysicsException("SOFT_SAVE_OLD_SOLVER", "this is a RigidDynamicsWorld save (PHYDYN01); load it with RigidDynamicsWorld. SoftStep reads only PHYSOFT1.");
        bool v6 = data.Length >= 8 && data[..8].SequenceEqual(SoftSave.MagicCompound);
        bool v5 = v6 || (data.Length >= 8 && data[..8].SequenceEqual(SoftSave.MagicJoint));   // J24d: joints
        bool v4 = v5 || (data.Length >= 8 && data[..8].SequenceEqual(SoftSave.MagicMesh));   // J24d
        bool v3 = v4 || (data.Length >= 8 && data[..8].SequenceEqual(SoftSave.MagicConvex));
        bool v2 = v3 || (data.Length >= 8 && data[..8].SequenceEqual(SoftSave.MagicFilters));
        if (data.Length < 8 || (!v2 && !data[..8].SequenceEqual(SoftSave.Magic)))
            throw new SoftPhysicsException("SOFT_SAVE_MAGIC", "not a SoftStep save (expected PHYSOFT1 to PHYSOFT6).");
        int extra = v2 ? FilterRecordBytes : 0, bodyExtra = (v2 ? FilterRecordBytes + 1 : 0) + (v3 ? 4 : 0) + (v6 ? 8 : 0);
        var r = new Reader(data);
        r.Skip(8);
        byte[] fingerprint = r.Bytes(32).ToArray();
        // J24d: a PHYSOFT2 world with a cylinder has the hull contract; known once the bodies are read. A world without a body
        // (or with boxes and spheres only) checks here, so another contract stops before the records are read.
        string? contract = v3 ? SoftSave.ContractOf(fingerprint, true) : SoftSave.ContractOf(fingerprint, false) ?? SoftSave.ContractOf(fingerprint, true);
        if (contract is null)
            throw new SoftPhysicsException("SOFT_SAVE_CONTRACT", $"the save was written under another SoftStep contract; this build reads '{SoftSave.Current(v3)}'.");
        var settings = new SoftWorldSettings
        {
            Gravity = new(r.F(), r.F(), r.F()),
            TickRate = r.I(),
            Substeps = r.I(),
            ContactHertz = r.F(),
            ContactDampingRatio = r.F(),
            MaxPushOutSpeed = r.F(),
            LinearSlop = r.F(),
            SpeculativeDistance = r.F(),
            AabbMargin = r.F(),
            RestitutionThreshold = r.F(),
            MaxLinearSpeed = r.F(),
            MaxAngularSpeed = r.F(),
            WorldHalfExtent = r.F(),
            ContactRefreshDistance = r.F(),
            SleepEnabled = SleepFlag(r.B()),
            SleepSpeed = r.F(),
            SleepTime = r.F(),
        };
        long tick = r.L();
        if (tick < 0) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"tick {tick} is negative.");
        int planeCount = r.Count(32 + extra);
        var planes = new SoftPlane[planeCount];
        for (int i = 0; i < planeCount; i++)
        {
            planes[i] = new(r.U(), new(r.F(), r.F(), r.F()), r.F(), new(r.F(), r.F(), r.F()));
            if (v2) planes[i] = planes[i] with { FilterGroup = r.U(), FilterMask = r.U(), IsSensor = SensorFlag(r.B()) };
        }
        SoftWorld world;
        try { world = new SoftWorld(settings, planes); }
        catch (SoftPhysicsException e) { throw new SoftPhysicsException("SOFT_SAVE_INVALID", e.Message); }
        // The constructor normalises plane normals; restore the saved bits exactly.
        world.planes = planes;
        world.tick = tick;
        SoftConvexShape[] shapes = [];
        if (v3)
        {
            shapes = new SoftConvexShape[r.Count(v4 ? 0 : 8 + 4 * 12 + 4 * 16)];
            for (int s = 0; s < shapes.Length; s++)
            {
                int nv = r.I(), nf = r.I();
                if (nv < 4 || nv > SoftConvexShape.MaxVertices || nf < 4 || nf > SoftConvexShape.MaxFaces)
                    throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"convex shape {s} has {nv} vertices and {nf} faces.");
                var verts = new SoftVector3[nv];
                for (int k = 0; k < nv; k++) verts[k] = new(r.F(), r.F(), r.F());
                var faces = new int[nf][];
                for (int f = 0; f < nf; f++)
                {
                    int len = r.I();
                    if (len < 3 || len > SoftConvexShape.MaxVertices) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"convex shape {s}: face {f} has {len} vertices.");
                    faces[f] = new int[len];
                    for (int k = 0; k < len; k++) faces[f][k] = r.I();
                }
                try { shapes[s] = SoftConvexShape.Create(verts, faces); }
                catch (SoftPhysicsException e) { throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"convex shape {s}: {e.Message}"); }
            }
        }
        var compounds = v6 ? ReadCompounds(ref r, shapes) : [];
        if (v4) world.meshes = ReadMeshes(ref r, settings);
        int count = r.Count(BodyRecordBytes + bodyExtra);
        var b = world.bodies;
        b.Reserve(count);
        b.Count = count;
        for (int i = 0; i < count; i++)
        {
            b.Id[i] = r.U();
            b.Kind[i] = r.B();
            b.Static[i] = r.B();
            for (int col = 0; col < SoftBodyColumns.FloatColumns; col++) b.F[col][i] = r.F();
            b.Asleep[i] = r.B(); b.Quiet[i] = r.I(); b.Island[i] = r.U();
            if (v2) { b.Group[i] = r.U(); b.Mask[i] = r.U(); b.Sensor[i] = SensorFlag(r.B()) ? (byte)1 : (byte)0; b.Segments[i] = r.B(); }
            else { b.Group[i] = 1u; b.Mask[i] = uint.MaxValue; b.Sensor[i] = 0; b.Segments[i] = 0; }
            int shape = v3 ? r.I() : -1;
            bool convex = b.Kind[i] == (byte)SoftShapeKind.Convex;
            if (convex ? (uint)shape >= (uint)shapes.Length : shape != -1) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body record {i} has a wrong convex shape index.");
            b.Convex[i] = convex ? shapes[shape] : null;
            int compoundAt = v6 ? r.I() : -1;
            uint partFirst = v6 ? r.U() : 0;
            bool compound = b.Kind[i] == (byte)SoftShapeKind.Compound;
            if (compound ? (uint)compoundAt >= (uint)compounds.Length : compoundAt != -1 || partFirst != 0) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body record {i} has a wrong compound shape index.");
            b.Compound[i] = compound ? compounds[compoundAt] : null;
            b.PartFirst[i] = partFirst;
            if (b.Asleep[i] > 1 || b.Quiet[i] < 0 || (b.Asleep[i] != 0) != (b.Island[i] != 0) || (b.Static[i] != 0 && b.Asleep[i] != 0)
                || (b.Asleep[i] != 0 && !settings.SleepEnabled))
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body record {i} has an invalid sleep state.");
            bool cylinder = b.Kind[i] == (byte)SoftShapeKind.Cylinder;
            if (b.Kind[i] > (v6 ? 4 : v3 ? 3 : v2 ? 2 : 1) || b.Static[i] > 2 || b.Id[i] == 0
                || (cylinder ? b.Segments[i] < 3 || b.Segments[i] > SoftHull.MaxSegments : b.Segments[i] != 0)) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body record {i} is damaged.");
            for (int col = 0; col < SoftBodyColumns.FloatColumns; col++)
                if (!SoftMath.IsFinite(b.F[col][i])) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body {b.Id[i]} has a non-finite value.");
        }
        bool hull = v3;
        for (int i = 0; i < count && !hull; i++) hull = b.Kind[i] == (byte)SoftShapeKind.Cylinder;
        contract = SoftSave.ContractOf(fingerprint, hull);
        string current = SoftSave.Current(hull);
        if (contract is null)
            throw new SoftPhysicsException("SOFT_SAVE_CONTRACT", $"the save was written under another SoftStep contract; this build reads '{current}'.");
        if (contract != current && (options & SoftLoadOptions.ContinueOlderContract) == 0)
            throw new SoftPhysicsException("SOFT_SAVE_CONTRACT", $"the save was written under '{contract}'; this build finds or solves contacts differently ('{current}'), so it would continue differently. Load it with SoftLoadOptions.ContinueOlderContract to continue it with this build's solver.");
        b.ClearWorldSlot();
        world.RebuildLookup();
        for (int i = 1; i < count; i++)
            if (world.lookupIds[i - 1] == world.lookupIds[i]) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body id {world.lookupIds[i]} appears twice.");
        if (world.meshes.Length > 0)
        {
            // J24d: mesh ids unique among bodies and planes; no body or plane id in the triangle range.
            foreach (var mi in world.meshes)
                if (world.Find(mi.Mesh.Id) >= 0 || world.PlaneIndex(mi.Mesh.Id) >= 0) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"mesh id {mi.Mesh.Id} is also a body or plane id.");
            for (int i = 0; i < count; i++) if (b.Id[i] >= SoftWorld.MeshTriangleIds) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"body id {b.Id[i]} is in the mesh triangle range.");
            foreach (var p in planes) if (p.Id >= SoftWorld.MeshTriangleIds) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"plane id {p.Id} is in the mesh triangle range.");
        }
        if (v6) world.RestorePartRanges();
        world.EnsureOrderCapacity(count);
        var minX = b.F[SoftBodyColumns.FatMinX];
        var keys = new float[count];
        var ids = new uint[count];
        for (int i = 0; i < count; i++) { world.order[i] = i; keys[i] = minX[i]; ids[i] = b.Id[i]; }
        // (fat min x, id) is a total order: the insertion sort of Step gives the same.
        Array.Sort(world.order, 0, count, Comparer<int>.Create((x, y) =>
            keys[x] < keys[y] ? -1 : keys[x] > keys[y] ? 1 : ids[x].CompareTo(ids[y])));
        int pairCount = r.Count(10);
        var c = world.contacts;
        c.Reserve(pairCount);
        c.Count = pairCount;
        for (int k = 0; k < pairCount; k++)
        {
            c.Keys[k] = r.UL();
            if (k > 0 && c.Keys[k] <= c.Keys[k - 1]) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "pairs are not in ascending key order.");
            uint high = (uint)(c.Keys[k] >> 32), low = (uint)c.Keys[k];
            if (world.meshes.Length > 0 && high >= SoftWorld.MeshTriangleIds && world.MeshOfKey(high, out _) < 0)
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a pair names a mesh triangle that does not exist.");
            // Side A is a plane, a mesh triangle or the body with the lower id; side B is a body.
            if (!world.IsPairSide(low) || (world.PairPlane(high) == -1 && (high >= low || !world.IsPairSide(high) || world.OwnerId(high, out _) == world.OwnerId(low, out _))))
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"a pair names the ids {high} and {low}, which are not a pair of this world.");
            int pc = r.B();
            if (pc > 4) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a pair has more than four points.");
            c.PointCount[k] = (byte)pc;
            byte color = r.B();
            if (color >= SoftWorld.MaxColors && color != SoftContactSet.NoColor)
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a pair colour is out of range.");
            c.Color[k] = color;
            for (int q = 0; q < pc; q++)
            {
                ref SoftStoredPoint sp = ref c.Points[k * 4 + q];
                sp.Feature = r.U();
                sp.NormalImpulse = r.F();
                sp.FrictionImpulse = new(r.F(), r.F(), r.F());
                sp.HasAnchor = r.B();
                if (sp.HasAnchor > (v2 ? 2 : 1)) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a friction anchor flag is out of range.");
                sp.AnchorA = new(r.F(), r.F(), r.F());
                sp.AnchorB = new(r.F(), r.F(), r.F());
                if (!SoftMath.IsFinite(sp.NormalImpulse) || sp.NormalImpulse < 0f || !sp.FrictionImpulse.IsFinite() || !sp.AnchorA.IsFinite() || !sp.AnchorB.IsFinite())
                    throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"a contact point of the pair {high}, {low} has a non-finite value or a negative normal impulse.");
            }
        }
        if (v5) ReadJoints(ref r, world, v6);
        if (!r.AtEnd) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "trailing bytes after the contact list.");
        world.LoadedContract = contract;
        return world;
    }

    private const int BodyRecordBytes = 4 + 2 + SoftBodyColumns.FloatColumns * 4 + 1 + 4 + 4;
    private const int FilterRecordBytes = 4 + 4 + 1;
    private const int MeshRecordBytes = 4 + 1 + 4 + 7 * 4 + 3 * 4 + 4 + 4;
    private const int JointRecordBytes = 4 + 1 + 4 + 4 + 12 * 4 + 4 * 4 + 2 * 4 + 3 + 2 * 4 + JointSlots * 4;

    // J24d: the joint table of a PHYSOFT5 save (ids ascending; each checked like AddJoint, without waking).
    private static void ReadJoints(ref Reader r, SoftWorld world, bool v6)
    {
        int count = r.Count(JointRecordBytes + (v6 ? 8 : 0));
        if ((count < 1 && !v6) || count > MaxJoints) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"{count} joints (1 to {MaxJoints} in a PHYSOFT5 save).");
        Span<float> imp = stackalloc float[JointSlots];
        uint last = 0;
        for (int i = 0; i < count; i++)
        {
            uint id = r.U(); byte kind = r.B(); uint a = r.U(), b = r.U();
            var j = new SoftJoint(id, (SoftJointKind)kind, a, b)
            {
                AnchorA = new(r.F(), r.F(), r.F()), AnchorB = new(r.F(), r.F(), r.F()),
                AxisA = new(r.F(), r.F(), r.F()), AxisB = new(r.F(), r.F(), r.F()),
                Relative = new(r.F(), r.F(), r.F(), r.F()),
                Distance = r.F(), MaxForce = r.F(),
                CollideConnected = Flag(r.B()), Enabled = Flag(r.B()), MotorEnabled = Flag(r.B()),
                MotorSpeed = r.F(), MotorMaxForce = r.F(),
            };
            if (v6) j = j with { SwingLimit = r.F(), TwistLimit = r.F() };
            for (int k = 0; k < JointSlots; k++) { imp[k] = r.F(); if (!SoftMath.IsFinite(imp[k])) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"joint {id} has a non-finite impulse."); }
            if (i > 0 && id <= last) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "joints are not in ascending id order.");
            last = id;
            try { world.Validate(j); }
            catch (SoftPhysicsException e) { throw new SoftPhysicsException("SOFT_SAVE_INVALID", e.Message); }
            world.InsertJoint(j, imp);
        }

        static bool Flag(byte v) => v <= 1 ? v == 1 : throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a joint flag is out of range.");
    }

    // J24d: the mesh table of a PHYSOFT4 save (in triangle id order, the ranges apart).
    private static SoftMeshInstance[] ReadMeshes(ref Reader r, SoftWorldSettings settings)
    {
        var list = new SoftMeshInstance[r.Count(MeshRecordBytes + 12)];
        if (list.Length > MaxMeshes) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"{list.Length} meshes (at most {MaxMeshes}).");
        long end = 0, total = 0;
        for (int i = 0; i < list.Length; i++)
        {
            uint id = r.U(); byte kind = r.B(); uint first = r.U();
            SoftVector3 pos = new(r.F(), r.F(), r.F());
            SoftQuaternion q = new(r.F(), r.F(), r.F(), r.F());
            SoftMaterial mat = new(r.F(), r.F(), r.F());
            uint group = r.U(), mask = r.U();
            SoftMeshShape shape;
            try
            {
                if (kind == 1)
                {
                    int sx = r.I(), sy = r.I(); float es = r.F();
                    if (sx < 2 || sy < 2 || sx > SoftMeshShape.MaxSide || sy > SoftMeshShape.MaxSide) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"mesh {id}: a height field of {sx} × {sy}.");
                    var h = new float[sx * sy];   // the reader stops at the end of the data
                    for (int k = 0; k < h.Length; k++) h[k] = r.F();
                    shape = SoftMeshShape.CreateHeightfield(h, sx, sy, es);
                }
                else if (kind == 0)
                {
                    var v = new SoftVector3[r.Count(12)];
                    for (int k = 0; k < v.Length; k++) v[k] = new(r.F(), r.F(), r.F());
                    var ix = new int[r.Count(4)];
                    for (int k = 0; k < ix.Length; k++) ix[k] = r.I();
                    shape = SoftMeshShape.CreateTrimesh(v, ix);
                }
                else throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"mesh {id} has kind {kind}.");
            }
            catch (SoftPhysicsException e) when (e.Message.StartsWith("SOFT_SAVE", StringComparison.Ordinal) == false)
            {
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"mesh {id}: {e.Message}");
            }
            float q2 = q.LengthSquared();
            if (id == 0 || id >= MeshTriangleIds || !pos.IsFinite() || !q.IsFinite() || !(q2 > 0.998f && q2 < 1.002f)
                || first < MeshTriangleIds || first - MeshTriangleIds < end || !SoftMath.IsFinite(mat.Friction) || !SoftMath.IsFinite(mat.Restitution) || !SoftMath.IsFinite(mat.RollingResistance))
                throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"mesh record {i} is damaged.");
            for (int k = 0; k < i; k++) if (list[k].Mesh.Id == id) throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"mesh id {id} appears twice.");
            end = (long)(first - MeshTriangleIds) + shape.TriangleCount;
            total += shape.TriangleCount;
            if (end > uint.MaxValue - MeshTriangleIds + 1L || total > MaxMeshTriangles) throw new SoftPhysicsException("SOFT_SAVE_INVALID", "the mesh triangles do not fit.");
            list[i] = new SoftMeshInstance(new SoftMesh(id, shape, pos, q, mat) { FilterGroup = group, FilterMask = mask }, first);
        }
        _ = settings;
        return list;
    }

    private static bool SensorFlag(byte v) =>
        v <= 1 ? v == 1 : throw new SoftPhysicsException("SOFT_SAVE_INVALID", "a sensor flag is not 0 or 1.");

    // J24b: a filter, a sensor, a sensor's remembered overlap point or a cylinder anywhere (the save is then PHYSOFT2; body
    // records end with group, mask, sensor and the cylinder's side count, plane records with group, mask and sensor).
    private bool UsesFilters()
    {
        foreach (var p in planes) if (p.FilterGroup != 1u || p.FilterMask != uint.MaxValue || p.IsSensor) return true;
        var b = bodies;
        for (int i = 0; i < b.Count; i++) if (b.Group[i] != 1u || b.Mask[i] != uint.MaxValue || b.Sensor[i] != 0 || b.Segments[i] != 0) return true;
        var c = contacts;
        for (int k = 0; k < c.Count; k++) if (c.PointCount[k] > 0 && c.Points[k * 4].HasAnchor == 2) return true;
        return false;
    }

    // J24c: the convex shapes of the bodies in body order (each once) and each body's index in that list (-1 none).
    private List<SoftConvexShape> ConvexTable(out int[] index)
    {
        var b = bodies;
        var list = new List<SoftConvexShape>();
        index = new int[b.Count];
        for (int i = 0; i < b.Count; i++)
        {
            for (int p = 0; b.Compound[i] is { } parts && p < parts.Count; p++)
                if (parts.Part(p).Convex is { } hull && !list.Exists(x => ReferenceEquals(x, hull))) list.Add(hull);
            var s = b.Convex[i];
            if (s is null) { index[i] = -1; continue; }
            int k = list.FindIndex(x => ReferenceEquals(x, s));
            if (k < 0) { k = list.Count; list.Add(s); }
            index[i] = k;
        }
        return list;
    }

    private static bool SleepFlag(byte v) =>
        v <= 1 ? v == 1 : throw new SoftPhysicsException("SOFT_SAVE_INVALID", "the sleep flag is not 0 or 1.");

    private ref struct Writer(byte[] buffer)
    {
        internal readonly byte[] Buffer = buffer;
        internal int Position;
        internal void Bytes(ReadOnlySpan<byte> s) { s.CopyTo(Buffer.AsSpan(Position)); Position += s.Length; }
        internal void B(byte v) { Buffer[Position++] = v; }
        internal void I(int v) { BinaryPrimitives.WriteInt32LittleEndian(Buffer.AsSpan(Position), v); Position += 4; }
        internal void U(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(Buffer.AsSpan(Position), v); Position += 4; }
        internal void L(long v) { BinaryPrimitives.WriteInt64LittleEndian(Buffer.AsSpan(Position), v); Position += 8; }
        internal void UL(ulong v) { BinaryPrimitives.WriteUInt64LittleEndian(Buffer.AsSpan(Position), v); Position += 8; }
        internal void F(float v) => I(BitConverter.SingleToInt32Bits(v));
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> data = data;
        private int position;
        internal readonly bool AtEnd => position == data.Length;
        private ReadOnlySpan<byte> Take(int n)
        {
            if (data.Length - position < n) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", $"the save ends at byte {data.Length}, {n} more bytes expected at {position}.");
            var s = data.Slice(position, n);
            position += n;
            return s;
        }
        internal void Skip(int n) => Take(n);
        internal ReadOnlySpan<byte> Bytes(int n) => Take(n);
        internal byte B() => Take(1)[0];
        internal int I() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        internal uint U() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        internal long L() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
        internal ulong UL() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
        internal float F() => BitConverter.Int32BitsToSingle(I());
        internal int Count(int minimumRecord)
        {
            int n = I();
            if (n < 0 || (long)n * minimumRecord > data.Length - position) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", $"record count {n} does not fit in the save.");
            return n;
        }
    }
}
