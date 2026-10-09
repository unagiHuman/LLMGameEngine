using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

// Focused checks for accepted-storage sharing and ordinary shape scratch reuse.
// All fixtures use public authoring, Fork, Step and full snapshot boundaries.
internal static class LargeMutableCostChecks
{
    private const long S = Fix64.Scale;
    private const ulong Seed = 0x731c0057;
    private const uint Floor = 1_000_000;
    private static readonly ComponentId CounterId = ComponentId.Parse("8ac20000-0000-4000-8000-000000000001");
    private static readonly FieldId NumberId = FieldId.Parse("8ac30000-0000-4000-8000-000000000001");
    private static EntityId Entity(uint number) => EntityId.Parse($"8ac10000-0000-4000-8000-{number:x12}");
    private static EcsComponentSchema Schema() => new(CounterId, "cost-counter", 1,
        [new(NumberId, "number", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static EcsComponent Counter(long value) => new(CounterId, [new(NumberId, EcsValue.FromInt64(value))]);
    private static EcsEntityDefinition Definition(uint number, long value) => new(Entity(number), "cost-" + number, [Counter(value)]);
    private static EcsSystemDefinition[] Systems() => [new("rng", usesRandom: true), new("drain")];
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private static void Require(bool condition, string name)
    { if (!condition) throw new InvalidOperationException("large-mutable-cost: " + name); }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Equal(byte[] expected, byte[] actual, string name) => Require(expected.AsSpan().SequenceEqual(actual), name);

    internal static void Verify(string output)
    {
        Directory.CreateDirectory(output);
        var checks = new List<string>();
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        EcsForkChecks(null, checks, hashes);
        EcsForkChecks(EcsScaleProfile.Test2048, checks, hashes);
        RagdollRollbackChecks(checks, hashes);
        DenseChecks(false, checks, hashes);
        DenseChecks(true, checks, hashes);
        // No Save/hash/contact inspection occurs inside either timed window.
        var costs = new[] { DenseCost(false), DenseCost(true) };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("case", "cost");
            writer.WriteString("mode", "large-mutable-focused-copy-cost");
            writer.WriteNumber("processId", Environment.ProcessId); writer.WriteNumber("logicalProcessors", Environment.ProcessorCount);
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            writer.WriteStartObject("semanticHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
            writer.WriteStartArray("ordinaryShapeWindows");
            foreach (var cost in costs)
            {
                writer.WriteStartObject(); writer.WriteString("scene", cost.Scene); writer.WriteNumber("bodies", 64);
                writer.WriteNumber("planes", 1); writer.WriteNumber("workers", 0); writer.WriteNumber("warmTicks", 32);
                writer.WriteNumber("measuredTicks", 96); writer.WriteNumber("startTick", cost.StartTick); writer.WriteNumber("endTick", cost.EndTick);
                writer.WriteNumber("startContacts", cost.StartContacts); writer.WriteNumber("endContacts", cost.EndContacts);
                writer.WriteNumber("wallMilliseconds", cost.WallMilliseconds); writer.WriteNumber("meanMilliseconds", cost.WallMilliseconds / 96);
                writer.WriteNumber("minMilliseconds", cost.Minimum); writer.WriteNumber("maxMilliseconds", cost.Maximum);
                writer.WriteNumber("allThreadAllocatedBytes", cost.Bytes); writer.WriteNumber("allocatedBytesPerTick", cost.Bytes / 96.0);
                writer.WriteNumber("gen0Collections", cost.Gen0); writer.WriteNumber("gen1Collections", cost.Gen1); writer.WriteNumber("gen2Collections", cost.Gen2);
                writer.WriteString("finalSha256", cost.FinalHash); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteString("scope", "Small default/Test2048 ECS public Fork ownership, full allocator generations/minfree/FIFO/RNG/Restore; explicit large Ragdoll2-body/1-joint owned pose updates followed by late callback/job failure and retry. Owned Geometry Box64 shallow-contact grids: connected single island and 32 independent two-body islands, serial versus 4 workers for 32 Ticks, full bytes/events each Tick and serial full Load at Tick16. Two separate serial 32-warm/96-measured ordinary-shape examples with natural GC/JIT; no per-Tick serialization in timing, no host/checkpoint/rendering, no all-active4000 or general dense64Hz claim.");
            writer.WriteEndObject(); writer.Flush();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray());
    }

    private static void EcsForkChecks(EcsScaleProfile? profile, List<string> checks, SortedDictionary<string, string> hashes)
    {
        string label = profile is null ? "ecs-default" : "ecs-test2048";
        var parent = new EcsWorld([Schema()], Systems(), Seed, profile);
        var h1 = parent.Create(Definition(1, 1)); var h2 = parent.Create(Definition(2, 2)); var h3 = parent.Create(Definition(3, 3));
        parent.QueueSet(h1, Counter(10)); parent.QueueDestroy(h2); parent.QueueCreate(Definition(4, 4));
        var child = parent.Fork(); // Fork before a public Save has materialized the accepted bytes.
        byte[] original = parent.Save(); var sibling = parent.Fork(); // And after Save.
        var parentReference = EcsWorld.Load(original); var childReference = EcsWorld.Load(original);
        Equal(original, child.Save(), label + "-unsaved-fork"); Equal(original, sibling.Save(), label + "-saved-fork");
        checks.Add(label + "-unsaved-and-saved-fork-full-canonical");

        void Parent(Action<EcsWorld> action)
        {
            action(parent); action(parentReference); Equal(parentReference.Save(), parent.Save(), label + "-parent-reference");
            Equal(original, child.Save(), label + "-parent-write-child-held"); Equal(original, sibling.Save(), label + "-parent-write-sibling-held");
        }
        Parent(w => w.Set(h1, Counter(33)));
        Require(parent.GetComponent(Entity(1), CounterId).Get(NumberId).Raw == 33
            && child.GetComponent(Entity(1), CounterId).Get(NumberId).Raw == 1, label + "-component-first-write-detaches");
        Parent(w => w.Destroy(h3));
        EcsEntityHandle replacement = default, referenceReplacement = default;
        replacement = parent.Create(Definition(5, 55)); referenceReplacement = parentReference.Create(Definition(5, 55));
        Require(replacement == referenceReplacement && replacement.Index == h3.Index && replacement.Generation == h3.Generation + 1,
            label + "-minfree-generation");
        Equal(original, child.Save(), label + "-allocator-child-held"); Equal(original, sibling.Save(), label + "-allocator-sibling-held");
        uint random = parent.NextRandomUInt32(), referenceRandom = parentReference.NextRandomUInt32();
        Require(random == referenceRandom && child.RngCursor == 0 && sibling.RngCursor == 0, label + "-rng-owner-local");
        parent.Step(Good()); parentReference.Step(Good()); Equal(parentReference.Save(), parent.Save(), label + "-parent-fifo-rng");
        var created = parent.Get(Entity(4)).Handle;
        Require(created.Index == h2.Index && created.Generation == h2.Generation + 1
            && parent.GetComponent(Entity(1), CounterId).Get(NumberId).Raw == 10 && parent.PendingCount == 0 && parent.RngCursor == 2,
            label + "-fifo-set-destroy-create");
        Equal(original, child.Save(), label + "-parent-step-child-held"); Equal(original, sibling.Save(), label + "-parent-step-sibling-held");
        byte[] parentAccepted = parent.Save();
        checks.Add(label + "-source-first-write-component-allocator-fifo-rng-isolation");

        void Child(Action<EcsWorld> action)
        {
            action(child); action(childReference); Equal(childReference.Save(), child.Save(), label + "-child-reference");
            Equal(parentAccepted, parent.Save(), label + "-child-write-parent-held"); Equal(original, sibling.Save(), label + "-child-write-sibling-held");
        }
        Child(w => w.Remove(h3, CounterId)); Child(w => w.Add(h3, Counter(303))); Child(w => w.QueueSet(h3, Counter(333)));
        Child(w => { _ = w.NextRandomUInt32(); }); Child(w => { _ = w.Step(Good()); });
        Require(child.GetComponent(Entity(3), CounterId).Get(NumberId).Raw == 333 && child.RngCursor == 2 && child.PendingCount == 0,
            label + "-child-component-fifo-rng");
        checks.Add(label + "-child-first-write-component-allocator-fifo-rng-isolation");
        byte[] childAccepted = child.Save();
        sibling.ClearPending(); Require(sibling.PendingCount == 0 && sibling.Tick == 0 && sibling.RngCursor == 0, label + "-clear-pending");
        Equal(parentAccepted, parent.Save(), label + "-clear-parent-held"); Equal(childAccepted, child.Save(), label + "-clear-child-held");
        sibling.Restore(parentAccepted); Equal(parentAccepted, sibling.Save(), label + "-restore-parent");
        byte[] caller = childAccepted.ToArray(); parent.Restore(caller); caller[0] ^= 1;
        Equal(childAccepted, parent.Save(), label + "-restore-caller-ownership"); Equal(parentAccepted, sibling.Save(), label + "-restore-sibling-held");
        child.Set(child.Get(Entity(3)).Handle, Counter(444)); Equal(childAccepted, parent.Save(), label + "-restore-child-write-parent-held");
        Require(parent.Get(Entity(3)).Handle == h3 && parent.Get(Entity(4)).Handle == created, label + "-restore-full-handles");
        checks.Add(label + "-clear-restore-caller-bytes-and-both-owner-isolation");
        hashes.Add(label + "-parent", Hash(parentAccepted)); hashes.Add(label + "-child", Hash(childAccepted));
    }

    private static RagdollEcsSession Ragdoll()
    {
        var bodies = Enumerable.Range(1, 2).Select(i => new ContactBody(new(new((uint)i, RigidShape.Sphere, S, new(S / 8, 0, 0)),
            new((i - 1) * S / 2, 4 * S, 0), new(S / 64, 0, 0), PhysicsQuaternion.Identity, default))).ToArray();
        var joint = new JointDefinition(101, JointKind.BallSocket, 1, 2, new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default);
        var physics = new RigidDynamicsWorld(bodies, joints: [joint], scaleProfile: RigidWorldScaleProfile.Test1024);
        var bridge = RagdollPoseBridge.CreateLargeSharedWorld(physics,
            [new(1, 0, 1, FixedBonePose.Identity), new(2, 1, 2, FixedBonePose.Identity)]);
        return new(bridge, [new(Entity(1), 1), new(Entity(2), 2)], [Schema()], Systems(), Seed);
    }

    private static void RagdollRollbackChecks(List<string> checks, SortedDictionary<string, string> hashes)
    {
        var initial = Ragdoll(); initial.QueueAdd(initial.Get(Entity(2)).Handle, Counter(7));
        byte[] before = initial.Save(); var serial = initial.Fork(); var parallel = initial.Fork();
        using var scheduler = new JobScheduler(4);
        string? serialFailure = null, jobsFailure = null; int serialDrains = 0, jobsDrains = 0;
        EcsSystemInvocation[] Failing(Action drain) => [new("rng", c => { _ = c.NextRandomUInt32(); throw new InvalidOperationException("cost-ragdoll-late"); }), new("drain", _ => drain())];
        try { serial.Step(systems: Failing(() => serialDrains++)); } catch (InvalidOperationException error) { serialFailure = error.Message; }
        try { parallel.StepJobs(scheduler, systems: Failing(() => Interlocked.Increment(ref jobsDrains))); } catch (InvalidOperationException error) { jobsFailure = error.Message; }
        Require(serialFailure == "cost-ragdoll-late" && jobsFailure == serialFailure && serialDrains == 0 && jobsDrains == 1,
            "ragdoll-late-minimum-failure-and-all-jobs-drained");
        foreach (var candidate in new[] { initial, serial, parallel })
        {
            Equal(before, candidate.Save(), "ragdoll-late-full-state-held");
            Require(candidate.Tick == 0 && candidate.EcsTick == 0 && candidate.PendingCount == 1 && candidate.World.RngCursor == 0,
                "ragdoll-late-numeric-ecs-fifo-rng-held");
        }
        checks.Add("ragdoll-owned-pose-update-late-callback-and-jobs-rollback-drain");
        var reference = RagdollEcsSession.Load(before); var expected = reference.Step(systems: Good());
        var actualSerial = serial.Step(systems: Good()); var actualJobs = parallel.StepJobs(scheduler, systems: Good());
        Equal(reference.Save(), serial.Save(), "ragdoll-serial-retry-full-load"); Equal(reference.Save(), parallel.Save(), "ragdoll-jobs-retry-full-load");
        string events = Events(expected.Dynamics);
        Require(events == Events(actualSerial.Dynamics) && events == Events(actualJobs.Dynamics)
            && serial.World.RngCursor == 1 && parallel.World.RngCursor == 1 && serial.PendingCount == 0 && parallel.PendingCount == 0,
            "ragdoll-retry-events-rng-fifo");
        Require(serial.Physics.Bodies[0].State.Position != initial.Physics.Bodies[0].State.Position,
            "ragdoll-success-mirrors-real-numeric-pose-change");
        Equal(before, initial.Save(), "ragdoll-forks-success-parent-held");
        var escaped = serial.World; escaped.Set(escaped.Get(Entity(2)).Handle, Counter(999)); _ = escaped.NextRandomUInt32();
        Equal(reference.Save(), serial.Save(), "ragdoll-public-world-getter-first-write-isolation");
        checks.Add("ragdoll-retry-full-load-serial-jobs-events-and-public-world-isolation");
        hashes.Add("ragdoll-before", Hash(before)); hashes.Add("ragdoll-retry", Hash(serial.Save())); hashes.Add("ragdoll-events", events);
    }

    private static RigidDynamicsWorld Dense(bool independent)
    {
        long spacing = S / 4 - RigidContactWorld.SlopRaw / 2;
        var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        var bodies = Enumerable.Range(0, 64).Select(i =>
        {
            int pair = i / 2;
            var position = independent ? new PhysicsVector3(pair % 8 * S + i % 2 * spacing, S / 8, pair / 8 * S)
                : new PhysicsVector3(i % 8 * spacing, S / 8, i / 8 * spacing);
            return RigidShapeMassProperties.CreateBody((uint)i + 1, S, geometry, position);
        });
        return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2),
            scaleProfile: RigidWorldScaleProfile.Test1024);
    }

    private static void DenseChecks(bool independent, List<string> checks, SortedDictionary<string, string> hashes)
    {
        string label = independent ? "shape64-independent32" : "shape64-connected1";
        var serial = Dense(independent); var parallel = RigidDynamicsWorld.Load(serial.Save());
        Require(serial.Bodies.All(b => b.Geometry is { ShapeKind: RigidGeometryKind.Box } && !b.IsStatic)
            && serial.Contacts.Any(c => c.BodyB != Floor) && serial.Contacts.Any(c => c.BodyB == Floor), label + "-ordinary-shape-body-and-plane-contact");
        using var scheduler = new JobScheduler(4);
        var trace = new List<string>(); int eventCount = 0; bool workerPosition = false;
        for (int tick = 1; tick <= 32; tick++)
        {
            var a = serial.Step(); var b = parallel.StepJobs(scheduler);
            byte[] accepted = serial.Save(); Equal(accepted, parallel.Save(), label + "-full-bytes-tick" + tick);
            string events = Events(a); Require(events == Events(b), label + "-full-events-tick" + tick);
            eventCount += a.Events.Length; trace.Add(Hash(accepted)); trace.Add(events);
            if (tick == 1)
            {
                var stats = parallel.LastSolverJobStatistics;
                Require(stats.MaxIslandCount == (independent ? 32 : 1), label + "-actual-island-count");
                Require(independent ? stats.VelocityIslandJobs > 0 : stats.FallbackReasons.HasFlag(RigidSolverJobFallback.SingleActiveIsland),
                    label + "-actual-worker-or-single-island-fallback");
            }
            workerPosition |= parallel.LastSolverJobStatistics.PositionIslandJobs > 0;
            if (tick == 16)
            {
                serial = RigidDynamicsWorld.Load(accepted); Equal(accepted, serial.Save(), label + "-full-load-midpoint");
            }
        }
        Require(eventCount > 0 && (!independent || workerPosition), label + "-impulse-events-and-position-worker-path");
        checks.Add(label + "-32ticks-serial-workers-fullsave-events-and-midpoint-load");
        hashes.Add(label + "-trace", Hash(Encoding.UTF8.GetBytes(string.Join("\n", trace))));
        hashes.Add(label + "-final", Hash(serial.Save()));
    }

    private sealed record CostWindow(string Scene, long StartTick, long EndTick, int StartContacts, int EndContacts,
        double WallMilliseconds, double Minimum, double Maximum, long Bytes, int Gen0, int Gen1, int Gen2, string FinalHash);
    private static CostWindow DenseCost(bool independent)
    {
        var world = Dense(independent); for (int i = 0; i < 32; i++) world.Step();
        long startTick = world.Tick; int startContacts = world.Contacts.Length;
        var latency = new double[96];
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long bytes = GC.GetTotalAllocatedBytes(true), start = Stopwatch.GetTimestamp();
        for (int i = 0; i < latency.Length; i++)
        {
            long before = Stopwatch.GetTimestamp(); world.Step();
            latency[i] = (Stopwatch.GetTimestamp() - before) * 1000.0 / Stopwatch.Frequency;
        }
        long end = Stopwatch.GetTimestamp(); bytes = GC.GetTotalAllocatedBytes(true) - bytes;
        int g0 = GC.CollectionCount(0) - gen0, g1 = GC.CollectionCount(1) - gen1, g2 = GC.CollectionCount(2) - gen2;
        Require(world.Tick == startTick + latency.Length, "ordinary-shape-short-window-ticks");
        return new(independent ? "shape64-independent32" : "shape64-connected1", startTick, world.Tick, startContacts, world.Contacts.Length,
            (end - start) * 1000.0 / Stopwatch.Frequency, latency.Min(), latency.Max(), bytes, g0, g1, g2, Hash(world.Save()));
    }

    private static string Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount);
        writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount); writer.Write(result.Events.Length);
        foreach (var impulse in result.Events)
        {
            writer.Write(impulse.Substep); var contact = impulse.Contact;
            writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.ChildA); writer.Write(contact.ChildB); writer.Write(contact.FeatureId);
            Vector(contact.Point); Vector(contact.Normal); writer.Write(contact.PenetrationRaw);
            writer.Write(impulse.NormalImpulseRaw); Vector(impulse.TangentImpulse); writer.Write(impulse.Continuous); writer.Write(impulse.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length);
        foreach (var trigger in result.TriggerEvents)
        { writer.Write(trigger.Tick); writer.Write(trigger.Pair.ColliderA); writer.Write(trigger.Pair.ColliderB); writer.Write((uint)trigger.Kind); }
        writer.Flush(); return Hash(stream.ToArray());
    }
}
