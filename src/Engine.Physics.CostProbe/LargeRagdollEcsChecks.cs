using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsController;

namespace Engine.Physics.CostProbe;

// Same diagnostic source compiles at51e4b31. Large reference ownership uses
// public World/ECS operations, never a new bridge codec or private proof.
public static class LargeRagdollEcsChecks
{
    private const long S = Fix64.Scale;
    private const ulong Seed = 0x6a726167;
    private static readonly MethodInfo? LargeFactory = typeof(RagdollPoseBridge).GetMethod("CreateLargeSharedWorld", BindingFlags.Public | BindingFlags.Static);
    private static readonly ComponentId CounterId = ComponentId.Parse("7bf20000-0000-4000-8000-000000000001");
    private static readonly FieldId NumberId = FieldId.Parse("7bf30000-0000-4000-8000-000000000001");
    private static readonly Dictionary<int, byte[]> LargeSeeds = [];
    private static EntityId Entity(uint id) => EntityId.Parse($"7bf10000-0000-4000-8000-{id:x12}");
    private static EcsComponentSchema CounterSchema => new(CounterId, "ragdoll-large-counter", 1, [new(NumberId, "number", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static EcsComponent Counter(long number) => new(CounterId, [new(NumberId, EcsValue.FromInt64(number))]);
    private static EcsComponentSchema[] Schemas() => [EcsPhysicsSession.BindingSchema, EcsPhysicsSession.PoseSchema, RagdollEcsSession.BoneBindingSchema, CounterSchema];
    private static EcsSystemDefinition[] Systems() => [new("rng", usesRandom: true), new("drain")];
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private static RagdollBoneBinding[] Bones() => Enumerable.Range(1, 15).Select(i => new RagdollBoneBinding((uint)i, (uint)(i - 1), (uint)i, FixedBonePose.Identity)).ToArray();
    private static RigidDynamicsWorld World(int count, RigidWorldScaleProfile profile)
    {
        Require(count >= 15, "ragdoll-fixture-count");
        var bodies = Enumerable.Range(1, count).Select(i =>
        {
            bool bone = i <= 15, box = bone && i % 2 == 0; var position = bone ? new PhysicsVector3((i - 1) * S / 2, 4 * S, 0) : new PhysicsVector3((i - 16) % 64 * S / 2, 4 * S, 4 * S + (i - 16) / 64 * S / 2);
            return new ContactBody(new(new((uint)i, box ? RigidShape.Box : RigidShape.Sphere, S, box ? new(S / 8, S / 8, S / 8) : new(S / 8, 0, 0)), position, new(S / 64, 0, 0), PhysicsQuaternion.Identity, default));
        });
        var joints = Enumerable.Range(1, 14).Select(i => new JointDefinition(10000u + (uint)i, JointKind.BallSocket, (uint)i, (uint)(i + 1), new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default));
        return new(bodies, joints: joints, scaleProfile: profile);
    }
    private static PhysicsEntityBinding[] Roots(RigidDynamicsWorld world) => world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).OrderBy(r => r.EntityId).ToArray();
    private static RagdollPoseBridge LargeBridge(RigidDynamicsWorld world, uint instance = 1) => (RagdollPoseBridge)LargeFactory!.Invoke(null, [world, Bones(), instance])!;
    private static RagdollEcsSession Session(RigidDynamicsWorld world, bool large) => new(large ? LargeBridge(world) : RagdollPoseBridge.CreateSharedWorld(world, Bones()), Roots(world), [CounterSchema], Systems(), Seed);
    private static EcsComponent Binding(ContactBody body) => new(EcsPhysicsSession.BindingComponentId,
        [new(EcsPhysicsSession.ColliderIdField, EcsValue.FromInt64(body.State.Definition.Id)), new(EcsPhysicsSession.ColliderKindField, EcsValue.FromInt64(1)), new(EcsPhysicsSession.KinematicField, EcsValue.FromBoolean(false))]);
    private static EcsComponent Pose(ContactBody body)
    {
        var p = body.State.Position; var q = body.State.Orientation; var v = body.State.Velocity;
        return new(EcsPhysicsSession.PoseComponentId,
            [new(EcsPhysicsSession.PositionXField, EcsValue.FromInt64(p.XRaw)), new(EcsPhysicsSession.PositionYField, EcsValue.FromInt64(p.YRaw)), new(EcsPhysicsSession.PositionZField, EcsValue.FromInt64(p.ZRaw)),
             new(EcsPhysicsSession.OrientationXField, EcsValue.FromInt64(q.XRaw)), new(EcsPhysicsSession.OrientationYField, EcsValue.FromInt64(q.YRaw)), new(EcsPhysicsSession.OrientationZField, EcsValue.FromInt64(q.ZRaw)), new(EcsPhysicsSession.OrientationWField, EcsValue.FromInt64(q.WRaw)),
             new(EcsPhysicsSession.VelocityXField, EcsValue.FromInt64(v.XRaw)), new(EcsPhysicsSession.VelocityYField, EcsValue.FromInt64(v.YRaw)), new(EcsPhysicsSession.VelocityZField, EcsValue.FromInt64(v.ZRaw))]);
    }
    private static EcsComponent Bone(uint id) => new(RagdollEcsSession.BoneBindingComponentId,
        [new(RagdollEcsSession.BoneIdField, EcsValue.FromInt64(id)), new(RagdollEcsSession.ParentBoneIdField, EcsValue.FromInt64(id - 1)), new(RagdollEcsSession.InstanceIdField, EcsValue.FromInt64(1)),
         new(RagdollEcsSession.LocalPositionXField, EcsValue.FromInt64(0)), new(RagdollEcsSession.LocalPositionYField, EcsValue.FromInt64(0)), new(RagdollEcsSession.LocalPositionZField, EcsValue.FromInt64(0)),
         new(RagdollEcsSession.LocalOrientationXField, EcsValue.FromInt64(0)), new(RagdollEcsSession.LocalOrientationYField, EcsValue.FromInt64(0)), new(RagdollEcsSession.LocalOrientationZField, EcsValue.FromInt64(0)), new(RagdollEcsSession.LocalOrientationWField, EcsValue.FromInt64(S))]);
    private static EcsWorld ReferenceEcs(RigidDynamicsWorld physics)
    {
        var ecs = new EcsWorld(Schemas(), Systems(), Seed, physics.ScaleProfile == RigidWorldScaleProfile.Test1024 ? EcsScaleProfile.Test2048 : EcsScaleProfile.Test8192);
        ecs.CreateEntities(physics.Bodies.OrderBy(b => Entity(b.State.Definition.Id)).Select(b => new EcsEntityDefinition(Entity(b.State.Definition.Id), "ragdoll-shared/" + b.State.Definition.Id, b.State.Definition.Id <= 15 ? [Binding(b), Pose(b), Bone(b.State.Definition.Id)] : [Binding(b), Pose(b)])));
        return ecs;
    }
    private static DynamicsStepResult ReferenceStep(RigidDynamicsWorld physics, EcsWorld ecs)
    {
        var result = physics.Step(); var updates = physics.Bodies.Select(b => new EcsComponentUpdate(ecs.Get(Entity(b.State.Definition.Id)).Handle, Pose(b))).ToArray(); ecs.SetComponents(updates); ecs.Step(Good()); return result;
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> rows)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); var values = rows.ToArray(); w.Write(values.Length); foreach (string value in values) w.Write(value); w.Flush(); return Hash(stream.ToArray()); }
    private static string Entities(EcsWorld world)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); w.Write(world.Tick); w.Write(world.Seed); w.Write(world.RngState); w.Write(world.RngCursor); w.Write(world.PendingCount); w.Write(world.RegistryFingerprint); var entities = world.Entities; w.Write(entities.Length);
        foreach (var e in entities) { w.Write(e.Id.ToString()); w.Write(e.Name); w.Write(e.Handle.Index); w.Write(e.Handle.Generation); w.Write(e.Components.Length); foreach (var c in e.Components) { w.Write(c.ComponentId.ToString()); w.Write(c.Fields.Length); foreach (var f in c.Fields) { w.Write(f.FieldId.ToString()); w.Write((uint)f.Value.Kind); w.Write(f.Value.Raw); w.Write(f.Value.Text ?? ""); w.Write(f.Value.Reference?.ToString() ?? ""); } } }
        foreach (var p in world.PendingCommands) { w.Write((uint)p.Kind); w.Write(p.Handle.Index); w.Write(p.Handle.Generation); w.Write(p.ComponentId.ToString()); if (p.Component is { } c) { w.Write(c.ComponentId.ToString()); foreach (var f in c.Fields) { w.Write(f.FieldId.ToString()); w.Write((uint)f.Value.Kind); w.Write(f.Value.Raw); } } }
        w.Flush(); return Hash(stream.ToArray());
    }
    private static string BonesHash(FixedBoneState[] bones)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); foreach (var b in bones) { w.Write(b.BoneId); w.Write(b.WorldPose.Position.XRaw); w.Write(b.WorldPose.Position.YRaw); w.Write(b.WorldPose.Position.ZRaw); w.Write(b.WorldPose.Orientation.XRaw); w.Write(b.WorldPose.Orientation.YRaw); w.Write(b.WorldPose.Orientation.ZRaw); w.Write(b.WorldPose.Orientation.WRaw); w.Write(b.WorldLinearVelocity.XRaw); w.Write(b.WorldLinearVelocity.YRaw); w.Write(b.WorldLinearVelocity.ZRaw); w.Write(b.WorldAngularVelocity.XRaw); w.Write(b.WorldAngularVelocity.YRaw); w.Write(b.WorldAngularVelocity.ZRaw); } w.Flush(); return Hash(stream.ToArray()); }
    private static string Events(DynamicsStepResult result) => Hash(ComparisonRunner.Events(result));
    private static string Magic(byte[] bytes) => Encoding.ASCII.GetString(bytes, 0, 8);
    private static string Json(Action<Utf8JsonWriter> action) { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Failure(Action action) { try { action(); return ""; } catch (Exception e) { while ((e is TargetInvocationException or JobExecutionException) && e.InnerException is not null) e = e.InnerException; return e.GetType().Name + ":" + e.Message; } }
    private static void RequireError(Action action, string expected, string name) => Require(Failure(action) == expected, name);
    private static byte[] Tamper(byte[] source, int offset, uint value, bool authenticate = true)
    { var bytes = (byte[])source.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value); if (authenticate) SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private static byte[] ReplacePairEcs(byte[] source, byte[] ecs, bool large)
    {
        int rootOffset = large ? 68 : 44, bridgeOffset = large ? 72 : 48, ecsLengthOffset = large ? 76 : 52, header = large ? 80 : 56;
        int roots = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(rootOffset))), bridge = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(bridgeOffset))), start = checked(header + roots * 40 + bridge);
        byte[] bytes = new byte[checked(start + ecs.Length + 32)]; source.AsSpan(0, start).CopyTo(bytes); ecs.CopyTo(bytes, start); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(ecsLengthOffset), checked((uint)ecs.Length)); SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes;
    }
    private static int Property(object owner, string name) => Convert.ToInt32(owner.GetType().GetProperty(name)!.GetValue(owner));

    public static string Checks()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var newHashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void New(bool value, string name) { Require(value, name); newChecks.Add(name); }
        var recipe = HumanoidRagdollRecipe.Create(100, 1000, new(new(0, 4 * S, 0), PhysicsQuaternion.Identity)); var humanoid = recipe.CreateBridge(new(default)); byte[] animation = humanoid.Save();
        Check(Magic(animation) == "RAGPOSE1" && humanoid.Physics.DiscreteJointPosition64Enabled, "actual-humanoid-original-RAGPOSE1-and-explicit-JP64"); humanoid.EnterPhysics(recipe.BindWorldBoneStates); byte[] entered = humanoid.Save(); var humanoidEvent = humanoid.Step(); var physics = humanoid.Save(); var humanFork = humanoid.Fork(); humanoid.BeginRecovery(); var source = humanoid.WorldBoneStates; humanoid.BlendRecovery(source, Fix64.FromRaw(S / 2)); byte[] recovery = humanoid.Save();
        Check(recovery.AsSpan().SequenceEqual(RagdollPoseBridge.Load(recovery).Save()) && humanoid.Mode == RagdollPoseMode.Recovery && humanoid.Physics.Tick == 1, "actual-humanoid-shortstep-recovery-full-canonical"); humanoid.BlendRecovery(source, Fix64.FromRaw(S)); humanoid.FinishRecovery(); Check(humanoid.Mode == RagdollPoseMode.Animation && physics.AsSpan().SequenceEqual(humanFork.Save()), "actual-humanoid-recovery-finish-independent-fork"); hashes.Add("actual-humanoid", HashStrings([Hash(animation), Hash(entered), Hash(physics), Hash(recovery), Hash(humanoid.Save()), Events(humanoidEvent)]));
        var mixed = RagdollMixedScene.Create(); byte[] mixedInitial = mixed.Save(); Check(Magic(mixedInitial) == "RAGECS01" && Magic(mixed.Bridge.Save()) == "RAGSHR01", "actual-mixed-original-shared-and-pair-codecs"); var mixedEvent = mixed.Step(systems: RagdollMixedScene.Systems()); byte[] mixedFinal = mixed.Save(); Check(mixedFinal.AsSpan().SequenceEqual(RagdollEcsSession.Load(mixedFinal).Save()) && mixed.Query(RagdollEcsSession.BoneBindingComponentId).Length == 15, "actual-mixed-shortstep-complete-canonical-and-bones"); hashes.Add("actual-mixed", HashStrings([Hash(mixedInitial), Hash(mixedFinal), Events(mixedEvent.Dynamics)]));
        foreach (int workers in new[] { 1, 2, 4 }) { using var jobs = new JobScheduler(workers); var fork = RagdollEcsSession.Load(mixedInitial); var result = fork.StepJobs(jobs, systems: RagdollMixedScene.Systems()); Check(mixedFinal.AsSpan().SequenceEqual(fork.Save()) && Events(result.Dynamics) == Events(mixedEvent.Dynamics), "actual-mixed-worker" + workers + "-complete-save-events"); }
        foreach (var profile in new[] { RigidWorldScaleProfile.Test1024, RigidWorldScaleProfile.Test4096 })
        {
            var legacy = Session(World(18, profile), false); byte[] old = legacy.Save(); Check(Magic(old) == "RAGECS01" && Magic(legacy.Bridge.Save()) == "RAGSHR01" && old.AsSpan().SequenceEqual(RagdollEcsSession.Load(old).Save()), "legacy-factory-small-" + profile + "-old-codec-canonical"); var result = legacy.Step(systems: Good()); hashes.Add("legacy-small-" + profile, HashStrings([Hash(old), Hash(legacy.Save()), Events(result.Dynamics)]));
            // The old pair codec also accepted a small canonical ECSWRL02 child.
            // Rebuild only the external wrapper lengths/digest; no owner/proof edits.
            byte[] childPair = ReplacePairEcs(old, ReferenceEcs(World(18, profile)).Save(), false); var withChild = RagdollEcsSession.Load(childPair); Check(childPair.AsSpan().SequenceEqual(withChild.Save()) && Magic(withChild.World.Save()) == "ECSWRL02", "legacy-pair-small-" + profile + "-canonical-large-ecs-child-accepted"); var childResult = withChild.Step(systems: Good()); hashes.Add("legacy-small-large-child-" + profile, HashStrings([Hash(childPair), Hash(withChild.Save()), Events(childResult.Dynamics)]));
        }
        foreach (int count in new[] { 1000, 4000 })
        {
            var profile = count == 1000 ? RigidWorldScaleProfile.Test1024 : RigidWorldScaleProfile.Test4096; var numeric = World(count, profile); var ecs = ReferenceEcs(numeric); ecs.QueueAdd(ecs.Get(Entity((uint)count)).Handle, Counter(7)); var referenceRows = new List<string> { Hash(numeric.Save()), Hash(ecs.Save()), Entities(ecs) };
            RagdollEcsSession? actual = LargeFactory is null ? null : Session(World(count, profile), true);
            if (actual is not null) { actual.QueueAdd(actual.Get(Entity((uint)count)).Handle, Counter(7)); LargeSeeds[count] = actual.Save(); New(Magic(LargeSeeds[count]) == "RAGECS37" && Magic(actual.Bridge.Save()) == "RAGSHR37" && actual.Entities.Length == count && actual.Query(RagdollEcsSession.BoneBindingComponentId).Length == 15, "large-" + count + "-explicit-codecs-all-roots-and15bone-components"); New(actual.Physics.Save().AsSpan().SequenceEqual(numeric.Save()) && actual.World.Save().AsSpan().SequenceEqual(ecs.Save()) && Entities(actual.World) == Entities(ecs), "large-" + count + "-initial-reference-numeric-and-ecs-semantic"); }
            for (int tick = 1; tick <= 2; tick++)
            {
                var result = ReferenceStep(numeric, ecs); referenceRows.AddRange([Hash(numeric.Save()), Hash(ecs.Save()), Entities(ecs), Events(result)]);
                if (actual is not null)
                {
                    var output = actual.Step(systems: Good()); byte[] saved = actual.Save(); New(actual.Tick == tick && actual.EcsTick == tick && actual.Physics.Save().AsSpan().SequenceEqual(numeric.Save()) && actual.World.Save().AsSpan().SequenceEqual(ecs.Save()) && Entities(actual.World) == Entities(ecs) && Events(output.Dynamics) == Events(result), "large-" + count + "-tick" + tick + "-full-numeric-ecs-rng-fifo-events-reference");
                    New(saved.AsSpan().SequenceEqual(RagdollEcsSession.Load(saved).Save()), "large-" + count + "-tick" + tick + "-new-codec-canonical"); if (tick == 1) actual = RagdollEcsSession.Load(saved); else { var restored = RagdollEcsSession.Load(LargeSeeds[count]); restored.Restore(saved); New(saved.AsSpan().SequenceEqual(restored.Save()), "large-" + count + "-complete-restore-and-load-suffix"); newHashes.Add("large-" + count + "-self-restart", Hash(saved)); }
                }
            }
            Check(ecs.PendingCount == 0 && ecs.RngCursor == 2 && ecs.Query(RagdollEcsSession.BoneBindingComponentId).Length == 15 && numeric.Contacts.Length == 0, "large-reference-" + count + "-short-ticks-rng-pending-bones-contact-free"); hashes.Add("large-reference-" + count, HashStrings(referenceRows));
        }
        if (LargeFactory is not null) Focused(newChecks, newHashes);
        return Json(w => { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("largeApiAvailable", LargeFactory is not null); w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("newCodecHashes"); foreach (var row in newHashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("rejections"); foreach (var row in errors) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartArray("checks"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteStartArray("newChecks"); foreach (string name in newChecks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteString("scope", "Common real Humanoid RAGPOSE1 keeps explicit JP64 and short physics/recovery; mixed RAGSHR01/RAGECS01 and small old factories keep complete bytes and workers. Large1000/4000 public raw World+explicit-profile ECS manual mirror is an independent semantic/full-child-save/RNG/FIFO/event reference, with15 aligned raw Sphere/Box bones14BallSocket joints; it is not an old large RagdollEcsSession performance result. Only new bridge/pair codecs check their own complete restart/Restore bytes. No old5.x suite/128Tick/fullhost/GPU."); w.WriteEndObject(); });
    }

    private static void Focused(List<string> checks, SortedDictionary<string, string> hashes)
    {
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void Error(Action action, string expected, string name) { RequireError(action, expected, name); checks.Add(name); }
        var session = Session(World(18, RigidWorldScaleProfile.Test1024), true); session.QueueAdd(session.Get(Entity(18)).Handle, Counter(7)); byte[] initial = session.Save();
        Check(Property(session, "RootCapacity") == 2048 && Property(session, "RagdollSnapshotByteCapacity") == 33619968 && Property(session, "EcsSnapshotByteCapacity") == 8 * 1024 * 1024 && Property(session, "SnapshotByteCapacity") == 42090608 && session.World.ScaleProfile == EcsScaleProfile.Test2048, "large1024-declared-pair-limits-and-ecs2048");
        var other = Session(World(18, RigidWorldScaleProfile.Test4096), true); Check(Property(other, "RootCapacity") == 8192 && Property(other, "EcsSnapshotByteCapacity") == 16 * 1024 * 1024 && Property(other, "SnapshotByteCapacity") == 50724976 && other.World.ScaleProfile == EcsScaleProfile.Test8192, "large4096-declared-pair-limits-and-ecs8192");
        var serial = RagdollEcsSession.Load(initial); var step = serial.Step(systems: Good()); byte[] expected = serial.Save();
        Check(serial.Mode == RagdollPoseMode.Animation && serial.Tick == 1 && serial.Physics.Bodies[0].State.Position != session.Physics.Bodies[0].State.Position, "explicit-large-animation-mode-continues-common-numeric-world");
        var captured = serial.Physics.Bodies.Take(15).Select(b => new FixedBoneState(b.State.Definition.Id, new(b.State.Position, b.State.Orientation), b.State.Velocity)).ToArray(); Check(BonesHash(captured) == BonesHash(serial.Bridge.ReadPhysics()), "explicit-large-fixed-bone-capture-from-numeric-world");
        foreach (int count in new[] { 1, 2, 4 }) { using var jobs = new JobScheduler(count); var actual = RagdollEcsSession.Load(initial); var result = actual.StepJobs(jobs, systems: Good()); Check(expected.AsSpan().SequenceEqual(actual.Save()) && Events(result.Dynamics) == Events(step.Dynamics), "large-small-worker" + count + "-complete-pair-events"); }
        var parent = RagdollEcsSession.Load(initial); var child = parent.Fork(); var sibling = parent.Fork(); parent.Step(systems: Good()); byte[] parentAfter = parent.Save(); Check(initial.AsSpan().SequenceEqual(child.Save()) && initial.AsSpan().SequenceEqual(sibling.Save()), "large-parent-step-child-sibling-pending-held"); child.Step(impulses: [new(18, new(S / 32, 0, 0), default)], systems: Good()); Check(parentAfter.AsSpan().SequenceEqual(parent.Save()) && initial.AsSpan().SequenceEqual(sibling.Save()), "large-child-input-step-parent-sibling-held");
        var exposedPhysics = parent.Physics; var exposedEcs = parent.World; exposedPhysics.Step(); exposedEcs.NextRandomUInt32(); Check(parentAfter.AsSpan().SequenceEqual(parent.Save()), "large-public-child-worlds-own-numeric-and-rng-state");
        var resumed = RagdollEcsSession.Load(expected); var expectedSuffix = serial.Step(systems: Good()); var suffix = resumed.Step(systems: Good()); Check(serial.Save().AsSpan().SequenceEqual(resumed.Save()) && Events(expectedSuffix.Dynamics) == Events(suffix.Dynamics), "large-small-full-load-pending-suffix"); session.Restore(resumed.Save()); Check(session.Save().AsSpan().SequenceEqual(resumed.Save()), "large-small-same-identity-complete-restore");
        var failure = RagdollEcsSession.Load(initial); int drains = 0;
        using (var jobs = new JobScheduler(4))
        {
            Error(() => failure.StepJobs(jobs, systems: [new("rng", c => { c.NextRandomUInt32(); throw new InvalidOperationException("large-ragdoll-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]), "InvalidOperationException:large-ragdoll-late-ecs", "large-late-ecs-first-diagnostic");
            Check(drains == 1 && initial.AsSpan().SequenceEqual(failure.Save()) && failure.PendingCount == 1 && failure.World.RngCursor == 0 && failure.Tick == 0, "large-late-ecs-drained-full-numeric-rng-pending-retained"); var retry = failure.StepJobs(jobs, systems: Good()); Check(expected.AsSpan().SequenceEqual(failure.Save()) && Events(retry.Dynamics) == Events(step.Dynamics), "large-late-ecs-retry-full-pair-events");
        }
        byte[] pair = Session(World(18, RigidWorldScaleProfile.Test1024), true).Save(); var bridge = LargeBridge(World(18, RigidWorldScaleProfile.Test1024)); byte[] boneBytes = bridge.Save();
        Check(Property(bridge, "BodyCapacity") == 1024 && Property(bridge, "BoneCapacity") == 32 && Property(bridge, "PhysicsSnapshotByteCapacity") == 16777296 && Property(bridge, "SnapshotByteCapacity") == 33619968, "large-bridge-profile-and-independent-byte-limits");
        Error(() => LargeBridge(World(18, RigidWorldScaleProfile.Test256)), "RigidBodyException:RAGDOLL_SCALE_PROFILE", "large-bridge-explicit-Test256-refused");
        Error(() => RagdollPoseBridge.Load(Tamper(boneBytes, 44, 999)), "RigidBodyException:RAGDOLL_SCALE_PROFILE", "large-bridge-authenticated-profile-refused");
        foreach (int offset in new[] { 48, 52, 56, 60 }) Error(() => RagdollPoseBridge.Load(Tamper(boneBytes, offset, BinaryPrimitives.ReadUInt32LittleEndian(boneBytes.AsSpan(offset)) + 1)), "RigidBodyException:RAGDOLL_SCALE_LIMITS", "large-bridge-authenticated-limit-offset" + offset + "-refused");
        foreach (int offset in new[] { 8, 12 }) Error(() => RagdollPoseBridge.Load(Tamper(boneBytes, offset, BinaryPrimitives.ReadUInt32LittleEndian(boneBytes.AsSpan(offset)) ^ 1)), "RigidBodyException:RAGDOLL_SNAPSHOT_FORMAT", "large-bridge-authenticated-format-offset" + offset + "-refused");
        Error(() => RagdollPoseBridge.Load(Tamper(boneBytes, 88, 33)), "RigidBodyException:RAGDOLL_SNAPSHOT_COUNT", "large-bridge-bone-count-guard-before-allocation"); Error(() => RagdollPoseBridge.Load(Tamper(boneBytes, 104, 16777297)), "RigidBodyException:RAGDOLL_SNAPSHOT_COUNT", "large-bridge-child-byte-count-guard");
        Error(() => RagdollPoseBridge.Load(Tamper(boneBytes, 8, 38, false)), "RigidBodyException:RAGDOLL_SNAPSHOT_HASH", "large-bridge-unrepaired-hash-refused");
        Error(() => RagdollEcsSession.Load(Tamper(pair, 44, 999)), "EcsException:RAGDOLL_ECS_SCALE_PROFILE", "large-pair-authenticated-physics-profile-refused"); Error(() => RagdollEcsSession.Load(Tamper(pair, 48, 999)), "EcsException:RAGDOLL_ECS_SCALE_PROFILE", "large-pair-authenticated-ecs-profile-refused");
        foreach (int offset in new[] { 52, 56, 60, 64 }) Error(() => RagdollEcsSession.Load(Tamper(pair, offset, BinaryPrimitives.ReadUInt32LittleEndian(pair.AsSpan(offset)) + 1)), "EcsException:RAGDOLL_ECS_SCALE_LIMITS", "large-pair-authenticated-limit-offset" + offset + "-refused");
        foreach (int offset in new[] { 8, 12 }) Error(() => RagdollEcsSession.Load(Tamper(pair, offset, BinaryPrimitives.ReadUInt32LittleEndian(pair.AsSpan(offset)) ^ 1)), "EcsException:RAGDOLL_ECS_SNAPSHOT_FORMAT", "large-pair-authenticated-format-offset" + offset + "-refused");
        Error(() => RagdollEcsSession.Load(Tamper(pair, 68, 2049)), "EcsException:RAGDOLL_ECS_SNAPSHOT_COUNT", "large-pair-root-cap-guard-before-allocation"); Error(() => RagdollEcsSession.Load(Tamper(pair, 72, 33619969)), "EcsException:RAGDOLL_ECS_SNAPSHOT_COUNT", "large-pair-bridge-child-count-guard"); Error(() => RagdollEcsSession.Load(Tamper(pair, 76, 8 * 1024 * 1024 + 1)), "EcsException:RAGDOLL_ECS_SNAPSHOT_COUNT", "large-pair-ecs-child-count-guard");
        Error(() => RagdollEcsSession.Load(Tamper(pair, 8, 38, false)), "EcsException:RAGDOLL_ECS_SNAPSHOT_HASH", "large-pair-unrepaired-hash-refused");
        var incompatibleChild = ReplacePairEcs(pair, ReferenceEcs(World(18, RigidWorldScaleProfile.Test4096)).Save(), true); Error(() => RagdollEcsSession.Load(incompatibleChild), "EcsException:RAGDOLL_ECS_SCALE_PROFILE", "large-pair-canonical-child-ecs-profile-disagreement");
        var legacyBridge = RagdollPoseBridge.CreateSharedWorld(World(18, RigidWorldScaleProfile.Test1024), Bones()); byte[] legacyBridgeBefore = legacyBridge.Save(); Error(() => legacyBridge.Restore(boneBytes), "RigidBodyException:RAGDOLL_RESTORE_IDENTITY", "large-bridge-explicit-flag-restore-mismatch"); Check(legacyBridgeBefore.AsSpan().SequenceEqual(legacyBridge.Save()), "large-bridge-restore-mismatch-old-bytes-held");
        var target = Session(World(18, RigidWorldScaleProfile.Test1024), true); byte[] before = target.Save(); Error(() => target.Restore(other.Save()), "EcsException:RAGDOLL_ECS_RESTORE_PROFILE", "large-pair-profile-restore-mismatch"); Check(before.AsSpan().SequenceEqual(target.Save()), "large-pair-profile-restore-mismatch-held");
        var legacyPair = Session(World(18, RigidWorldScaleProfile.Test1024), false); byte[] legacyBefore = legacyPair.Save(); Error(() => legacyPair.Restore(pair), "EcsException:RAGDOLL_ECS_RESTORE_PROFILE", "large-pair-explicit-flag-restore-mismatch"); Check(legacyBefore.AsSpan().SequenceEqual(legacyPair.Save()), "large-pair-explicit-flag-restore-mismatch-held");
        hashes.Add("small-new-suffix", Hash(resumed.Save())); hashes.Add("small-new-fork-parent", Hash(parentAfter)); hashes.Add("small-new-fork-child", Hash(child.Save()));
    }

    public static string Measure(int count)
    {
        Require(LargeFactory is not null && LargeSeeds.ContainsKey(count), "large-ragdoll-performance-new-api-only"); var session = RagdollEcsSession.Load(LargeSeeds[count]); session.Step(systems: Good()); var samples = new List<(long Tick, double Ms, long Bytes, int G0, int G1, int G2)>(); var events = new List<string>();
        for (int i = 0; i < 2; i++) { int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp(); var result = session.Step(systems: Good()); long end = Stopwatch.GetTimestamp(), allocation = GC.GetAllocatedBytesForCurrentThread() - bytes; samples.Add((session.Tick, (end - start) * 1000.0 / Stopwatch.Frequency, allocation, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2)); events.Add(Events(result.Dynamics)); }
        byte[] saved = session.Save(); Require(saved.AsSpan().SequenceEqual(RagdollEcsSession.Load(saved).Save()), "large-ragdoll-measured-complete-canonical");
        return Json(w => { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteNumber("roots", count); w.WriteNumber("bones", 15); w.WriteNumber("joints", 14); w.WriteString("layer", "new-actual-ragdoll-ecs-session"); w.WriteNumber("warmTicks", 1); w.WriteNumber("measuredTicks", 2); w.WriteNumber("snapshotBytes", saved.Length); w.WriteString("sessionSha256", Hash(saved)); w.WriteString("eventsSha256", HashStrings(events)); w.WriteStartArray("samples"); foreach (var row in samples) { w.WriteStartObject(); w.WriteNumber("tick", row.Tick); w.WriteNumber("milliseconds", row.Ms); w.WriteNumber("coordinatorAllocatedBytes", row.Bytes); w.WriteNumber("gen0Collections", row.G0); w.WriteNumber("gen1Collections", row.G1); w.WriteNumber("gen2Collections", row.G2); w.WriteEndObject(); } w.WriteEndArray(); w.WriteString("scope", "New actual Session only, one warm1/measured2 serial window per1000/4000 roots including15 aligned contact-free raw Sphere/Box bones and14BallSocket joints. All share velocity1/64, gravity0. Construction/load, event hashing and explicit final Save/Load are outside Step time/allocation. Baseline cannot create a large RagdollEcsSession; no before/after rate is inferred from the semantic reference."); w.WriteEndObject(); });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private static JsonElement Call(Type type, string method, params object[] arguments) { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, arguments)!); return json.RootElement.Clone(); }
    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || !Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use fixed JIT, absolute products and a new output directory.");
        Type Load(string directory) { var context = new ProductContext(directory); return context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")).GetType(typeof(LargeRagdollEcsChecks).FullName!, true)!; }
        var beforeType = Load(beforeDirectory); var afterType = Load(afterDirectory); var before = Call(beforeType, "Checks"); var after = Call(afterType, "Checks"); foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.GetProperty(property).GetRawText() == after.GetProperty(property).GetRawText(), "large-ragdoll-old-and-reference-exact-" + property); Require(!before.GetProperty("largeApiAvailable").GetBoolean() && after.GetProperty("largeApiAvailable").GetBoolean(), "large-ragdoll-new-api-only-after"); var performance = new[] { Call(afterType, "Measure", 1000), Call(afterType, "Measure", 4000) };
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w => { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "large-ragdoll-ecs"); w.WriteString("baseline", "51e4b31"); w.WritePropertyName("beforeChecks"); before.WriteTo(w); w.WritePropertyName("afterChecks"); after.WriteTo(w); w.WriteStartArray("newSessionPerformance"); foreach (var result in performance) result.WriteTo(w); w.WriteEndArray(); w.WriteString("scope", "Same-source independent ALCs compare old complete codecs and large public World/ECS semantic reference. New explicit large codecs validate their own complete load/Restore/restart bytes. Short performance exists only for the new actual large Session; baseline large Session is unavailable, so no comparative performance rate. No prior suites/header sweep/128Tick/GPU/game integration."); w.WriteEndObject(); }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunLargeRagdollEcs(string beforeDirectory, string afterDirectory, string outputDirectory) => LargeRagdollEcsChecks.Run(beforeDirectory, afterDirectory, outputDirectory);
}
