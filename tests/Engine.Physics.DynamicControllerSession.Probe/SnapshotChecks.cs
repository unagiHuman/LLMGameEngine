using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.DynamicControllerSession.Probe;

internal static partial class Program
{
    private readonly record struct OuterFields(int ActorEntity, int ActorIndex, int ActorGeneration,
        int StateGround, int NormalY, int DisplacementX, int InputFlag, int? InputY, int? InputJump,
        int GroundEntity, int GroundIndex, int GroundGeneration, int GroundCollider, int GroundKind,
        int GroundHash, int NestedLength, int Nested);
    private static OuterFields Fields(byte[] bytes)
    {
        int offset = 0;
        int Take(int count) { if (count < 0 || offset > bytes.Length - 32 - count) throw new InvalidOperationException("Truncated MUTCTL16 fixture."); int result = offset; offset += count; return result; }
        if (!bytes.AsSpan(Take(8), 8).SequenceEqual("MUTCTL16"u8)) throw new InvalidOperationException("Wrong outer fixture.");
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
            RejectHeld(name, session, () => session.Restore(changed), codes); Reject(name + "-load", () => _ = MutableDynamicControllerSession.Load(changed), codes);
        }
        Invalid("DS09-ground-uuid", b => System.Text.Encoding.ASCII.GetBytes(Entity(301).ToString()).CopyTo(b, f.GroundEntity), "MUTDYN_SUPPORT_WITNESS");
        Invalid("DS09-ground-generation", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.GroundGeneration), session.Ground.Handle.Generation + 1), "MUTDYN_SUPPORT_WITNESS");
        Invalid("DS09-ground-collider", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.GroundCollider), 301), "MUTDYN_SUPPORT_WITNESS");
        Invalid("DS09-ground-kind", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.GroundKind), (uint)PhysicsEntityColliderKind.Body), "MUTDYN_SUPPORT_WITNESS");
        Invalid("DS09-ground-definition-hash", b => b[f.GroundHash] ^= 1, "MUTDYN_SUPPORT_WITNESS");
        foreach (var item in new[] { ("actor", f.ActorEntity), ("ground", f.GroundEntity) })
            Invalid("DS09-zero-" + item.Item1 + "-uuid", b => System.Text.Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000000").CopyTo(b, item.Item2), "MUTDYN_SNAPSHOT_ENTITY");
        foreach (var item in new[] { ("actor", f.ActorIndex, f.ActorGeneration), ("ground", f.GroundIndex, f.GroundGeneration) })
        {
            Invalid("DS09-zero-" + item.Item1 + "-generation", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(item.Item3), 0), "MUTDYN_SNAPSHOT_HANDLE");
            Invalid("DS09-negative-" + item.Item1 + "-index", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(item.Item2), -1), "MUTDYN_SNAPSHOT_LENGTH");
            Invalid("DS09-overflow-" + item.Item1 + "-index", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(item.Item2), EcsWorld.MaximumEntities), "MUTDYN_SNAPSHOT_LENGTH");
        }
        Invalid("DS10-state-normal", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(f.NormalY), 0), "DYNCTL_STATE");
        Invalid("DS10-state-velocity", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(f.DisplacementX), 1), "DYNCTL_STATE_VELOCITY");
        Invalid("DS10-state-ground", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(f.StateGround), 999), "DYNCTL_STATE_GROUND");
        Invalid("DS10-pending-y", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(f.InputY!.Value), 1), "DYNCTL_INPUT");
        Invalid("DS10-pending-jump", b => b[f.InputJump!.Value] = 1, "DYNCTL_JUMP_UNSUPPORTED");
        Invalid("DS10-input-flag", b => b[f.InputFlag] = 2, "MUTDYN_SNAPSHOT_FLAG");
        Invalid("DS10-version", b => b[8] = 15, "MUTDYN_SNAPSHOT_FORMAT");
        Invalid("DS10-fingerprint", b => b[12] ^= 1, "MUTDYN_SNAPSHOT_FORMAT");
        Invalid("DS10-count", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(f.NestedLength), -1), "MUTDYN_SNAPSHOT_LENGTH");
        Invalid("DS10-nested-version", b => b[f.Nested + 8] = 13, "MUTDYN_SESSION_PROFILE");
        var badHash = good.ToArray(); badHash[^1] ^= 1; RejectHeld("DS10-hash", session, () => session.Restore(badHash), "MUTDYN_SNAPSHOT_HASH");
        var extra = Rehash([.. good[..^32], 0, .. new byte[32]]); RejectHeld("DS10-trailing", session, () => session.Restore(extra), "MUTDYN_SNAPSHOT_LENGTH");
        UnsupportedCommands(session, good); AdvancedRestoreContracts();
        var foreign = Fixture(bodyX: 4 * S, mass: 2 * S); RejectHeld("DS11-foreign-initial-lineage", session, () => session.Restore(foreign.Save()), "MUTDYN_RESTORE_PROFILE");
        session.Step(); session.Restore(good); Equal("DS11-valid-current-numeric-pending-restore-exact", good, session.Save()); Budget("DS09-DS11", session);
    }
    private static void UnsupportedCommands(MutableDynamicControllerSession session, byte[] good)
    {
        var definition = Definition(session.Session, 1); var joint = new JointDefinition(7, JointKind.BallSocket, ActorId, 1,
            Sphere(x: 4 * S).State.Position - Actor.State.Position, default, default, default, default, default);
        RejectHeld("DS08-direct-body-edit", session, () => session.QueueEditBody(Handle(session, 1), definition, definition with { MassRaw = 2 * S }), "MUTDYN_BODY_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-plane", session, () => session.QueueCreatePlane(new(Entity(500), "far-plane"), new(new(500, -PhysicsVector3.UnitX, -16 * S))), "MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-mesh", session, () => session.QueueCreateMesh(new(Entity(500), "far-mesh"), FarMesh()), "MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-terrain-delete", session, () => session.QueueDestroyTerrain(Handle(session, GroundId)), "MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
        RejectHeld("DS08-direct-joint", session, () => session.QueueCreateJoint(joint, session.ControllerHandle, Handle(session, 1)), "MUTDYN_JOINT_UNSUPPORTED");
        RejectHeld("DS08-direct-joint-delete", session, () => session.QueueDestroyJoint(new(7, 1)), "MUTDYN_JOINT_UNSUPPORTED");
        RejectHeld("DS08-direct-target", session, () => session.SetKinematicTargets([new(Entity(ActorId), session.ControllerHandle, Position(session), PhysicsQuaternion.Identity)]), "MUTDYN_EXTERNAL_TARGET_UNSUPPORTED");
        void Pending(string name, Action<MutableRigidSession> edit, string code)
        {
            var nested = session.Session; edit(nested); byte[] input = ReplaceNested(good, nested.Save()); File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), input);
            Reject(name + "-load", () => _ = MutableDynamicControllerSession.Load(input), code); RejectHeld(name + "-restore", session, () => session.Restore(input), code);
        }
        Pending("DS08-pending-body-edit", s => s.QueueEditBody(s.Get(Entity(1)).Handle, definition, definition with { MassRaw = 2 * S }), "MUTDYN_BODY_EDIT_UNSUPPORTED");
        Pending("DS08-pending-plane", s => s.QueueCreatePlane(new(Entity(500), "far-plane"), new(new(500, -PhysicsVector3.UnitX, -16 * S))), "MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
        Pending("DS08-pending-mesh", s => s.QueueCreateMesh(new(Entity(500), "far-mesh"), FarMesh()), "MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
        Pending("DS08-pending-terrain-delete", s => s.QueueDestroyTerrain(s.Get(Entity(GroundId)).Handle), "MUTDYN_TERRAIN_EDIT_UNSUPPORTED");
        Pending("DS08-pending-joint", s => s.QueueCreateJoint(joint, s.Get(Entity(ActorId)).Handle, s.Get(Entity(1)).Handle), "MUTDYN_JOINT_UNSUPPORTED");
        Pending("DS08-pending-target", s => s.SetKinematicTargets([new(ActorId, Position(session), PhysicsQuaternion.Identity)]), "MUTDYN_EXTERNAL_TARGET_UNSUPPORTED");
    }
    private static MutableDynamicControllerSession RestoreFixture()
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
    private static byte[] ConstructorCandidate(MutableDynamicControllerSession source, RigidDynamicsWorld physics, PhysicsEntityBinding[]? bindings = null)
    {
        var original = source.Session.Save(); var session = new MutableRigidSession(physics, bindings ?? source.PhysicsBindings,
            [ScoreSchema], seed: 41, authoringTopology: true);
        Check("DS11-generated-constructor-handles-registry-match", source.Entities.Length == session.Entities.Length
            && source.Entities.All(e => session.Get(e.Id).Handle == e.Handle) && source.Schemas.SequenceEqual(session.Schemas) && source.Systems.Length == session.Systems.Length);
        var nested = session.Save(); original.AsSpan(44, 32).CopyTo(nested.AsSpan(44, 32)); Rehash(nested);
        File.WriteAllBytes(Path.Combine(Output, "DS11-constructor-" + Checks.Count + ".nested.bin"), nested);
        Equal("DS11-generated-nested-full-canonical", nested, MutableRigidSession.Load(nested).Save()); return ReplaceNested(source.Save(), nested);
    }
    private static void ValidCandidateRefusal(string name, MutableDynamicControllerSession source, byte[] candidate, string code)
    {
        File.WriteAllBytes(Path.Combine(Output, name + ".candidate.bin"), candidate);
        var acceptedExternal = MutableDynamicControllerSession.Load(candidate);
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
            ValidCandidateRefusal("DS11-retained-body-" + change, source, ConstructorCandidate(source, AlteredWorld(physics, bodies)), "MUTDYN_RESTORE_BODY_DEFINITION");
        }
        var actorMass = physics.Bodies.Select(b => b.State.Definition.Id == ActorId ? Shape(ActorId, b.Geometry!, b.State.Position, true, 2 * S) : b).ToArray();
        ValidCandidateRefusal("DS11-actor-definition", source, ConstructorCandidate(source, AlteredWorld(physics, actorMass)), "MUTDYN_RESTORE_ACTOR_DEFINITION");
        foreach (var filter in new[] { new ColliderCollisionFilter(1, 2, uint.MaxValue), new ColliderCollisionFilter(1, 1, 2), new ColliderCollisionFilter(1, 1, uint.MaxValue, true) })
            ValidCandidateRefusal("DS11-retained-filter-" + Rejections.Count, source, ConstructorCandidate(source, AlteredWorld(physics, collision: new([filter]))), "MUTDYN_RESTORE_FIXED_FILTER");
        foreach (var pair in new[] { new DisabledCollisionPair(ActorId, 301), new DisabledCollisionPair(1, ActorId), new DisabledCollisionPair(1, 2) })
            ValidCandidateRefusal("DS11-protected-pair-" + pair.ColliderA + "-" + pair.ColliderB, source,
                ConstructorCandidate(source, AlteredWorld(physics, collision: new(disabledPairs: [pair]))), "MUTDYN_RESTORE_PROTECTED_PAIR");
        foreach (bool rotate in new[] { false, true })
        {
            var bodies = physics.Bodies.Select(b => b.State.Definition.Id != 5 ? b : b with
            { State = b.State with { Position = rotate ? b.State.Position : b.State.Position + new PhysicsVector3(S, 0, 0), Orientation = rotate ? new(0, S, 0, 0) : b.State.Orientation } }).ToArray();
            ValidCandidateRefusal("DS11-static-pose-" + (rotate ? "orientation" : "position"), source, ConstructorCandidate(source, AlteredWorld(physics, bodies)), "MUTDYN_RESTORE_STATIC_BODY_POSE");
        }
        var rebindBodies = physics.Bodies.Select(b => b.State.Definition.Id == 1 ? Sphere(6, 4 * S) : b).ToArray();
        var rebindBindings = source.PhysicsBindings.Select(b => b.ColliderId == 1 ? new PhysicsEntityBinding(b.EntityId, 6) : b).ToArray();
        ValidCandidateRefusal("DS11-retained-collider-rebind", source, ConstructorCandidate(source, AlteredWorld(physics, rebindBodies), rebindBindings), "MUTDYN_RESTORE_BODY_OWNER_KIND");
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
    private static void KindConversionCandidates(MutableDynamicControllerSession source)
    {
        source = source.Fork(); source.ClearCommands();
        var ecs = source.World; var handle = Handle(source, 1); ecs.Remove(handle, EcsPhysicsSession.BindingComponentId); ecs.Remove(handle, EcsPhysicsSession.PoseComponentId);
        var physics = source.Physics.WithBodyChanges([], [1]).World;
        var candidate = ReplaceNested(source.Save(), CombinedNested(source.Session, ecs, physics));
        ValidCandidateRefusal("DS11-retained-body-to-nonphysics", source, candidate, "MUTDYN_RESTORE_BODY_OWNER_KIND");
        source = source.Fork(); source.ClearInput(source.ControllerHandle); source.QueueCreate(new(Entity(900), "retained-nonphysics")); source.Step();
        Input(source, new(S / 128, 0, 0)); ecs = source.World; handle = Handle(source, 900);
        var addition = Sphere(6, 12 * S); physics = source.Physics.WithBodyChanges([new(addition, true)], []).World;
        ecs.Add(handle, Binding(6)); ecs.Add(handle, Pose(addition));
        candidate = ReplaceNested(source.Save(), CombinedNested(source.Session, ecs, physics));
        ValidCandidateRefusal("DS11-retained-nonphysics-to-body", source, candidate, "MUTDYN_RESTORE_BODY_OWNER_KIND");
    }
    private static void LifetimeAndTerrainCandidates(MutableDynamicControllerSession source)
    {
        var nested = source.Session; nested.QueueCreatePlane(new(Entity(500), "forbidden-terrain"), new(new(500, -PhysicsVector3.UnitX, -32 * S))); nested.Step();
        var candidate = ReplaceNested(source.Save(), nested.Save());
        ValidCandidateRefusal("DS11-fixed-terrain", source, candidate, "MUTDYN_RESTORE_FIXED_TERRAIN");
        nested = source.Session; var ground = nested.Get(Entity(GroundId)).Handle; nested.QueueDestroyTerrain(ground);
        nested.QueueCreatePlane(new(Entity(GroundId), "same-raw-ground-new-generation"), new(new(GroundId, PhysicsVector3.UnitY, 0))); nested.Step();
        candidate = ReplaceNested(source.Save(), nested.Save()); var fields = Fields(candidate); var current = nested.Get(Entity(GroundId)).Handle;
        BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(fields.GroundIndex), current.Index); BinaryPrimitives.WriteUInt32LittleEndian(candidate.AsSpan(fields.GroundGeneration), current.Generation); Rehash(candidate);
        File.WriteAllBytes(Path.Combine(Output, "DS11-ground-recreated.candidate.bin"), candidate);
        var valid = MutableDynamicControllerSession.Load(candidate); Equal("DS11-ground-recreated-semantic-canonical", candidate, valid.Save());
        Check("DS11-ground-same-raw-id-new-generation", valid.Ground.ColliderId == source.Ground.ColliderId && valid.Ground.DefinitionSha256 == source.Ground.DefinitionSha256 && valid.Ground.Handle != source.Ground.Handle);
        RejectHeld("DS11-ground-retained-authority-owner", source, () => source.Restore(candidate), "MUTDYN_RESTORE_TERRAIN_OWNER");
        nested = source.Session; var actor = nested.Physics.Bodies.Single(b => b.State.Definition.Id == ActorId); nested.QueueDestroy(nested.Get(Entity(ActorId)).Handle);
        nested.QueueCreateBody(new(Entity(ActorId), "same-actor-new-generation"), new(actor)); nested.Step(); candidate = ReplaceNested(source.Save(), nested.Save()); fields = Fields(candidate);
        current = nested.Get(Entity(ActorId)).Handle; BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(fields.ActorIndex), current.Index); BinaryPrimitives.WriteUInt32LittleEndian(candidate.AsSpan(fields.ActorGeneration), current.Generation); Rehash(candidate);
        File.WriteAllBytes(Path.Combine(Output, "DS11-actor-recreated.candidate.bin"), candidate);
        valid = MutableDynamicControllerSession.Load(candidate); Equal("DS11-actor-recreated-semantic-canonical", candidate, valid.Save());
        Check("DS11-actor-same-raw-new-lifetime", valid.ControllerHandle != source.ControllerHandle); File.WriteAllBytes(Path.Combine(Output, "DS11-actor-recreated.candidate.bin"), candidate);
        RejectHeld("DS11-actor-lifetime-authority", source, () => source.Restore(candidate), "MUTDYN_RESTORE_PROFILE");
    }
}
