using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.StabilizationFocused.Probe;

internal static class CodecChecks
{
    private const long S = Fixtures.S;
    internal static void Run()
    {
        var d = new Lane("D", 1, stabilized: false).D!;
        var j = new Lane("J", 1, stabilized: false).J!;
        byte[] oldD = d.Save(), oldJ = j.Save(); var old = d.World; byte[] oldW = old.Save();
        Program.Check("codec-old-magics", Magic(oldW, "PHYPAT13") && Magic(oldD, "DYNCTL16") && Magic(oldJ, "DYNJNT18"));
        Program.Check("codec-old-default-mode", !old.StabilizationV19Enabled && !d.StabilizationV19Enabled && !j.StabilizationV19Enabled);
        Program.Check("codec-old-maximum-unchanged", DynamicCapsuleControllerWorld.MaximumWorldSnapshotBytes == RigidDynamicsWorld.MaximumKinematicSnapshotBytes + 80
            && JointCapsuleControllerWorld.MaximumSnapshotBytes == RigidDynamicsWorld.MaximumKinematicSnapshotBytes + 592);
        LegacyInitial.Compare();
        var world = old.WithStabilizationV19(); byte[] bytes = world.Save();
        Program.Check("codec-world-explicit-mode", world.StabilizationV19Enabled && Magic(bytes, "PHYSTB19") && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8)) == 19);
        Program.Equal("codec-world-immutable-nested-old", oldW, NestedWorld(bytes));
        Program.Equal("codec-world-old-owner-held", oldW, old.Save());
        Program.Equal("codec-world-canonical", bytes, RigidDynamicsWorld.Load(bytes).Save());
        // v5 was never accepted; a valid payload hash must not mask its older proof semantics.
        var previousProofRevision = (byte[])bytes.Clone();
        Convert.FromHexString("743dd161d58acffe32a29e883fd62a00646d4b6c4a1bf345250657fb82ed5c19").CopyTo(previousProofRevision, 12);
        Program.Refuse("codec-world-previous-proof-revision", "STABILIZATION_V19_SNAPSHOT_FORMAT",
            () => _ = RigidDynamicsWorld.Load(Rehash(previousProofRevision)));
        byte[] fp = SHA256.HashData(Encoding.UTF8.GetBytes(RigidDynamicsWorld.StabilizationV19ContractId + "|"
            + RigidDynamicsWorld.ContactManifoldCcdContractId + "|" + RigidDynamicsWorld.StabilizationV19SolverContractId + "|" + RigidDynamicsWorld.StabilizationV19ProofContractId));
        Program.Equal("codec-world-independent-fingerprint", fp, bytes.AsSpan(12, 32).ToArray());
        Program.Check("codec-world-maximum-bounded", bytes.Length == oldW.Length + 80 && bytes.Length <= RigidDynamicsWorld.MaximumStabilizationSnapshotBytes);
        Program.Equal("codec-world-repeat-optin-noop", bytes, world.WithStabilizationV19().Save());
        Topology(world, bytes, j.World.WithStabilizationV19());
        Program.Refuse("codec-world-restore-old-new", "DYNAMICS_SNAPSHOT_TOPOLOGY", () => old.Restore(bytes), old.Save);
        Program.Refuse("codec-world-restore-new-old", "DYNAMICS_SNAPSHOT_TOPOLOGY", () => world.Restore(oldW), world.Save);
        var changedSettings = new RigidDynamicsWorld(old.Bodies, old.Planes, old.Settings with { FrictionRaw = S / 4 },
            continuousBodies: old.ContinuousBodies, sleep: old.SleepConfiguration, collision: old.CollisionConfiguration,
            kinematicBodies: old.KinematicBodies, contactManifoldCcd: true).WithStabilizationV19();
        Program.Refuse("codec-world-restore-current-settings", "DYNAMICS_SNAPSHOT_TOPOLOGY", () => world.Restore(changedSettings.Save()), world.Save);
        var bad = (byte[])bytes.Clone(); bad[^1] ^= 1;
        Program.Refuse("codec-world-hash", "STABILIZATION_V19_SNAPSHOT_HASH", () => world.Restore(bad), world.Save);
        bad = Mutate(bytes, 8, 20); Program.Refuse("codec-world-version", "STABILIZATION_V19_SNAPSHOT_FORMAT", () => world.Restore(bad), world.Save);
        bad = Mutate(bytes, 12, (byte)(bytes[12] ^ 1)); Program.Refuse("codec-world-fingerprint", "STABILIZATION_V19_SNAPSHOT_FORMAT", () => world.Restore(bad), world.Save);
        var malformedNested = Mutate(oldW, 12, (byte)(oldW[12] ^ 1));
        Program.Refuse("codec-world-rehashed-nested-fingerprint", "CCD_MANIFOLD_SNAPSHOT_FORMAT", () => world.Restore(WorldEnvelope(bytes, malformedNested)), world.Save);
        var recursive = WorldEnvelope(bytes, bytes);
        Program.Refuse("codec-world-recursive-new", "STABILIZATION_V19_SNAPSHOT_NESTED", () => world.Restore(recursive), world.Save);
        var alternating = WorldEnvelope(oldW, bytes);
        Program.Refuse("codec-world-alternated-nesting", "CCD_MANIFOLD_SNAPSHOT_NESTED", () => world.Restore(WorldEnvelope(bytes, alternating)), world.Save);
        byte[] deep = bytes; for (int i = 0; i < 64; i++) deep = WorldEnvelope((i & 1) == 0 ? oldW : bytes, deep);
        Program.Refuse("codec-world-deep64-fixed-depth", "CCD_MANIFOLD_SNAPSHOT_NESTED", () => world.Restore(deep), world.Save);
        // A valid nested value plus a rehashed unbound payload must still fail.
        var tail = AppendPayload(bytes, 1);
        Program.Refuse("codec-world-rehashed-tail", "STABILIZATION_V19_SNAPSHOT_NESTED", () => world.Restore(tail), world.Save);
        var borrowed = world.Bodies; borrowed[0] = borrowed[0] with { State = borrowed[0].State with { Position = new(16 * S, 16 * S, 0) } };
        Program.Equal("codec-world-body-getter-owned", bytes, world.Save());
        var savedAlias = world.Save(); savedAlias[^1] ^= 1;
        Program.Equal("codec-world-save-owned", bytes, world.Save());
        Controllers(d, j, oldD, oldJ, world);
        Unsupported(old, world);
        SessionBoundary(old, world);
        string directory = Path.Combine(Program.Output, "codec"); Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "old-world.bin"), oldW); File.WriteAllBytes(Path.Combine(directory, "world.bin"), bytes);
        File.WriteAllBytes(Path.Combine(directory, "dynamic.bin"), DynamicCapsuleControllerWorld.CreateStabilized(d.World, d.Settings).Save());
        File.WriteAllBytes(Path.Combine(directory, "joint.bin"), JointCapsuleControllerWorld.CreateStabilized(j.World, j.Settings).Save());
    }
    private static void Topology(RigidDynamicsWorld world, byte[] before, RigidDynamicsWorld jointWorld)
    {
        Program.Equal("codec-topology-noop-body", before, world.WithBodyChanges([], []).World.Save());
        Program.Equal("codec-topology-noop-definition", before, world.WithBodyDefinitionChanges([]).World.Save());
        Program.Equal("codec-topology-noop-terrain", before, world.WithTerrainChanges([], [], []).World.Save());
        Program.Equal("codec-topology-noop-joint", before, world.WithJointChanges([], []).World.Save());
        var added = world.WithBodyChanges([new(Fixtures.Shape(600, RigidGeometry.Sphere(Fixtures.R), new(16 * S, 4 * S, 0)))], []).World;
        Program.Check("codec-topology-body-add-mode", added.StabilizationV19Enabled && added.Bodies.Length == world.Bodies.Length + 1);
        Program.Check("codec-topology-body-remove-mode", added.WithBodyChanges([], [600]).World.StabilizationV19Enabled);
        var def = new RigidPrimitiveDefinition(RigidGeometryKind.Box, new(Fixtures.R, Fixtures.R, Fixtures.R), S);
        Program.Check("codec-topology-definition-mode", world.WithBodyDefinitionChanges([new(2, def, def with { MassRaw = 2 * S })]).World.StabilizationV19Enabled);
        var terrain = world.WithTerrainChanges([new(new(600, PhysicsVector3.UnitY, -16 * S))], [], []).World;
        Program.Check("codec-topology-terrain-add-remove-mode", terrain.StabilizationV19Enabled && terrain.WithTerrainChanges([], [], [600]).World.StabilizationV19Enabled);
        var joint = jointWorld.Joints.Single(); byte[] jointBefore = jointWorld.Save();
        var removed = jointWorld.WithJointChanges([], [joint.Id]).World;
        Program.Check("codec-topology-joint-remove-add-mode", removed.StabilizationV19Enabled && removed.WithJointChanges([joint], []).World.StabilizationV19Enabled);
        Program.Equal("codec-topology-joint-owner-held", jointBefore, jointWorld.Save());
        Program.Equal("codec-topology-world-owner-held", before, world.Save());
    }
    private static void Controllers(DynamicCapsuleControllerWorld oldD, JointCapsuleControllerWorld oldJ, byte[] oldDBytes, byte[] oldJBytes, RigidDynamicsWorld stabilized)
    {
        var d = DynamicCapsuleControllerWorld.CreateStabilized(oldD.World, oldD.Settings);
        var j = JointCapsuleControllerWorld.CreateStabilized(oldJ.World, oldJ.Settings);
        Program.Check("codec-controller-magics", Magic(d.Save(), "DYNSTB19") && Magic(j.Save(), "JNTSTB19"));
        byte[] dynamicFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(DynamicCapsuleControllerWorld.ContractId + "|"
            + RigidDynamicsWorld.KinematicContractId + "|" + "controllerccd-primitive-bandclosure-predictiveyaw-bernstein-path-v1" + "|"
            + RigidDynamicsWorld.ContactManifoldCcdContractId + "|" + RigidDynamicsWorld.QueryContractId + "|" + RigidDynamicsWorld.ShapeContractId));
        byte[] jointFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(JointCapsuleControllerWorld.ContractId + "|"
            + RigidDynamicsWorld.KinematicContractId + "|" + JointCapsuleControllerWorld.ExecutionContractId + "|"
            + RigidDynamicsWorld.ContactManifoldCcdContractId + "|" + RigidDynamicsWorld.QueryContractId + "|" + RigidDynamicsWorld.ShapeContractId));
        Program.Equal("codec-D-independent-old-fingerprint", dynamicFingerprint, oldDBytes.AsSpan(12, 32).ToArray());
        Program.Equal("codec-J-independent-old-fingerprint", jointFingerprint, oldJBytes.AsSpan(12, 32).ToArray());
        Program.Equal("codec-D-independent-new-fingerprint", SHA256.HashData([.. dynamicFingerprint, .. Encoding.UTF8.GetBytes(RigidDynamicsWorld.StabilizationV19ContractId)]), d.Save().AsSpan(12, 32).ToArray());
        Program.Equal("codec-J-independent-new-fingerprint", SHA256.HashData([.. jointFingerprint, .. Encoding.UTF8.GetBytes(RigidDynamicsWorld.StabilizationV19ContractId)]), j.Save().AsSpan(12, 32).ToArray());
        Program.Check("codec-controller-active-contracts", d.ActiveContractId == DynamicCapsuleControllerWorld.StabilizedContractId && j.ActiveContractId == JointCapsuleControllerWorld.StabilizedContractId);
        Program.Equal("codec-D-canonical", d.Save(), DynamicCapsuleControllerWorld.Load(d.Save()).Save());
        Program.Equal("codec-J-canonical", j.Save(), JointCapsuleControllerWorld.Load(j.Save()).Save());
        Program.Equal("codec-D-explicit-resume", d.Save(), DynamicCapsuleControllerWorld.ResumeStabilized(d.World, d.Settings, d.State).Save());
        Program.Equal("codec-J-explicit-resume", j.Save(), JointCapsuleControllerWorld.ResumeStabilized(j.World, j.Settings, j.State).Save());
        Program.Equal("codec-D-old-owner-held", oldDBytes, oldD.Save()); Program.Equal("codec-J-old-owner-held", oldJBytes, oldJ.Save());
        Program.Refuse("codec-D-old-constructor", "DYNCTL_STABILIZATION_FACTORY_REQUIRED", () => _ = new DynamicCapsuleControllerWorld(stabilized, d.Settings));
        Program.Refuse("codec-J-old-constructor", "JNTCTL_STABILIZATION_FACTORY_REQUIRED", () => _ = new JointCapsuleControllerWorld(j.World, j.Settings));
        Program.Refuse("codec-D-old-resume", "DYNCTL_STABILIZATION_FACTORY_REQUIRED", () => _ = DynamicCapsuleControllerWorld.Resume(d.World, d.Settings, d.State));
        Program.Refuse("codec-J-old-resume", "JNTCTL_STABILIZATION_FACTORY_REQUIRED", () => _ = JointCapsuleControllerWorld.Resume(j.World, j.Settings, j.State));
        Program.Refuse("codec-D-restore-mode", "DYNCTL_RESTORE_PROFILE", () => d.Restore(oldDBytes), d.Save);
        Program.Refuse("codec-J-restore-mode", "JNTCTL_RESTORE_PROFILE", () => j.Restore(oldJBytes), j.Save);
        Program.Refuse("codec-D-topology-mode", "STABILIZATION_TOPOLOGY_MODE", () => d.WithTopologyChanges(oldD.World), d.Save);
        Program.Refuse("codec-J-topology-mode", "STABILIZATION_TOPOLOGY_MODE", () => j.WithTopologyChanges(oldJ.World), j.Save);
        foreach (string id in new[] { "D", "J" })
        {
            string code = id == "D" ? "DYNCTL" : "JNTCTL";
            Func<byte[]> save = id == "D" ? d.Save : j.Save;
            Action<byte[]> restore = id == "D" ? b => d.Restore(b) : b => j.Restore(b);
            Action<CapsuleControllerInput> input = id == "D" ? d.SetInput : j.SetInput;
            Action clear = id == "D" ? d.ClearInput : j.ClearInput;
            input(new(new(S / 128, 0, 0))); byte[] pending = save();
            Program.Refuse("codec-" + id + "-invalid-input-atomic", code + "_INPUT", () => input(new(new(S / 16, 0, 0))), save);
            Program.Refuse("codec-" + id + "-bad-input-flag", code + "_SNAPSHOT_FLAG", () => restore(Mutate(pending, 108, 2)), save);
            Program.Refuse("codec-" + id + "-bad-jump-flag", code + "_SNAPSHOT_FLAG", () => restore(Mutate(pending, 133, 2)), save);
            Program.Refuse("codec-" + id + "-snapshot-hash", code + "_SNAPSHOT_HASH", () => { var bad = (byte[])pending.Clone(); bad[^1] ^= 1; restore(bad); }, save);
            Program.Refuse("codec-" + id + "-snapshot-fingerprint", code + "_SNAPSHOT_FORMAT", () => restore(Mutate(pending, 12, (byte)(pending[12] ^ 1))), save);
            Program.Refuse("codec-" + id + "-snapshot-version", code + "_SNAPSHOT_FORMAT", () => restore(Mutate(pending, 8, 18)), save);
            Program.Refuse("codec-" + id + "-rehashed-state-malform", code + "_STATE", () => { var bad = (byte[])pending.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(56), 0); restore(Rehash(bad)); }, save);
            Program.Refuse("codec-" + id + "-nested-mode", code + "_SNAPSHOT_NESTED", () => restore(ControllerNested(pending, id == "D" ? oldD.World.Save() : oldJ.World.Save())), save);
            if (id == "D") Program.Equal("codec-D-pending-resume", pending, DynamicCapsuleControllerWorld.ResumeStabilized(d.World, d.Settings, d.State, d.PendingInput).Save());
            else Program.Equal("codec-J-pending-resume", pending, JointCapsuleControllerWorld.ResumeStabilized(j.World, j.Settings, j.State, j.PendingInput).Save());
            clear();
        }
        byte[] heldD = d.Save(), heldJ = j.Save(); var fd = d.Fork(); var fj = j.Fork();
        fd.SetInput(new(new(S / 128, 0, 0))); fj.SetInput(new(new(S / 128, 0, 0)));
        Program.Equal("codec-D-fork-independent-owner", heldD, d.Save()); Program.Equal("codec-J-fork-independent-owner", heldJ, j.Save());
        Program.Check("codec-forks-mode-retained", fd.StabilizationV19Enabled && fj.StabilizationV19Enabled);
        var borrowed = d.World; _ = borrowed.WithBodyChanges([new(Fixtures.Box(600, new(16 * S, 4 * S, 0)))], []);
        Program.Equal("codec-D-world-getter-owned", heldD, d.Save());
        string dir = Path.Combine(Program.Output, "codec-owned-step");
        using var trace = new Trace(dir);
        var dr = Program.HeldStep(dir, fd.Save, fd.Step); trace.Add("D-fork", 1, fd.Save(), fd.World, dr.Dynamics, dr.StaticHits);
        var jr = Program.HeldStep(dir, fj.Save, fj.Step); trace.Add("J-fork", 1, fj.Save(), fj.World, jr.Dynamics, jr.StaticHits);
        Program.Check("codec-D-J-owned-Step-mode-retained", fd.Tick == 1 && fj.Tick == 1 && fd.World.StabilizationV19Enabled && fj.World.StabilizationV19Enabled);
        Program.Equal("codec-D-after-fork-Step-owner-held", heldD, d.Save()); Program.Equal("codec-J-after-fork-Step-owner-held", heldJ, j.Save());
    }
    private static void Unsupported(RigidDynamicsWorld old, RigidDynamicsWorld world)
    {
        Program.Refuse("codec-old-Capsule-unsupported", "CONTROLLER_STABILIZATION_UNSUPPORTED", () => _ = new CapsuleControllerWorld(world, new(Fixtures.Actor)), world.Save);
        var noManifold = new RigidDynamicsWorld([Fixtures.Box(600, new(16 * S, 4 * S, 0))]);
        Program.Refuse("codec-no-Manifold", "STABILIZATION_V19_MANIFOLD", () => noManifold.WithStabilizationV19(), noManifold.Save);
        var rest = new RigidDynamicsWorld(old.Bodies, old.Planes, old.Settings with { RestitutionRaw = 1 }, continuousBodies: old.ContinuousBodies,
            sleep: old.SleepConfiguration, collision: old.CollisionConfiguration, kinematicBodies: old.KinematicBodies, contactManifoldCcd: true);
        Program.Refuse("codec-restitution-unsupported", "STABILIZATION_V19_RESTITUTION", () => rest.WithStabilizationV19(), rest.Save);
        var compound = RigidGeometry.Compound([new(1, RigidGeometry.Sphere(Fixtures.R), default, PhysicsQuaternion.Identity, S)]);
        ContactBody Body(bool stat) => Fixtures.Shape(600, compound, new(16 * S, 4 * S, 0), stat: stat);
        var dynamic = new RigidDynamicsWorld([Body(false)], contactManifoldCcd: true);
        Program.Refuse("codec-moving-Compound", "STABILIZATION_V19_BODY_SHAPE", () => dynamic.WithStabilizationV19(), dynamic.Save);
        var kin = new RigidDynamicsWorld([Body(true)], kinematicBodies: [600], contactManifoldCcd: true);
        Program.Refuse("codec-kinematic-Compound", "STABILIZATION_V19_BODY_SHAPE", () => kin.WithStabilizationV19(), kin.Save);
        Program.Check("codec-static-Compound-admitted", new RigidDynamicsWorld([Body(true)], contactManifoldCcd: true).WithStabilizationV19().StabilizationV19Enabled);
        var mesh = RigidStaticMesh.Cook([new(1, new(0, 0, 0), new(S, 0, 0), new(0, 0, S))]);
        var meshWorld = new RigidDynamicsWorld([Fixtures.Box(600, new(16 * S, 4 * S, 0))], meshes: [new(601, mesh, default)], contactManifoldCcd: true);
        Program.Refuse("codec-Mesh-unsupported", "STABILIZATION_V19_MESH", () => meshWorld.WithStabilizationV19(), meshWorld.Save);
    }
    private static PhysicsEntityBinding[] Bindings(RigidDynamicsWorld world)
        => world.Bodies.Select(b => b.State.Definition.Id).Concat(world.Planes.Select(p => p.Id)).Select(id => new PhysicsEntityBinding(EntityId.Parse("7a000000-0000-4000-8000-" + id.ToString("x12")), id)).ToArray();
    private static void SessionBoundary(RigidDynamicsWorld old, RigidDynamicsWorld stabilized)
    {
        Program.Refuse("codec-MutableSession-constructor-unsupported", "MUTABLE_STABILIZATION_UNSUPPORTED", () => _ = new MutableRigidSession(stabilized, Bindings(stabilized), jointTopology: true), stabilized.Save);
        var session = new MutableRigidSession(old, Bindings(old), jointTopology: true);
        byte[] before = session.Save(), mixed = ReplaceSessionPhysics(before, stabilized.Save());
        Program.Refuse("codec-MutableSession-Load-unsupported", "MUTABLE_STABILIZATION_UNSUPPORTED", () => _ = MutableRigidSession.Load(mixed), session.Save);
        Program.Refuse("codec-MutableSession-Restore-unsupported", "MUTABLE_STABILIZATION_UNSUPPORTED", () => session.Restore(mixed), session.Save);
        var body = Fixtures.Shape(600, RigidGeometry.Sphere(Fixtures.R), new(16 * S, 4 * S, 0));
        session.QueueCreateBody(new(EntityId.Parse("7a000000-0000-4000-8000-000000000600"), "pending-body"), new(body));
        byte[] pending = session.Save();
        var taggedBody = new RigidDynamicsWorld([body], contactManifoldCcd: true).WithStabilizationV19().Save();
        byte[] taggedPending = ReplaceOnlyPendingBody(pending, taggedBody);
        Program.Refuse("codec-MutableSession-pendingBody-unsupported", "MUTABLE_BODY_STABILIZATION_UNSUPPORTED", () => session.Restore(taggedPending), session.Save);
        Program.Equal("codec-MutableSession-pending-unchanged", pending, session.Save());
    }
    private static byte[] ReplaceSessionPhysics(byte[] bytes, byte[] physics)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(76)), ecs = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(80));
        int oldLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(84)), offset = checked(92 + 40 * count + ecs);
        byte[] result = [.. bytes.AsSpan(0, offset), .. physics, .. bytes.AsSpan(offset + oldLength, bytes.Length - 32 - offset - oldLength), .. new byte[32]];
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(84), physics.Length); return Rehash(result);
    }
    private static byte[] ReplaceOnlyPendingBody(byte[] bytes, byte[] body)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(76)), ecs = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(80)), physics = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(84));
        if (!Magic(bytes, "RIGSES13") || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(88)) != 1) throw new InvalidDataException("Expected one public pending CreateBody.");
        int offset = checked(92 + 40 * count + ecs + physics);
        int jointCount = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 8)); offset += 12 + 12 * jointCount;
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)) != 1) throw new InvalidDataException("CreateBody tag.");
        offset += 4 + 36; int nameLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)); offset += 4 + nameLength;
        if (BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)) != 0) throw new InvalidDataException("Expected public empty component authoring entity.");
        offset += 4; int oldLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
        byte[] result = [.. bytes.AsSpan(0, offset), .. new byte[4], .. body, .. bytes.AsSpan(offset + 4 + oldLength, bytes.Length - 32 - offset - 4 - oldLength), .. new byte[32]];
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(offset), body.Length); return Rehash(result);
    }
    internal static byte[] Rehash(byte[] bytes) { SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private static byte[] Mutate(byte[] bytes, int offset, byte value) { var result = (byte[])bytes.Clone(); result[offset] = value; return Rehash(result); }
    private static bool Magic(byte[] bytes, string expected) => bytes.AsSpan(0, 8).SequenceEqual(Encoding.ASCII.GetBytes(expected));
    private static byte[] NestedWorld(byte[] bytes) => bytes.AsSpan(48, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(44))).ToArray();
    private static byte[] WorldEnvelope(byte[] template, byte[] nested)
    {
        byte[] result = new byte[48 + nested.Length + 32]; template.AsSpan(0, 44).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(44), nested.Length); nested.CopyTo(result, 48); return Rehash(result);
    }
    private static byte[] ControllerNested(byte[] template, byte[] nested)
    {
        int offset = template[108] == 0 ? 109 : 134;
        byte[] result = new byte[offset + 4 + nested.Length + 32]; template.AsSpan(0, offset).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(offset), nested.Length); nested.CopyTo(result, offset + 4); return Rehash(result);
    }
    private static byte[] AppendPayload(byte[] bytes, byte value) => Rehash([.. bytes.AsSpan(0, bytes.Length - 32), value, .. new byte[32]]);
}
