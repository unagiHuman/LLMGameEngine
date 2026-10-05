using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

internal static partial class Program
{
    private static JointDefinition MutableBall(uint id = 7) => new(id, JointKind.BallSocket, 100, 1,
        new(0, S, 0), default, default, default, default, default);
    private static JointDefinition MutableHinge(uint id = 7) => new(id, JointKind.Hinge, 100, 1,
        new(0, S, 0), default, PhysicsVector3.UnitZ, PhysicsVector3.UnitZ, PhysicsVector3.UnitX, PhysicsVector3.UnitX);
    private static MutableRigidSession MutableJointFixture(bool enabled = true)
    {
        var physics = new RigidDynamicsWorld([ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, S, 0)),
            ShapeBody(2, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(3 * S, S, 0)),
            ShapeBody(100, RigidGeometry.Box(new(S / 2, S / 8, S / 2)), isStatic: true)],
            settings: new(new(0, -S, 0), 0, S / 2, true), continuousBodies: [1], sleep: new(QuietTicks: 8));
        return new(physics, new uint[] { 1, 2, 100 }.Select(id => new PhysicsEntityBinding(MutableEntity(id), id)), jointTopology: enabled);
    }
    private static void MutableQueueJoint(MutableRigidSession session, JointDefinition joint)
        => session.QueueCreateJoint(joint, session.Get(MutableEntity(joint.BodyA)).Handle, session.Get(MutableEntity(joint.BodyB)).Handle);
    private static void MutableJointReject(string name, MutableRigidSession session, Action action, string? expected = null)
    {
        var before = session.Save(); string code = MutableSessionCode(action);
        Check(name + "-reject", code != "none" && (expected is null || code == expected));
        Check(name + "-all-save-held", before.AsSpan().SequenceEqual(session.Save()));
        Payload.Add("mutable-joint-reject\t" + name + "\t" + code + "\t" + Convert.ToHexStringLower(SHA256.HashData(before)));
    }
    private static void MutableJointRecord(MutableRigidSession session, DynamicsStepResult? result = null)
    {
        var bytes = session.Save();
        Payload.Add("mutable-joint\t" + session.Tick + "\t" + Convert.ToBase64String(bytes) + "\t" +
            string.Join(';', (result?.Events ?? []).Select(e => e.ToString())) + "\t" + MutableTriggerText(result?.TriggerEvents ?? []));
        Check("mutable-joint-canonical-" + session.Tick, bytes.AsSpan().SequenceEqual(MutableRigidSession.Load(bytes).Save()));
    }
    private static MutableRigidStepResult[] MutableJointSuffix(MutableRigidSession session, int ticks)
    {
        var events = new List<MutableRigidStepResult>();
        for (int i = 0; i < ticks; i++)
        {
            if (session.PendingCount == 0 && session.Tick % 16 == 0 && session.JointBindings.Length != 0)
                session.QueueDestroyJoint(session.JointBindings[0].Handle);
            else if (session.PendingCount == 0 && session.JointBindings.Length == 0)
                MutableQueueJoint(session, session.Tick % 32 < 16 ? MutableBall() : MutableHinge());
            var result = session.Step(); events.Add(result); MutableJointRecord(session, result.Dynamics);
            Check("mutable-joint-owned-mirror-" + session.Tick, session.Tick == session.World.Tick
                && session.PhysicsBindings.All(b => session.GetColliderId(b.EntityId) == b.ColliderId));
        }
        return events.ToArray();
    }
    private static void MutableJointSuite(string output)
    {
        MutableManifoldCcdSuite();
        var source = DynamicsCheckpoint(); _ = source.Step(); var original = source.Save();
        var oldStates = source.JointStates; uint removedId = source.Joints[0].Id;
        var removed = source.WithJointChanges([], [removedId]).World;
        Check("joint-topology-source-owned", original.AsSpan().SequenceEqual(source.Save()));
        Check("joint-topology-survivor-body-raw", source.Bodies.SequenceEqual(removed.Bodies) && source.Tick == removed.Tick);
        Check("joint-topology-survivor-warm", oldStates.Where(s => s.JointId != removedId).SequenceEqual(removed.JointStates));
        Check("joint-topology-unrelated-contact-warm", source.ContactCache.SequenceEqual(removed.ContactCache));
        var restored = removed.WithJointChanges([source.Joints[0]], []).World;
        Check("joint-topology-readded-cold", restored.JointStates.Single(s => s.JointId == removedId) == new JointState(removedId, default, default, 0, 0));
        MutableWorldReject("joint-topology-unknown", source, () => source.WithJointChanges([], [999]), "JOINT_TOPOLOGY_REMOVE_UNKNOWN");
        MutableWorldReject("joint-topology-duplicate-remove", source, () => source.WithJointChanges([], [removedId, removedId]), "JOINT_TOPOLOGY_REMOVE_DUPLICATE");
        MutableWorldReject("joint-topology-existing-id", source, () => source.WithJointChanges([source.Joints[0]], []), "JOINT_TOPOLOGY_ID_CONFLICT");
        MutableWorldReject("joint-topology-batch-limit", source, () => source.WithJointChanges(Enumerable.Repeat(source.Joints[0], 65), []), "JOINT_TOPOLOGY_BATCH_COUNT");
        Check("joint-topology-noop-exact", source.WithJointChanges([], []).World.Save().AsSpan().SequenceEqual(original));
        var extraBody = source.WithBodyChanges([new(new ContactBody(GBody(60, RigidShape.Box,
            new(S / 8, S / 8, S / 8), new(20 * S, 5 * S, 0))))], []).World;
        var extraJoint = new JointDefinition(2, JointKind.BallSocket, 20, 60, new(0, 2 * S, 0), default, default, default, default, default);
        var extended = extraBody.WithJointChanges([extraJoint], []).World;
        Check("joint-topology-add-preserves-existing-warm", source.JointStates.SequenceEqual(extended.JointStates.Where(s => s.JointId != 2))
            && source.ContactCache.SequenceEqual(extended.ContactCache));
        var allJoints = Enumerable.Range(1, 64).Select(id => extraJoint with { Id = (uint)id }).ToArray();
        var full = new RigidDynamicsWorld(extraBody.Bodies, extraBody.Planes, extraBody.Settings, allJoints);
        MutableWorldReject("joint-topology-world-capacity", full, () => full.WithJointChanges([extraJoint with { Id = 65 }], []), "JOINT_TOPOLOGY_COUNT");
        MutableWorldReject("joint-topology-invalid-endpoint", source, () => source.WithJointChanges([extraJoint with { BodyB = 999 }], []), "DYNAMICS_JOINT_ID");

        var session = MutableJointFixture(); var a = session.Get(MutableEntity(100)).Handle; var b = session.Get(MutableEntity(1)).Handle;
        MutableQueueJoint(session, MutableBall()); var pending = session.Save();
        Check("joint-session-pending-v13", pending.AsSpan(0, 8).SequenceEqual("RIGSES13"u8)
            && MutableRigidSession.Load(pending).Save().AsSpan().SequenceEqual(pending));
        var loaded = MutableRigidSession.Load(pending); _ = session.Step(); _ = loaded.Step();
        Check("joint-session-pending-applied-exact", session.Save().AsSpan().SequenceEqual(loaded.Save()));
        var first = session.GetJointHandle(7); Check("joint-session-first-generation", first == new MutableJointHandle(7, 1));
        Check("joint-session-ccd-enabled", session.Physics.JointCcdProfile && session.Physics.JointStates[0].LinearImpulse != default);
        Check("joint-session-endpoint-owner", session.JointBindings[0].HandleA == a && session.JointBindings[0].HandleB == b);
        var copy = session.JointBindings; copy[0] = default; Check("joint-session-public-copy", session.GetJointHandle(7) == first);
        session.QueueDestroyJoint(first); MutableQueueJoint(session, MutableHinge()); _ = session.Step();
        var second = session.GetJointHandle(7); Check("joint-session-reuse-new-lifetime", second.Id == first.Id && second.Generation == 2);
        MutableJointReject("joint-session-stale-delete", session, () => session.QueueDestroyJoint(first), "MUTABLE_JOINT_STALE_HANDLE");
        session.QueueDestroy(b); MutableJointReject("joint-session-attached-body-atomic", session, () => session.Step(), "TOPOLOGY_JOINT_DEPENDENCY");
        session.ClearPending();
        MutableQueueJoint(session, MutableBall()); MutableJointReject("joint-session-late-duplicate-atomic", session, () => session.Step(), "JOINT_TOPOLOGY_ID_CONFLICT");
        session.ClearPending();
        var before = session.Save(); var damaged = (byte[])before.Clone();
        int ecsLength = BinaryPrimitives.ReadInt32LittleEndian(damaged.AsSpan(80, 4));
        int physicsLength = BinaryPrimitives.ReadInt32LittleEndian(damaged.AsSpan(84, 4));
        int lifetimeOffset = 92 + ecsLength + physicsLength;
        ulong next = BinaryPrimitives.ReadUInt64LittleEndian(damaged.AsSpan(lifetimeOffset, 8));
        BinaryPrimitives.WriteUInt64LittleEndian(damaged.AsSpan(lifetimeOffset + 16, 8), next);
        SHA256.HashData(damaged.AsSpan(0, damaged.Length - 32)).CopyTo(damaged, damaged.Length - 32);
        MutableJointReject("joint-session-rehashed-generation", session, () => session.Restore(damaged), "MUTABLE_JOINT_LIFETIMES");
        var legacy = MutableJointFixture(false); var legacyBytes = legacy.Save();
        Check("joint-session-legacy-format", legacyBytes.AsSpan(0, 8).SequenceEqual("RIGSES12"u8)
            && legacyBytes.AsSpan().SequenceEqual(MutableRigidSession.Load(legacyBytes).Save()));
        MutableJointReject("joint-session-legacy-profile", legacy, () => MutableQueueJoint(legacy, MutableBall()), "MUTABLE_JOINT_PROFILE");
        MutableJointReject("joint-session-cross-profile-restore", session, () => session.Restore(legacyBytes), "MUTABLE_RESTORE_PROFILE");
        var staleEndpoint = MutableJointFixture(); var staleB = staleEndpoint.Get(MutableEntity(1)).Handle;
        staleEndpoint.QueueDestroy(staleB); MutableQueueJoint(staleEndpoint, MutableBall());
        MutableJointReject("joint-session-late-stale-endpoint", staleEndpoint, () => staleEndpoint.Step());
        var staleQueue = MutableJointFixture(); var currentB = staleQueue.Get(MutableEntity(1)).Handle;
        MutableJointReject("joint-session-queue-stale-endpoint", staleQueue,
            () => staleQueue.QueueCreateJoint(MutableBall(), staleQueue.Get(MutableEntity(100)).Handle,
                new(currentB.Index, currentB.Generation + 1)));
        var many = MutableJointFixture(); for (int i = 0; i < 64; i++) MutableQueueJoint(many, MutableBall((uint)i + 1));
        MutableJointReject("joint-session-pending-capacity", many, () => MutableQueueJoint(many, MutableBall(65)), "MUTABLE_PENDING_COUNT");
        var bodyRemoval = MutableRigidSession.Load(session.Save()); bodyRemoval.QueueDestroyJoint(second); bodyRemoval.QueueDestroy(b); _ = bodyRemoval.Step();
        Check("joint-session-remove-then-body-fifo", bodyRemoval.JointBindings.Length == 0 && bodyRemoval.Physics.Bodies.Length == 2);
        var wake = MutableJointFixture(); for (int i = 0; i < 9; i++) _ = wake.Step();
        var awake = wake.Physics.WithJointChanges([MutableBall()], []).World;
        Check("joint-topology-all-dynamic-wake", awake.SleepStates.All(s => !s.IsSleeping && s.QuietTicks == 0));
        Check("joint-topology-raw-held-wake", awake.Bodies.SequenceEqual(wake.Physics.Bodies));

        session.QueueDestroyJoint(second); MutableQueueJoint(session, MutableBall());
        var checkpoint = session.Save(); File.WriteAllBytes(Path.Combine(output, "joint-resume.bin"), checkpoint);
        int start = Payload.Count; var suffixEvents = MutableJointSuffix(session, 128);
        File.WriteAllText(Path.Combine(output, "joint-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new System.Text.UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "joint-resume-final.bin"), session.Save());
        File.WriteAllBytes(Path.Combine(output, "joint-resume-events.bin"), MutableEventBytes(suffixEvents));
        var replay = MutableRigidSession.Load(checkpoint); replay.Restore(checkpoint); int replayStart = Payload.Count; var replayEvents = MutableJointSuffix(replay, 128);
        Check("joint-session-same-process-suffix", Payload.Skip(start).Take(128).SequenceEqual(Payload.Skip(replayStart)) && session.Save().AsSpan().SequenceEqual(replay.Save())
            && MutableEventBytes(suffixEvents).AsSpan().SequenceEqual(MutableEventBytes(replayEvents)));
    }
    private static void ResumeMutableJoint(string checkpoint, string output)
    {
        var session = MutableRigidSession.Load(File.ReadAllBytes(checkpoint)); var events = MutableJointSuffix(session, 128);
        File.WriteAllBytes(Path.Combine(output, "final.bin"), session.Save());
        File.WriteAllBytes(Path.Combine(output, "events.bin"), MutableEventBytes(events));
        Check("joint-session-separate-pid-128", true);
    }
}
