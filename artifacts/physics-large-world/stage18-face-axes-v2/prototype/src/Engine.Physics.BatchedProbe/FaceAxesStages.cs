using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record FaceAxesCase(Fixture Fixture, BatchedSolverSettings Settings, int Ticks);
    private static string FaceAxesName(bool legacy) => legacy ? "LegacyPerSideNormalize" : "ReuseSatAxes";
    private static BatchedRigidWorld FaceAxesWorld(FaceAxesCase test, bool legacy)
    {
        var world = StageWorld(test.Fixture, test.Settings); world.SetLegacyFaceAxisNormalizationForProbe(legacy); return world;
    }
    private static void RequireFaceAxesRoute(BatchedRigidWorld old, BatchedRigidWorld current)
    {
        var a = old.BoxFaceAxisDiagnosticsForProbe; var b = current.BoxFaceAxisDiagnosticsForProbe;
        Require(a.Reused == 0 && b.LegacyNormalized == 0 && a.LegacyNormalized == b.Reused,
            "face-axes-matched-attempted-step-routing");
    }
    private static void WriteFaceAxesCounters(Utf8JsonWriter writer, BatchedRigidWorld world)
    {
        var count = world.BoxFaceAxisDiagnosticsForProbe;
        writer.WriteNumber("attemptedStepFaceAxisReuses", count.Reused);
        writer.WriteNumber("attemptedStepLegacyFaceAxisNormalizations", count.LegacyNormalized);
    }

    private static void VerifyFaceAxesKernel(Utf8JsonWriter writer)
    {
        var old = new RigidCollision.BoxWorkspace { LegacyFaceAxisNormalization = true };
        var current = new RigidCollision.BoxWorkspace(); var aOutput = new RigidContact[4]; var bOutput = new RigidContact[4];
        int calls = 0, oracleCalls = 0, facesA = 0, facesB = 0, edge = 0, empty = 0, fourPoints = 0;
        long legacySides = 0, reusedSides = 0;
        using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(ulong number) { Span<byte> bytes = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(bytes, number); trace.AppendData(bytes); }
        void Contacts(ReadOnlySpan<RigidContact> contacts)
        {
            Append((ulong)contacts.Length);
            foreach (var c in contacts)
            {
                Append(c.BodyA); Append(c.BodyB); Append(c.FeatureId); Append(c.ChildA); Append(c.ChildB);
                Append(unchecked((ulong)c.Point.XRaw)); Append(unchecked((ulong)c.Point.YRaw)); Append(unchecked((ulong)c.Point.ZRaw));
                Append(unchecked((ulong)c.Normal.XRaw)); Append(unchecked((ulong)c.Normal.YRaw)); Append(unchecked((ulong)c.Normal.ZRaw)); Append((ulong)c.PenetrationRaw);
            }
        }
        FreeRigidBody Body(uint id, PhysicsVector3 half, PhysicsVector3 p, PhysicsQuaternion q) =>
            new(new(id, RigidShape.Box, S, half), p, default, q, default);
        int Pair(string name, FreeRigidBody a, FreeRigidBody b, long margin = RigidCollision.ContactMarginRaw, int reference = 0)
        {
            var pa = RigidCollision.PrepareBoxUnchecked(a); var pb = RigidCollision.PrepareBoxUnchecked(b);
            int na = RigidCollision.BetweenPreparedBoxes(pa, pb, old, aOutput, margin);
            int nb = RigidCollision.BetweenPreparedBoxes(pa, pb, current, bOutput, margin);
            var oracle = margin == RigidCollision.ContactMarginRaw ? RigidCollision.Between(a, b) : RigidCollision.BetweenUnchecked(a, b, margin);
            Require(na == nb && aOutput.AsSpan(0, na).SequenceEqual(bOutput.AsSpan(0, nb)) && oracle.AsSpan().SequenceEqual(bOutput.AsSpan(0, nb)),
                "face-axes-all-contact-fields-independent-oracle-" + name);
            Require(old.FaceAxisReuseCountForProbe == 0 && current.FaceAxisLegacyNormalizationCountForProbe == 0
                && old.FaceAxisLegacyNormalizationCountForProbe == current.FaceAxisReuseCountForProbe
                && old.LastFaceReferenceForProbe == current.LastFaceReferenceForProbe, "face-axes-direct-matched-routing-" + name);
            if (reference != 0) Require(current.LastFaceReferenceForProbe == reference && nb > 0, "face-axes-real-reference-" + name);
            if (current.LastFaceReferenceForProbe == 1) facesA++; else if (current.LastFaceReferenceForProbe == 2) facesB++;
            edge += oracle.Count(c => c.FeatureId >> 56 == 4); if (nb == 0) empty++; if (nb == 4) fourPoints++;
            legacySides += old.FaceAxisLegacyNormalizationCountForProbe; reusedSides += current.FaceAxisReuseCountForProbe;
            calls++; oracleCalls++; Contacts(oracle); return nb;
        }
        var half = new PhysicsVector3(S / 8, S / 8, S / 8); var identity = PhysicsQuaternion.Identity;
        var plain = Body(1, half, default, identity); var touching = Body(2, half, new(S / 4, 0, 0), identity);
        Require(Pair("axis-tie-four", plain, touching, reference: 1) == 4, "face-axes-tie-four-point-manifold");
        Pair("clip-offset", plain, touching with { Position = new(S / 4 - S / 1024, S / 16, -S / 32) }, reference: 1);
        var z = BulkBoxRotation(0, 0, S / 3, S);
        var broad = Body(1, new(S / 2, S / 2, S / 2), default, identity);
        // The public raw-body oracle requires each half extent >= S/8.
        var thin = Body(2, new(S / 8, S, 3 * S / 4), z.Rotate(new(79 * S / 100, 0, 0)), z);
        Pair("reference-b", broad, thin, reference: 2);
        Pair("canonical-id-swap-reference-a", broad with { Definition = broad.Definition with { Id = 2 } },
            thin with { Definition = thin.Definition with { Id = 1 } }, reference: 1);
        Pair("reversed-argument-order", thin, broad, reference: 2);
        var general = BulkBoxRotation(7 * S / 10, S / 5, -S / 10, S / 2);
        Pair("general-3d-signed-axes", Body(1, half, default, general), Body(2, half, general.Rotate(new(-S / 4 + S / 1024, S / 32, S / 16)), general));
        var turn = BulkBoxRotation(0, S, 0, 0);
        Pair("negative-canonical-axis", Body(1, half, default, turn), Body(2, half, turn.Rotate(new(S / 4 - S / 4096, 0, 0)), turn), reference: 1);
        var skew = BulkBoxRotation(S / 5, -S / 3, S / 7, S);
        // Fixed edge fixture from ContactSuite: this unaffected branch must
        // clear per-call face diagnostics after the preceding face queries.
        var edgeRotation = BulkBoxRotation(-3_781_616_652, -1_566_396_905, -1_201_938_619, 497_859_277);
        var slender = new PhysicsVector3(2 * S, S / 8, S / 8);
        Require(Pair("edge-no-op", Body(1, slender, default, identity),
            Body(2, slender, new(0, -1_025_078_386, 1_025_078_386), edgeRotation)) == 1
            && bOutput[0].FeatureId >> 56 == 4 && current.LastFaceReferenceForProbe == 0
            && current.FaceAxisReuseCountForProbe == 0, "face-axes-real-edge-no-op-clears-per-call-diagnostics");
        foreach (var boundary in new[] { (Gap: 64L, Margin: 64L, Count: 4), (Gap: 65L, Margin: 64L, Count: 0),
            (Gap: 65L, Margin: 65L, Count: 4), (Gap: 66L, Margin: 65L, Count: 0) })
            Require(Pair("raw-margin-" + boundary.Gap + "-" + boundary.Margin, plain,
                touching with { Position = new(S / 4 + boundary.Gap, 0, 0) }, boundary.Margin) == boundary.Count, "face-axes-64-65-boundary");
        for (int mode = 0; mode < 4; mode++)
        {
            var geometry = RigidGeometry.Box(new(3 * S / 8, S / 8, S / 4));
            var a = RigidShapeMassProperties.CreateBody(9, 2 * S, geometry, new(0, S, 0), orientation: z);
            var b = RigidShapeMassProperties.CreateBody(3, 3 * S, geometry, new(S / 8, S + S / 8, S / 8), orientation: skew);
            if ((mode & 1) != 0) a = a with { Geometry = null }; if ((mode & 2) != 0) b = b with { Geometry = null };
            var oracle = RigidShapeCollision.BetweenOverlappingRoots(a, b);
            int count = Pair("raw-geometry-adapter-" + mode, BulkBoxLegacy(a), BulkBoxLegacy(b));
            Require(oracle.AsSpan().SequenceEqual(bOutput.AsSpan(0, count)), "face-axes-shape-root-adapter-all-fields");
        }
        Require(Pair("reused-empty", plain, touching with { Position = new(2 * S, 0, 0) }) == 0
            && current.FaceAxisReuseCountForProbe == 0 && current.LastFaceReferenceForProbe == 0, "face-axes-early-reject-resets-diagnostics");
        var plane = new RigidPlane(Floor, PhysicsVector3.UnitY, 0); var preparedPlain = RigidCollision.PrepareBoxUnchecked(plain);
        var planeOracle = RigidCollision.AgainstPlane(plain, plane);
        int oldPlane = RigidCollision.AgainstPlanePreparedBox(preparedPlain, plane, old, aOutput);
        int newPlane = RigidCollision.AgainstPlanePreparedBox(preparedPlain, plane, current, bOutput);
        Require(oldPlane == newPlane && aOutput.AsSpan(0, oldPlane).SequenceEqual(bOutput.AsSpan(0, newPlane))
            && planeOracle.AsSpan().SequenceEqual(bOutput.AsSpan(0, newPlane)), "face-axes-unaffected-plane-complete-contact-fields");
        Contacts(planeOracle);
        Require(Pair("reused-face-after-empty", touching, plain, reference: 1) == 4, "face-axes-four-after-zero-and-reversed-id");
        Require(facesA > 0 && facesB > 0 && edge > 0 && fourPoints > 0 && empty > 0 && legacySides > 0 && legacySides == reusedSides,
            "face-axes-targeted-face-reference-boundary-work-observed");
        writer.WriteNumber("representativePairCalls", calls); writer.WriteNumber("independentOraclePairCalls", oracleCalls);
        writer.WriteNumber("independentOraclePlaneCalls", 1);
        writer.WriteNumber("referenceAFaceCalls", facesA); writer.WriteNumber("referenceBFaceCalls", facesB); writer.WriteNumber("edgeFeatures", edge);
        writer.WriteNumber("emptyCalls", empty); writer.WriteNumber("fourPointCalls", fourPoints); writer.WriteNumber("legacyExecutedClipSides", legacySides); writer.WriteNumber("reusedExecutedClipSides", reusedSides);
        writer.WriteString("completeContactTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset()));
    }

    private static bool VerifyFaceAxes(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        writer.WriteStartObject("kernelDifferential");
        try { VerifyFaceAxesKernel(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject(); writer.WriteStartArray("fixtures");
        FaceAxesCase[] tests = [new(Make("dense64"), SurfaceSettings(), 16), new(BulkBoxMixedFixture(), SurfaceSettings(), 8),
            new(Make("ragdoll4"), SurfaceSettings(), 8), new(ManifoldFixture("manifold-rotation-fallback"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 1),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 4)];
        if (passed) foreach (var test in tests)
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, test.Settings, 4); writer.WriteNumber("ticks", test.Ticks);
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var old = FaceAxesWorld(test, true); var current = FaceAxesWorld(test, false);
                byte[] initial = old.Save(); Require(initial.AsSpan().SequenceEqual(current.Save()), "face-axes-initial-authority");
                var saves = new byte[test.Ticks][]; var statistics = new BatchedSolverStatistics[test.Ticks]; int fallbacks = 0, maxJobs = 0; long reused = 0, normalized = 0;
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); old.StepJobs(scheduler, input); current.StepJobs(scheduler, input);
                    saves[tick] = old.Save(); statistics[tick] = old.LastStatistics;
                    Require(saves[tick].AsSpan().SequenceEqual(current.Save()) && statistics[tick] == current.LastStatistics, "face-axes-full-save-and-every-statistic-tick" + (tick + 1));
                    RequireFaceAxesRoute(old, current); SurfaceCounters(current);
                    normalized += old.BoxFaceAxisDiagnosticsForProbe.LegacyNormalized; reused += current.BoxFaceAxisDiagnosticsForProbe.Reused;
                    var quality = Inspect(test.Fixture, current.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "face-axes-independent-fresh-quality");
                    fallbacks += statistics[tick].ManifoldFallbackCount; maxJobs = Math.Max(maxJobs, statistics[tick].ScheduledJobCount); completed++; compared++;
                }
                if (test.Fixture.Name is "dense64" or "bulk-box-rotated-raw-geometry") Require(reused > 0 && normalized > 0, "face-axes-real-box-face-work-exercised");
                if (test.Fixture.Name is "surface-sliding-box" or "manifold-rotation-fallback") Require(reused == 0 && normalized == 0, "face-axes-plane-only-negative-control");
                if (test.Fixture.Name == "manifold-rotation-fallback") Require(fallbacks == 1, "face-axes-real-speculative-reset-retry");
                foreach (var body in test.Fixture.Bodies.Where(body => body.IsStatic))
                    Require(old.Bodies.Single(b => b.State.Definition.Id == body.State.Definition.Id) == body && current.Bodies.Single(b => b.State.Definition.Id == body.State.Definition.Id) == body, "face-axes-static-body-held");
                if (test.Fixture.Name == "dense64") foreach (int workers in new[] { 1, 2 })
                {
                    using var worker = new JobScheduler(workers); var alternative = FaceAxesWorld(test, false);
                    for (int tick = 0; tick < 4; tick++)
                    {
                        alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()) && statistics[tick] == alternative.LastStatistics, "face-axes-worker-count-full-save-and-every-statistic"); workerCompared++;
                    }
                }
                if (test.Fixture.Name is "dense64" or "bulk-box-rotated-raw-geometry")
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); loaded.SetLegacyFaceAxisNormalizationForProbe(false);
                    var fork = loaded.Fork(); fork.SetLegacyFaceAxisNormalizationForProbe(false);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "face-axes-fork-independent-owner"); fork.Step(BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(loaded.Save()) && saves[tick].AsSpan().SequenceEqual(fork.Save()) && statistics[tick] == loaded.LastStatistics,
                            "face-axes-load-fork-complete-save-suffix");
                        Require(loaded.BoxFaceAxisDiagnosticsForProbe.LegacyNormalized == 0 && fork.BoxFaceAxisDiagnosticsForProbe.LegacyNormalized == 0, "face-axes-load-fork-new-route"); suffixCompared += 2;
                    }
                }
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves)); writer.WriteString("finalSha256", Hash(current.Save()));
                writer.WriteNumber("sumAttemptedStepLegacyFaceAxisNormalizations", normalized); writer.WriteNumber("sumAttemptedStepFaceAxisReuses", reused);
                writer.WriteNumber("actualManifoldFallbacks", fallbacks); writer.WriteNumber("maximumScheduledJobs", maxJobs);
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedCompleteSaveAndEveryStatisticTicks", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartObject("lateFailureDrainAndRetry");
        if (passed) try { VerifyFaceAxesFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaveAndEveryStatisticTicks", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("counterScope", "Workspace counters reset on each Between call; World counters sum optimized Box-Box clip sides during one attempted Step, including abandoned attempt/retry work. They exclude planes, generic shapes, Speculative initial contacts, public getters and independent final quality, and remain outside Save/Statistics.");
        writer.WriteString("scope", "Focused exact face-axis reuse only: explicit reference A/B, canonical IDs/arguments, general 3D signed axes, clipping/ties and raw64/65 margin boundaries with complete contact-output equality to the independent public/legacy oracle; one unaffected Plane call then immediate Face reentry on the same workspace. Short dense/mixed/rag4 full Save and all statistics with both Jobs4; plane-only Point and real Speculative retry no-op controls, dense workers1/2, dense/mixed Load/Fork suffix and both-route late bounds held/drain/opposite retry. No prior broad Box/math/codec suite repetition, crossCPU/long-term/host64Hz claim.");
        return passed;
    }

    private static void VerifyFaceAxesFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        var box = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, box, new(0, S / 8, 3 * S), isStatic: true));
        bodies.Add(RigidShapeMassProperties.CreateBody(2001, S, box, new(S / 4 - S / 4096, S / 8, 3 * S), new(-S / 8, 0, 0)));
        var test = new FaceAxesCase(chain with { Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] }, SurfaceSettings(), 1);
        writer.WriteStartArray("variants");
        try
        {
            foreach (bool legacy in new[] { true, false })
            {
                writer.WriteStartObject(); writer.WriteString("faceAxes", FaceAxesName(legacy));
                try
                {
                    var world = FaceAxesWorld(test, legacy); byte[] held = world.Save(); var statistics = world.LastStatistics;
                    using var scheduler = new JobScheduler(4); string? failure = null;
                    try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
                    Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()), "face-axes-late-failed-candidate-complete-authority-held");
                    Require(legacy ? world.BoxFaceAxisDiagnosticsForProbe.LegacyNormalized > 0 : world.BoxFaceAxisDiagnosticsForProbe.Reused > 0, "face-axes-real-face-work-before-late-failure");
                    int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete();
                    Require(completed == 1, "face-axes-late-failed-workers-drained-scheduler-reused");
                    var reference = BatchedRigidWorld.Load(held); reference.SetLegacyFaceAxisNormalizationForProbe(!legacy);
                    BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)]; world.StepJobs(scheduler, retry); reference.Step(retry);
                    Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "face-axes-failed-workspace-opposite-route-retry-exact"); SurfaceCounters(world);
                    if (legacy) RequireFaceAxesRoute(world, reference); else RequireFaceAxesRoute(reference, world);
                    Require(world.LastStatistics.MaximumColorWidth >= 17 && world.LastStatistics.ScheduledJobCount > 0 && world.LastStatistics.ContactManifoldCount > 0, "face-axes-retry-real-wide-jobs-and-contact");
                    writer.WriteString("lateObservedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed); writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save())); WriteFaceAxesCounters(writer, world); writer.WriteString("status", "passed");
                }
                finally { writer.WriteEndObject(); }
            }
        }
        finally { writer.WriteEndArray(); }
        writer.WriteString("failureScope", "Both collision routes execute real face work before late bounds failure and hold complete public authority/statistics. After worker drain the retry full Save matches opposite-route serial execution; scheduler reuse changes actual ScheduledJobCount, so retry Statistics are not compared to the fresh serial reference.");
    }

    private static bool CostFaceAxes(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured);
        writer.WriteString("ordering", "Both variants prewarm together for16 ticks, then each measured tick alternates old→new on even index and new→old on odd index. A single shared Jobs4 scheduler executes each completed Step sequentially. No forcedGC, no per-Tick Save/getter/quality calls in measured windows.");
        writer.WriteStartArray("pairedWindows");
        foreach (string name in new[] { "dense64", "ragdoll4" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); string? failure = null;
            var samples = new[] { new List<Sample>(Measured), new List<Sample>(Measured) }; var statistics = new BatchedSolverStatistics[2, Measured]; var countReused = new long[2]; var countLegacy = new long[2];
            try
            {
                var test = new FaceAxesCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var worlds = new[] { FaceAxesWorld(test, true), FaceAxesWorld(test, false) };
                _ = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp());
                for (int tick = 0; tick < Warm; tick++) foreach (int variant in tick % 2 == 0 ? new[] { 0, 1 } : new[] { 1, 0 }) worlds[variant].StepJobs(scheduler, test.Fixture.Inputs[tick]);
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    foreach (int variant in tick % 2 == 0 ? new[] { 0, 1 } : new[] { 1, 0 })
                    {
                        long bytes = GC.GetTotalAllocatedBytes(true); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                        worlds[variant].StepJobs(scheduler, test.Fixture.Inputs[tick]); double ms = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                        long allocated = GC.GetTotalAllocatedBytes(true) - bytes;
                        samples[variant].Add(new(ms, allocated, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                        statistics[variant, tick - Warm] = worlds[variant].LastStatistics; var count = worlds[variant].BoxFaceAxisDiagnosticsForProbe;
                        countReused[variant] += count.Reused; countLegacy[variant] += count.LegacyNormalized;
                    }
                    RequireFaceAxesRoute(worlds[0], worlds[1]); Require(statistics[0, tick - Warm] == statistics[1, tick - Warm], "face-axes-paired-cost-every-statistic");
                }
                var finals = worlds.Select(world => world.Save()).ToArray(); Require(finals[0].AsSpan().SequenceEqual(finals[1]), "face-axes-paired-cost-final-complete-save");
                if (name == "dense64") Require(countLegacy[0] > 0 && countReused[1] == countLegacy[0], "face-axes-cost-real-face-work");
                var qualities = new Quality[2];
                for (int variant = 0; variant < 2; variant++)
                {
                    var replay = FaceAxesWorld(test, variant != 0);
                    for (int tick = 0; tick < Ticks; tick++)
                    {
                        replay.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                        if (tick >= Warm)
                        {
                            Require(statistics[variant, tick - Warm] == replay.LastStatistics, "face-axes-cost-opposite-replay-every-measured-statistic");
                            var quality = Inspect(test.Fixture, replay.Bodies); Require(Within(quality), "face-axes-cost-independent-every-measured-quality"); qualities[variant] = MergeQuality(qualities[variant], quality);
                        }
                    }
                    Require(finals[variant].AsSpan().SequenceEqual(replay.Save()), "face-axes-cost-opposite-replay-final-complete-save");
                }
                writer.WriteStartArray("variants");
                for (int variant = 0; variant < 2; variant++)
                {
                    writer.WriteStartObject(); writer.WriteString("faceAxes", FaceAxesName(variant == 0)); var times = samples[variant].Select(sample => sample.Milliseconds).Order().ToArray();
                    writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]); writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                    long allocated = samples[variant].Sum(sample => sample.Bytes); writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                    writer.WriteNumber("sumAttemptedStepFaceAxisReuses", countReused[variant]); writer.WriteNumber("sumAttemptedStepLegacyFaceAxisNormalizations", countLegacy[variant]);
                    writer.WriteBoolean("measuredStepsHaveNoOptimizedBoxFaceWork", countReused[variant] + countLegacy[variant] == 0);
                    writer.WriteStartArray("collections"); writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen0)); writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen1)); writer.WriteNumberValue(samples[variant].Sum(sample => sample.Gen2)); writer.WriteEndArray();
                    WriteQuality(writer, qualities[variant]); WriteSurfaceStatistics(writer, worlds[variant].LastStatistics); writer.WriteString("finalSaveSha256", Hash(finals[variant]));
                    writer.WriteStartArray("ticks"); for (int index = 0; index < samples[variant].Count; index++)
                    {
                        var sample = samples[variant][index]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + index + 1); writer.WriteNumberValue(sample.Milliseconds); writer.WriteNumberValue(sample.Bytes); writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray();
                    }
                    writer.WriteEndArray(); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("completedLegacyMeasuredTicks", samples[0].Count); writer.WriteNumber("completedReuseMeasuredTicks", samples[1].Count);
            if (failure is not null)
            {
                writer.WriteStartArray("completedSamplesBeforeFailure");
                for (int variant = 0; variant < 2; variant++)
                {
                    writer.WriteStartObject(); writer.WriteString("faceAxes", FaceAxesName(variant == 0)); writer.WriteStartArray("ticks");
                    for (int index = 0; index < samples[variant].Count; index++)
                    {
                        var sample = samples[variant][index]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + index + 1); writer.WriteNumberValue(sample.Milliseconds); writer.WriteNumberValue(sample.Bytes);
                        writer.WriteNumberValue(sample.Gen0); writer.WriteNumberValue(sample.Gen1); writer.WriteNumberValue(sample.Gen2); writer.WriteEndArray();
                    }
                    writer.WriteEndArray(); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separatePairedProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" })
        {
            var test = new FaceAxesCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var worlds = new[] { FaceAxesWorld(test, true), FaceAxesWorld(test, false) };
            for (int tick = 0; tick < Warm; tick++) foreach (int variant in tick % 2 == 0 ? new[] { 0, 1 } : new[] { 1, 0 }) worlds[variant].StepJobs(scheduler, test.Fixture.Inputs[tick]);
            foreach (var world in worlds) world.EnablePhaseClockForProbe();
            var clocks = new double[2, 8, 9]; var total = new double[2]; var phases = new double[2, 8];
            for (int tick = Warm; tick < Warm + 8; tick++) foreach (int variant in tick % 2 == 0 ? new[] { 0, 1 } : new[] { 1, 0 })
            {
                worlds[variant].StepJobs(scheduler, test.Fixture.Inputs[tick]); var clock = worlds[variant].PhaseClockForProbe!;
                total[variant] += clock.TotalMilliseconds; clocks[variant, tick - Warm, 0] = clock.TotalMilliseconds;
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) { double ms = clock.Milliseconds(phase); phases[variant, (int)phase] += ms; clocks[variant, tick - Warm, (int)phase + 1] = ms; }
            }
            Require(worlds[0].Save().AsSpan().SequenceEqual(worlds[1].Save()) && worlds[0].LastStatistics == worlds[1].LastStatistics, "face-axes-paired-profile-final-full-save-and-statistics"); RequireFaceAxesRoute(worlds[0], worlds[1]);
            for (int variant = 0; variant < 2; variant++)
            {
                writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("faceAxes", FaceAxesName(variant == 0)); writer.WriteNumber("meanTotalMilliseconds", total[variant] / 8);
                writer.WriteStartObject("meanPhaseMilliseconds"); foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phases[variant, (int)phase] / 8); writer.WriteEndObject();
                writer.WriteStartArray("ticks"); for (int index = 0; index < 8; index++) { writer.WriteStartArray(); writer.WriteNumberValue(Warm + index + 1); for (int column = 0; column < 9; column++) writer.WriteNumberValue(clocks[variant, index, column]); writer.WriteEndArray(); } writer.WriteEndArray();
                WriteFaceAxesCounters(writer, worlds[variant]); writer.WriteString("finalSaveSha256", Hash(worlds[variant].Save())); writer.WriteEndObject();
            }
        }
        writer.WriteEndArray();
        writer.WriteString("allocationScope", "Per completed Step all-thread allocation uses precise GC.GetTotalAllocatedBytes(true) immediately before/after that single Step outside its clock; sums exclude measurement/report/Save/oracle work between Steps. Collection deltas are per Step, naturalGC remains enabled. Both worlds are resident; paired interleaving controls order drift but this short window is not a stable performance guarantee.");
        writer.WriteString("scope", "Same frozen product LegacyPerSideNormalize versus ReuseSatAxes, Surface/Swept/LocalBlocks/Colored Jobs4. Main clocks disabled, paired warm16/measure16 with raw timing/all-thread allocations and attempted-Step route counts. Opposite-route full32Tick replay compares every measured statistic and final complete Save, and independently inspects every measured quality outside timing. Separate paired warm16/profile8 diagnosis; Collision contains optimized calls, FinalQuality retains independent legacy geometry. Rag samples without actual Box face calls cannot establish this optimization's benefit. No SIMD/pure-arithmetic/long-term/host64Hz certification.");
        return passed;
    }
}
