using System.Reflection;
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

// CoreCLR diagnostic only: private receipt observations never change a state
// or fabricate an accepted World. Every fixture below uses the public API.
public static class DeferredSnapshotChecks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly ComponentId Main = ComponentId.Parse("79a00000-0000-4000-8000-000000000001");
    private static readonly ComponentId Label = ComponentId.Parse("79a00000-0000-4000-8000-000000000002");
    private static readonly FieldId Number = FieldId.Parse("79b00000-0000-4000-8000-000000000001");
    private static readonly FieldId Flag = FieldId.Parse("79b00000-0000-4000-8000-000000000002");
    private static readonly FieldId Reference = FieldId.Parse("79b00000-0000-4000-8000-000000000003");
    private static readonly FieldId Text = FieldId.Parse("79b00000-0000-4000-8000-000000000004");
    private static readonly FieldId LabelText = FieldId.Parse("79b00000-0000-4000-8000-000000000005");
    private static EntityId Entity(int i) => EntityId.Parse($"79c00000-0000-4000-8000-{i:x12}");
    private static EcsComponent Value(long number, EntityId? reference = null, string text = "漢é🚀")
        => new(Main, [new(Number, EcsValue.FromInt64(number)), new(Flag, EcsValue.FromBoolean(number != 0)),
            new(Reference, EcsValue.FromEntity(reference)), new(Text, EcsValue.FromString(text))]);
    private static EcsComponent LabelValue(string text) => new(Label, [new(LabelText, EcsValue.FromString(text))]);

    public static string Run(string originalReport)
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        { if (!passed) throw new InvalidOperationException(name); checks.Add(name); }
        void Same(byte[] expected, byte[] actual, string name) => Check(expected.AsSpan().SequenceEqual(actual), name);

        EcsComponentSchema[] schemas = [new(Main, "all-value-kinds", 1,
            [new(Number, "number", EcsValueKind.Int64, EcsValue.FromInt64(0)),
             new(Flag, "flag", EcsValueKind.Boolean, EcsValue.FromBoolean(false)),
             new(Reference, "reference", EcsValueKind.EntityReference, EcsValue.FromEntity(null)),
             new(Text, "text", EcsValueKind.String, EcsValue.FromString(""))]),
            new(Label, "label", 1, [new(LabelText, "text", EcsValueKind.String, EcsValue.FromString(""))])];
        EcsSystemDefinition[] definitions = [new("change", writes: [Main], usesRandom: true), new("drain", writes: [Label])];
        var world = new EcsWorld(schemas, definitions, 7);
        var actor = world.Create(new(Entity(1), "actor漢", [Value(1)]));
        var removed = world.Create(new(Entity(2), "removed", [Value(2, Entity(1))]));
        world.Destroy(removed);
        var replacement = world.Create(new(Entity(3), "replacement", [Value(3, Entity(1), "") ]));
        Check(replacement.Index == removed.Index && replacement.Generation > removed.Generation, "ecs-size-fixture-reuses-full-slot-generation");
        world.QueueAdd(actor, LabelValue("日本語"));
        world.QueueSet(actor, Value(-7, null, "é"));
        world.QueueRemove(actor, Label);
        world.QueueDestroy(replacement);
        world.QueueCreate(new(Entity(4), "queued🚀", [Value(4, Entity(1), "四") ]));
        int pendingLength = Length(world);
        Check(HasReceipt(world), "ecs-pending-receipt-belongs-to-current-storage");
        byte[] pending = world.Save();
        Check(pending.Length == pendingLength && world.PendingCount == 5, "ecs-exact-length-all-values-unicode-free-slot-and-all-fifo-kinds");
        Same(pending, EcsWorld.Load(pending).Save(), "ecs-sized-pending-full-canonical-roundtrip");
        EcsSystemInvocation[] calls = [new("change", c => { c.NextRandomUInt32(); }), new("drain", _ => { })];
        world.Step(calls);
        Check(Deferred(world) && world.PendingCount == 0 && world.RngCursor == 1, "ecs-step-validates-length-without-encoding-and-flushes-fifo-rng");
        int postStepLength = Length(world);
        byte[] postStep = world.Save();
        Check(postStep.Length == postStepLength, "ecs-postflush-size-receipt-matches-original-writer-length");

        world.NextRandomUInt32();
        var lazyFork = world.Fork();
        Check(HasReceipt(lazyFork), "ecs-fork-retains-current-typed-length-receipt");
        byte[] parentBefore = lazyFork.Save();
        byte[] exposed = world.Save(); exposed[0] ^= 1;
        Same(parentBefore, world.Save(), "ecs-save-public-clone-cannot-corrupt-accepted-bytes");
        byte[] second = world.Save();
        Check(!ReferenceEquals(second, exposed), "ecs-repeated-save-returns-distinct-caller-arrays");
        lazyFork.NextRandomUInt32(); lazyFork.Set(actor, Value(19));
        Same(parentBefore, world.Save(), "ecs-fork-rng-and-component-edits-do-not-change-parent-cache");
        Check(!lazyFork.Save().AsSpan().SequenceEqual(parentBefore), "ecs-fork-materializes-its-own-different-current-state");
        world.Step(calls);
        Check(Deferred(world), "ecs-after-cached-save-step-invalidates-bytes");
        byte[] dirtyExpected = world.Fork().Save();
        object beforeStorage = Field(world, "_state")!;
        object? beforeBytes = Field(world, "_acceptedSnapshot");
        int beforeLength = Length(world), drained = 0;
        EcsSystemInvocation[] failing = [new("change", c => { c.Set(Entity(1), Value(99)); c.NextRandomUInt32(); throw new InvalidOperationException("diagnostic-ecs-late"); }),
            new("drain", _ => Interlocked.Increment(ref drained))];
        using (var scheduler = new JobScheduler(4))
        {
            Check(Failure(() => world.StepJobs(scheduler, failing)) == "InvalidOperationException" && Volatile.Read(ref drained) == 1
                && ReferenceEquals(Field(world, "_state"), beforeStorage) && ReferenceEquals(Field(world, "_acceptedSnapshot"), beforeBytes)
                && Length(world) == beforeLength, "ecs-dirty-late-job-failure-drains-and-preserves-state-rng-fifo-receipt");
            Same(dirtyExpected, world.Save(), "ecs-dirty-failed-step-materializes-unchanged-complete-state");
            var retryReference = EcsWorld.Load(dirtyExpected); retryReference.Step(calls);
            world.StepJobs(scheduler, calls);
            Same(retryReference.Save(), world.Save(), "ecs-dirty-failed-step-retry-serial-jobs-full-save-exact");
        }
        world.Step(calls);
        byte[] beforeRestore = world.Fork().Save();
        byte[] corrupt = (byte[])pending.Clone(); corrupt[^1] ^= 1;
        Check(Failure(() => world.Restore(corrupt)) == "EcsException:ECS_SNAPSHOT_HASH", "ecs-dirty-restore-corruption-rejected");
        Same(beforeRestore, world.Save(), "ecs-dirty-failed-restore-keeps-complete-current-state");
        byte[] restoreInput = (byte[])pending.Clone(); world.Restore(restoreInput); restoreInput[0] ^= 1;
        Same(pending, world.Save(), "ecs-success-restore-replaces-old-cache-and-owns-input-bytes");

        // Public legal state close to the existing 4 MiB limit. A single byte
        // of UTF8 payload crosses the limit only after a system has completed.
        var capacitySchemas = Enumerable.Range(0, 16).Select(i => new EcsComponentSchema(
            ComponentId.Parse($"79d00000-0000-4000-8000-{i + 1:x12}"), $"s{i:00}", 1,
            Enumerable.Range(0, 16).Select(j => new EcsFieldSchema(FieldId.Parse($"79e00000-0000-4000-{i:0000}-{j + 1:x12}"),
                $"f{j:00}", EcsValueKind.String, EcsValue.FromString(""))))).ToArray();
        EcsComponent Padded(EcsComponentSchema schema, int utf8Bytes)
        {
            var values = new List<EcsFieldValue>();
            foreach (var field in schema.Fields)
            {
                int bytes = Math.Min(768, utf8Bytes); utf8Bytes -= bytes;
                string text = new('漢', bytes / 3);
                text += bytes % 3 == 1 ? "a" : bytes % 3 == 2 ? "é" : "";
                values.Add(new(field.Id, EcsValue.FromString(text)));
            }
            if (utf8Bytes != 0) throw new InvalidOperationException("diagnostic-padding-capacity");
            return new(schema.Id, values);
        }
        var full = capacitySchemas.Select(s => Padded(s, 16 * 465)).ToArray();
        var componentBoundary = new EcsWorld(capacitySchemas);
        var componentHandle = componentBoundary.Create(new(Entity(133), "component-boundary"));
        int emptyComponentLength = componentBoundary.Save().Length;
        // Each component contributes40 bytes plus16*(field ID36, kind4,
        // UTF8 length4), leaving7448 payload bytes at the existing8192 cap.
        componentBoundary.Add(componentHandle, Padded(capacitySchemas[0], 8192 - 744));
        Check(Length(componentBoundary) == emptyComponentLength + EcsWorld.MaximumComponentBytes,
            "ecs-component-exact-8192-cap-accepted-before-save");
        byte[] componentCap = componentBoundary.Save();
        Check(componentCap.Length - emptyComponentLength == EcsWorld.MaximumComponentBytes,
            "ecs-component-exact-cap-length-agrees-with-original-writer");
        object componentState = Field(componentBoundary, "_state")!; object? componentBytes = Field(componentBoundary, "_acceptedSnapshot");
        int componentLength = Length(componentBoundary);
        Check(Failure(() => componentBoundary.Set(componentHandle, Padded(capacitySchemas[0], 8193 - 744)))
            == "EcsException:ECS_COMPONENT_SIZE" && ReferenceEquals(Field(componentBoundary, "_state"), componentState)
            && ReferenceEquals(Field(componentBoundary, "_acceptedSnapshot"), componentBytes) && Length(componentBoundary) == componentLength,
            "ecs-component-cap-plus-one-rejected-at-set-before-save-and-keeps-receipt");
        Same(componentCap, componentBoundary.Save(), "ecs-component-oversize-set-keeps-old-canonical-world");
        ComponentId paddingId = capacitySchemas[13].Id;
        var capacity = new EcsWorld(capacitySchemas, [new("grow", writes: [paddingId]), new("drain")]);
        for (int i = 1; i <= 31; i++) capacity.Create(new(Entity(100 + i), "e", full));
        var capacityHandle = capacity.Create(new(Entity(132), "e", full[..13].Append(Padded(capacitySchemas[13], 0))));
        int fixedSize = capacity.Save().Length;
        int padding = EcsWorld.MaximumSnapshotBytes - 1 - fixedSize;
        Check(padding is > 0 and < 7448, "ecs-size-boundary-fixture-has-legal-component-padding");
        capacity.Set(capacityHandle, Padded(capacitySchemas[13], padding));
        byte[] below = capacity.Save();
        Check(below.Length == EcsWorld.MaximumSnapshotBytes - 1 && Length(capacity) == below.Length,
            "ecs-public-valid-state-exactly-one-byte-below-existing-cap");
        EcsSystemInvocation[] Grow(int bytes, Action onDrain) => [new("grow", c => c.Set(Entity(132), Padded(capacitySchemas[13], bytes))), new("drain", _ => onDrain())];
        var atCap = capacity.Fork(); atCap.Step(Grow(padding + 1, () => { }));
        Check(Deferred(atCap) && Length(atCap) == EcsWorld.MaximumSnapshotBytes, "ecs-serial-step-exact-cap-accepted-before-any-save");
        byte[] atCapBytes = atCap.Save();
        Check(atCapBytes.Length == EcsWorld.MaximumSnapshotBytes, "ecs-serial-exact-cap-writer-agrees-with-preaccepted-length");
        using (var scheduler = new JobScheduler(4))
        {
            var jobsAtCap = capacity.Fork(); jobsAtCap.StepJobs(scheduler, Grow(padding + 1, () => { }));
            Check(Deferred(jobsAtCap) && Length(jobsAtCap) == EcsWorld.MaximumSnapshotBytes, "ecs-jobs-step-exact-cap-accepted-before-any-save");
            Same(atCapBytes, jobsAtCap.Save(), "ecs-exact-cap-serial-jobs-full-save-agrees");
            foreach (bool jobs in new[] { false, true })
            {
                var rejected = capacity.Fork(); object state = Field(rejected, "_state")!;
                object? cached = Field(rejected, "_acceptedSnapshot"); int size = Length(rejected), completed = 0;
                var growth = Grow(padding + 2, () => Interlocked.Increment(ref completed));
                string failure = Failure(() => { if (jobs) rejected.StepJobs(scheduler, growth); else rejected.Step(growth); });
                Check(failure == "EcsException:ECS_SNAPSHOT_SIZE" && completed == 1 && rejected.Tick == capacity.Tick
                    && ReferenceEquals(Field(rejected, "_state"), state) && ReferenceEquals(Field(rejected, "_acceptedSnapshot"), cached)
                    && Length(rejected) == size, "ecs-" + (jobs ? "jobs" : "serial") + "-cap-plus-one-rejected-at-step-before-save-and-keeps-receipt");
                Same(below, rejected.Save(), "ecs-" + (jobs ? "jobs" : "serial") + "-oversize-step-retains-old-canonical-world");
            }
        }

        if (!Path.IsPathFullyQualified(originalReport) || new FileInfo(originalReport).Length > 1024 * 1024)
            throw new ArgumentException("diagnostic-original-report-path");
        using var report = JsonDocument.Parse(File.ReadAllBytes(originalReport));
        Check(report.RootElement.GetProperty("status").GetString() == "passed", "session-original-report-remains-passed");
        var expected = report.RootElement.GetProperty("ticks").EnumerateArray().ToDictionary(t => t.GetProperty("tick").GetInt64(),
            t => (Pair: t.GetProperty("stateHash").GetString()!, Events: t.GetProperty("eventHash").GetString()!));
        var finalPairs = new List<string>(); int eventChecks = 0;
        foreach (int workers in new[] { 0, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers);
            var session = RagdollMixedScene.Create(converged: true, coupled: true);
            session.EnterPhysics(session.WorldBoneStates);
            var systems = RagdollMixedScene.Systems();
            bool allTicksDeferred = true;
            for (int tick = 1; tick <= 128; tick++)
            {
                BodyImpulse[] impulses = tick == 1 ? [RagdollMixedScene.BoxHit] : [];
                var result = scheduler is null ? session.Step(impulses: impulses, systems: systems) : session.StepJobs(scheduler, impulses: impulses, systems: systems);
                if (Hash(ComparisonRunner.Events(result.Dynamics)) != expected[tick].Events)
                    throw new InvalidOperationException($"session-unsaved-{workers}-event-{tick}");
                allTicksDeferred &= Field(session, "_snapshot") is null && Deferred((EcsWorld)Field(session, "_world")!);
                eventChecks++;
            }
            Check(allTicksDeferred && session.Tick == 128 && session.EcsTick == 128 && Field(session, "_snapshot") is null
                && Deferred((EcsWorld)Field(session, "_world")!), "session-unsaved128-" + workers + "-keeps-current-pair-and-no-encoded-snapshots");
            byte[] final = session.Save(); finalPairs.Add(Hash(final));
            Check(Hash(final) == expected[128].Pair && Field(session, "_snapshot") is byte[], "session-unsaved128-" + workers + "-first-save-exact-original-final-pair");
            byte[] independent = session.Save();
            Check(!ReferenceEquals(final, independent), "session-unsaved128-" + workers + "-repeated-save-independent-caller-array");
            final[0] ^= 1; Same(independent, session.Save(), "session-unsaved128-" + workers + "-caller-byte-edit-cannot-change-owner");
            Same(independent, RagdollEcsSession.Load(independent).Save(), "session-unsaved128-" + workers + "-canonical-load-roundtrip");
        }
        Check(finalPairs[0] == finalPairs[1], "session-unsaved128-serial-jobs-final-complete-pair-exact");

        var owner = RagdollMixedScene.Create(converged: true, coupled: true); owner.EnterPhysics(owner.WorldBoneStates);
        var mixedSystems = RagdollMixedScene.Systems(); owner.Step(impulses: [RagdollMixedScene.BoxHit], systems: mixedSystems);
        Check(Field(owner, "_snapshot") is null, "session-lazy-fork-fixture-is-dirty");
        var independentFork = owner.Fork(); byte[] ownerExpected = independentFork.Save();
        Check(Field(owner, "_snapshot") is null, "session-fork-save-does-not-materialize-parent-cache");
        independentFork.QueueSet(independentFork.Get(RagdollMixedScene.Entity(1)).Handle,
            new(RagdollMixedScene.CounterComponent, [new(RagdollMixedScene.CounterField, EcsValue.FromInt64(-7))]));
        byte[] changedFork = independentFork.Save();
        Check(!changedFork.AsSpan().SequenceEqual(ownerExpected) && Field(owner, "_snapshot") is null, "session-lazy-fork-pending-edit-is-independent");
        Same(ownerExpected, owner.Save(), "session-lazy-fork-edit-keeps-parent-complete-pair");
        var cachedFork = owner.Fork(); cachedFork.Step(systems: mixedSystems);
        Same(ownerExpected, owner.Save(), "session-cached-fork-step-invalidates-only-child");
        Check(cachedFork.Tick == owner.Tick + 1 && Field(cachedFork, "_snapshot") is null, "session-cached-fork-step-has-independent-current-clock-and-lazy-cache");
        using (var scheduler = new JobScheduler(4))
        {
            foreach (bool cached in new[] { false, true })
            {
                var failed = owner.Fork(); failed.Step(systems: mixedSystems);
                byte[] before = failed.Fork().Save(); if (cached) _ = failed.Save();
                object bridge = Field(failed, "_bridge")!, ecs = Field(failed, "_world")!; object? bytes = Field(failed, "_snapshot");
                int drain = 0;
                EcsSystemInvocation[] bad = [new(mixedSystems[0].Name, c => { mixedSystems[0].Execute(c); Interlocked.Increment(ref drain); }),
                    new(mixedSystems[1].Name, c => { mixedSystems[1].Execute(c); throw new InvalidOperationException("diagnostic-session-late"); })];
                Check(Failure(() => failed.StepJobs(scheduler, systems: bad)) == "InvalidOperationException" && drain == 1
                    && ReferenceEquals(Field(failed, "_bridge"), bridge) && ReferenceEquals(Field(failed, "_world"), ecs)
                    && ReferenceEquals(Field(failed, "_snapshot"), bytes), "session-" + (cached ? "cached" : "dirty") + "-postphysics-ecs-failure-drains-and-preserves-entire-pair-cache");
                Same(before, failed.Save(), "session-" + (cached ? "cached" : "dirty") + "-failed-step-complete-pair-kept");
                var reference = RagdollEcsSession.Load(before); var referenceStep = reference.Step(systems: mixedSystems);
                var retry = failed.StepJobs(scheduler, systems: mixedSystems);
                Same(reference.Save(), failed.Save(), "session-" + (cached ? "cached" : "dirty") + "-retry-full-pair-exact");
                Same(ComparisonRunner.Events(referenceStep.Dynamics), ComparisonRunner.Events(retry.Dynamics), "session-" + (cached ? "cached" : "dirty") + "-retry-events-exact");
            }
        }
        owner.Step(systems: mixedSystems); byte[] beforeBadRestore = owner.Fork().Save();
        byte[] badPair = (byte[])ownerExpected.Clone(); badPair[^1] ^= 1;
        Check(Failure(() => owner.Restore(badPair)) == "EcsException:RAGDOLL_ECS_SNAPSHOT_HASH", "session-dirty-corrupt-restore-rejected");
        Same(beforeBadRestore, owner.Save(), "session-failed-restore-preserves-complete-current-pair");
        byte[] ownedInput = (byte[])ownerExpected.Clone(); owner.Restore(ownedInput); ownedInput[0] ^= 1;
        Same(ownerExpected, owner.Save(), "session-success-restore-owns-input-and-replaces-old-current-cache");

        const long scale = Fix64.Scale;
        ContactBody Sphere(uint id, PhysicsVector3 position, bool geometry, bool isStatic = false, long radius = scale / 4)
            => geometry ? RigidShapeMassProperties.CreateBody(id, scale, RigidGeometry.Sphere(radius), position) with { IsStatic = isStatic }
                : new(new(new(id, RigidShape.Sphere, scale, new(radius, 0, 0)), position, default, PhysicsQuaternion.Identity, default), isStatic);
        RigidDynamicsWorld PhysicsFixture(string profile)
        {
            bool shape = profile == "shape", trigger = profile == "legacy-trigger";
            ContactBody[] bodies = trigger
                ? [Sphere(1, new(0, 2 * scale, 0), false, radius: scale / 8), Sphere(2, new(2 * scale, scale / 4, 0), false),
                    Sphere(100, new(0, 2 * scale, 0), false, isStatic: true)]
                : [Sphere(1, new(0, scale / 4, 0), shape), Sphere(2, new(2 * scale, scale / 4, 0), shape)];
            return new(bodies, [new(1000, PhysicsVector3.UnitY, 0)], new(new(0, -2 * scale, 0)),
                collision: trigger ? new([new(100, 1, uint.MaxValue, true)]) : null,
                materials: profile == "material" ? [new(1, new(scale / 2, scale / 4))] : null,
                scaleProfile: profile == "scale" ? RigidWorldScaleProfile.Test256 : null);
        }
        (bool Accepted, long Bytes) Variable(RigidDynamicsWorld physics, bool prototype = false)
        {
            object?[] args = [0L];
            bool accepted = (bool)Call(physics, prototype ? "TryRagdollPrototypeSnapshotVariableLength" : "TryRagdollSnapshotVariableLength", args)!;
            return (accepted, (long)args[0]!);
        }
        int BridgeLength(RagdollPoseBridge bridge) => (int)Call(bridge, "ValidateDeferredSnapshotLength", [])!;
        foreach (string profile in new[] { "legacy", "shape", "material", "scale", "legacy-trigger" })
        {
            var initial = PhysicsFixture(profile); byte[] prototypeBytes = initial.Save();
            var prototypeVariable = Variable(initial, prototype: true);
            Check(prototypeVariable.Accepted && !Variable(initial).Accepted, "physics-" + profile + "-immutable-prototype-counts-but-no-successful-step-receipt");
            var physics = initial.Fork();
            Check(!Variable(physics).Accepted, "physics-" + profile + "-fresh-public-fork-cannot-inherit-receipt");
            var entered = physics.Step(); var current = Variable(physics);
            Check(current.Accepted && physics.ContactCache.Length > 0, "physics-" + profile + "-successful-step-stamps-nonzero-warm-state-receipt");
            int stride = profile is "legacy" or "legacy-trigger" ? 120 : 128;
            Check(current.Bytes == stride * (long)physics.ContactCache.Length + 8L * physics.TriggerPairs.Length,
                "physics-" + profile + "-actual-warm-and-trigger-counts-select-exact-variable-stride");
            byte[] warm = physics.Save();
            Check(prototypeBytes.LongLength + current.Bytes - prototypeVariable.Bytes == warm.LongLength,
                "physics-" + profile + "-prototype-plus-variable-difference-matches-full-writer-length");
            var failedBodies = Field(physics, "_bodies"); var failedCache = Field(physics, "_cache");
            var failedJoints = Field(physics, "_jointStates"); var failedTriggers = Field(physics, "_triggerPairs"); long tick = physics.Tick;
            Check(Failure(() => physics.Step(impulses: [new(999, new(scale, 0, 0), default)])) == "RigidBodyException:DYNAMICS_UNKNOWN_BODY"
                && physics.Tick == tick && ReferenceEquals(Field(physics, "_bodies"), failedBodies) && ReferenceEquals(Field(physics, "_cache"), failedCache)
                && ReferenceEquals(Field(physics, "_jointStates"), failedJoints) && ReferenceEquals(Field(physics, "_triggerPairs"), failedTriggers)
                && Variable(physics) == current, "physics-" + profile + "-failed-step-retains-old-state-and-successful-length-receipt");
            Same(warm, physics.Save(), "physics-" + profile + "-failed-step-keeps-old-canonical-world");
            Check(!Variable(physics.Fork()).Accepted, "physics-" + profile + "-warm-public-clone-invalidates-private-receipt");
            physics.Restore(warm);
            Check(!Variable(physics).Accepted, "physics-" + profile + "-successful-restore-clears-old-validation-receipt");
            physics.Step(); Check(Variable(physics).Accepted, "physics-" + profile + "-postrestore-step-establishes-new-receipt");
            if (profile == "legacy-trigger")
            {
                Check(entered.TriggerEvents.Any(e => e.Kind == TriggerEventKind.Enter) && physics.TriggerPairs.Length == 1,
                    "physics-trigger-variable-fixture-has-real-entered-pair");
                long withTrigger = Variable(physics).Bytes;
                var exited = physics.Step(impulses: [new(1, new(32 * scale, 0, 0), default)]);
                Check(exited.TriggerEvents.Any(e => e.Kind == TriggerEventKind.Exit) && physics.TriggerPairs.Length == 0
                    && withTrigger - Variable(physics).Bytes == 8,
                    "physics-real-trigger-exit-removes-exact-eight-variable-bytes");
                Check(prototypeBytes.LongLength + Variable(physics).Bytes - prototypeVariable.Bytes == physics.Save().LongLength,
                    "physics-trigger-exit-variable-difference-still-matches-full-writer");
            }
            var bridge = RagdollPoseBridge.CreateSharedWorld(initial, [new(1, 0, 1, FixedBonePose.Identity)]);
            bridge.Step();
            var acceptedPhysics = (RigidDynamicsWorld)Field(bridge, "_physics")!;
            var acceptedPrototype = (RigidDynamicsWorld)Field(bridge, "_prototype")!;
            var bridgeCurrent = Variable(acceptedPhysics); var bridgePrototype = Variable(acceptedPrototype, prototype: true);
            Check(bridgeCurrent.Accepted && bridgePrototype.Accepted && ((byte[])Field(bridge, "_prototypeSnapshot")!).LongLength
                + bridgeCurrent.Bytes - bridgePrototype.Bytes == acceptedPhysics.Save().LongLength,
                "bridge-" + profile + "-accepted-numeric-length-matches-private-immutable-prototype");
            Check(BridgeLength(bridge) == bridge.Save().Length, "bridge-" + profile + "-validated-deferred-length-matches-complete-canonical-writer");
            if (profile == "shape")
            {
                bridge.EnterPhysics(bridge.WorldBoneStates); bridge.Step(); bridge.BeginRecovery();
                int recoveryLength = BridgeLength(bridge);
                Check(recoveryLength == bridge.Save().Length, "bridge-recovery-extra-source-and-target-state-length-matches-writer");
                bridge.BlendRecovery(bridge.WorldBoneStates, Fix64.One); bridge.FinishRecovery();
                Check(recoveryLength - BridgeLength(bridge) == 216 && BridgeLength(bridge) == bridge.Save().Length,
                    "bridge-finished-recovery-removes-two-exact-108-byte-state-records");
            }
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("fixture", "deferred-accepted-snapshot-v1");
            writer.WriteString("scope", "Public ECS/Session ownership, failure and exact-size fixtures with private read-only receipt observations. Existing 8192-byte component and4MiB snapshot caps are checked before Save. Fresh mixed serial/four-worker Scenes each run128 Ticks without intermediate Save; every event and final complete pair match the unchanged original. Small primitive legacy/shape/material/Test256 worlds certify actual receipt eligibility, writer-length deltas, real trigger enter/exit, failure/Fork/Restore invalidation, and complete bridge/recovery lengths. Large boundary bytes remain process-local; no performance or general engine regression claim.");
            writer.WriteNumber("checks", checks.Count); writer.WriteNumber("unsavedOriginalEventComparisons", eventChecks); writer.WriteNumber("unsavedOriginalFinalPairComparisons", finalPairs.Count);
            writer.WriteNumber("ecsSnapshotCapBytes", EcsWorld.MaximumSnapshotBytes); writer.WriteString("originalReportSha256", Hash(File.ReadAllBytes(originalReport)));
            writer.WriteStartArray("passed"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static object? Field(object instance, string name) => instance.GetType().GetField(name, Members)!.GetValue(instance);
    private static int Length(EcsWorld world) => (int)Field(world, "_acceptedSnapshotLength")!;
    private static bool HasReceipt(EcsWorld world) => ReferenceEquals(Field(world, "_snapshotStorage"), Field(world, "_state")) && Length(world) >= 124;
    private static bool Deferred(EcsWorld world) => HasReceipt(world) && Field(world, "_acceptedSnapshot") is null;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Failure(Action action)
    {
        try { action(); return "success"; }
        catch (EcsException exception) { return nameof(EcsException) + ":" + exception.Code; }
        catch (RigidBodyException exception) { return nameof(RigidBodyException) + ":" + exception.Code; }
        catch (Exception exception) { return exception.GetType().Name; }
    }
    private static object? Call(object instance, string name, object?[] args)
    {
        try { return instance.GetType().GetMethod(name, Members)!.Invoke(instance, args); }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw(); throw; }
    }
}
