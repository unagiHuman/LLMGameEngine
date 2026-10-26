using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceCcdFixture(string Name, bool Passed, bool Accepted, string? Refusal, bool ReplayExact,
    bool Atomic, double PairMillimetres, double BowlMillimetres, RiceGrainStatistics Work);
internal sealed record RiceCcdReport(string Contract, bool Passed, bool FastBodyPileExact, int BaselineSubsteps,
    int MixedSubsteps, RiceCcdFixture[] Fixtures, RiceAdaptiveSupportFixture? SupportDependencies = null,
    RiceSphereRowFixture? SphereRows = null, RiceAdaptiveSubsetFixture? CandidateSubset = null,
    RiceAdaptivePredictionFixture? PredictionSharing = null, RiceSphereBoundsSimdFixture? BoundsSimd = null,
    RiceAdaptiveGeometryFixture? GeometryCache = null,
    RiceAdaptiveInitialGridFixture? InitialGridCache = null, RiceAdaptiveFutureRankFixture? FutureRanks = null);
internal sealed record RiceCcdDiagnosticFixture(string Contract, bool Passed, bool SaveAndStatisticsExact,
    bool ImmutableAcceptedCopy, bool DisabledRetains, bool RefusalRetains, int AcceptedPrefixTicks,
    int RepeatedRefusals, string? Refusal, RiceCcdSubdivisionDiagnostics AcceptedDiagnostics);
