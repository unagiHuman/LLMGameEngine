using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private sealed record BulkBoxCase(Fixture Fixture, BatchedSolverSettings Settings, int Ticks);
    private static BatchedRigidWorld BulkBoxWorld(BulkBoxCase test, bool legacy)
    {
        var world = StageWorld(test.Fixture, test.Settings);
        world.SetLegacyBoxCollisionForProbe(legacy);
        return world;
    }
    private static PhysicsQuaternion BulkBoxRotation(long x, long y, long z, long w)
    {
        var q = new PhysicsQuaternion(x, y, z, w);
        Require(q.TryNormalize(out q), "bulk-box-unit-rotation");
        return q.Canonicalize();
    }
    private static FreeRigidBody BulkBoxLegacy(ContactBody body) => body.Geometry is null ? body.State
        : new(body.State.Definition with { MassRaw = S }, body.State.Position, default, body.State.Orientation, default);

    private static Fixture BulkBoxMixedFixture()
    {
        var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        var rotations = new[] { PhysicsQuaternion.Identity, BulkBoxRotation(0, S / 3, 0, S), BulkBoxRotation(0, -S / 4, 0, S) };
        var bodies = new List<ContactBody>();
        for (int pair = 0; pair < 3; pair++)
        {
            var q = rotations[pair]; var position = new PhysicsVector3((pair - 1) * 3 * S, S / 8 - S / 4096, 0);
            var a = RigidShapeMassProperties.CreateBody((uint)(2 * pair + 1), S, geometry, position, orientation: q, isStatic: true);
            var b = RigidShapeMassProperties.CreateBody((uint)(2 * pair + 2), S, geometry,
                position + q.Rotate(new(S / 4 - S / 4096, 0, 0)), q.Rotate(new(0, 0, S / 8)), q);
            if (pair is 0 or 2) a = a with { Geometry = null };
            if (pair == 0) b = b with { Geometry = null };
            bodies.Add(a); bodies.Add(b);
        }
        return new("bulk-box-rotated-raw-geometry", bodies.ToArray(), [new(Floor, PhysicsVector3.UnitY, 0)], [], new(0, -2 * S, 0),
            Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray(), 0);
    }

    private static void VerifyBulkBoxKernel(Utf8JsonWriter writer)
    {
        var workspace = new RigidCollision.BoxWorkspace(); var output = new RigidContact[4];
        var rotations = new[] { PhysicsQuaternion.Identity, BulkBoxRotation(0, S / 3, 0, S), BulkBoxRotation(S / 4, 0, 0, S),
            BulkBoxRotation(S / 5, -S / 3, S / 7, S), BulkBoxRotation(1, 0, 0, S), BulkBoxRotation(-S / 4, S / 6, S / 3, S) };
        PhysicsVector3[] dimensions = [new(S / 8, S / 8, S / 8), new(3 * S / 8, S / 8, S / 4), new(S / 8, S / 2, S / 8)];
        PhysicsVector3[] offsets = [default, new(S / 4, 0, 0), new(S / 4, S / 8, 0), new(S / 8, S / 4, S / 8),
            new(S / 3, S / 3, S / 3), new(-S / 4, S / 8, S / 4)];
        int pairs = 0, planes = 0, rawPublic = 0, geometryPairs = 0, fourPoint = 0, edge = 0, referenceB = 0, empty = 0;
        using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(ulong number) { Span<byte> bytes = stackalloc byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(bytes, number); trace.AppendData(bytes); }
        void Contacts(RigidContact[] expected, int actual, string label)
        {
            Require(expected.Length == actual && expected.AsSpan().SequenceEqual(output.AsSpan(0, actual)), label);
            Append((ulong)actual);
            foreach (var c in expected)
            {
                Append(c.BodyA); Append(c.BodyB); Append(c.FeatureId);
                Append(unchecked((ulong)c.Point.XRaw)); Append(unchecked((ulong)c.Point.YRaw)); Append(unchecked((ulong)c.Point.ZRaw));
                Append(unchecked((ulong)c.Normal.XRaw)); Append(unchecked((ulong)c.Normal.YRaw)); Append(unchecked((ulong)c.Normal.ZRaw));
                Append((ulong)c.PenetrationRaw); Append(c.ChildA); Append(c.ChildB);
            }
        }
        FreeRigidBody Body(uint id, PhysicsVector3 d, PhysicsVector3 position, PhysicsQuaternion rotation) => new(new(id, RigidShape.Box, S, d), position, default, rotation, default);
        void Pair(FreeRigidBody a, FreeRigidBody b, long margin)
        {
            var expected = RigidCollision.BetweenUnchecked(a, b, margin);
            var pa = RigidCollision.PrepareBoxUnchecked(a); var pb = RigidCollision.PrepareBoxUnchecked(b);
            int actual = RigidCollision.BetweenPreparedBoxes(pa, pb, workspace, output, margin);
            Contacts(expected, actual, "bulk-box-all-pair-fields-exact"); pairs++;
            if (expected.Length == 0) empty++;
            if (expected.Length == 4) fourPoint++;
            edge += expected.Count(c => c.FeatureId >> 56 == 4);
            referenceB += expected.Count(c => c.FeatureId >> 56 == 3 && (c.FeatureId & (1UL << 32)) == 0);
            if (margin == RigidCollision.ContactMarginRaw)
            { Require(expected.AsSpan().SequenceEqual(RigidCollision.Between(a, b)), "bulk-box-public-canonical-oracle-exact"); rawPublic++; }
        }
        for (int first = 0; first < rotations.Length; first++)
        for (int second = 0; second < rotations.Length; second++)
        for (int offset = 0; offset < offsets.Length; offset++)
        {
            var a = Body(13, dimensions[first % dimensions.Length], new(-S / 3, S / 2, S / 7), rotations[first]);
            var b = Body(2, dimensions[(second + 1) % dimensions.Length], a.Position + offsets[offset], rotations[second]);
            Pair(a, b, offset % 3 == 0 ? 0 : offset % 3 == 1 ? 64 : 65);
        }
        var plain = Body(1, dimensions[0], default, PhysicsQuaternion.Identity);
        foreach (long gap in new[] { 0L, 1L, 63L, 64L, 65L, 66L }) foreach (long margin in new[] { 0L, 64L, 65L })
            Pair(plain, Body(2, dimensions[0], new(S / 4 + gap, 0, 0), PhysicsQuaternion.Identity), margin);
        for (int mode = 0; mode < 4; mode++)
        {
            var geometry = RigidGeometry.Box(dimensions[1]);
            var a = RigidShapeMassProperties.CreateBody(9, 2 * S, geometry, new(0, S, 0), orientation: rotations[1]);
            var b = RigidShapeMassProperties.CreateBody(3, 3 * S, geometry, new(S / 8, S + S / 8, S / 8), orientation: rotations[3]);
            if ((mode & 1) != 0) a = a with { Geometry = null };
            if ((mode & 2) != 0) b = b with { Geometry = null };
            var pa = RigidCollision.PrepareBoxUnchecked(BulkBoxLegacy(a)); var pb = RigidCollision.PrepareBoxUnchecked(BulkBoxLegacy(b));
            Contacts(RigidShapeCollision.BetweenOverlappingRoots(a, b), RigidCollision.BetweenPreparedBoxes(pa, pb, workspace, output), "bulk-box-root-adapter-exact"); geometryPairs++;
        }
        foreach (var rotation in rotations)
        {
            long support = 0; var d = dimensions[1];
            foreach (long x in new[] { -d.XRaw, d.XRaw }) foreach (long y in new[] { -d.YRaw, d.YRaw }) foreach (long z in new[] { -d.ZRaw, d.ZRaw })
                support = Math.Max(support, -rotation.Rotate(new(x, y, z)).YRaw);
            foreach (long gap in new[] { -S / 4, 0L, 64L, 65L })
            {
                var body = Body(3, d, new(S / 7, support + gap, -S / 5), rotation); var prepared = RigidCollision.PrepareBoxUnchecked(body);
                foreach (var plane in new[] { new RigidPlane(1, PhysicsVector3.UnitY, 0), new RigidPlane(50, new(0, S + 1, 0), 0) })
                {
                    var expected = RigidCollision.AgainstPlaneUnchecked(body, plane);
                    Contacts(expected, RigidCollision.AgainstPlanePreparedBox(prepared, plane, workspace, output), "bulk-box-all-plane-fields-exact"); planes++;
                    Require(expected.AsSpan().SequenceEqual(RigidCollision.AgainstPlane(body, plane)), "bulk-box-public-plane-canonical-oracle-exact");
                }
            }
        }
        var p0 = RigidCollision.PrepareBoxUnchecked(plain); var p1 = RigidCollision.PrepareBoxUnchecked(plain with { Definition = plain.Definition with { Id = 2 }, Position = new(S / 4, 0, 0) });
        var separated = RigidCollision.PrepareBoxUnchecked(p1.Body with { Position = new(2 * S, 0, 0) });
        Require(RigidCollision.BetweenPreparedBoxes(p0, p1, workspace, output) == 4, "bulk-box-workspace-first-four");
        var four = (RigidContact[])output.Clone();
        Require(RigidCollision.BetweenPreparedBoxes(p0, separated, workspace, output) == 0, "bulk-box-workspace-zero-count");
        Require(RigidCollision.BetweenPreparedBoxes(p1, p0, workspace, output) == 4 && output.AsSpan().SequenceEqual(four), "bulk-box-workspace-four-after-zero-and-reversed-id");
        int capacityChecks = 0;
        foreach (int length in new[] { 0, 1, 3 })
        {
            var held = (RigidContact[])output.Clone(); bool rejected = false;
            try { RigidCollision.BetweenPreparedBoxes(p0, p1, workspace, output.AsSpan(0, length)); } catch (ArgumentException) { rejected = true; }
            Require(rejected && held.AsSpan().SequenceEqual(output), "bulk-box-short-pair-span-rejects-before-output-write"); capacityChecks++;
            rejected = false;
            try { RigidCollision.AgainstPlanePreparedBox(p0, new(Floor, PhysicsVector3.UnitY, 0), workspace, output.AsSpan(0, length)); } catch (ArgumentException) { rejected = true; }
            Require(rejected && held.AsSpan().SequenceEqual(output), "bulk-box-short-plane-span-rejects-before-output-write"); capacityChecks++;
        }
        Require(fourPoint > 0 && edge > 0 && referenceB > 0 && empty > 0, "bulk-box-face-edge-reference-b-and-separated-observed");
        writer.WriteNumber("pairCases", pairs); writer.WriteNumber("planeCases", planes); writer.WriteNumber("publicRawCases", rawPublic);
        writer.WriteNumber("rawGeometryAdapterCases", geometryPairs); writer.WriteNumber("fourPointPairCases", fourPoint);
        writer.WriteNumber("edgeFeatures", edge); writer.WriteNumber("referenceBFeatures", referenceB); writer.WriteNumber("emptyPairCases", empty);
        writer.WriteNumber("shortSpanAtomicRejections", capacityChecks); writer.WriteBoolean("fourZeroFourWorkspaceReuse", true);
        writer.WriteString("completeContactTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset()));
    }

    private static bool VerifyBulkBox(Utf8JsonWriter writer)
    {
        bool passed = true; int compared = 0, workerCompared = 0, suffixCompared = 0;
        writer.WriteStartObject("kernelDifferential");
        try { VerifyBulkBoxKernel(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        writer.WriteEndObject();
        var tests = new List<BulkBoxCase> { new(Make("dense64"), SurfaceSettings(), 32), new(Make("ragdoll4"), SurfaceSettings(), 16),
            new(BulkBoxMixedFixture(), SurfaceSettings(), 8), new(ManifoldFixture("manifold-mixed-pairs"), SurfaceSettings(), 8),
            new(ManifoldFixture("manifold-rotation-fallback"), SurfaceSettings(collision: BatchedCollisionMode.SpeculativeManifold), 1),
            new(SurfaceFixture("surface-sliding-box"), SurfaceSettings(BatchedContactSolveMode.PointRows), 8) };
        foreach (bool first in new[] { true, false }) tests.Add(new(StaticSurfaceFixture(first, false), SurfaceSettings(), 8));
        writer.WriteStartArray("fixtures");
        if (passed) foreach (var test in tests)
        {
            writer.WriteStartObject(); StageFixtureFields(writer, test.Fixture); WriteSurfaceSettings(writer, test.Settings, 4); writer.WriteNumber("ticks", test.Ticks);
            string? failure = null; int completed = 0; Quality maximum = default;
            try
            {
                using var scheduler = new JobScheduler(4); var old = BulkBoxWorld(test, true); var current = BulkBoxWorld(test, false);
                byte[] initial = old.Save(); Require(initial.AsSpan().SequenceEqual(current.Save()), "bulk-box-initial-authority");
                var saves = new byte[test.Ticks][]; var stats = new BatchedSolverStatistics[test.Ticks]; int fallbacks = 0, maxJobs = 0;
                for (int tick = 0; tick < test.Ticks; tick++)
                {
                    var input = BodyAccessInput(test.Fixture, tick); old.Step(input); current.StepJobs(scheduler, input);
                    saves[tick] = old.Save(); stats[tick] = old.LastStatistics;
                    Require(saves[tick].AsSpan().SequenceEqual(current.Save()) && SameBodyAccessStatistics(stats[tick], current.LastStatistics), "bulk-box-full-save-and-statistics-tick" + (tick + 1));
                    var quality = Inspect(test.Fixture, current.Bodies); maximum = MergeQuality(maximum, quality); Require(Within(quality), "bulk-box-independent-fresh-quality");
                    fallbacks += stats[tick].ManifoldFallbackCount; maxJobs = Math.Max(maxJobs, current.LastStatistics.ScheduledJobCount); completed++; compared++;
                }
                if (test.Fixture.Name == "manifold-rotation-fallback") Require(fallbacks == 1, "bulk-box-real-speculative-reset-swept-retry");
                if (test.Fixture.Bodies.Any(b => b.IsStatic))
                    Require(test.Fixture.Bodies.Where(b => b.IsStatic).All(b => current.Bodies.Single(c => c.State.Definition.Id == b.State.Definition.Id) == b), "bulk-box-static-body-held");
                if (test.Fixture.Name == "dense64") foreach (int workers in new[] { 1, 2 })
                {
                    using var worker = new JobScheduler(workers); var alternative = BulkBoxWorld(test, false);
                    for (int tick = 0; tick < 8; tick++) { alternative.StepJobs(worker, BodyAccessInput(test.Fixture, tick)); Require(saves[tick].AsSpan().SequenceEqual(alternative.Save()), "bulk-box-worker-count-full-save"); workerCompared++; }
                }
                if (test.Ticks >= 8)
                {
                    int prefix = test.Ticks - 4; var loaded = BatchedRigidWorld.Load(saves[prefix - 1]); loaded.SetLegacyBoxCollisionForProbe(false);
                    var fork = loaded.Fork(); fork.SetLegacyBoxCollisionForProbe(false);
                    for (int tick = prefix; tick < test.Ticks; tick++)
                    {
                        byte[] heldFork = fork.Save(); loaded.StepJobs(scheduler, BodyAccessInput(test.Fixture, tick));
                        Require(heldFork.AsSpan().SequenceEqual(fork.Save()), "bulk-box-fork-independent-owner"); fork.Step(BodyAccessInput(test.Fixture, tick));
                        Require(saves[tick].AsSpan().SequenceEqual(loaded.Save()) && saves[tick].AsSpan().SequenceEqual(fork.Save()), "bulk-box-load-fork-exact-suffix"); suffixCompared += 2;
                    }
                }
                var publicContacts = current.Contacts; byte[] heldAuthority = current.Save(); if (publicContacts.Length > 0) publicContacts[0] = default;
                Require(heldAuthority.AsSpan().SequenceEqual(current.Save()) && current.Contacts.All(c => c.BodyA != 0), "bulk-box-public-contact-copy-owner-held");
                writer.WriteString("initialSha256", Hash(initial)); writer.WriteString("completeTickSaveTraceSha256", StageDigest(initial, saves));
                writer.WriteString("finalSha256", Hash(current.Save())); writer.WriteNumber("maximumScheduledJobs", maxJobs); writer.WriteNumber("actualManifoldFallbacks", fallbacks);
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteNumber("comparedCompleteSaves", completed); WriteQuality(writer, maximum); writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject();
            if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartObject("contactBufferFailureAndRetry");
        if (passed) try { VerifyBulkBoxBufferFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteStartObject("lateFailureDrainAndRetry");
        if (passed) try { VerifySurfaceFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("failure", Error(error)); writer.WriteString("status", "failed"); }
        else writer.WriteString("status", "not-run");
        writer.WriteEndObject(); writer.WriteNumber("comparedCompleteSaves", compared); writer.WriteNumber("additionalWorkerComparedTicks", workerCompared); writer.WriteNumber("loadForkSuffixSteps", suffixCompared);
        writer.WriteString("scope", "Focused exact collision change: prepared Box SAT/clipping/plane scratch and reusable Swept contact output; scalar Q32 operations, tie/provenance/reduction order retained. Independent legacy kernel all contact fields, legacy serial versus bulk Jobs4 complete Save/statistics every Tick, Jobs1/2 short dense controls, Load/Fork and contact-buffer/late failure rollback. Sphere/Capsule generic fallback, static A/B, raw/geometry rotations, Point control and real Speculative-to-Swept retry. Final fresh quality continues using the legacy generic geometry oracle; Speculative initial geometry is not optimized. Edge BigInteger allocations remain. No SIMD, broad feature/long-term/64Hz or512ragdoll certification.");
        return passed;
    }

    private static void VerifyBulkBoxBufferFailure(Utf8JsonWriter writer)
    {
        var test = new BulkBoxCase(Make("dense64"), SurfaceSettings(), 1); var world = BulkBoxWorld(test, false);
        byte[] held = world.Save(); var statistics = world.LastStatistics; using var scheduler = new JobScheduler(4);
        world.SetContactBufferLimitForProbe(1); string? failure = null;
        try { world.StepJobs(scheduler); } catch (RigidBodyException error) { failure = error.Code; }
        Require(failure == "BATCHED_CONTACT_COUNT" && world.Tick == 0 && statistics == world.LastStatistics && held.AsSpan().SequenceEqual(world.Save()), "bulk-box-buffer-capacity-failed-candidate-authority-held");
        int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete(); Require(completed == 1, "bulk-box-buffer-failure-scheduler-reusable");
        world.SetContactBufferLimitForProbe(BatchedRigidWorld.MaximumContacts); var reference = BulkBoxWorld(test, true);
        world.StepJobs(scheduler); reference.Step(); Require(reference.Save().AsSpan().SequenceEqual(world.Save()) && SameBodyAccessStatistics(reference.LastStatistics, world.LastStatistics), "bulk-box-buffer-scratch-count-reset-retry-exact");
        writer.WriteString("observedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed); writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save()));
    }

    private static bool CostBulkBox(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (bool legacy in new[] { true, false })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("boxCollision", legacy ? "LegacyArrays" : "PreparedScratch");
            var test = new BulkBoxCase(Make(name), SurfaceSettings(), Ticks); var samples = new List<Sample>(); string? failure = null;
            try
            {
                using var scheduler = new JobScheduler(4); var world = BulkBoxWorld(test, legacy);
                for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.StepJobs(scheduler, test.Fixture.Inputs[tick]); double ms = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(ms, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                }
                long allocated = GC.GetTotalAllocatedBytes(true) - allocation; var times = samples.Select(s => s.Milliseconds).Order().ToArray();
                writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteStartArray("collections"); foreach (int n in new[] { GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2 }) writer.WriteNumberValue(n); writer.WriteEndArray();
                byte[] final = world.Save(); var replay = BulkBoxWorld(test, !legacy); Quality maximum = default;
                for (int tick = 0; tick < Ticks; tick++)
                {
                    replay.StepJobs(scheduler, test.Fixture.Inputs[tick]);
                    if (tick >= Warm) { var q = Inspect(test.Fixture, replay.Bodies); Require(Within(q), "bulk-box-cost-independent-measured-quality"); maximum = MergeQuality(maximum, q); }
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()), "bulk-box-cost-opposite-collision-final-save-exact");
                WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, world.LastStatistics); writer.WriteString("finalSaveSha256", Hash(final));
                writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var s = samples[i]; writer.WriteStartArray(); writer.WriteNumberValue(Warm + i + 1); writer.WriteNumberValue(s.Milliseconds); writer.WriteNumberValue(s.Bytes); writer.WriteNumberValue(s.Gen0); writer.WriteNumberValue(s.Gen1); writer.WriteNumberValue(s.Gen2); writer.WriteEndArray(); } writer.WriteEndArray();
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("failure", failure); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteEndObject(); if (!passed) break;
        }
        writer.WriteEndArray(); writer.WriteStartArray("separateProfileWindows");
        if (passed) foreach (string name in new[] { "dense64", "ragdoll4" }) foreach (bool legacy in new[] { true, false })
        {
            var test = new BulkBoxCase(Make(name), SurfaceSettings(), Ticks); using var scheduler = new JobScheduler(4); var world = BulkBoxWorld(test, legacy);
            for (int tick = 0; tick < Warm; tick++) world.StepJobs(scheduler, test.Fixture.Inputs[tick]);
            world.EnablePhaseClockForProbe(); var phaseTotals = new double[8]; double total = 0; writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("boxCollision", legacy ? "LegacyArrays" : "PreparedScratch"); writer.WriteStartArray("ticks");
            for (int tick = Warm; tick < Warm + 8; tick++)
            {
                world.StepJobs(scheduler, test.Fixture.Inputs[tick]); var clock = world.PhaseClockForProbe!; total += clock.TotalMilliseconds;
                writer.WriteStartArray(); writer.WriteNumberValue(tick + 1); writer.WriteNumberValue(clock.TotalMilliseconds);
                foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) { double ms = clock.Milliseconds(phase); phaseTotals[(int)phase] += ms; writer.WriteNumberValue(ms); } writer.WriteEndArray();
            }
            writer.WriteEndArray(); writer.WriteNumber("meanTotalMilliseconds", total / 8); writer.WriteStartObject("meanPhaseMilliseconds");
            foreach (var phase in Enum.GetValues<BatchedMeasuredPhase>()) writer.WriteNumber(phase.ToString(), phaseTotals[(int)phase] / 8);
            writer.WriteEndObject(); writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "Same frozen product LegacyArrays→PreparedScratch, both Surface/Swept/LocalBlocks/Colored Jobs4 with local Body access, warm16/measure16, naturalGC/JIT. Main cost clocks disabled; raw samples and all-thread allocations retained. Opposite collision replay with independent measured-Tick quality outside timing. Separate warm16/profile8 diagnostic includes scheduler wait in Solver and the unchanged fresh final geometry in FinalQuality. Prepared scalar Box face/plane array reduction only; edge BigInteger allocation, other shapes and Speculative initial generation remain. No SIMD or long-term/host64Hz attribution.");
        return passed;
    }
}
