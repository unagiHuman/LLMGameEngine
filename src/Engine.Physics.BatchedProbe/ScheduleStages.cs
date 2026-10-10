using System.Diagnostics;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    // Stage19.1 selected this existing budget by fixed quality/energy gates, before timing.
    // This focused derived-cache change does not alter the public default or numerical contract.
    private static BatchedSolverSettings ScheduleSettings() =>
        SurfaceSettings() with { Substeps = 1, VelocityIterations = 8 };
    private static BatchedRigidWorld ScheduleWorld(Fixture fixture, bool legacy)
    {
        var world = StageWorld(fixture, ScheduleSettings()); world.SetLegacyFeatureScheduleForProbe(legacy); return world;
    }
    private static Fixture ScheduleMixedFixture()
    {
        var fixture = ManifoldFixture("manifold-mixed-pairs");
        var rotation = new PhysicsQuaternion(0, 0, S / 5, S);
        Require(rotation.TryNormalize(out rotation), "schedule-rigid-mixed-fixture-unit-rotation"); rotation = rotation.Canonicalize();
        var bodies = fixture.Bodies.Select(body => body with { State = body.State with
        {
            Position = rotation.Rotate(body.State.Position), Velocity = rotation.Rotate(body.State.Velocity),
            AngularMomentum = rotation.Rotate(body.State.AngularMomentum), Orientation = rotation
        } }).ToArray();
        Require(fixture.Bodies.All(body => body.State.Orientation == PhysicsQuaternion.Identity), "schedule-rigid-mixed-original-orientations");
        return fixture with { Name = "schedule-rotated-mixed-pairs", Bodies = bodies };
    }
    private static BatchedSolverStatistics ScheduleComparable(BatchedSolverStatistics statistics, bool serial = false) =>
        serial ? statistics with { ScheduleReused = false, ScheduledJobCount = 0 }
            : statistics with { ScheduleReused = false };
    private static void WriteScheduleDiagnostics(Utf8JsonWriter writer, BatchedSchedulePreparationDiagnostics diagnostics)
    {
        writer.WriteBoolean("colored", diagnostics.Colored); writer.WriteBoolean("reused", diagnostics.Reused);
        writer.WriteBoolean("rebuilt", diagnostics.Rebuilt); writer.WriteBoolean("featureOnlyChange", diagnostics.FeatureOnlyChange);
        writer.WriteNumber("changedContactKeys", diagnostics.ChangedContactKeys);
        writer.WriteBoolean("graphPreservedAtPrepare", diagnostics.GraphPreservedAtPrepare);
    }
    private static void ScheduleCounters(BatchedRigidWorld world)
    {
        var statistics = world.LastStatistics;
        Require(statistics.Substeps == 1 && statistics.VelocityIterations == 8 && statistics.SolverNarrowphasePasses == 1
            && statistics.QualityNarrowphasePasses == 1 && statistics.NarrowphasePasses == 2 && statistics.BroadphaseBuilds == 2,
            "schedule-existing-selected-budget-and-fresh-work");
        Require(statistics.ConstraintCount == 0 || statistics.NonconflictProofCount > 0,
            "schedule-actual-dynamic-endpoint-nonconflict-proof");
        var diagnostics = world.SchedulePreparationDiagnosticsForProbe;
        Require(diagnostics.Colored && diagnostics.Reused == statistics.ScheduleReused && diagnostics.Rebuilt != diagnostics.Reused,
            "schedule-last-accepted-prepare-observation-consistent");
    }
    private sealed record ScheduleDirectCase(string Name, ContactBody[] BeforeBodies, ContactBody[] AfterBodies,
        RigidContact[] BeforeContacts, RigidContact[] AfterContacts, bool Reuse, bool FeatureOnly,
        BatchedManifoldContact[]? BeforeManifold = null, BatchedManifoldContact[]? AfterManifold = null);

    private static ScheduleDirectCase[] ScheduleDirectCases()
    {
        ContactBody[] bodies = Enumerable.Range(1, 33).Select(id => RigidShapeMassProperties.CreateBody((uint)id,
            S, RigidGeometry.Sphere(S / 8), new((id - 1) * S / 2, S / 8 - S / 2048, 0))).ToArray();
        RigidContact[] contacts = Enumerable.Range(0, 32).Select(index => new RigidContact((uint)index + 1,
            Floor, 1, new(index * S / 2, 0, 0), -PhysicsVector3.UnitY, S / 512)).ToArray();
        ContactBody[] staticBodies = (ContactBody[])bodies.Clone(); staticBodies[^1] = staticBodies[^1] with { IsStatic = true };
        ContactBody[] changedId = (ContactBody[])bodies.Clone();
        changedId[^1] = RigidShapeMassProperties.CreateBody(34, S, RigidGeometry.Sphere(S / 8), bodies[^1].State.Position);
        ContactBody[] addedBody = [.. bodies, RigidShapeMassProperties.CreateBody(34, S, RigidGeometry.Sphere(S / 8), new(20 * S, S, 0))];
        RigidContact[] endpoint = (RigidContact[])contacts.Clone(); endpoint[0] = endpoint[0] with { BodyB = 33 };
        RigidContact[] firstExtra = [contacts[0], contacts[0] with { FeatureId = 2 }, .. contacts[1..]];
        RigidContact[] secondExtra = [contacts[0], contacts[1], contacts[1] with { FeatureId = 2 }, .. contacts[2..]];
        BatchedManifoldContact[] manifold = contacts.Select((contact, index) => new BatchedManifoldContact(contact,
            contact.Point - bodies[index].State.Position, default, -contact.PenetrationRaw)).ToArray();
        BatchedManifoldContact[] separated = (BatchedManifoldContact[])manifold.Clone();
        separated[0] = separated[0] with { SignedSeparationRaw = S / 1024 };
        return
        [
            new("same-ownership-and-rows", bodies, bodies, contacts, contacts, true, false),
            new("feature-only", bodies, bodies, contacts, contacts.Select(contact => contact with { FeatureId = 101 }).ToArray(), true, true),
            new("latest-numerical-rows", bodies, bodies, contacts,
                contacts.Select(contact => contact with { Point = contact.Point + new PhysicsVector3(S / 64, 0, 0), PenetrationRaw = S / 128 }).ToArray(), true, false),
            new("dynamic-endpoint", bodies, bodies, contacts, endpoint, false, false),
            new("dynamic-mask-unused-body", bodies, staticBodies, contacts, contacts, false, false),
            new("body-id-unused-slot", bodies, changedId, contacts, contacts, false, false),
            new("body-count-unused-slot", bodies, addedBody, contacts, contacts, false, false),
            new("contact-count", bodies, bodies, contacts, firstExtra, false, false),
            new("same-count-different-surface-row-layout", bodies, bodies, firstExtra, secondExtra, false, false),
            new("friction-row-eligibility", bodies, bodies, contacts, contacts, false, false, manifold, separated)
        ];
    }
    private static byte[] ScheduleSolverState(BatchedConstraintSolver solver)
    {
        using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) solver.WriteState(writer);
        return stream.ToArray();
    }
    private static BatchedConstraintSolver ScheduleDirectSolver(ContactBody[] bodies, bool legacy)
    {
        var indices = bodies.Select((body, slot) => (body.State.Definition.Id, slot)).ToDictionary(pair => pair.Id, pair => pair.slot);
        var solver = new BatchedConstraintSolver(indices, [], [Floor], BatchedContactSolveMode.SurfaceManifolds);
        solver.SetLegacyFeatureScheduleForProbe(legacy); return solver;
    }
    private static void ScheduleDirectPrepareAndSolve(BatchedConstraintSolver solver, BatchedBodyStore store,
        RigidContact[] contacts, BatchedManifoldContact[]? manifold, JobScheduler scheduler)
    {
        store.Prepare(); solver.Prepare(store, contacts, ScheduleSettings(), S / 64, manifold);
        solver.WarmStart(store); solver.Solve(store, 8, scheduler);
    }
    private static void VerifyScheduleDirect(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("directTransitions");
        try { foreach (var test in ScheduleDirectCases())
        {
            writer.WriteStartObject(); writer.WriteString("transition", test.Name);
            try
            {
                using var scheduler = new JobScheduler(4); var old = ScheduleDirectSolver(test.BeforeBodies, true);
                var current = ScheduleDirectSolver(test.BeforeBodies, false);
                var oldStore = new BatchedBodyStore(test.BeforeBodies); var currentStore = new BatchedBodyStore(test.BeforeBodies);
                ScheduleDirectPrepareAndSolve(old, oldStore, test.BeforeContacts, test.BeforeManifold, scheduler);
                ScheduleDirectPrepareAndSolve(current, currentStore, test.BeforeContacts, test.BeforeManifold, scheduler);
                Require(oldStore.Export().AsSpan().SequenceEqual(currentStore.Export())
                    && ScheduleSolverState(old).AsSpan().SequenceEqual(ScheduleSolverState(current)), "schedule-direct-initial-numerical-and-warm-authority");
                Require(current.ScheduledJobCount > 0 && current.MaximumColorWidth == 32,
                    "schedule-direct-real-width32-job-graph-created");
                // Keep the pre-transition numerical state for a stale-row control. Topology controls use
                // fresh after-stores; the retained graph must resolve this latest store, not its old owner.
                ContactBody[] preceding = currentStore.Export(); byte[] precedingWarm = ScheduleSolverState(current);
                if (!ReferenceEquals(test.BeforeBodies, test.AfterBodies))
                { oldStore = new(test.AfterBodies); currentStore = new(test.AfterBodies); }
                oldStore.Prepare(); currentStore.Prepare();
                old.Prepare(oldStore, test.AfterContacts, ScheduleSettings(), S / 64, test.AfterManifold);
                current.Prepare(currentStore, test.AfterContacts, ScheduleSettings(), S / 64, test.AfterManifold);
                var oldDiagnostics = old.SchedulePreparationDiagnosticsForProbe;
                var currentDiagnostics = current.SchedulePreparationDiagnosticsForProbe;
                Require(currentDiagnostics.Reused == test.Reuse && currentDiagnostics.Rebuilt != test.Reuse
                    && currentDiagnostics.GraphPreservedAtPrepare == test.Reuse,
                    "schedule-direct-complete-signature-reuse-or-rebuild");
                Require(currentDiagnostics.FeatureOnlyChange == test.FeatureOnly
                    && currentDiagnostics.ChangedContactKeys == (test.FeatureOnly ? 32 : 0), "schedule-direct-exact-last-prepare-feature-observation");
                Require(oldDiagnostics.Reused == (test.Reuse && !test.FeatureOnly), "schedule-direct-old-feature-comparison-control");
                old.WarmStart(oldStore); current.WarmStart(currentStore); old.Solve(oldStore, 8, scheduler); current.Solve(currentStore, 8, scheduler);
                byte[] warm = ScheduleSolverState(current);
                Require(oldStore.Export().AsSpan().SequenceEqual(currentStore.Export()) && ScheduleSolverState(old).AsSpan().SequenceEqual(warm),
                    "schedule-direct-latest-store-and-rows-exact-numerical-and-warm-authority");
                Require(old.ColorCount == current.ColorCount && old.MaximumColorWidth == current.MaximumColorWidth
                    && old.NonconflictProofCount == current.NonconflictProofCount && old.ScheduledJobCount == current.ScheduledJobCount,
                    "schedule-direct-color-proof-and-actual-job-count-exact");
                if (test.Name == "latest-numerical-rows")
                {
                    var staleStore = new BatchedBodyStore(preceding); var stale = ScheduleDirectSolver(test.BeforeBodies, false);
                    using (var reader = new BinaryReader(new MemoryStream(precedingWarm))) stale.ReadState(reader);
                    ScheduleDirectPrepareAndSolve(stale, staleStore, test.BeforeContacts, null, scheduler);
                    Require(!staleStore.Export().AsSpan().SequenceEqual(currentStore.Export()), "schedule-direct-retained-graph-actually-reads-changed-numerical-rows");
                    writer.WriteBoolean("staleRowControlProducesDifferentBodyState", true);
                }
                writer.WriteStartObject("legacyLastPrepare"); WriteScheduleDiagnostics(writer, oldDiagnostics); writer.WriteEndObject();
                writer.WriteStartObject("structuralLastPrepare"); WriteScheduleDiagnostics(writer, currentDiagnostics); writer.WriteEndObject();
                writer.WriteNumber("contactCount", current.ContactCount); writer.WriteNumber("rowCount", current.RowCount);
                writer.WriteNumber("colorCount", current.ColorCount); writer.WriteNumber("maximumColorWidth", current.MaximumColorWidth);
                writer.WriteNumber("actualScheduledJobs", current.ScheduledJobCount); writer.WriteNumber("nonconflictProofCount", current.NonconflictProofCount);
                writer.WriteString("completeWarmStateSha256", Hash(warm)); writer.WriteString("status", "passed");
            }
            finally { writer.WriteEndObject(); }
        } }
        finally { writer.WriteEndArray(); }
        writer.WriteString("directScope", "Prepared-contact cache transitions use32 independent surface groups and a real Jobs graph. All numerical bodies and complete warm payload compare old/new. Changed target/arms additionally differ from a stale-row control. These synthetic contact rows isolate ownership/layout invalidation; they are not independent collision geometry quality fixtures.");
    }
    internal static bool VerifyScheduleStages(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        writer.WriteStartObject("directScheduleTransitions");
        try { VerifyScheduleDirect(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject(); writer.WriteStartArray("fixtures");
        foreach (var test in new[] { (Fixture: Make("dense64"), Ticks: 16), (Fixture: ScheduleMixedFixture(), Ticks: 8), (Fixture: Make("ragdoll4"), Ticks: 8) })
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, ScheduleSettings(), 4); writer.WriteNumber("ticks", test.Ticks);
            if (!passed) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-focused-acceptance-failed"); writer.WriteEndObject(); continue; }
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var old = ScheduleWorld(test.Fixture, true); var current = ScheduleWorld(test.Fixture, false);
                byte[] initial = old.Save(); Require(initial.AsSpan().SequenceEqual(current.Save()), "schedule-world-initial-authority");
                var saves = new byte[test.Ticks][]; var statistics = new BatchedSolverStatistics[test.Ticks];
                int oldReused = 0, currentReused = 0, featureOnly = 0, graphRetained = 0, changedKeys = 0;
                var freshPairs = new HashSet<(uint A, uint B)>();
                writer.WriteStartArray("acceptedLastPrepareTicks");
                try { for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); old.StepJobs(scheduler, input); current.StepJobs(scheduler, input);
                    ScheduleCounters(old); ScheduleCounters(current); saves[tick] = old.Save(); statistics[tick] = old.LastStatistics;
                    Require(saves[tick].AsSpan().SequenceEqual(current.Save()) && ScheduleComparable(statistics[tick]) == ScheduleComparable(current.LastStatistics),
                        "schedule-world-every-complete-save-and-all-statistics-except-derived-reuse");
                    var quality = Inspect(test.Fixture, current.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "schedule-world-independent-fresh-quality");
                    if (test.Fixture.Name == "schedule-rotated-mixed-pairs")
                        foreach (var contact in current.Contacts) freshPairs.Add((contact.BodyA, contact.BodyB));
                    var before = old.SchedulePreparationDiagnosticsForProbe; var after = current.SchedulePreparationDiagnosticsForProbe;
                    oldReused += before.Reused ? 1 : 0; currentReused += after.Reused ? 1 : 0; featureOnly += after.FeatureOnlyChange ? 1 : 0;
                    graphRetained += after.GraphPreservedAtPrepare ? 1 : 0; changedKeys += after.ChangedContactKeys;
                    writer.WriteStartObject(); writer.WriteNumber("tick", tick + 1);
                    writer.WriteStartObject("legacy"); WriteScheduleDiagnostics(writer, before); writer.WriteEndObject();
                    writer.WriteStartObject("structural"); WriteScheduleDiagnostics(writer, after); writer.WriteEndObject(); writer.WriteEndObject(); completed++; compared++;
                } }
                finally { writer.WriteEndArray(); }
                if (test.Fixture.Name == "schedule-rotated-mixed-pairs")
                {
                    for (uint pair = 0; pair < 6; pair++) Require(freshPairs.Contains((2 * pair + 1, 2 * pair + 2)), "schedule-all-six-rigidly-rotated-primitive-pairs-reach-fresh-contact");
                    writer.WriteNumber("actualFreshPrimitivePairs", freshPairs.Count);
                }
                if (test.Fixture.Name == "dense64") foreach (int workers in new[] { 1, 2 })
                {
                    using var worker = new JobScheduler(workers); var alternative = ScheduleWorld(test.Fixture, false);
                    for (int tick = 0; tick < 4; tick++)
                    {
                        alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()) && ScheduleComparable(statistics[tick]) == ScheduleComparable(alternative.LastStatistics),
                            "schedule-world-workers1-2-full-save-and-comparable-statistics"); workerCompared++;
                    }
                }
                if (test.Fixture.Name is "dense64" or "schedule-rotated-mixed-pairs")
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); loaded.SetLegacyFeatureScheduleForProbe(false);
                    var fork = loaded.Fork(); fork.SetLegacyFeatureScheduleForProbe(false);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); var input = BodyAccessInput(test.Fixture, tick); loaded.StepJobs(scheduler, input);
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "schedule-world-fork-owner-independent"); fork.StepJobs(scheduler, input);
                        foreach (var owner in new[] { loaded, fork })
                            Require(saves[tick].AsSpan().SequenceEqual(owner.Save()) && ScheduleComparable(statistics[tick]) == ScheduleComparable(owner.LastStatistics),
                                "schedule-world-load-fork-full-suffix-and-comparable-statistics"); suffixCompared += 2;
                    }
                }
                writer.WriteNumber("legacyAcceptedLastPrepareReusedTicks", oldReused); writer.WriteNumber("structuralAcceptedLastPrepareReusedTicks", currentReused);
                writer.WriteNumber("structuralAcceptedLastPrepareFeatureOnlyTicks", featureOnly); writer.WriteNumber("structuralAcceptedLastPrepareGraphPreservedTicks", graphRetained);
                writer.WriteNumber("structuralAcceptedLastPrepareChangedContactKeys", changedKeys);
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves)); writer.WriteString("finalSaveSha256", Hash(current.Save()));
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedCompleteSaves", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure);
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("bothVariantsLateFailureDrainAndRetry");
        if (passed) try { VerifyScheduleFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaves", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("scope", "Only schedule cache invalidation changes: complete ordered constraint ownership/row layout, body identities and dynamic mask remain mandatory. Feature/numerical changes reuse the same stable colors and graph while callbacks read latest rows. Old/new Jobs4 compare complete Save and every statistic except ScheduleReused; Jobs1/2 and Load/Fork short suffix use the same exclusion. No old full math/codec/Surface suite, arithmetic/order/quality change or64Hz certification.");
        writer.WriteString("diagnosticScope", "Observations refer only to each accepted solver owner's last Prepare; owner buffers alternate, so keys compare with that owner's previous Prepare, not necessarily the immediately preceding World Tick. Counts sum the explicitly listed accepted Tick observations, not substeps, failed candidates or all prepares. GraphPreservedAtPrepare does not claim a Solve with changed iteration budget reused that graph. ChangedContactKeys is zero when ownership/layout/body signature fails before key comparison.");
        return passed;
    }

    private static void VerifyScheduleFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 3 * S), new(S / 8, 0, 0)));
        var fixture = chain with { Name = "schedule-late-bounds-chain-and-surface", Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] };
        writer.WriteStartArray("variants");
        try { foreach (bool legacy in new[] { true, false })
        {
            writer.WriteStartObject(); writer.WriteString("scheduleComparison", legacy ? "FeatureKeys" : "OwnershipAndLayout");
            try
            {
                using var scheduler = new JobScheduler(4); var world = ScheduleWorld(fixture, legacy); byte[] held = world.Save(); var statistics = world.LastStatistics;
                string? failure = null; try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
                Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()),
                    "schedule-late-failure-complete-authority-and-statistics-held");
                var attempted = world.CandidateSchedulePreparationDiagnosticsForProbe;
                int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete();
                Require(completed == 1, "schedule-late-failure-worker-drain-and-scheduler-reuse");
                var reference = BatchedRigidWorld.Load(held); reference.SetLegacyFeatureScheduleForProbe(legacy);
                BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)]; world.StepJobs(scheduler, retry); reference.Step(retry);
                Require(world.Save().AsSpan().SequenceEqual(reference.Save()) && ScheduleComparable(world.LastStatistics, true) == ScheduleComparable(reference.LastStatistics, true),
                    "schedule-failed-candidate-discarded-independent-serial-retry-exact");
                ScheduleCounters(world); Require(world.LastStatistics.ScheduledJobCount > 0 && world.LastStatistics.MaximumColorWidth >= 17,
                    "schedule-retry-real-wide-jobs");
                var quality = Inspect(fixture, world.Bodies); Require(Within(quality), "schedule-retry-independent-fresh-quality");
                writer.WriteString("observedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed);
                writer.WriteStartObject("rejectedCandidateLastPrepare"); WriteScheduleDiagnostics(writer, attempted); writer.WriteEndObject();
                writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save())); writer.WriteString("status", "passed");
            }
            finally { writer.WriteEndObject(); }
        } }
        finally { writer.WriteEndArray(); }
        writer.WriteString("retryStatisticsComparison", "Only ScheduleReused and ScheduledJobCount are excluded against independent serial retry. Every failed-step public statistic and complete Save remain held exactly.");
    }

    internal static bool CostScheduleStages(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured);
        writer.WriteNumber("separateProfileTicks", 8); WriteSurfaceSettings(writer, ScheduleSettings(), 4); writer.WriteStartArray("pairedWindows");
        foreach (string name in new[] { "dense64", "ragdoll4" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); string? failure = null;
            try { ScheduleCostWindow(writer, Make(name), false); } catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); string? failure = null;
            try { ScheduleCostWindow(writer, Make(name), true); } catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteString("scope", "No verification gate rerun. One paired window per fixture, alternating legacy/structural first on every Tick, warm16/measure16, naturalGC. All-thread allocation queries surround Step timing; Save/getters/diagnostics/quality/statistics/JSON are outside measured clocks. Opposite comparison serial replay validates every measured physical/proof statistic except ScheduleReused and ScheduledJobCount and exact final complete Save, with fresh quality on every measured Tick. Separate paired warm16/profile8. Listed diagnostics are last accepted Prepare only; no full-Step graph-reuse inference or stable64Hz claim.");
        return passed;
    }
    private static void ScheduleCostWindow(Utf8JsonWriter writer, Fixture fixture, bool profile)
    {
        using var scheduler = new JobScheduler(4); BatchedRigidWorld[] worlds = [ScheduleWorld(fixture, true), ScheduleWorld(fixture, false)];
        var samples = new[] { new List<Sample>(Measured), new List<Sample>(Measured) };
        var statistics = new[] { new List<BatchedSolverStatistics>(Measured), new List<BatchedSolverStatistics>(Measured) };
        var diagnostics = new[] { new List<BatchedSchedulePreparationDiagnostics>(Measured), new List<BatchedSchedulePreparationDiagnostics>(Measured) };
        var phases = new[] { new List<double[]>(8), new List<double[]>(8) }; int measured = profile ? 8 : Measured;
        _ = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp()).TotalMilliseconds;
        for (int tick = 0; tick < Warm; tick++)
        { int first = tick & 1; worlds[first].StepJobs(scheduler, BodyAccessInput(fixture, tick)); worlds[1 - first].StepJobs(scheduler, BodyAccessInput(fixture, tick)); }
        if (profile) foreach (var world in worlds) world.EnablePhaseClockForProbe();
        for (int index = 0; index < measured; index++)
        {
            int tick = Warm + index, first = index & 1;
            for (int order = 0; order < 2; order++)
            {
                int variant = order == 0 ? first : 1 - first; var world = worlds[variant]; var input = BodyAccessInput(fixture, tick);
                long bytes = profile ? 0 : GC.GetTotalAllocatedBytes(true); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2);
                long clock = Stopwatch.GetTimestamp(); world.StepJobs(scheduler, input); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                long allocated = profile ? 0 : GC.GetTotalAllocatedBytes(true) - bytes;
                samples[variant].Add(new(elapsed, allocated, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                if (profile)
                {
                    var phaseClock = world.PhaseClockForProbe!; var row = new double[9]; row[0] = phaseClock.TotalMilliseconds;
                    foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) row[(int)phase + 1] = phaseClock.Milliseconds(phase); phases[variant].Add(row);
                }
            }
            for (int variant = 0; variant < 2; variant++)
            { ScheduleCounters(worlds[variant]); statistics[variant].Add(worlds[variant].LastStatistics); diagnostics[variant].Add(worlds[variant].SchedulePreparationDiagnosticsForProbe); }
        }
        writer.WriteStartArray("variants");
        try { for (int variant = 0; variant < 2; variant++)
        {
            byte[] final = worlds[variant].Save(); var replay = ScheduleWorld(fixture, variant != 0); Quality maximum = default;
            for (int tick = 0; tick < Warm + measured; tick++)
            {
                replay.Step(BodyAccessInput(fixture, tick)); if (tick < Warm) continue;
                var quality = Inspect(fixture, replay.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "schedule-cost-independent-every-measured-quality");
                Require(ScheduleComparable(statistics[variant][tick - Warm], true) == ScheduleComparable(replay.LastStatistics, true),
                    "schedule-cost-opposite-comparison-serial-every-measured-statistic");
            }
            Require(final.AsSpan().SequenceEqual(replay.Save()), "schedule-cost-opposite-comparison-complete-final-save");
            writer.WriteStartObject(); writer.WriteString("scheduleComparison", variant == 0 ? "FeatureKeys" : "OwnershipAndLayout");
            var times = samples[variant].Select(sample => sample.Milliseconds).Order().ToArray();
            writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(times.Length - 1) / 2]);
            writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * times.Length) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
            writer.WriteNumber("untimedMeasuredQualityTicks", measured); WriteQuality(writer, maximum); writer.WriteString("finalSaveSha256", Hash(final));
            if (!profile)
            {
                long allocation = samples[variant].Sum(sample => sample.Bytes); writer.WriteNumber("allThreadAllocatedBytes", allocation);
                writer.WriteNumber("allocatedBytesPerTick", (double)allocation / measured); writer.WriteStartArray("collections");
                writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen0)); writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen1));
                writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen2)); writer.WriteEndArray();
            }
            writer.WriteStartArray("ticks"); for (int index = 0; index < measured; index++)
            {
                var sample = samples[variant][index]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + index + 1); writer.WriteNumberValue(sample.Milliseconds);
                writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteStartArray("measuredStatistics"); foreach (var row in statistics[variant])
            { writer.WriteStartObject(); WriteBudgetStatistics(writer, row); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteNumber("acceptedLastPrepareReusedTicks", diagnostics[variant].Count(row => row.Reused));
            writer.WriteNumber("acceptedLastPrepareRebuiltTicks", diagnostics[variant].Count(row => row.Rebuilt));
            writer.WriteNumber("acceptedLastPrepareFeatureOnlyTicks", diagnostics[variant].Count(row => row.FeatureOnlyChange));
            writer.WriteNumber("acceptedLastPrepareGraphPreservedTicks", diagnostics[variant].Count(row => row.GraphPreservedAtPrepare));
            writer.WriteNumber("acceptedLastPrepareChangedContactKeys", diagnostics[variant].Sum(row => row.ChangedContactKeys));
            writer.WriteStartArray("acceptedLastPrepareTicks"); foreach (var row in diagnostics[variant])
            { writer.WriteStartObject(); WriteScheduleDiagnostics(writer, row); writer.WriteEndObject(); } writer.WriteEndArray();
            if (profile)
            {
                writer.WriteNumber("meanPhaseClockTotalMilliseconds", phases[variant].Average(row => row[0])); writer.WriteStartObject("meanPhaseMilliseconds");
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phases[variant].Average(row => row[(int)phase + 1]));
                writer.WriteEndObject(); writer.WriteStartArray("phaseTicks"); foreach (var row in phases[variant])
                { writer.WriteStartArray(); foreach (double milliseconds in row) writer.WriteNumberValue(milliseconds); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            writer.WriteString("status", "passed"); writer.WriteEndObject();
        } }
        finally { writer.WriteEndArray(); }
        writer.WriteString("executionOrder", "Legacy first on even measured indices; structural first on odd. Warmup alternates identically.");
    }
}
