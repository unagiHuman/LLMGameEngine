using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.JointControllerSession.Probe;

internal static partial class Program
{
    private readonly record struct OuterFields(int ActorEntity, int ActorIndex, int ActorGeneration,
        int StateGround, int NormalY, int DisplacementX, int InputFlag, int? InputY, int? InputJump,
        int GroundEntity, int GroundIndex, int GroundGeneration, int GroundCollider, int GroundKind,
        int GroundHash, int NestedLength, int Nested);
    private static OuterFields Fields(byte[] bytes)
    {
        int offset = 0;
        int Take(int count) { if (count < 0 || offset > bytes.Length - 32 - count) throw new InvalidOperationException("Truncated MUTJNT18 fixture."); int result = offset; offset += count; return result; }
        if (!bytes.AsSpan(Take(8), 8).SequenceEqual("MUTJNT18"u8)) throw new InvalidOperationException("Wrong outer fixture.");
        _ = Take(4); _ = Take(32); _ = Take(32); int actor = Take(36), actorIndex = Take(4), actorGeneration = Take(4); _ = Take(12);
        int stateGround = Take(4), normalY = Take(24) + 8, displacement = Take(24), inputFlag = Take(1); int? inputY = null, jump = null;
        byte flag = bytes[inputFlag]; if (flag > 1) throw new InvalidOperationException("Wrong input flag.");
        if (flag == 1) { inputY = Take(24) + 8; jump = Take(1); }
        int ground = Take(36), index = Take(4), generation = Take(4), collider = Take(4), kind = Take(4), hash = Take(32), length = Take(4);
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(length)); int nested = Take(count);
        if (offset != bytes.Length - 32) throw new InvalidOperationException("Trailing outer fixture.");
        return new(actor, actorIndex, actorGeneration, stateGround, normalY, displacement, inputFlag, inputY, jump, ground, index, generation, collider, kind, hash, length, nested);
    }
    private static byte[] Rehash(byte[] bytes)
    { SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32)); return bytes; }
    private static byte[] ReplaceNested(byte[] outer, byte[] nested)
    {
        var fields = Fields(outer); byte[] candidate = new byte[fields.Nested + nested.Length + 32]; outer.AsSpan(0, fields.Nested).CopyTo(candidate);
        BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(fields.NestedLength), nested.Length); nested.CopyTo(candidate, fields.Nested); return Rehash(candidate);
    }
    private static MeshTopologyAddition FarMesh() => new(new(500, RigidStaticMesh.Cook([
        new(1, new(-S, 0, -S), new(-S, 0, S), new(S, 0, -S)), new(2, new(S, 0, -S), new(-S, 0, S), new(S, 0, S))], RigidMeshSidedness.FrontOnly), new(16 * S, 0, 0)));
    private static void SnapshotAndRestore()
    {
        var session = Fixture(bodyX: 4 * S); session.Step(); Input(session, new(S / 128, 0, 0)); byte[] good = session.Save(); var f = Fields(good);
        Check("DS09-cursor-crosscheck-current-public-values", BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(f.StateGround)) == session.State.GroundId
            && BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(f.ActorIndex)) == session.ControllerHandle.Index
            && BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(f.GroundGeneration)) == session.Ground.Handle.Generation
            && BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(f.GroundCollider)) == session.Ground.ColliderId
            && good.AsSpan(f.GroundHash, 32).SequenceEqual(Convert.FromHexString(session.Ground.DefinitionSha256)));
        void Invalid(string name, Action<byte[]> edit, params string[] codes)
        {
            var changed = good.ToArray(); edit(changed); Rehash(changed); File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), changed);
            RejectHeld(name, session, () => session.Restore(changed), codes); Reject(name + "-load", () => _ = MutableJointControllerSession.Load(changed), codes);
        }
        Invalid("DS09-ground-uuid", b => System.Text.Encoding.ASCII.GetBytes(Entity(301).ToString()).CopyTo(b, f.GroundEntity), "MUTJNT_SUPPORT_WITNESS");
        Invalid("DS09-ground-generation", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.GroundGeneration), session.Ground.Handle.Generation + 1), "MUTJNT_SUPPORT_WITNESS");
        Invalid("DS09-ground-collider", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.GroundCollider), 301), "MUTJNT_SUPPORT_WITNESS");
        Invalid("DS09-ground-kind", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.GroundKind), (uint)PhysicsEntityColliderKind.Body), "MUTJNT_SUPPORT_WITNESS");
        Invalid("DS09-ground-definition-hash", b => b[f.GroundHash] ^= 1, "MUTJNT_SUPPORT_WITNESS");
        foreach (var item in new[] { ("actor", f.ActorEntity), ("ground", f.GroundEntity) })
            Invalid("DS09-zero-" + item.Item1 + "-uuid", b => System.Text.Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000000").CopyTo(b, item.Item2), "MUTJNT_SNAPSHOT_ENTITY");
        foreach (var item in new[] { ("actor", f.ActorIndex, f.ActorGeneration), ("ground", f.GroundIndex, f.GroundGeneration) })
        {
            Invalid("DS09-zero-" + item.Item1 + "-generation", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(item.Item3), 0), "MUTJNT_SNAPSHOT_HANDLE");
            Invalid("DS09-negative-" + item.Item1 + "-index", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(item.Item2), -1), "MUTJNT_SNAPSHOT_LENGTH");
            Invalid("DS09-overflow-" + item.Item1 + "-index", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(item.Item2), EcsWorld.MaximumEntities), "MUTJNT_SNAPSHOT_LENGTH");
        }
        Invalid("DS10-state-normal", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(f.NormalY), 0), "JNTCTL_STATE");
        Invalid("DS10-state-velocity", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(f.DisplacementX), 1), "JNTCTL_STATE_VELOCITY");
        Invalid("DS10-state-ground", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.StateGround), 999), "JNTCTL_STATE_GROUND");
        Invalid("DS10-pending-y", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(f.InputY!.Value), 1), "JNTCTL_INPUT");
        Invalid("DS10-pending-jump", b => b[f.InputJump!.Value] = 1, "JNTCTL_JUMP_UNSUPPORTED");
        Invalid("DS10-input-flag", b => b[f.InputFlag] = 2, "MUTJNT_SNAPSHOT_FLAG");
        Invalid("DS10-version", b => b[8] = 15, "MUTJNT_SNAPSHOT_FORMAT");
        Invalid("DS10-fingerprint", b => b[12] ^= 1, "MUTJNT_SNAPSHOT_FORMAT");
        Invalid("DS10-count", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(f.NestedLength), -1), "MUTJNT_SNAPSHOT_LENGTH");
        Invalid("DS10-nested-version", b => b[f.Nested + 8] = 13, "MUTJNT_SESSION_PROFILE");
        var badHash = good.ToArray(); badHash[^1] ^= 1; RejectHeld("DS10-hash", session, () => session.Restore(badHash), "MUTJNT_SNAPSHOT_HASH");
        var extra = Rehash([.. good[..^32], 0, .. new byte[32]]); RejectHeld("DS10-trailing", session, () => session.Restore(extra), "MUTJNT_SNAPSHOT_LENGTH");
        UnsupportedCommands(session, good); AdvancedRestoreContracts();
        var foreign = Fixture(bodyX: 4 * S, mass: 2 * S); RejectHeld("DS11-foreign-initial-lineage", session, () => session.Restore(foreign.Save()), "MUTJNT_RESTORE_PROFILE");
        session.Step(); session.Restore(good); Equal("DS11-valid-current-numeric-pending-restore-exact", good, session.Save()); Budget("DS09-DS11", session);
    }
    private static void UnsupportedCommands(MutableJointControllerSession session, byte[] good)
    {
        var definition = Definition(session.Session, 1); var joint = new JointDefinition(7, JointKind.BallSocket, ActorId, 1,
            Sphere(x: 4 * S).State.Position - Actor.State.Position, default, default, default, default, default);
        RejectHeld("DS08-direct-body-edit", session, () => session.QueueEditBody(Handle(session, 1), definition, definition with { MassRaw = 2 * S }), "MUTJNT_BODY_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-plane", session, () => session.QueueCreatePlane(new(Entity(500), "far-plane"), new(new(500, -PhysicsVector3.UnitX, -16 * S))), "MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-mesh", session, () => session.QueueCreateMesh(new(Entity(500), "far-mesh"), FarMesh()), "MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-terrain-delete", session, () => session.QueueDestroyTerrain(Handle(session, GroundId)), "MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-actor-joint", session, () => session.QueueCreateJoint(joint, session.ControllerHandle, Handle(session, 1)), "MUTJNT_ACTOR_ENDPOINT");
        RejectHeld("DS08-direct-unknown-joint-delete", session, () => session.QueueDestroyJoint(new(7, 1)), "MUTABLE_JOINT_STALE_HANDLE");
        RejectHeld("DS08-direct-target", session, () => session.SetKinematicTargets([new(Entity(ActorId), session.ControllerHandle, Position(session), PhysicsQuaternion.Identity)]), "MUTJNT_EXTERNAL_TARGET_UNSUPPORTED");
        void Pending(string name, Action<MutableRigidSession> edit, string code)
        {
            var nested = session.Session; edit(nested); byte[] input = ReplaceNested(good, nested.Save()); File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), input);
            Reject(name + "-load", () => _ = MutableJointControllerSession.Load(input), code); RejectHeld(name + "-restore", session, () => session.Restore(input), code);
        }
        Pending("DS08-pending-body-edit", s => s.QueueEditBody(s.Get(Entity(1)).Handle, definition, definition with { MassRaw = 2 * S }), "MUTJNT_BODY_EDIT_UNSUPPORTED");
        Pending("DS08-pending-plane", s => s.QueueCreatePlane(new(Entity(500), "far-plane"), new(new(500, -PhysicsVector3.UnitX, -16 * S))), "MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
        Pending("DS08-pending-mesh", s => s.QueueCreateMesh(new(Entity(500), "far-mesh"), FarMesh()), "MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
        Pending("DS08-pending-terrain-delete", s => s.QueueDestroyTerrain(s.Get(Entity(GroundId)).Handle), "MUTJNT_TERRAIN_EDIT_UNSUPPORTED");
        Pending("DS08-pending-actor-joint", s => s.QueueCreateJoint(joint, s.Get(Entity(ActorId)).Handle, s.Get(Entity(1)).Handle), "MUTJNT_ACTOR_ENDPOINT");
        Pending("DS08-pending-target", s => s.SetKinematicTargets([new(ActorId, Position(session), PhysicsQuaternion.Identity)]), "MUTJNT_EXTERNAL_TARGET_UNSUPPORTED");
    }
    private static MutableJointControllerSession RestoreFixture()
    {
        ContactBody[] bodies = [Actor, Sphere(1, 4 * S), Sphere(2, -4 * S), Shape(5, RigidGeometry.Box(new(S / 8, S / 4, S / 2)), new(8 * S, ActorY, 0), true)];
        var physics = new RigidDynamicsWorld(bodies, [new(GroundId, PhysicsVector3.UnitY, 0), new(301, -PhysicsVector3.UnitX, -16 * S)],
            continuousBodies: [1, 2], kinematicBodies: [ActorId], contactManifoldCcd: true);
        return new(physics, bodies.Select(b => b.State.Definition.Id).Concat(physics.Planes.Select(p => p.Id)).Select(id => new PhysicsEntityBinding(Entity(id), id)),
            Entity(ActorId), new(ActorId, Skin), [ScoreSchema], seed: 41);
    }
    private static RigidDynamicsWorld AlteredWorld(RigidDynamicsWorld current, ContactBody[]? bodies = null, RigidCollisionConfiguration? collision = null)
    {
        bodies ??= current.Bodies;
        return new(bodies, current.Planes, current.Settings, continuousBodies: bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id),
            collision: collision, kinematicBodies: [ActorId], contactManifoldCcd: true);
    }
    // Origin lineage is an opaque stored witness. Transfer only that existing
    // 32-byte header to a generated public-constructor current state, then require
    // complete public Load + canonical proof before testing any Restore guard.
    private static byte[] ConstructorCandidate(MutableJointControllerSession source, RigidDynamicsWorld physics, PhysicsEntityBinding[]? bindings = null)
    {
        var original = source.Session.Save(); var session = new MutableRigidSession(physics, bindings ?? source.PhysicsBindings,
            [ScoreSchema], seed: 41, authoringTopology: true);
        Check("DS11-generated-constructor-handles-registry-match", source.Entities.Length == session.Entities.Length
            && source.Entities.All(e => session.Get(e.Id).Handle == e.Handle) && source.Schemas.SequenceEqual(session.Schemas) && source.Systems.Length == session.Systems.Length);
        var nested = session.Save(); original.AsSpan(44, 32).CopyTo(nested.AsSpan(44, 32)); Rehash(nested);
        File.WriteAllBytes(Path.Combine(Output, "DS11-constructor-" + Checks.Count + ".nested.bin"), nested);
        Equal("DS11-generated-nested-full-canonical", nested, MutableRigidSession.Load(nested).Save()); return ReplaceNested(source.Save(), nested);
    }
    private static void ValidCandidateRefusal(string name, MutableJointControllerSession source, byte[] candidate, string code)
    {
        File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), candidate);
        var acceptedExternal = MutableJointControllerSession.Load(candidate);
        Equal(name + "-semantic-candidate-load-canonical", candidate, acceptedExternal.Save());
        Check(name + "-controller-lifetime-and-ground-held", acceptedExternal.ControllerHandle == source.ControllerHandle && acceptedExternal.Ground == source.Ground);
        RejectHeld(name, source, () => source.Restore(candidate), code);
    }
    private static void AdvancedRestoreContracts()
    {
        var source = RestoreFixture(); source.Step(); source.QueueCreate(new(Entity(900), "held-pending-game"));
        Input(source, new(S / 128, 0, 0)); _ = source.NextRandomUInt32(); var physics = source.Physics;
        Check("DS11-adversarial-source-has-held-fifo-input-rng", source.PendingCount == 1 && source.PendingInput is not null && source.World.RngCursor == 1);
        foreach (string change in new[] { "mass", "radius", "shape", "mode" })
        {
            var bodies = physics.Bodies.Select(b => b.State.Definition.Id != 1 ? b : change switch
            {
                "mass" => Shape(1, b.Geometry!, b.State.Position, mass: 2 * S),
                "radius" => Shape(1, RigidGeometry.Sphere(S / 4), b.State.Position),
                "shape" => Shape(1, RigidGeometry.Capsule(S / 8, S / 8), b.State.Position),
                _ => Shape(1, b.Geometry!, b.State.Position, true)
            }).ToArray();
            ValidCandidateRefusal("DS11-retained-body-" + change, source, ConstructorCandidate(source, AlteredWorld(physics, bodies)), "MUTJNT_RESTORE_BODY_DEFINITION");
        }
        var actorMass = physics.Bodies.Select(b => b.State.Definition.Id == ActorId ? Shape(ActorId, b.Geometry!, b.State.Position, true, 2 * S) : b).ToArray();
        ValidCandidateRefusal("DS11-actor-definition", source, ConstructorCandidate(source, AlteredWorld(physics, actorMass)), "MUTJNT_RESTORE_ACTOR_DEFINITION");
        foreach (var filter in new[] { new ColliderCollisionFilter(1, 2, uint.MaxValue), new ColliderCollisionFilter(1, 1, 2), new ColliderCollisionFilter(1, 1, uint.MaxValue, true) })
            ValidCandidateRefusal("DS11-retained-filter-" + Rejections.Count, source, ConstructorCandidate(source, AlteredWorld(physics, collision: new([filter]))), "MUTJNT_RESTORE_FIXED_FILTER");
        foreach (var pair in new[] { new DisabledCollisionPair(ActorId, 301), new DisabledCollisionPair(1, ActorId), new DisabledCollisionPair(1, 2) })
            ValidCandidateRefusal("DS11-protected-pair-" + pair.ColliderA + "-" + pair.ColliderB, source,
                ConstructorCandidate(source, AlteredWorld(physics, collision: new(disabledPairs: [pair]))), "MUTJNT_RESTORE_PROTECTED_PAIR");
        foreach (bool rotate in new[] { false, true })
        {
            var bodies = physics.Bodies.Select(b => b.State.Definition.Id != 5 ? b : b with
            { State = b.State with { Position = rotate ? b.State.Position : b.State.Position + new PhysicsVector3(S, 0, 0), Orientation = rotate ? new(0, S, 0, 0) : b.State.Orientation } }).ToArray();
            ValidCandidateRefusal("DS11-static-pose-" + (rotate ? "orientation" : "position"), source, ConstructorCandidate(source, AlteredWorld(physics, bodies)), "MUTJNT_RESTORE_STATIC_BODY_POSE");
        }
        var rebindBodies = physics.Bodies.Select(b => b.State.Definition.Id == 1 ? Sphere(6, 4 * S) : b).ToArray();
        var rebindBindings = source.PhysicsBindings.Select(b => b.ColliderId == 1 ? new PhysicsEntityBinding(b.EntityId, 6) : b).ToArray();
        ValidCandidateRefusal("DS11-retained-collider-rebind", source, ConstructorCandidate(source, AlteredWorld(physics, rebindBodies), rebindBindings), "MUTJNT_RESTORE_BODY_OWNER_KIND");
        KindConversionCandidates(source); LifetimeAndTerrainCandidates(source);
    }
    // Keep the RIGSES14 registry/lineage and allocator, replace complete public
    // ECS/Physics Saves, adjust only the declared lengths and recompute SHA.
    // This helper accepts only command-free RIGSES14 with no fixed binding/joint.
    private static byte[] CombinedNested(MutableRigidSession source, EcsWorld ecs, RigidDynamicsWorld physics)
    {
        byte[] old = source.Save();
        if (!old.AsSpan(0, 8).SequenceEqual("RIGSES14"u8) || BinaryPrimitives.ReadInt32LittleEndian(old.AsSpan(76)) != 0
            || BinaryPrimitives.ReadInt32LittleEndian(old.AsSpan(88)) != 0 || source.Physics.Joints.Length != 0)
            throw new InvalidOperationException("Unsupported generated combined fixture.");
        int tail = checked(92 + BinaryPrimitives.ReadInt32LittleEndian(old.AsSpan(80)) + BinaryPrimitives.ReadInt32LittleEndian(old.AsSpan(84)));
        byte[] state = ecs.Save(), numeric = physics.Save(), result = new byte[92 + state.Length + numeric.Length + old.Length - tail];
        old.AsSpan(0, 92).CopyTo(result); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(80), state.Length); BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(84), numeric.Length);
        state.CopyTo(result, 92); numeric.CopyTo(result, 92 + state.Length); old.AsSpan(tail).CopyTo(result.AsSpan(92 + state.Length + numeric.Length)); Rehash(result);
        File.WriteAllBytes(Path.Combine(Output, "DS11-combined-" + Checks.Count + ".nested.bin"), result);
        Equal("DS11-combined-nested-full-canonical", result, MutableRigidSession.Load(result).Save()); return result;
    }
    private static EcsComponent Binding(uint id) => new(EcsPhysicsSession.BindingComponentId,
        [new(EcsPhysicsSession.ColliderIdField, EcsValue.FromInt64(id)), new(EcsPhysicsSession.ColliderKindField, EcsValue.FromInt64((long)PhysicsEntityColliderKind.Body)), new(EcsPhysicsSession.KinematicField, EcsValue.FromBoolean(false))]);
    private static EcsComponent Pose(ContactBody body) => new(EcsPhysicsSession.PoseComponentId,
        [new(EcsPhysicsSession.PositionXField, EcsValue.FromInt64(body.State.Position.XRaw)), new(EcsPhysicsSession.PositionYField, EcsValue.FromInt64(body.State.Position.YRaw)), new(EcsPhysicsSession.PositionZField, EcsValue.FromInt64(body.State.Position.ZRaw)),
         new(EcsPhysicsSession.OrientationXField, EcsValue.FromInt64(body.State.Orientation.XRaw)), new(EcsPhysicsSession.OrientationYField, EcsValue.FromInt64(body.State.Orientation.YRaw)), new(EcsPhysicsSession.OrientationZField, EcsValue.FromInt64(body.State.Orientation.ZRaw)), new(EcsPhysicsSession.OrientationWField, EcsValue.FromInt64(body.State.Orientation.WRaw)),
         new(EcsPhysicsSession.VelocityXField, EcsValue.FromInt64(body.State.Velocity.XRaw)), new(EcsPhysicsSession.VelocityYField, EcsValue.FromInt64(body.State.Velocity.YRaw)), new(EcsPhysicsSession.VelocityZField, EcsValue.FromInt64(body.State.Velocity.ZRaw))]);
    private static void KindConversionCandidates(MutableJointControllerSession source)
    {
        source = source.Fork(); source.ClearCommands();
        var ecs = source.World; var handle = Handle(source, 1); ecs.Remove(handle, EcsPhysicsSession.BindingComponentId); ecs.Remove(handle, EcsPhysicsSession.PoseComponentId);
        var physics = source.Physics.WithBodyChanges([], [1]).World;
        var candidate = ReplaceNested(source.Save(), CombinedNested(source.Session, ecs, physics));
        ValidCandidateRefusal("DS11-retained-body-to-nonphysics", source, candidate, "MUTJNT_RESTORE_BODY_OWNER_KIND");
        source = source.Fork(); source.ClearInput(source.ControllerHandle); source.QueueCreate(new(Entity(900), "retained-nonphysics")); source.Step();
        Input(source, new(S / 128, 0, 0)); ecs = source.World; handle = Handle(source, 900);
        var addition = Sphere(6, 12 * S); physics = source.Physics.WithBodyChanges([new(addition, true)], []).World;
        ecs.Add(handle, Binding(6)); ecs.Add(handle, Pose(addition));
        candidate = ReplaceNested(source.Save(), CombinedNested(source.Session, ecs, physics));
        ValidCandidateRefusal("DS11-retained-nonphysics-to-body", source, candidate, "MUTJNT_RESTORE_BODY_OWNER_KIND");
    }
    private readonly record struct NestedJointFields(int Ecs, int EcsLength, int Physics, int PhysicsLength,
        int NextGeneration, int LifetimeCount, int Lifetimes, int Pending, int PendingCount);
    private static NestedJointFields JointFields(byte[] nested)
    {
        if (!nested.AsSpan(0, 8).SequenceEqual("RIGSES14"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(nested.AsSpan(8)) != 14) throw new InvalidOperationException("Wrong Joint nested fixture.");
        int roots = BinaryPrimitives.ReadInt32LittleEndian(nested.AsSpan(76));
        int ecsLength = BinaryPrimitives.ReadInt32LittleEndian(nested.AsSpan(80));
        int physicsLength = BinaryPrimitives.ReadInt32LittleEndian(nested.AsSpan(84));
        int pendingCount = BinaryPrimitives.ReadInt32LittleEndian(nested.AsSpan(88));
        int ecs = checked(92 + roots * 40), physics = checked(ecs + ecsLength), next = checked(physics + physicsLength);
        int count = BinaryPrimitives.ReadInt32LittleEndian(nested.AsSpan(next + 8));
        int lifetimes = next + 12, pending = checked(lifetimes + count * 12);
        Check("S06-nested-layout-public-joint-count", roots >= 0 && ecsLength > 0 && physicsLength > 0
            && count >= 0 && pendingCount >= 0 && pending <= nested.Length - 32
            && nested.AsSpan(ecs, 8).SequenceEqual("ECSWRL01"u8) && nested.AsSpan(physics, 8).SequenceEqual("PHYPAT13"u8));
        return new(ecs, ecsLength, physics, physicsLength, next, count, lifetimes, pending, pendingCount);
    }
    private static int LifetimeOffset(byte[] nested, uint id)
    {
        var f = JointFields(nested);
        for (int i = 0; i < f.LifetimeCount; i++)
            if (BinaryPrimitives.ReadUInt32LittleEndian(nested.AsSpan(f.Lifetimes + 12 * i)) == id) return f.Lifetimes + 12 * i;
        throw new InvalidOperationException("Missing authored Joint lifetime.");
    }
    private static RigidDynamicsWorld JointAlteredWorld(RigidDynamicsWorld original, JointDefinition[] definitions)
        => new(original.Bodies, original.Planes, original.Settings, definitions,
            original.ContinuousBodies, original.SleepConfiguration, original.Meshes, original.CollisionConfiguration,
            original.KinematicBodies, contactManifoldCcd: true);
    private static byte[] RecreatedJointEndpoint(MutableJointControllerSession source, uint body, bool changeUuid)
    {
        // Public authoring creates a legitimate replacement Body lifetime and
        // a legitimate new Joint lifetime. A generated external lifetime table
        // then claims the old Joint generation; both public Loads must accept
        // its full canonical bytes before the narrow Restore guard is tested.
        var nested = source.Session; var definition = source.Physics.Joints.Single(j => j.Id == 60);
        var oldBody = source.Physics.Bodies.Single(b => b.State.Definition.Id == body);
        var oldHandle = Handle(source, body); var newEntity = Entity(changeUuid ? body + 2 : body);
        nested.QueueDestroyJoint(new(60, 2)); nested.QueueDestroy(oldHandle);
        nested.QueueCreateBody(new(newEntity, "generated-endpoint-replacement"), new(oldBody, true)); nested.Step();
        EntityId ownerA = body == definition.BodyA ? newEntity : Entity(definition.BodyA);
        EntityId ownerB = body == definition.BodyB ? newEntity : Entity(definition.BodyB);
        nested.QueueCreateJoint(definition, nested.Get(ownerA).Handle, nested.Get(ownerB).Handle); nested.Step();
        var newHandle = nested.Get(newEntity).Handle;
        Check("S05-generated-endpoint-new-lifetime-" + body, newHandle.Index == oldHandle.Index
            && newHandle.Generation == oldHandle.Generation + 1 && nested.GetJointHandle(60) == new MutableJointHandle(60, 3));
        byte[] bytes = nested.Save(); BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(LifetimeOffset(bytes, 60) + 4), 2); Rehash(bytes);
        File.WriteAllBytes(Path.Combine(Output, "S05-endpoint-" + body + "-" + changeUuid + ".nested.bin"), bytes);
        Equal("S05-generated-endpoint-full-nested-canonical-" + body + "-" + changeUuid, bytes, MutableRigidSession.Load(bytes).Save());
        return ReplaceNested(source.Save(), bytes);
    }
    private static void JointSnapshotAndRestore()
    {
        var source = JointFixture(); Input(source, new(S / 128, 0, 0)); _ = source.NextRandomUInt32();
        byte[] good = source.Save(); var outer = Fields(good); byte[] nestedGood = source.Session.Save(); var n = JointFields(nestedGood);
        Check("S06-exact-new-profile-outer-and-lifetime-layout", good.AsSpan(0, 8).SequenceEqual("MUTJNT18"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(8)) == 18 && outer.InputFlag == 184
            && outer.NestedLength == 294 && outer.Nested == 298 && good.Length == 330 + nestedGood.Length
            && n.LifetimeCount == 2 && n.PendingCount == 0
            && BinaryPrimitives.ReadUInt64LittleEndian(nestedGood.AsSpan(n.NextGeneration)) == 3
            && BinaryPrimitives.ReadUInt32LittleEndian(nestedGood.AsSpan(n.Lifetimes)) == 50
            && BinaryPrimitives.ReadUInt64LittleEndian(nestedGood.AsSpan(n.Lifetimes + 4)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(nestedGood.AsSpan(n.Lifetimes + 12)) == 60
            && BinaryPrimitives.ReadUInt64LittleEndian(nestedGood.AsSpan(n.Lifetimes + 16)) == 2);
        // All same-lifetime definition mutations are otherwise valid current
        // profiles with coincident anchors / aligned axes and cold state.
        foreach (string change in new[] { "anchor", "axis", "limit", "motor", "body-ids" })
        {
            var definitions = source.Physics.Joints.Select(j => j.Id != 60 ? j : change switch
            {
                "anchor" => j with { LocalAnchorA = j.LocalAnchorA + new PhysicsVector3(1, 0, 0) },
                "axis" => j with { LocalAxisA = PhysicsVector3.UnitX, LocalAxisB = PhysicsVector3.UnitX,
                    LocalReferenceA = PhysicsVector3.UnitY, LocalReferenceB = PhysicsVector3.UnitY },
                "limit" => j with { LimitEnabled = true, LowerAngleRaw = -S / 4, UpperAngleRaw = S / 4 },
                "motor" => j with { MotorEnabled = true, MotorSpeedRaw = S / 8, MaximumMotorTorqueRaw = S / 64 },
                _ => j with { BodyA = j.BodyB, BodyB = j.BodyA, LocalAnchorA = j.LocalAnchorB, LocalAnchorB = j.LocalAnchorA }
            }).ToArray();
            var candidate = ConstructorCandidate(source, JointAlteredWorld(source.Physics, definitions));
            ValidCandidateRefusal("S05-same-joint-generation-" + change, source, candidate, "MUTJNT_RESTORE_JOINT_LIFETIME");
        }
        foreach (uint endpoint in new uint[] { 20, 21 })
            foreach (bool uuid in new[] { false, true })
                ValidCandidateRefusal("S05-same-joint-endpoint-" + endpoint + "-" + (uuid ? "uuid" : "full-handle"),
                    source, RecreatedJointEndpoint(source, endpoint, uuid), "MUTJNT_RESTORE_JOINT_LIFETIME");
        var changedDefinition = Ball() with { LocalAnchorA = new(S / 8 + 1, 0, 0) };
        var legal = source.Fork(); legal.QueueDestroyJoint(new(50, 1)); legal.QueueCreateJoint(changedDefinition, Handle(legal, 10), Handle(legal, 11));
        legal.Step(); byte[] accepted = legal.Save(); source.Restore(accepted);
        Equal("S05-different-generation-restore-full-exact", accepted, source.Save());
        JointOwners("S05-different-generation-owner-table", source, (changedDefinition, 3), (Hinge(), 2));
        RejectHeld("S05-restore-old-joint-handle-stale", source, () => source.QueueDestroyJoint(new(50, 1)), "MUTABLE_JOINT_STALE_HANDLE");
        JointMeshRestoreContracts();

        // Invalid codecs have valid enclosing hashes but must fail decoding;
        // they are kept separate from the valid semantic Restore candidates.
        source = JointFixture(); good = source.Save(); nestedGood = source.Session.Save(); n = JointFields(nestedGood);
        void InvalidNested(string name, Action<byte[], NestedJointFields> edit, params string[] codes)
        {
            byte[] nested = nestedGood.ToArray(); edit(nested, n); Rehash(nested); var candidate = ReplaceNested(good, nested);
            File.WriteAllBytes(Path.Combine(Output, name + ".nested.bin"), nested);
            File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), candidate);
            Reject(name + "-nested-load", () => _ = MutableRigidSession.Load(nested), codes);
            Reject(name + "-outer-load", () => _ = MutableJointControllerSession.Load(candidate), codes);
            RejectHeld(name + "-restore", source, () => source.Restore(candidate), codes);
        }
        InvalidNested("S06-zero-joint-id", (b, f) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.Lifetimes), 0), "MUTABLE_JOINT_LIFETIMES");
        InvalidNested("S06-zero-joint-generation", (b, f) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(f.Lifetimes + 4), 0), "MUTABLE_JOINT_LIFETIMES");
        InvalidNested("S06-zero-next-generation", (b, f) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(f.NextGeneration), 0), "MUTABLE_JOINT_LIFETIMES");
        InvalidNested("S06-next-not-after-live-generations", (b, f) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(f.NextGeneration), 2), "MUTABLE_JOINT_LIFETIMES");
        InvalidNested("S06-duplicate-joint-id", (b, f) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.Lifetimes + 12), 50), "MUTABLE_JOINT_LIFETIMES");
        InvalidNested("S06-duplicate-joint-generation", (b, f) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(f.Lifetimes + 16), 1), "MUTABLE_JOINT_LIFETIMES");
        foreach (uint endpoint in new uint[] { 10, 11 })
            InvalidNested("S06-zero-endpoint-uuid-" + endpoint, (b, f) =>
            {
                byte[] ecs = b.AsSpan(f.Ecs, f.EcsLength).ToArray(); byte[] uuid = System.Text.Encoding.ASCII.GetBytes(Entity(endpoint).ToString());
                int found = -1, count = 0;
                for (int at = 0; at <= ecs.Length - 32 - uuid.Length; at++)
                    if (ecs.AsSpan(at, uuid.Length).SequenceEqual(uuid)) { found = at; count++; }
                Check("S06-endpoint-uuid-unique-ecs-identity-" + endpoint, count == 1);
                System.Text.Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000000").CopyTo(ecs, found);
                Rehash(ecs); ecs.CopyTo(b, f.Ecs);
            }, "ECS_SNAPSHOT_UUID");
        var inputless = Fields(good);
        Check("S06-exact-absent-input-outer-layout", inputless.NestedLength == 269 && inputless.Nested == 273 && good.Length == 305 + nestedGood.Length);
        foreach (string kind in new[] { "collider-zero", "input-flag", "old-profile-magic" })
        {
            byte[] bad = good.ToArray();
            if (kind == "collider-zero") BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(inputless.GroundCollider), 0);
            else if (kind == "input-flag") bad[inputless.InputFlag] = 2;
            else "MUTCTL16"u8.CopyTo(bad);
            Rehash(bad); string code = kind == "collider-zero" ? "MUTJNT_SUPPORT_WITNESS" : kind == "input-flag" ? "MUTJNT_SNAPSHOT_FLAG" : "MUTJNT_SNAPSHOT_FORMAT";
            File.WriteAllBytes(Path.Combine(Output, "S06-" + kind + ".candidate.bin"), bad);
            Reject("S06-" + kind + "-load", () => _ = MutableJointControllerSession.Load(bad), code);
            RejectHeld("S06-" + kind + "-restore", source, () => source.Restore(bad), code);
        }
        var pending = JointFixture(joints: false); pending.QueueCreateJoint(Ball(), Handle(pending, 10), Handle(pending, 11));
        byte[] pendingOuter = pending.Save(); byte[] pendingNested = pending.Session.Save(); var p = JointFields(pendingNested);
        Check("S06-exact-single-joint-command-offset", p.PendingCount == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(pendingNested.AsSpan(p.Pending)) == 7
            && BinaryPrimitives.ReadInt32LittleEndian(pendingNested.AsSpan(p.Pending + 4)) == Handle(pending, 10).Index
            && BinaryPrimitives.ReadUInt32LittleEndian(pendingNested.AsSpan(p.Pending + 20)) == 50
            && pendingNested.Length - 32 - p.Pending == 214);
        foreach (bool endpointB in new[] { false, true })
            foreach (string invalid in new[] { "zero-generation", "negative-index", "overflow-index", "wrong-body-owner" })
            {
                byte[] bad = pendingNested.ToArray(); int endpoint = p.Pending + (endpointB ? 12 : 4);
                if (invalid == "zero-generation") BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(endpoint + 4), 0);
                else if (invalid == "negative-index") BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(endpoint), -1);
                else if (invalid == "overflow-index") BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(endpoint), EcsWorld.MaximumEntities);
                else
                {
                    var wrong = Handle(pending, endpointB ? 21u : 20u);
                    BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(endpoint), wrong.Index);
                    BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(endpoint + 4), wrong.Generation);
                }
                Rehash(bad); var candidate = ReplaceNested(pendingOuter, bad);
                string name = "S06-pending-" + (endpointB ? "B" : "A") + "-" + invalid;
                string code = invalid == "zero-generation" ? "ECS_HANDLE_STALE" : invalid.EndsWith("index", StringComparison.Ordinal) ? "MUTABLE_SNAPSHOT_COUNT" : "MUTABLE_JOINT_ENDPOINT";
                File.WriteAllBytes(Path.Combine(Output, name + ".nested.bin"), bad); File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), candidate);
                Reject(name + "-nested-load", () => _ = MutableRigidSession.Load(bad), code);
                Reject(name + "-outer-load", () => _ = MutableJointControllerSession.Load(candidate), code);
                RejectHeld(name + "-restore", pending, () => pending.Restore(candidate), code);
            }
        var duplicate = pending.Session; duplicate.QueueCreateJoint(Ball(), Handle(pending, 10), Handle(pending, 11));
        byte[] duplicateNested = duplicate.Save();
        Equal("S06-duplicate-pending-general-canonical-first", duplicateNested, MutableRigidSession.Load(duplicateNested).Save());
        var duplicateOuter = ReplaceNested(pendingOuter, duplicateNested);
        File.WriteAllBytes(Path.Combine(Output, "S06-duplicate-pending.nested.bin"), duplicateNested);
        File.WriteAllBytes(Path.Combine(Output, "S06-duplicate-pending.candidate.bin"), duplicateOuter);
        Reject("S06-duplicate-pending-narrow-load", () => _ = MutableJointControllerSession.Load(duplicateOuter), "JOINT_TOPOLOGY_ID_CONFLICT");
        RejectHeld("S06-duplicate-pending-narrow-restore", pending, () => pending.Restore(duplicateOuter), "JOINT_TOPOLOGY_ID_CONFLICT");
        var exhaustedBase = JointFixture(joints: false); byte[] exhaustedNested = exhaustedBase.Session.Save();
        BinaryPrimitives.WriteUInt64LittleEndian(exhaustedNested.AsSpan(JointFields(exhaustedNested).NextGeneration), ulong.MaxValue); Rehash(exhaustedNested);
        File.WriteAllBytes(Path.Combine(Output, "S06-exhausted-next.nested.bin"), exhaustedNested);
        Equal("S06-exhausted-next-general-canonical", exhaustedNested, MutableRigidSession.Load(exhaustedNested).Save());
        byte[] exhaustedOuter = ReplaceNested(exhaustedBase.Save(), exhaustedNested);
        File.WriteAllBytes(Path.Combine(Output, "S06-exhausted-next.candidate.bin"), exhaustedOuter);
        var exhausted = MutableJointControllerSession.Load(exhaustedOuter);
        Equal("S06-exhausted-next-outer-canonical", exhaustedOuter, exhausted.Save());
        exhausted.QueueCreateJoint(Ball(), Handle(exhausted, 10), Handle(exhausted, 11)); Input(exhausted);
        RejectHeld("S06-joint-generation-exhaustion-application", exhausted, () => exhausted.Step(), "MUTABLE_JOINT_GENERATION_EXHAUSTED");
        var rows = JointFixture();
        for (uint id = 70; id < 77; id++) rows.QueueCreateJoint(Ball(id), Handle(rows, 10), Handle(rows, 11));
        Check("S06-pending-row30-current-table-held", rows.PendingCount == 7 && rows.JointBindings.Length == 2);
        RejectHeld("S06-pending-row33-refused", rows, () => rows.QueueCreateJoint(Ball(77), Handle(rows, 10), Handle(rows, 11)), "MUTJNT_JOINT_ROW_BUDGET");
        var trigger = JointFixture(continuation: true);
        RejectHeld("S06-trigger-joint-endpoint", trigger, () => trigger.QueueCreateJoint(Ball(70, 10, TriggerId), Handle(trigger, 10), Handle(trigger, TriggerId)), "MUTJNT_TRIGGER_ENDPOINT");
        RejectHeld("S06-plane-is-not-body-endpoint", trigger, () => trigger.QueueCreateJoint(Ball(70, 10, GroundId), Handle(trigger, 10), Handle(trigger, GroundId)), "MUTABLE_JOINT_ENDPOINT");
        RejectHeld("S06-static-static-joint", trigger, () => trigger.QueueCreateJoint(Ball(70, 11, TriggerId), Handle(trigger, 11), Handle(trigger, TriggerId)), "JOINT_BODY");
    }
    private static void JointMeshRestoreContracts()
    {
        var initial = JointFixture().Physics; var mesh = FarMesh().Mesh;
        var physics = new RigidDynamicsWorld(initial.Bodies, initial.Planes, initial.Settings, initial.Joints,
            initial.ContinuousBodies, meshes: [mesh], kinematicBodies: [ActorId], contactManifoldCcd: true);
        var bindings = initial.Bodies.Select(b => b.State.Definition.Id).Concat(initial.Planes.Select(p => p.Id))
            .Append(mesh.Id).Select(id => new PhysicsEntityBinding(Entity(id), id));
        var source = new MutableJointControllerSession(physics, bindings, Entity(ActorId), new(ActorId, Skin), [ScoreSchema], seed: 41);
        Input(source, new(S / 128, 0, 0));
        RigidDynamicsWorld Alter(RigidStaticMeshCollider changed, RigidCollisionConfiguration? collision = null)
            => new(initial.Bodies, initial.Planes, initial.Settings, initial.Joints, initial.ContinuousBodies,
                meshes: [changed], collision: collision, kinematicBodies: [ActorId], contactManifoldCcd: true);
        ValidCandidateRefusal("S05-fixed-mesh-pose", source, ConstructorCandidate(source,
            Alter(mesh with { Position = mesh.Position + new PhysicsVector3(S, 0, 0) })), "MUTJNT_RESTORE_FIXED_TERRAIN");
        ValidCandidateRefusal("S05-fixed-mesh-filter", source, ConstructorCandidate(source,
            Alter(mesh, new([new(mesh.Id, 2, uint.MaxValue)]))), "MUTJNT_RESTORE_FIXED_FILTER");
        ValidCandidateRefusal("S05-actor-fixed-mesh-disabled-pair", source, ConstructorCandidate(source,
            Alter(mesh, new(disabledPairs: [new(ActorId, mesh.Id)]))), "MUTJNT_RESTORE_PROTECTED_PAIR");
        var nested = source.Session; var old = nested.Get(Entity(mesh.Id)).Handle;
        nested.QueueDestroyTerrain(old); nested.QueueCreateMesh(new(Entity(mesh.Id), "same-mesh-new-lifetime"), new(mesh)); nested.Step();
        byte[] raw = nested.Save(); File.WriteAllBytes(Path.Combine(Output, "S05-fixed-mesh-owner.nested.bin"), raw);
        Equal("S05-fixed-mesh-new-owner-nested-canonical", raw, MutableRigidSession.Load(raw).Save());
        Check("S05-fixed-mesh-same-raw-different-full-lifetime", nested.Physics.Meshes.SequenceEqual(source.Physics.Meshes)
            && nested.Get(Entity(mesh.Id)).Handle == new EcsEntityHandle(old.Index, old.Generation + 1));
        ValidCandidateRefusal("S05-fixed-mesh-owner-lifetime", source, ReplaceNested(source.Save(), raw), "MUTJNT_RESTORE_TERRAIN_OWNER");
    }
    private static void LifetimeAndTerrainCandidates(MutableJointControllerSession source)
    {
        var nested = source.Session; nested.QueueCreatePlane(new(Entity(500), "forbidden-terrain"), new(new(500, -PhysicsVector3.UnitX, -32 * S))); nested.Step();
        var candidate = ReplaceNested(source.Save(), nested.Save());
        ValidCandidateRefusal("DS11-fixed-terrain", source, candidate, "MUTJNT_RESTORE_FIXED_TERRAIN");
        nested = source.Session; var ground = nested.Get(Entity(GroundId)).Handle; nested.QueueDestroyTerrain(ground);
        nested.QueueCreatePlane(new(Entity(GroundId), "same-raw-ground-new-generation"), new(new(GroundId, PhysicsVector3.UnitY, 0))); nested.Step();
        candidate = ReplaceNested(source.Save(), nested.Save()); var fields = Fields(candidate); var current = nested.Get(Entity(GroundId)).Handle;
        BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(fields.GroundIndex), current.Index); BinaryPrimitives.WriteUInt32LittleEndian(candidate.AsSpan(fields.GroundGeneration), current.Generation); Rehash(candidate);
        File.WriteAllBytes(Path.Combine(Output, "DS11-ground-recreated.candidate.bin"), candidate);
        var valid = MutableJointControllerSession.Load(candidate); Equal("DS11-ground-recreated-semantic-canonical", candidate, valid.Save());
        Check("DS11-ground-same-raw-id-new-generation", valid.Ground.ColliderId == source.Ground.ColliderId && valid.Ground.DefinitionSha256 == source.Ground.DefinitionSha256 && valid.Ground.Handle != source.Ground.Handle);
        RejectHeld("DS11-ground-retained-authority-owner", source, () => source.Restore(candidate), "MUTJNT_RESTORE_TERRAIN_OWNER");
        nested = source.Session; var actor = nested.Physics.Bodies.Single(b => b.State.Definition.Id == ActorId); nested.QueueDestroy(nested.Get(Entity(ActorId)).Handle);
        nested.QueueCreateBody(new(Entity(ActorId), "same-actor-new-generation"), new(actor)); nested.Step(); candidate = ReplaceNested(source.Save(), nested.Save()); fields = Fields(candidate);
        current = nested.Get(Entity(ActorId)).Handle; BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(fields.ActorIndex), current.Index); BinaryPrimitives.WriteUInt32LittleEndian(candidate.AsSpan(fields.ActorGeneration), current.Generation); Rehash(candidate);
        File.WriteAllBytes(Path.Combine(Output, "DS11-actor-recreated.candidate.bin"), candidate);
        valid = MutableJointControllerSession.Load(candidate); Equal("DS11-actor-recreated-semantic-canonical", candidate, valid.Save());
        Check("DS11-actor-same-raw-new-lifetime", valid.ControllerHandle != source.ControllerHandle); File.WriteAllBytes(Path.Combine(Output, "DS11-actor-recreated.candidate.bin"), candidate);
        RejectHeld("DS11-actor-lifetime-authority", source, () => source.Restore(candidate), "MUTJNT_RESTORE_PROFILE");
    }
}