[JsonSerializable(typeof(RiceCcdReport))]
[JsonSerializable(typeof(RiceCcdDiagnosticFixture))]
internal partial class CcdFixtureJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunSphereCcdFixtures(string output, bool adaptive = false)
    {
        const long s = FixtureUnit; RiceSolverMode solver = adaptive ? RiceSolverMode.SphereAdaptive : RiceSolverMode.SphereCcd;
        long r = new RiceGrainWorld(1, solver, RiceCollisionShape.Sphere, 64).RadiusRaw >> 16;
        FixtureBody Body(long x, long y, long z = 0, long vx = 0, long vy = 0, long vz = 0)
            => new(new(x, y, z), new(0, 0, s), new(vx, vy, vz));
        var results = new List<RiceCcdFixture>();
        RiceGrainWorld Run(string name, FixtureBody[] bodies, Func<RiceGrainWorld, bool>? response = null,
            bool toss = false, string? refusal = null, bool permitSafetyRefusal = false)
        {
            byte[] input = ColdSphereSnapshot(solver, bodies); var first = RiceGrainWorld.Load(input); var other = RiceGrainWorld.Load(input);
            first.CollectCcdSubdivisionDiagnostics = !adaptive;
            byte[] before = first.Save(); var statistics = first.LastStatistics; var timings = first.LastTimings;
            var adaptiveWork = first.LastAdaptiveWork; var diagnostics = first.LastCcdSubdivisionDiagnostics;
            var coverageWork = first.LastAdaptiveCoverageWork;
            var geometryWork = first.LastAdaptiveGeometryWork;
            string? failure = null, otherFailure = null;
            try { first.Step(toss); } catch (RigidBodyException e) { failure = e.Code; }
            try { other.Step(toss); } catch (RigidBodyException e) { otherFailure = e.Code; }
            bool exact = failure == otherFailure && first.Save().AsSpan().SequenceEqual(other.Save())
                && first.LastStatistics == other.LastStatistics && first.LastAdaptiveWork == other.LastAdaptiveWork
                && first.LastAdaptiveCoverageWork == other.LastAdaptiveCoverageWork
                && first.LastAdaptiveGeometryWork == other.LastAdaptiveGeometryWork;
            bool atomic = failure is null || first.Save().AsSpan().SequenceEqual(before) && first.Tick == 0
                && first.LastStatistics == statistics && first.LastTimings == timings && first.LastAdaptiveWork == adaptiveWork
                && first.LastAdaptiveCoverageWork == coverageWork
                && first.LastAdaptiveGeometryWork == geometryWork
                && ReferenceEquals(first.LastCcdSubdivisionDiagnostics, diagnostics);
            if (failure is not null)
            {
                for (int retry = 0; retry < 2; retry++)
                {
                    string? repeated = null;
                    try { first.Step(toss); } catch (RigidBodyException e) { repeated = e.Code; }
                    exact &= repeated == failure && first.Save().AsSpan().SequenceEqual(before);
                    atomic &= first.LastStatistics == statistics && first.LastTimings == timings && first.LastAdaptiveWork == adaptiveWork
                        && first.LastAdaptiveCoverageWork == coverageWork
                        && first.LastAdaptiveGeometryWork == geometryWork
                        && ReferenceEquals(first.LastCcdSubdivisionDiagnostics, diagnostics) && first.Tick == 0;
                }
            }
            bool expected = failure == refusal || permitSafetyRefusal && (failure is "RICE_SWEEP_SPEED" or "RICE_CONTACT_RESIDUAL");
            var oracle = Oracle(first); bool passed = expected && atomic && exact && oracle.Pair <= .2501 && oracle.Bowl <= .2501
                && (failure is not null || response is null || response(first));
            if (failure is null)
            {
                // Three suffix Ticks begin with a real W08 warm state. Compare
                // every accepted save, and any refusal must be transactional.
                var loaded = RiceGrainWorld.Load(first.Save());
                for (int tick = 0; tick < 3; tick++)
                {
                    byte[] snapshot = first.Save(); var stats = first.LastStatistics; var times = first.LastTimings;
                    var work = first.LastAdaptiveWork; var diagnostic = first.LastCcdSubdivisionDiagnostics;
                    var coverage = first.LastAdaptiveCoverageWork;
                    var geometry = first.LastAdaptiveGeometryWork;
                    string? a = null, b = null;
                    try { first.Step(); } catch (RigidBodyException e) { a = e.Code; }
                    try { loaded.Step(); } catch (RigidBodyException e) { b = e.Code; }
                    exact &= a == b && first.Save().AsSpan().SequenceEqual(loaded.Save())
                        && first.LastStatistics == loaded.LastStatistics && first.LastAdaptiveWork == loaded.LastAdaptiveWork
                        && first.LastAdaptiveCoverageWork == loaded.LastAdaptiveCoverageWork
                        && first.LastAdaptiveGeometryWork == loaded.LastAdaptiveGeometryWork;
                    if (a is not null)
                    {
                        atomic &= first.Save().AsSpan().SequenceEqual(snapshot) && first.LastStatistics == stats && first.LastTimings == times
                            && first.LastAdaptiveWork == work && first.LastAdaptiveCoverageWork == coverage
                            && first.LastAdaptiveGeometryWork == geometry
                            && ReferenceEquals(first.LastCcdSubdivisionDiagnostics, diagnostic);
                        break;
                    }
                    var suffix = Oracle(first); passed &= suffix.Pair <= .2501 && suffix.Bowl <= .2501;
                    loaded = RiceGrainWorld.Load(first.Save());
                }
                passed &= exact && atomic;
            }
            results.Add(new(name, passed, failure is null, failure, exact, atomic, oracle.Pair, oracle.Bowl, other.LastStatistics));
            Console.Error.WriteLine($"Fixture completed: {name}");
            return other; // first accepted Tick, for performance/response comparison
        }
        var pile = new FixtureBody[16];
        for (int row = 0; row < 4; row++) for (int column = 0; column < 4; column++)
            pile[row * 4 + column] = Body(12 * s + column * 31 * s / 100, -4 * s + r, row * 31 * s / 100);
        var baseline = Run("stationary-floor-pile", pile);
        var mixed = Run("isolated-399cm-s-pile", [.. pile, Body(-8 * s, 20 * s, vx: 399 * s)]);
        bool pileExact = baseline.Save().AsSpan(48, 16 * 96).SequenceEqual(mixed.Save().AsSpan(48, 16 * 96))
            && baseline.LastStatistics.Substeps == mixed.LastStatistics.Substeps;
        Run("out-of-cell-192cm-s-crossing", [Body(-s, 8 * s, vx: 96 * s), Body(s, 8 * s, vx: -96 * s)],
            w => w.Tick == 1 && w.Grains[0].Position.XRaw < w.Grains[1].Position.XRaw
                && Math.Abs(w.Grains[0].Velocity.XRaw >> 16) < 96 * s);
        Run(adaptive ? "post-impulse-stored-partner-activation" : "post-impulse-new-partner",
            [Body(-2 * r - 32, 8 * s, vx: 120 * s), Body(0, 8 * s), Body(3 * s / 5, 8 * s)],
            w => w.Tick == 1 && (adaptive ? w.LastStatistics.PredictionRestarts > 0 && w.Grains[2].Velocity.XRaw > 0
                : w.LastStatistics.CandidateExpansions > 0));
        Run(adaptive ? "terminal-quality-outside-body" : "terminal-repair-outside-body", [Body(0, 8 * s), Body(2 * r + 128, 8 * s),
            Body(4 * r + 256, 8 * s, vx: -4 * s), Body(20 * s, 0)],
            w => w.Tick == 1 && (adaptive || w.LastStatistics.PositionIterations > 0) && (w.Grains[3].Position.XRaw >> 16) == 20 * s
                && w.Grains[3].Position.ZRaw == 0);
        Run("coherent-64cm-s-translation", [Body(-s, 8 * s, vx: 64 * s), Body(s, 8 * s, vx: 64 * s)],
            w => w.Tick == 1 && w.LastStatistics.Substeps == 1);
        Run("fast-floor-approach", [Body(12 * s, -4 * s + r + s / 2, vy: -160 * s)],
            w => w.Tick == 1 && w.Grains[0].Position.YRaw >> 16 >= -4 * s + r - 1638);
        Run("fast-bowl-approach", [Body(0, r + s / 2, vy: -160 * s)], w => w.Tick == 1);
        Run("curved-bowl-toss", [Body(0, r + s / 20), Body(s / 2, r + s / 10)], w => w.Tick == 1, toss: true);
        Run("separating-near-speed-atomic", [Body(-r + 32, 8 * s, vx: -399 * s), Body(r - 32, 8 * s, vx: 399 * s)],
            refusal: adaptive ? null : "RICE_SWEEP_SPEED");
        if (adaptive)
        {
            Run("tangential-near-399cm-s", [Body(-r, 8 * s, vz: 399 * s), Body(r, 8 * s, vz: -399 * s)],
                w => w.LastStatistics.Substeps == 1);
            Run("separating-floor-399cm-s", [Body(12 * s, -4 * s + r, vy: 399 * s)],
                w => w.LastStatistics.Substeps == 1);
            const long internalDepth = s / 40 - 8;
            // 32/96 velocity raw produce even/odd half-raw ties at the coarse dt.
            // The three starts bracket the four-raw separating-proof allowance.
            foreach (int padding in new[] { 3, 4, 5 })
            {
                long speed = 32 * s + (padding == 4 ? 96 : 32), separation = 2 * r - internalDepth + padding;
                Run($"pair-cap-four-raw-away-{padding}", [Body(0, 8 * s, vx: -speed), Body(separation, 8 * s, vx: speed)],
                    w => w.Grains[0].Position.XRaw < w.Grains[1].Position.XRaw);
            }
            Run("pair-cap-four-raw-tangent-tie", [Body(0, 8 * s, vz: -32 * s - 32),
                Body(2 * r - internalDepth + 4, 8 * s, vz: 32 * s + 96)],
                w => w.Grains[0].Position.XRaw < w.Grains[1].Position.XRaw, permitSafetyRefusal: true);
            Run("forward-399cm-s-pair-hit", [Body(-2 * r - 32, 8 * s, vx: 399 * s), Body(0, 8 * s)],
                w => w.Tick == 1 && w.Grains[0].Position.XRaw < w.Grains[1].Position.XRaw);
            Run("forward-399cm-s-floor-hit", [Body(12 * s, -4 * s + r + s / 2, vy: -399 * s)],
                w => w.Tick == 1 && w.Grains[0].Position.YRaw >> 16 >= -4 * s + r - internalDepth);
            Run("fast-pair-third-future-partner-replay", [Body(-2 * r - 32, 8 * s, vx: 399 * s),
                Body(0, 8 * s), Body(3 * s / 5 + 1, 8 * s)],
                w => w.Tick == 1 && w.LastStatistics.PredictionRestarts > 0 && w.Grains[2].Velocity.XRaw > 0
                    && w.Grains[0].Position.XRaw < w.Grains[1].Position.XRaw
                    && w.Grains[1].Position.XRaw < w.Grains[2].Position.XRaw);
            // The initial mean-frame boxes omit the stationary diagonal B/C
            // partner. A/B's impact creates its sweep, requiring true discovery
            // as well as replay before C can receive any horizontal impulse.
            Run("post-impulse-new-diagonal-partner", [Body(-2 * r - 32, 8 * s, -r, vx: 120 * s),
                Body(0, 8 * s), Body(3 * s / 5, 8 * s, 3 * s / 5)],
                w => w.Tick == 1 && w.LastStatistics.CandidateExpansions > 0 && w.LastStatistics.PredictionRestarts > 0
                    && w.Grains[2].Velocity.XRaw > 0 && w.Grains[2].Velocity.ZRaw > 0);
            bool InsideMembraneOrAboveLip(RiceGrainWorld world)
            {
                var bowl = world.Bowl; var q = bowl.Orientation;
                var inverse = System.Numerics.Quaternion.Conjugate(new((float)Float(q.XRaw), (float)Float(q.YRaw),
                    (float)Float(q.ZRaw), (float)Float(q.WRaw)));
                var local = System.Numerics.Vector3.Transform(Vector(world.Grains[0].Position) - Vector(bowl.Position), inverse);
                return local.Y > Float(world.BowlDepthRaw) + Float(world.RadiusRaw)
                    || (local - new System.Numerics.Vector3(0, (float)Float(world.BowlRadiusRaw), 0)).Length()
                        <= Float(world.BowlRadiusRaw) - Float(world.RadiusRaw) + .02501;
            }
            // Neither initial tangency nor endpoint-only open-lip admission is
            // a whole-interval certificate. Accept a certified response or safe refusal.
            Run("curved-bowl-large-tangent", [Body(67 * s / 10, 28 * s / 10, vz: 399 * s)],
                InsideMembraneOrAboveLip, toss: true, permitSafetyRefusal: true);
            Run("curved-bowl-open-lip-crossing", [Body(68 * s / 10, 29 * s / 10, vx: 160 * s, vy: 80 * s)],
                InsideMembraneOrAboveLip, toss: true, permitSafetyRefusal: true);
            Run("pile-remote-floor-impact", [.. pile, Body(-12 * s, -4 * s + r + s / 2, vy: -160 * s)],
                w => w.LastStatistics.Substeps == baseline.LastStatistics.Substeps
                    && w.Save().AsSpan(48, 16 * 96).SequenceEqual(baseline.Save().AsSpan(48, 16 * 96)));
            Run("pile-remote-pair-impact", [.. pile, Body(-12 * s, 8 * s, vx: 96 * s), Body(-10 * s, 8 * s, vx: -96 * s)],
                w => w.LastStatistics.Substeps == baseline.LastStatistics.Substeps
                    && w.Save().AsSpan(48, 16 * 96).SequenceEqual(baseline.Save().AsSpan(48, 16 * 96)));
        }
        Run("late-position-atomic", [Body(64 * s - 128, 20 * s, vx: 20 * s)], refusal: "RICE_POSITION");
        // 16 is a legal historical warm-step input. It is only a hint: v8 must
        // never choose a width below S/32 or skip its finite refusal boundary.
        byte[] tinyWarm = baseline.Save(); BitConverter.GetBytes(16L).CopyTo(tinyWarm, 40);
        var tiny = RiceGrainWorld.Load(tinyWarm); var tinyLoad = RiceGrainWorld.Load(tinyWarm);
        byte[] tinyBefore = tiny.Save(); string? tinyFailure = null, tinyOtherFailure = null;
        try { tiny.Step(); } catch (RigidBodyException e) { tinyFailure = e.Code; }
        try { tinyLoad.Step(); } catch (RigidBodyException e) { tinyOtherFailure = e.Code; }
        bool tinyExact = tinyFailure == tinyOtherFailure && tiny.Save().AsSpan().SequenceEqual(tinyLoad.Save());
        bool tinyAtomic = tinyFailure is null || tiny.Save().AsSpan().SequenceEqual(tinyBefore)
            && tiny.LastStatistics == default && tiny.LastTimings == default && tiny.LastAdaptiveWork == default
            && tiny.LastAdaptiveCoverageWork == default && tiny.LastAdaptiveGeometryWork == default;
        long tinyStep = BitConverter.ToInt64(tiny.Save(), 40); var tinyOracle = Oracle(tiny);
        bool tinyPassed = tinyExact && tinyAtomic && (tinyFailure is null ? (tinyStep == 0 || tinyStep >= 32)
            && tiny.LastStatistics.Substeps <= 32 : tinyFailure == "RICE_SWEEP_SPEED" || tinyFailure == "RICE_CONTACT_RESIDUAL")
            && tinyOracle.Pair <= .2501 && tinyOracle.Bowl <= .2501;
        results.Add(new("saved-16raw-step-hint-bound", tinyPassed, tinyFailure is null, tinyFailure, tinyExact, tinyAtomic,
            tinyOracle.Pair, tinyOracle.Bowl, tiny.LastStatistics));

        // A refusal after two accepted Ticks exercises retention of real public
        // diagnostics/work, rather than only the all-zero cold state.
        byte[] lateInput = ColdSphereSnapshot(solver, [Body(64 * s - 3 * s / 4, 20 * s, vx: 20 * s)]);
        var late = RiceGrainWorld.Load(lateInput); var lateOther = RiceGrainWorld.Load(lateInput);
        late.CollectCcdSubdivisionDiagnostics = !adaptive;
        bool lateExact = true, prefixAccepted = true, immutable = true;
        RiceCcdSubdivisionDiagnostics? firstDiagnostic = null; RiceCcdSubdivisionReason[] firstReasons = [];
        for (int tick = 0; tick < 2; tick++)
        {
            try { late.Step(); lateOther.Step(); } catch (RigidBodyException) { prefixAccepted = false; break; }
            lateExact &= late.Save().AsSpan().SequenceEqual(lateOther.Save())
                && late.LastStatistics == lateOther.LastStatistics && late.LastAdaptiveWork == lateOther.LastAdaptiveWork
                && late.LastAdaptiveCoverageWork == lateOther.LastAdaptiveCoverageWork
                && late.LastAdaptiveGeometryWork == lateOther.LastAdaptiveGeometryWork;
            if (tick == 0) { firstDiagnostic = late.LastCcdSubdivisionDiagnostics; firstReasons = firstDiagnostic.Reasons.ToArray(); }
            else if (!adaptive) immutable &= firstDiagnostic is not null && firstDiagnostic.Tick == 1
                && firstDiagnostic.Reasons.SequenceEqual(firstReasons) && !ReferenceEquals(firstDiagnostic, late.LastCcdSubdivisionDiagnostics);
        }
        byte[] lateBefore = late.Save(); var lateStats = late.LastStatistics; var lateTimes = late.LastTimings;
        var lateWork = late.LastAdaptiveWork; var lateDiagnostic = late.LastCcdSubdivisionDiagnostics;
        var lateCoverage = late.LastAdaptiveCoverageWork;
        var lateGeometry = late.LastAdaptiveGeometryWork;
        bool lateAtomic = prefixAccepted && (!adaptive || lateGeometry.NormalRowBytes == 88);
        string? lateRefusal = null; int repeatedRefusals = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            string? refusalCode = null;
            try { late.Step(); } catch (RigidBodyException e) { refusalCode = e.Code; }
            if (attempt == 0) lateRefusal = refusalCode;
            lateAtomic &= refusalCode == "RICE_POSITION" && late.Save().AsSpan().SequenceEqual(lateBefore) && late.Tick == 2
                && late.LastStatistics == lateStats && late.LastTimings == lateTimes && late.LastAdaptiveWork == lateWork
                && late.LastAdaptiveCoverageWork == lateCoverage
                && late.LastAdaptiveGeometryWork == lateGeometry
                && ReferenceEquals(lateDiagnostic, late.LastCcdSubdivisionDiagnostics);
            if (refusalCode == "RICE_POSITION") repeatedRefusals++;
        }
        var lateOracle = Oracle(late);
        if (adaptive)
            results.Add(new("late-position-after-two-accepted", prefixAccepted && lateExact && lateAtomic,
                false, lateRefusal, lateExact, lateAtomic, lateOracle.Pair, lateOracle.Bowl, late.LastStatistics));
        bool diagnosticPassed = true;
        if (!adaptive)
        {
            if (lateDiagnostic.Reasons is not ICollection<RiceCcdSubdivisionReason> readonlyReasons || !readonlyReasons.IsReadOnly)
                immutable = false;
            else
            {
                try { readonlyReasons.Add(default); immutable = false; } catch (NotSupportedException) { }
            }
            var disabled = RiceGrainWorld.Load(ColdSphereSnapshot(solver, [Body(12 * s, -4 * s + r + s / 2, vy: -160 * s)]));
            disabled.CollectCcdSubdivisionDiagnostics = true; disabled.Step();
            var collected = disabled.LastCcdSubdivisionDiagnostics; var collectedReasons = collected.Reasons.ToArray();
            disabled.CollectCcdSubdivisionDiagnostics = false; disabled.Step();
            bool disabledRetains = disabled.Tick == 2 && collected.Collected && collected.Reasons.Count > 0
                && ReferenceEquals(collected, disabled.LastCcdSubdivisionDiagnostics) && collected.Reasons.SequenceEqual(collectedReasons);
            diagnosticPassed = prefixAccepted && lateExact && immutable && disabledRetains && lateAtomic && lateDiagnostic.Tick == 2;
            var diagnosticReport = new RiceCcdDiagnosticFixture("physics-rice-ccd-diagnostics-fixture-v1", diagnosticPassed,
                lateExact, immutable, disabledRetains, lateAtomic, prefixAccepted ? 2 : 0, repeatedRefusals, lateRefusal, lateDiagnostic);
            File.WriteAllText(Path.Combine(output, "ccd-diagnostic-fixture.json"),
                JsonSerializer.Serialize(diagnosticReport, CcdFixtureJson.Default.RiceCcdDiagnosticFixture));
        }
        var dependencies = adaptive ? RunAdaptiveSupportFixture() : null;
        var sphereRows = RunSphereRowFixture();
        var subset = adaptive ? RunAdaptiveSubsetFixture() : null;
        var prediction = adaptive ? RunAdaptivePredictionFixture() : null;
        var bounds = RunSphereBoundsSimdFixture();
        var geometryCache = adaptive ? RunAdaptiveGeometryFixture() : null;
        var initialGrid = adaptive ? RunAdaptiveInitialGridFixture() : null;
        Console.Error.WriteLine("Fixture completed: initial-grid; starting future-ranks");
        var futureRanks = adaptive ? RunAdaptiveFutureRankFixture() : null;
        Console.Error.WriteLine("Fixture completed: future-ranks");
        var report = new RiceCcdReport(adaptive ? "physics-rice-sphere-adaptive-fixtures-v1" : "physics-rice-sphere-ccd-fixtures-v1",
            pileExact && results.All(x => x.Passed) && (dependencies?.Passed ?? true) && sphereRows.Passed && (subset?.Passed ?? true)
                && (prediction?.Passed ?? true) && bounds.Passed && (geometryCache?.Passed ?? true)
                && (initialGrid?.Passed ?? true) && (futureRanks?.Passed ?? true), pileExact,
            baseline.LastStatistics.Substeps, mixed.LastStatistics.Substeps, results.ToArray(), dependencies, sphereRows, subset, prediction, bounds, geometryCache, initialGrid, futureRanks);
        string json = JsonSerializer.Serialize(report, CcdFixtureJson.Default.RiceCcdReport);
        File.WriteAllText(Path.Combine(output, "ccd-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed && diagnosticPassed ? 0 : 1;
    }
}
