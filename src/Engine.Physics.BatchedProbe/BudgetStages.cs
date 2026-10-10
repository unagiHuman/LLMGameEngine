using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    // Fixed before the first Build: quality qualification never depends on wall time.
    private sealed record BudgetCell(string Id, int Substeps, int Iterations);
    private sealed record BudgetTrace(Fixture Fixture, int Ticks, byte[] Initial, byte[][] Saves,
        BatchedSolverStatistics[] Statistics, Quality Maximum);
    private sealed record BudgetGate(BudgetCell Cell, bool Passed, bool AssessmentValid, BudgetTrace[] Traces);
    private static BudgetCell[] BudgetCells() =>
    [new("sub4iter8", 4, 8), new("sub4iter4", 4, 4), new("sub4iter2", 4, 2),
        new("sub2iter4", 2, 4), new("sub2iter2", 2, 2), new("sub1iter8", 1, 8), new("sub1iter4", 1, 4)];
    private static string[] BudgetPreference() =>
        ["sub1iter4", "sub2iter2", "sub1iter8", "sub2iter4", "sub4iter2", "sub4iter4", "sub4iter8"];
    private static BatchedSolverSettings BudgetSettings(BudgetCell cell) =>
        SurfaceSettings() with { Substeps = cell.Substeps, VelocityIterations = cell.Iterations };
    private static (Fixture Fixture, int Ticks)[] BudgetCases() =>
    [
        (Make("dense64"), 32), (Make("ragdoll4"), 32), (Make("ball-pendulum"), 32), (Make("hinge-limit"), 32),
        (SurfaceFixture("surface-stack"), 32), (SurfaceFixture("surface-sliding-box"), 32),
        (SurfaceFixture("surface-spinning-box"), 32), (Make("rest-box-min"), 32), (Make("rest-sphere-min"), 32),
        (ManifoldFixture("manifold-mixed-pairs"), 16), (StageCollisionFixture("fast-approach"), 16)
    ];
    private static void WriteBudget(Utf8JsonWriter writer, BudgetCell cell)
    {
        writer.WriteString("id", cell.Id); writer.WriteNumber("substeps", cell.Substeps);
        writer.WriteNumber("velocityIterations", cell.Iterations); writer.WriteNumber("solverSweepsPerTick", cell.Substeps * cell.Iterations);
    }
    private static bool BudgetQualityRejection(Exception error) =>
        error is RigidBodyException rigid && rigid.Code is "BATCHED_CONTACT_RESIDUAL" or "BATCHED_JOINT_RESIDUAL"
        || error is InvalidOperationException && error.Message.StartsWith("budget-quality-", StringComparison.Ordinal);
    private static void BudgetCounters(BatchedRigidWorld world, BudgetCell cell)
    {
        var s = world.LastStatistics;
        Require(s.Substeps == cell.Substeps && s.VelocityIterations == cell.Iterations,
            "budget-actual-selected-substeps-and-iterations");
        Require(s.SolverNarrowphasePasses == cell.Substeps && s.QualityNarrowphasePasses == 1
            && s.NarrowphasePasses == cell.Substeps + 1 && s.BroadphaseBuilds == 2
            && s.ManifoldRefreshes == 0 && s.ManifoldFallbackCount == 0 && s.SpeculativeContactCount == 0,
            "budget-actual-swept-fresh-substep-and-final-work");
        Require(s.ContactManifoldCount >= 0 && s.ContactManifoldCount <= s.ContactCount
            && s.SurfaceFrictionFallbackCount >= 0 && (s.ConstraintCount == 0 || s.NonconflictProofCount > 0),
            "budget-actual-surface-colored-counters");
    }
    private static BatchedSolverStatistics BudgetComparable(BatchedSolverStatistics s, bool restart = false) =>
        restart ? s with { ScheduledJobCount = 0, ScheduleReused = false } : s with { ScheduledJobCount = 0 };
    private static void WriteBudgetStatistics(Utf8JsonWriter writer, BatchedSolverStatistics s)
    {
        WriteSurfaceStatistics(writer, s);
        writer.WriteNumber("bodyCount", s.BodyCount); writer.WriteNumber("substeps", s.Substeps);
        writer.WriteNumber("velocityIterations", s.VelocityIterations);
    }
    private static void BudgetQuality(Fixture fixture, BatchedRigidWorld world, Quality q, int tick)
    {
        Require(Within(q), "budget-quality-fixed-contact-anchor-axis-limit-tick" + (tick + 1));
        if (fixture.Name.StartsWith("rest-", StringComparison.Ordinal))
            Require(q.Contact <= S / 1024, "budget-quality-smallest-support-fixed1-over1024-tick" + (tick + 1));
        if (fixture.Name == "fast-approach")
        {
            var bodies = world.Bodies;
            Require(bodies[0].State.Position.XRaw <= bodies[1].State.Position.XRaw
                && SpherePairGapRaw(bodies[0], bodies[1]) >= -ContactCap - 1,
                "budget-quality-fast-approach-no-cross-and-independent-distance");
        }
    }

    private static BudgetGate BudgetAssess(Utf8JsonWriter writer, BudgetCell cell)
    {
        writer.WriteStartObject(); WriteBudget(writer, cell); writer.WriteStartArray("fixtures");
        bool passed = true, valid = true; var traces = new List<BudgetTrace>();
        foreach (var test in BudgetCases())
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); writer.WriteNumber("plannedTicks", test.Ticks);
            if (test.Fixture.Name == "fast-approach")
            {
                writer.WriteStartArray("initialVelocityRaw"); foreach (var body in test.Fixture.Bodies)
                { writer.WriteStartArray(); writer.WriteNumberValue(body.State.Velocity.XRaw); writer.WriteNumberValue(body.State.Velocity.YRaw); writer.WriteNumberValue(body.State.Velocity.ZRaw); writer.WriteEndArray(); }
                writer.WriteEndArray();
            }
            string? failure = null; bool expectedRejection = false; int completed = 0; Quality maximum = default;
            var qualities = new List<Quality>(test.Ticks); var saves = new List<byte[]>(test.Ticks);
            var statistics = new List<BatchedSolverStatistics>(test.Ticks); byte[]? initial = null;
            int maximumManifolds = 0, maximumFeatures = 0, frictionFallbacks = 0, contactTicks = 0;
            var observedPairs = new HashSet<(uint, uint)>();
            try
            {
                var world = StageWorld(test.Fixture, BudgetSettings(cell)); initial = world.Save();
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    world.Step(BodyAccessInput(test.Fixture, tick)); BudgetCounters(world, cell);
                    var q = Inspect(test.Fixture, world.Bodies); qualities.Add(q); maximum = MergeQuality(maximum, q);
                    BudgetQuality(test.Fixture, world, q, tick); if (q.Contacts > 0) contactTicks++;
                    var s = world.LastStatistics; maximumManifolds = Math.Max(maximumManifolds, s.ContactManifoldCount);
                    maximumFeatures = Math.Max(maximumFeatures, s.ContactCount); frictionFallbacks += s.SurfaceFrictionFallbackCount;
                    if (test.Fixture.Name == "manifold-mixed-pairs")
                        foreach (var contact in world.Contacts) observedPairs.Add((contact.BodyA, contact.BodyB));
                    saves.Add(world.Save()); statistics.Add(s); completed++;
                }
                if (test.Fixture.Name is "dense64" or "surface-stack" or "surface-sliding-box" or "surface-spinning-box" or "rest-box-min")
                    Require(maximumManifolds > 0 && maximumFeatures > maximumManifolds,
                        "budget-quality-real-multiple-normal-features-and-shared-friction-manifolds");
                if (test.Fixture.Name is "surface-sliding-box" or "surface-spinning-box")
                    Require(frictionFallbacks == 0, "budget-quality-targeted-centroid-no-scalar-fallback");
                if (test.Fixture.Name == "rest-sphere-min")
                    Require(contactTicks > 0, "budget-quality-smallest-sphere-actual-support-contact");
                if (test.Fixture.Name == "hinge-limit")
                    Require(maximum.AbsoluteHingeAngle >= S / 8 - JointCap,
                        "budget-quality-hinge-limit-actually-exercised");
                if (test.Fixture.Name == "surface-sliding-box")
                {
                    var start = test.Fixture.Bodies[0].State.Velocity; var end = world.Bodies[0].State.Velocity;
                    Require((BigInteger)end.XRaw * end.XRaw + (BigInteger)end.ZRaw * end.ZRaw
                        < (BigInteger)start.XRaw * start.XRaw + (BigInteger)start.ZRaw * start.ZRaw,
                        "budget-quality-sliding-horizontal-speed-dissipates");
                }
                if (test.Fixture.Name == "surface-spinning-box")
                    Require(BigInteger.Abs(world.Bodies[0].State.AngularMomentum.YRaw)
                        < BigInteger.Abs(test.Fixture.Bodies[0].State.AngularMomentum.YRaw), "budget-quality-twist-dissipates");
                if (test.Fixture.Name == "manifold-mixed-pairs")
                    for (uint pair = 0; pair < 6; pair++) Require(observedPairs.Contains((2 * pair + 1, 2 * pair + 2)),
                        "budget-quality-all-six-primitive-pairs-actually-contact");
                if (test.Fixture.Name == "fast-approach") Require(contactTicks > 0, "budget-quality-fast-approach-actual-hit");
                traces.Add(new(test.Fixture, test.Ticks, initial, saves.ToArray(), statistics.ToArray(), maximum));
            }
            catch (Exception error)
            {
                passed = false; expectedRejection = BudgetQualityRejection(error); valid &= expectedRejection; failure = Error(error);
            }
            writer.WriteString("status", failure is null ? "quality-qualified" : expectedRejection ? "rejected-candidate" : "failed");
            writer.WriteString("failure", failure); writer.WriteNumber("completedTicks", completed);
            if (failure is not null) writer.WriteNumber("failureTick", Math.Min(completed + 1, test.Ticks));
            writer.WriteNumber("freshQualityTicks", qualities.Count); writer.WriteNumber("freshContactTicks", contactTicks);
            if (test.Fixture.Name == "fast-approach") writer.WriteBoolean("allCompletedTicksCheckedNoCrossAndDistance", completed > 0);
            writer.WriteNumber("maximumContactManifolds", maximumManifolds); writer.WriteNumber("maximumFeatureNormalRows", maximumFeatures);
            writer.WriteNumber("totalSurfaceFrictionFallbacks", frictionFallbacks); WriteQuality(writer, maximum);
            writer.WriteStartArray("qualityRawByTick"); foreach (var q in qualities)
            { writer.WriteStartArray(); writer.WriteNumberValue(q.Contact); writer.WriteNumberValue(q.Anchor); writer.WriteNumberValue(q.Axis); writer.WriteNumberValue(q.Limit); writer.WriteNumberValue(q.Contacts); writer.WriteEndArray(); }
            writer.WriteEndArray();
            if (initial is not null) writer.WriteString("initialAndCompletedSaveTraceSha256", StageDigest(initial, saves));
            if (saves.Count > 0) writer.WriteString("finalCompletedSaveSha256", Hash(saves[^1]));
            if (statistics.Count > 0) { writer.WriteStartObject("lastCompletedStatistics"); WriteBudgetStatistics(writer, statistics[^1]); writer.WriteEndObject(); }
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("status", passed ? "quality-qualified" : valid ? "rejected-candidate" : "failed");
        writer.WriteBoolean("assessmentValid", valid); writer.WriteEndObject();
        return new(cell, passed, valid, passed ? traces.ToArray() : []);
    }

    private static bool BudgetEnergy(Utf8JsonWriter writer, BudgetCell cell, out bool valid)
    {
        writer.WriteStartObject(); WriteBudget(writer, cell); writer.WriteStartArray("fixtures"); bool passed = true; valid = true;
        foreach (string name in new[] { "rest-box-min", "rest-sphere-min", "ragdoll1-no-input" })
        {
            var fixture = SurfaceFixture(name); long cap = name == "ragdoll1-no-input" ? ManifoldRagdollEnergyGrowthCapRaw : RestEnergyGrowthCapRaw;
            writer.WriteStartObject(); StageFixtureFields(writer, fixture); writer.WriteNumber("plannedTicks", 64); writer.WriteNumber("energyGrowthCapRaw", cap);
            string? failure = null; bool expectedRejection = false; int completed = 0; Quality maximum = default; BigInteger maximumGrowth = 0;
            var energy = new List<BigInteger>(64); byte[]? final = null;
            try
            {
                var world = StageWorld(fixture, BudgetSettings(cell)); BigInteger initial = ManifoldEnergyRaw(fixture, fixture.Bodies);
                for (int tick = 0; tick < 64; tick++)
                {
                    world.Step(); BudgetCounters(world, cell); var bodies = world.Bodies; var q = Inspect(fixture, bodies);
                    maximum = MergeQuality(maximum, q); BudgetQuality(fixture, world, q, tick);
                    BigInteger growth = ManifoldEnergyRaw(fixture, bodies) - initial; energy.Add(growth); maximumGrowth = BigInteger.Max(maximumGrowth, growth);
                    Require(growth <= cap, "budget-quality-no-input-fixed-energy-growth-tick" + (tick + 1)); completed++;
                }
                if (name == "rest-sphere-min")
                    Require(maximum.Contacts > 0, "budget-quality-energy-sphere-actual-support-contact");
                final = world.Save();
            }
            catch (Exception error) { passed = false; expectedRejection = BudgetQualityRejection(error); valid &= expectedRejection; failure = Error(error); }
            writer.WriteNumber("completedTicks", completed); if (failure is not null) writer.WriteNumber("failureTick", Math.Min(completed + 1, 64));
            writer.WriteString("maximumEnergyGrowthRaw", maximumGrowth.ToString()); WriteQuality(writer, maximum);
            writer.WriteStartArray("energyGrowthRawByTick"); foreach (var growth in energy) writer.WriteStringValue(growth.ToString()); writer.WriteEndArray();
            if (final is not null) writer.WriteString("finalSaveSha256", Hash(final));
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "quality-qualified" : expectedRejection ? "rejected-candidate" : "failed"); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("status", passed ? "quality-qualified" : valid ? "rejected-candidate" : "failed"); writer.WriteEndObject(); return passed;
    }

    internal static bool VerifyBudgetStages(Utf8JsonWriter writer)
    {
        writer.WriteNumber("primaryFixtureTicks", 32); writer.WriteNumber("mixedAndApproachFixtureTicks", 16);
        writer.WriteNumber("supportContactCapRaw", S / 1024); writer.WriteNumber("supportEnergyGrowthCapRaw", RestEnergyGrowthCapRaw);
        writer.WriteNumber("ragdollEnergyGrowthCapRaw", ManifoldRagdollEnergyGrowthCapRaw);
        writer.WriteStartArray("fixedSelectionPreference"); foreach (string id in BudgetPreference()) writer.WriteStringValue(id); writer.WriteEndArray();
        writer.WriteString("selectionRule", "First fixed-preference quality-qualified budget also passing64Tick no-input support/energy. Prefer fewer repeated preparation phases at equal solver sweep counts. No wall-clock, runtime or worker dependent selection.");
        var gates = new List<BudgetGate>(); writer.WriteStartArray("candidateGates");
        foreach (var cell in BudgetCells()) gates.Add(BudgetAssess(writer, cell)); writer.WriteEndArray();
        bool passed = gates.All(gate => gate.AssessmentValid) && gates[0].Passed;
        var energyOutcomes = new Dictionary<string, bool>(StringComparer.Ordinal);
        BudgetGate? selected = null; writer.WriteStartArray("energyQualification");
        if (gates[0].Passed)
        {
            bool baselineEnergy = BudgetEnergy(writer, gates[0].Cell, out bool valid); passed &= baselineEnergy && valid;
            energyOutcomes.Add(gates[0].Cell.Id, baselineEnergy);
            if (passed) foreach (string id in BudgetPreference())
            {
                var gate = gates.Single(gate => gate.Cell.Id == id); if (!gate.Passed) continue;
                if (id == "sub4iter8") { selected = gate; break; }
                bool energyPassed = BudgetEnergy(writer, gate.Cell, out valid); passed &= valid; energyOutcomes.Add(id, energyPassed);
                if (energyPassed) { selected = gate; break; }
                if (!valid) break;
            }
        }
        writer.WriteEndArray(); passed &= selected is not null;
        writer.WriteStartArray("candidateQualificationSummary"); foreach (var gate in gates)
        {
            writer.WriteStartObject(); WriteBudget(writer, gate.Cell); writer.WriteBoolean("primaryGatePassed", gate.Passed);
            writer.WriteString("energyStatus", energyOutcomes.TryGetValue(gate.Cell.Id, out bool energyPassed)
                ? energyPassed ? "quality-qualified" : "rejected-candidate" : "not-run");
            writer.WriteString("status", !gate.AssessmentValid ? "failed" : !gate.Passed ? "rejected-candidate"
                : energyOutcomes.TryGetValue(gate.Cell.Id, out energyPassed) ? energyPassed ? "quality-qualified" : "rejected-candidate"
                : "primary-only-energy-not-run");
            writer.WriteBoolean("selected", selected?.Cell.Id == gate.Cell.Id); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartObject("selectedBudget"); if (selected is not null) WriteBudget(writer, selected.Cell); writer.WriteString("status", selected is null ? "not-selected" : "quality-qualified"); writer.WriteEndObject();
        int jobs4 = 0, alternativeWorkers = 0, restartSteps = 0; writer.WriteStartArray("selectedDeterminism");
        if (passed && selected is not null) foreach (var trace in selected.Traces)
        {
            writer.WriteStartObject(); writer.WriteString("fixture", trace.Fixture.Name); string? failure = null; int completed = 0;
            try
            {
                using var scheduler = new JobScheduler(4); var world = StageWorld(trace.Fixture, BudgetSettings(selected.Cell));
                Require(trace.Initial.AsSpan().SequenceEqual(world.Save()), "budget-selected-initial-full-save");
                for (int tick = 0; tick < trace.Ticks; tick++)
                {
                    world.StepJobs(scheduler, BodyAccessInput(trace.Fixture, tick)); BudgetCounters(world, selected.Cell);
                    Require(trace.Saves[tick].AsSpan().SequenceEqual(world.Save())
                        && BudgetComparable(trace.Statistics[tick]) == BudgetComparable(world.LastStatistics),
                        "budget-selected-serial-jobs4-full-save-and-all-comparable-statistics-tick" + (tick + 1)); completed++; jobs4++;
                }
                if (trace.Fixture.Name is "dense64" or "ragdoll4")
                {
                    foreach (int workers in new[] { 1, 2 })
                    {
                        using var worker = new JobScheduler(workers); var alternative = StageWorld(trace.Fixture, BudgetSettings(selected.Cell));
                        for (int tick = 0; tick < 8; tick++)
                        {
                            alternative.StepJobs(worker, BodyAccessInput(trace.Fixture, tick));
                            Require(trace.Saves[tick].AsSpan().SequenceEqual(alternative.Save())
                                && BudgetComparable(trace.Statistics[tick]) == BudgetComparable(alternative.LastStatistics),
                                "budget-selected-workers1-2-full-save-and-comparable-statistics"); alternativeWorkers++;
                        }
                    }
                    int prefix = trace.Ticks - 8; byte[] held = trace.Saves[prefix - 1]; var loaded = BatchedRigidWorld.Load(held);
                    var fork = loaded.Fork(); var serialFork = loaded.Fork();
                    Require(held.AsSpan().SequenceEqual(loaded.Save()) && held.AsSpan().SequenceEqual(fork.Save())
                        && held.AsSpan().SequenceEqual(serialFork.Save()), "budget-selected-load-two-forks-full-authority");
                    for (int tick = prefix; tick < trace.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(), heldSerial = serialFork.Save(); var input = BodyAccessInput(trace.Fixture, tick);
                        loaded.StepJobs(scheduler, input);
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()) && heldSerial.AsSpan().SequenceEqual(serialFork.Save()), "budget-selected-fork-owners-independent");
                        fork.StepJobs(scheduler, input); serialFork.Step(input);
                        foreach (var owner in new[] { loaded, fork, serialFork })
                        {
                            Require(trace.Saves[tick].AsSpan().SequenceEqual(owner.Save())
                                && BudgetComparable(trace.Statistics[tick], true) == BudgetComparable(owner.LastStatistics, true),
                                "budget-selected-load-fork-full-suffix-and-comparable-statistics"); restartSteps++;
                        }
                    }
                }
                writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteString("completeTickSaveTraceSha256", StageDigest(trace.Initial, trace.Saves));
                writer.WriteStartObject("lastStatistics"); WriteBudgetStatistics(writer, world.LastStatistics); writer.WriteEndObject();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("exactSerialJobs4ComparedTicks", completed); writer.WriteString("failure", failure);
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteNumber("exactSerialJobs4ComparedTicks", jobs4); writer.WriteNumber("additionalWorkerComparedTicks", alternativeWorkers);
        writer.WriteNumber("loadForkSuffixSteps", restartSteps);
        writer.WriteStartObject("selectedLateFailureDrainAndRetry");
        if (passed && selected is not null)
        {
            try { VerifyBudgetFailure(writer, selected.Cell); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        }
        else { writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-selected-acceptance-failed"); }
        writer.WriteEndObject();
        writer.WriteString("statisticsComparison", "All fields compare. Only ScheduledJobCount is excluded for serial versus Jobs. Load/Fork additionally excludes ScheduleReused because derived color graphs start cold; complete Save, all physical counts, proof counts and budgets still compare.");
        writer.WriteString("scope", "Budget assessment of existing SurfaceManifolds/SweptPairs/LocalBlocks/Colored Q32 solver; no engine default, arithmetic, softness or bound change. Rejected lower budgets are expected evidence, not a passing trajectory. Baseline must pass every gate and64Tick support/ragdoll energy; selected budget additionally passes all fresh-quality gates, energy, same-budget complete Save determinism/restart and late-bound failure authority/drain/retry. Fast approach is the existing1m/s sphere fixture, not32m/s CCD certification. No old math/codec suite, general CCD, long-term, host64Hz or512ragdoll certification.");
        return passed;
    }

    private static void VerifyBudgetFailure(Utf8JsonWriter writer, BudgetCell cell)
    {
        WriteBudget(writer, cell); var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8),
            new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            new(0, S / 8 - S / 1024, 3 * S), new(S / 8, 0, 0)));
        var fixture = chain with { Name = "budget-late-bounds-chain-and-surface", Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] };
        var world = StageWorld(fixture, BudgetSettings(cell)); byte[] held = world.Save(); var statistics = world.LastStatistics;
        Require(world.Contacts.Length > 1, "budget-failure-initial-multiple-contact-features");
        using var scheduler = new JobScheduler(4); string? failure = null;
        try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
        Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics
            && held.AsSpan().SequenceEqual(world.Save()), "budget-late-failure-complete-authority-and-statistics-held");
        int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed));
        scheduler.Schedule(graph).Complete(); Require(completed == 1, "budget-failed-worker-drain-and-scheduler-reuse");
        var reference = BatchedRigidWorld.Load(held); BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)];
        world.StepJobs(scheduler, retry); reference.Step(retry); BudgetCounters(world, cell); BudgetCounters(reference, cell);
        Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "budget-failed-candidate-discarded-and-independent-serial-retry-full-save");
        Require(BudgetComparable(world.LastStatistics, true) == BudgetComparable(reference.LastStatistics, true),
            "budget-failed-candidate-retry-all-comparable-statistics");
        Require(world.LastStatistics.MaximumColorWidth >= 17 && world.LastStatistics.ScheduledJobCount > 0
            && world.LastStatistics.ContactManifoldCount > 0, "budget-retry-real-wide-jobs-and-surface-manifold");
        var quality = Inspect(fixture, world.Bodies); BudgetQuality(fixture, world, quality, 0); WriteQuality(writer, quality);
        writer.WriteString("observedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed);
        writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save()));
        writer.WriteStartObject("retryStatistics"); WriteBudgetStatistics(writer, world.LastStatistics); writer.WriteEndObject();
        writer.WriteString("statisticsComparison", "Complete retry physical/proof counts compare with the independently loaded serial reference; ScheduledJobCount and ScheduleReused are derived execution history and are excluded. All failed-step public statistics and complete Save remain exactly held.");
    }

    private static BudgetCell BudgetSelectedFromVerify(string outputDirectory, out string verifyHash)
    {
        string path = Path.Combine(Path.GetDirectoryName(outputDirectory)!, "verify", "report.json"); byte[] bytes = File.ReadAllBytes(path);
        using var document = JsonDocument.Parse(bytes); var root = document.RootElement;
        Require(root.GetProperty("case").GetString() == "budget-verify" && root.GetProperty("status").GetString() == "passed", "budget-cost-requires-passed-focused-verification");
        var selected = root.GetProperty("selectedBudget"); string id = selected.GetProperty("id").GetString()!;
        var cell = BudgetCells().Single(cell => cell.Id == id);
        Require(selected.GetProperty("status").GetString() == "quality-qualified" && selected.GetProperty("substeps").GetInt32() == cell.Substeps
            && selected.GetProperty("velocityIterations").GetInt32() == cell.Iterations, "budget-cost-verified-fixed-budget-selection");
        verifyHash = Convert.ToHexStringLower(SHA256.HashData(bytes)); return cell;
    }

    internal static bool CostBudgetStages(Utf8JsonWriter writer, string outputDirectory)
    {
        var selected = BudgetSelectedFromVerify(outputDirectory, out string verifyHash); var baseline = BudgetCells()[0];
        writer.WriteString("passedVerifyReportSha256", verifyHash); writer.WriteStartObject("selectedBudget"); WriteBudget(writer, selected); writer.WriteEndObject();
        writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteNumber("separateProfileTicks", 8);
        bool passed = true; writer.WriteStartArray("pairedWindows");
        foreach (string name in new[] { "dense64", "ragdoll4" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); string? failure = null;
            try { BudgetCostWindow(writer, Make(name), baseline, selected, false); }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); string? failure = null;
            try { BudgetCostWindow(writer, Make(name), baseline, selected, true); }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteString("scope", "One paired fixed-input window per fixture: alternating baseline/selected first execution on every Tick, warm16/measure16, naturalGC with no forced collection and clocks disabled. All-thread allocation queries precede and follow each Step clock; no Save/getter/quality/hash/JSON inside measured clocks. Same-budget untimed opposite serial replay compares every measured statistic except actual job count and exact final Save, with independent fresh quality each measured Tick. Baseline/selected may have different Q32 trajectories; no cross-budget state equality. Separate paired warm16/profile8 includes its own exact replay. No timing-based budget selection, repeated-until-good measurement, stable64Hz or host certification.");
        return passed;
    }

    private static void BudgetCostWindow(Utf8JsonWriter writer, Fixture fixture, BudgetCell baseline, BudgetCell selected, bool profile)
    {
        using var scheduler = new JobScheduler(4); BudgetCell[] cells = [baseline, selected];
        BatchedRigidWorld[] worlds = [StageWorld(fixture, BudgetSettings(baseline)), StageWorld(fixture, BudgetSettings(selected))];
        var samples = new[] { new List<Sample>(Measured), new List<Sample>(Measured) };
        var statistics = new[] { new List<BatchedSolverStatistics>(Measured), new List<BatchedSolverStatistics>(Measured) };
        var phases = new[] { new List<double[]>(8), new List<double[]>(8) }; int measured = profile ? 8 : Measured;
        _ = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp()).TotalMilliseconds;
        for (int tick = 0; tick < Warm; tick++)
        {
            int first = tick & 1; worlds[first].StepJobs(scheduler, BodyAccessInput(fixture, tick));
            worlds[1 - first].StepJobs(scheduler, BodyAccessInput(fixture, tick));
        }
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
            for (int variant = 0; variant < 2; variant++) { BudgetCounters(worlds[variant], cells[variant]); statistics[variant].Add(worlds[variant].LastStatistics); }
        }
        writer.WriteStartArray("variants");
        try { for (int variant = 0; variant < 2; variant++)
        {
            byte[] final = worlds[variant].Save(); var replay = StageWorld(fixture, BudgetSettings(cells[variant])); Quality maximum = default;
            for (int tick = 0; tick < Warm + measured; tick++)
            {
                replay.Step(BodyAccessInput(fixture, tick)); if (tick < Warm) continue;
                BudgetCounters(replay, cells[variant]); var quality = Inspect(fixture, replay.Bodies); maximum = MergeQuality(maximum, quality);
                BudgetQuality(fixture, replay, quality, tick);
                Require(BudgetComparable(statistics[variant][tick - Warm]) == BudgetComparable(replay.LastStatistics),
                    "budget-cost-same-budget-every-measured-statistic-independent-replay");
            }
            Require(final.AsSpan().SequenceEqual(replay.Save()), "budget-cost-same-budget-independent-replay-complete-final-save");
            writer.WriteStartObject(); writer.WriteString("role", variant == 0 ? "baseline" : "selected"); WriteBudget(writer, cells[variant]);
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
                var sample = samples[variant][index]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + index + 1);
                writer.WriteNumberValue(sample.Milliseconds); writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0);
                writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteStartArray("measuredStatistics"); foreach (var s in statistics[variant])
            { writer.WriteStartObject(); WriteBudgetStatistics(writer, s); writer.WriteEndObject(); } writer.WriteEndArray();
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
        writer.WriteString("executionOrder", "baseline first on even measured indices; selected first on odd; warmup alternates identically");
    }
}
