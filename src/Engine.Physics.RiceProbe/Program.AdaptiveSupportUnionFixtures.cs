using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveSupportUnionFixtureReport(bool Passed, string Scope, bool AuditCompiled, int Cases,
    int DifferentialGraphs, int DifferentialCalls, int FocusedSupportCalls, int FourPassCases, int ReceiptCases, int OverflowCases,
    int AcceptedPrefixTicks, int RefusalCases, bool? RefusalUnionPathReached,
    long LegacyPostpassLinkedVisits, long UnionCandidateEdges, long UnionPostpassRows,
    long UnionDuplicateEdges, long UnionWords, long UnionPasses, long UnionClearWords,
    RiceAdaptiveSupportFixture FullRowReference, string[] Failures);
[JsonSerializable(typeof(RiceAdaptiveSupportUnionFixtureReport))]
internal partial class RiceSupportUnionJson : JsonSerializerContext { }

internal static partial class Program
{
    private static readonly string[] SupportUnionAuditFieldNames =
    [
        "auditLoadNextSupportLegacyPostpassLinkedVisits", "auditLoadNextSupportUnionCandidateEdges",
        "auditLoadNextSupportUnionPostpassRows", "auditLoadNextSupportUnionDuplicateEdges",
        "auditLoadNextSupportUnionWords", "auditLoadNextSupportUnionPasses", "auditLoadNextSupportUnionClearWords"
    ];

    // Read the linked Physics DLL, not the consumer's compilation symbols.
    private static bool UnionAuditIsCompiled(PreparationAccess access)
        => (bool)access.Field("SupportUnionAuditCompiled").GetRawConstantValue()!;

    private static bool UnionAuditCountersZero(PreparationAccess access, RiceGrainWorld world)
        => SupportUnionAuditFieldNames.All(name => access.Get<long>(world, name) == 0);

    // Both worlds enter the same tracked support implementation. Only the
    // private union flag differs; all numerical rows, gates and old work must
    // remain exact. RosterSeeds is deliberately omitted after consumption:
    // the candidate reuses that private, no-longer-live storage as scratch.
    private sealed class SupportUnionTwin
    {
        internal readonly PreparationAccess Access = new();
        internal readonly RiceGrainWorld Actual, Reference;
        internal readonly byte[] Authority;
        internal int Active;
        internal SupportUnionTwin(int count, int rows)
        {
            Actual = Access.World(count); Reference = Access.World(count); Active = rows;
            Authority = Actual.Save();
            Access.Set(Actual, "adaptiveSupportUnionEnabled", true);
            Access.Set(Reference, "adaptiveSupportUnionEnabled", false);
            foreach (var world in new[] { Actual, Reference })
            {
                Array.Clear(Access.Get<GrainVector[]>(world, "candidateVelocity"));
                Access.Set(world, "activePersistentCount", rows);
                for (int rank = 0; rank < rows; rank++) Access.Get<int[]>(world, "activePersistent")[rank] = rank;
            }
        }
        internal SupportUnionTwin(RiceGrainWorld actual, RiceGrainWorld reference, int rows)
        {
            Actual = actual; Reference = reference; Active = rows; Authority = Actual.Save();
            Access.Set(Actual, "adaptiveSupportUnionEnabled", true);
            Access.Set(Reference, "adaptiveSupportUnionEnabled", false);
        }
        internal void Row(int index, int a, int b, GrainVector direction, long target = 0,
            long gap = -FixtureUnit, long impulse = 0)
        {
            object row = Activator.CreateInstance(Access.RowType)!;
            Access.Row("A").SetValue(row, a); Access.Row("B").SetValue(row, b);
            Access.Row("Direction").SetValue(row, direction); Access.Row("TargetRaw").SetValue(row, target);
            Access.Row("WallVelocity").SetValue(row, new GrainVector(0, FixtureUnit / 3, 0));
            Access.Row("ImpulseRaw").SetValue(row, impulse);
            Access.Row("InverseMassRaw").SetValue(row, (GrainScalar.One
                / (new GrainScalar(b >= 0 ? 2 * FixtureUnit : FixtureUnit) * GrainVector.Dot(direction, direction))).Raw);
            Access.Row("Prepared").SetValue(row, true);
            foreach (var world in new[] { Actual, Reference })
            {
                Access.Get<Array>(world, "sphereNormalRows").SetValue(row, index);
                Access.Get<long[]>(world, "persistentGaps")[index] = gap;
                Access.Get<bool[]>(world, "adaptiveSupportDirty")[index] = true;
            }
        }
        internal void Velocity(int body, GrainVector value, bool snapshot = false)
        {
            foreach (var world in new[] { Actual, Reference })
            {
                Access.Get<GrainVector[]>(world, "candidateVelocity")[body] = value;
                if (snapshot) Access.Get<GrainVector[]>(world, "adaptiveSupportLastVelocity")[body] = value;
            }
        }
        internal bool Same()
        {
            bool same = Actual.Save().AsSpan().SequenceEqual(Authority)
                && Reference.Save().AsSpan().SequenceEqual(Authority)
                && Actual.LastStatistics == Reference.LastStatistics && Actual.LastAdaptiveWork == Reference.LastAdaptiveWork
                && Actual.LastAdaptiveCoverageWork == Reference.LastAdaptiveCoverageWork
                && Actual.LastAdaptiveGeometryWork == Reference.LastAdaptiveGeometryWork;
            foreach (string name in new[] { "candidateVelocity", "candidateMomentum", "solverOmega", "adaptiveSupportLastVelocity" })
                same &= Access.Get<GrainVector[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<GrainVector[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportBodyGeneration", "adaptiveSupportGateGeneration", "adaptiveSupportCutoff" })
                same &= Access.Get<long[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<long[]>(Reference, name));
            foreach (string name in new[] { "activePersistent", "adaptiveSupportRanks", "adaptiveSupportHeads", "adaptiveSupportNextA",
                "adaptiveSupportNextB", "adaptiveSupportTopologyMembership", "adaptiveSupportChangedBodies" })
                same &= Access.Get<int[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<int[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportCurrent", "adaptiveSupportNext", "adaptiveSupportVelocityTouched" })
                same &= Access.Get<ulong[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<ulong[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportDirty", "adaptiveSupportUnsafe", "adaptiveSupportCutoffValid", "adaptiveSupportChangedBody" })
                same &= Access.Get<bool[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<bool[]>(Reference, name));
            // Compare every pre-existing support scalar, including seed and
            // receipt counts, rather than only the published last-Step copy.
            foreach (FieldInfo field in typeof(RiceGrainWorld).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                if (field.Name.StartsWith("adaptiveSupport", StringComparison.Ordinal) && !field.FieldType.IsArray
                    && field.Name != "adaptiveSupportUnionEnabled" && field.Name != "adaptiveSupportUnionPassActive")
                    same &= Equals(field.GetValue(Actual), field.GetValue(Reference));
            same &= Access.Get<int>(Actual, "velocitySolveCount") == Access.Get<int>(Reference, "velocitySolveCount")
                && !Access.Get<bool>(Actual, "adaptiveSupportUnionPassActive")
                && !Access.Get<bool>(Reference, "adaptiveSupportUnionPassActive")
                && !Access.Get<bool>(Actual, "adaptiveSupportRosterReceiptValid")
                && !Access.Get<bool>(Reference, "adaptiveSupportRosterReceiptValid");
            if (!UnionAuditIsCompiled(Access))
                same &= UnionAuditCountersZero(Access, Actual) && UnionAuditCountersZero(Access, Reference);
            var a = Access.Get<Array>(Actual, "sphereNormalRows"); var b = Access.Get<Array>(Reference, "sphereNormalRows");
            for (int rank = 0; rank < Active; rank++)
            {
                int index = Access.Get<int[]>(Actual, "activePersistent")[rank];
                same &= a.GetValue(index)!.Equals(b.GetValue(index)!);
            }
            return same;
        }
        internal string? Call(GrainScalar dt, bool tracked = true)
        {
            foreach (var world in new[] { Actual, Reference }) Access.Set(world, "activePersistentCount", Active);
            string method = tracked ? "SolveAdaptiveSupportTracked" : "SolveAdaptiveSupport";
            string? actual = PreparationError(() => Access.Invoke(Actual, method, dt));
            string? reference = PreparationError(() => Access.Invoke(Reference, method, dt));
            return actual == reference ? actual : "DifferentExceptions:" + actual + "/" + reference;
        }
    }

    private static int RunAdaptiveSupportUnionFixtures(string output)
    {
        const long s = FixtureUnit;
        const string prefix = "auditLoadNextSupport";
        var failures = new List<string>(); var access = new PreparationAccess();
        bool auditCompiled = UnionAuditIsCompiled(access);
        int cases = 0, calls = 0, fourPass = 0, receipts = 0, overflow = 0;
        long linked = 0, candidates = 0, unique = 0, duplicates = 0, words = 0, passes = 0, clears = 0;
        void Check(string label, bool passed) { PreparationCheck(failures, label, passed); cases++; }
        void Accumulate(RiceGrainWorld actual, RiceGrainWorld reference)
        {
            linked += access.Get<long>(reference, prefix + "LegacyPostpassLinkedVisits");
            candidates += access.Get<long>(actual, prefix + "UnionCandidateEdges");
            unique += access.Get<long>(actual, prefix + "UnionPostpassRows");
            duplicates += access.Get<long>(actual, prefix + "UnionDuplicateEdges");
            words += access.Get<long>(actual, prefix + "UnionWords");
            passes += access.Get<long>(actual, prefix + "UnionPasses");
            clears += access.Get<long>(actual, prefix + "UnionClearWords");
        }
        var cold = access.World(1);
        Check("union-default-on", access.Get<bool>(cold, "adaptiveSupportUnionEnabled")
            && !access.Get<bool>(cold, "adaptiveSupportUnionPassActive") && UnionAuditCountersZero(access, cold));

        // Repeat the existing 16 graph / 96 call scenarios with a flag twin,
        // including insertion at rank64, local data invalidation and dt reset.
        const int graphs = 16, bodyCount = 73, rowCount = 137;
        for (int seed = 0; seed < graphs; seed++)
        {
            var random = new Random(0x52494345 + seed);
            var twin = new SupportUnionTwin(bodyCount, rowCount);
            for (int body = 0; body < bodyCount; body++) twin.Velocity(body, new(random.Next(-12, 13) * s + body,
                random.Next(-12, 13) * s - body, random.Next(-12, 13) * s));
            for (int index = 0; index <= rowCount; index++)
            {
                int a = index % bodyCount, b = index % 7 == 0 ? -1 : (a + 1 + index / bodyCount) % bodyCount;
                GrainVector direction = (index % 4) switch
                { 0 => GrainVector.UnitX, 1 => -GrainVector.UnitX, 2 => GrainVector.UnitY, _ => new(46341, 46341, 0) };
                twin.Row(index, a, b, direction, random.Next(0, 13) * s + index % 2,
                    index % 3 == 0 ? 512 : -128, index % 5 == 0 ? 512 * s : index % 3 == 0 ? 256 * s : 0);
            }
            for (int call = 0; call < 6; call++)
            {
                if (call == 2)
                {
                    int body = seed * 13 % bodyCount;
                    twin.Velocity(body, access.Get<GrainVector[]>(twin.Actual, "candidateVelocity")[body]
                        + new GrainVector(-7 * s - 1, 5 * s + 1, 0));
                }
                if (call == 3)
                {
                    foreach (var world in new[] { twin.Actual, twin.Reference })
                    {
                        int[] ranks = access.Get<int[]>(world, "activePersistent");
                        Array.Copy(ranks, 64, ranks, 65, twin.Active - 64); ranks[64] = rowCount;
                        access.Get<bool[]>(world, "adaptiveSupportDirty")[rowCount] = true;
                    }
                    twin.Active++;
                }
                if (call == 4)
                    foreach (var world in new[] { twin.Actual, twin.Reference })
                    {
                        var rows = access.Get<Array>(world, "sphereNormalRows"); object row = rows.GetValue(63)!;
                        access.Row("TargetRaw").SetValue(row, 14 * s + 1); rows.SetValue(row, 63);
                        access.Get<bool[]>(world, "adaptiveSupportDirty")[63] = true;
                    }
                // Direct fixture writes deliberately use the full-Body legacy
                // entrance, exactly like the original graph oracle.
                string? error = twin.Call(new GrainScalar(call == 5 ? s / 2 : s), tracked: false);
                Check($"union-graph-{seed}-call-{call}", error is null && twin.Same()); calls++;
            }
            Accumulate(twin.Actual, twin.Reference);
        }

        // A chain crossing 63/64 and 127/128 keeps changing for four passes.
        // Its shared endpoints add the same row to the provisional union twice;
        // an early row must be re-seeded after a later neighbor changes it.
        var chain = new SupportUnionTwin(130, 137);
        for (int rank = 0; rank < 137; rank++) chain.Row(rank, rank % 130, -1, GrainVector.UnitZ, -s, 0);
        int[] chainRanks = [0, 63, 64, 127, 128, 136];
        for (int at = 0; at < chainRanks.Length; at++) chain.Row(chainRanks[at], at, at + 1, GrainVector.UnitX);
        Check("union-chain-cold-dense", chain.Call(GrainScalar.One) is null && chain.Same()
            && access.Get<long>(chain.Actual, prefix + "UnionPasses") == 0
            && access.Get<long>(chain.Actual, prefix + "UnionClearWords") == 0
            && access.Get<ulong[]>(chain.Actual, "adaptiveSupportRosterSeeds").All(value => value == 0)); calls++;
        Check("union-chain-zero-change", chain.Call(GrainScalar.One) is null && chain.Same()
            && access.Get<long>(chain.Actual, prefix + "UnionPasses") == 0
            && access.Get<long>(chain.Actual, prefix + "UnionCandidateEdges") == 0
            && access.Get<long>(chain.Actual, prefix + "UnionClearWords") == (auditCompiled ? 3 : 0)
            && access.Get<ulong[]>(chain.Actual, "adaptiveSupportRosterSeeds").All(value => value == 0)); calls++;
        chain.Velocity(0, new(8 * s, 0, 0), snapshot: true);
        foreach (var world in new[] { chain.Actual, chain.Reference }) access.Get<bool[]>(world, "adaptiveSupportDirty")[0] = true;
        Check("union-chain-four-passes-boundaries-reseed", chain.Call(GrainScalar.One) is null && chain.Same()
            && (!auditCompiled || access.Get<long>(chain.Actual, prefix + "UnionPasses") == 4
                && access.Get<long>(chain.Actual, prefix + "UnionWords") == 12
                && access.Get<long>(chain.Actual, prefix + "UnionDuplicateEdges") > 0)
            // All six pair rows change on each of four passes. These old
            // numerical work/generation checks remain live in the Primary DLL.
            && access.Get<long>(chain.Actual, "adaptiveSupportSolves") == 24
            && access.Get<long>(chain.Actual, "adaptiveSupportGeneration") == 48
            && chainRanks.All(rank => (access.Get<ulong[]>(chain.Actual, "adaptiveSupportRosterSeeds")[rank >> 6]
                & (1UL << (rank & 63))) != 0)
            && access.Get<ulong[]>(chain.Reference, "adaptiveSupportRosterSeeds").All(value => value == 0)
            && access.Get<GrainVector[]>(chain.Actual, "candidateVelocity")[6].XRaw != 0
            && access.Get<long[]>(chain.Actual, "adaptiveSupportGateGeneration")[0]
                < access.Get<long[]>(chain.Actual, "adaptiveSupportBodyGeneration")[1]);
        calls++; fourPass++;
        long chainCandidates = access.Get<long>(chain.Actual, prefix + "UnionCandidateEdges");
        long chainUnique = access.Get<long>(chain.Actual, prefix + "UnionPostpassRows");
        Check("union-completed-edge-accounting", auditCompiled ? chainCandidates == chainUnique
                + access.Get<long>(chain.Actual, prefix + "UnionDuplicateEdges")
                && access.Get<long>(chain.Reference, prefix + "LegacyPostpassLinkedVisits") == chainCandidates
            : UnionAuditCountersZero(access, chain.Actual) && UnionAuditCountersZero(access, chain.Reference));
        Accumulate(chain.Actual, chain.Reference);

        // Consume an Order receipt before overwriting its scratch, then prove
        // that a subsequent call cannot consume that receipt a second time.
        var rosterOn = new SupportRosterTwin(); var rosterOff = new SupportRosterTwin();
        var roster = new SupportUnionTwin(rosterOn.Actual, rosterOff.Actual, rosterOn.Count + 1);
        rosterOn.Insert(32, 100); rosterOff.Insert(32, 100);
        rosterOn.Impulse(32, GrainVector.UnitX, -4 * s); rosterOff.Impulse(32, GrainVector.UnitX, -4 * s);
        // Each helper also compares receipt versus its original graph path;
        // the outer twin compares ON/OFF receipt counters and state exactly.
        bool onComplete = rosterOn.Complete(true), offComplete = rosterOff.Complete(true);
        Check("union-roster-consume-before-scratch", rosterOn.Receipt && rosterOff.Receipt
            && onComplete && offComplete && roster.Same()
            && (!auditCompiled || access.Get<long>(roster.Actual, prefix + "UnionPasses") > 0)); receipts++;
        onComplete = rosterOn.Complete(false); offComplete = rosterOff.Complete(false);
        Check("union-roster-single-consumption", onComplete && offComplete && roster.Same()); receipts++;
        Accumulate(roster.Actual, roster.Reference);
        Check("union-all-completed-edge-accounting", auditCompiled ? candidates == unique + duplicates
                && linked == candidates && clears >= words && passes > 0
            : linked == 0 && candidates == 0 && unique == 0 && duplicates == 0 && words == 0 && passes == 0 && clears == 0);

        // Fail on B's generation increment after A completed its first union
        // walk. Both retain exactly the same checked partial numerical state;
        // no successful postpass count is claimed for this interrupted pass.
        var partial = new SupportUnionTwin(2, 1); partial.Row(0, 0, 1, GrainVector.UnitX);
        Check("union-partial-cold", partial.Call(GrainScalar.One) is null && partial.Same()); calls++;
        Check("union-partial-sparse", partial.Call(GrainScalar.One) is null && partial.Same()); calls++;
        partial.Velocity(0, new(8 * s, 0, 0), snapshot: true);
        foreach (var world in new[] { partial.Actual, partial.Reference })
        {
            access.Get<bool[]>(world, "adaptiveSupportDirty")[0] = true;
            access.Set(world, "adaptiveSupportGeneration", long.MaxValue - 1);
        }
        Check("union-checked-generation-after-first-walk", partial.Call(GrainScalar.One) == nameof(OverflowException)
            && partial.Same() && (!auditCompiled || access.Get<long>(partial.Actual, prefix + "UnionCandidateEdges") > 0)
            && (access.Get<ulong[]>(partial.Actual, "adaptiveSupportRosterSeeds")[0] & 1UL) != 0
            && access.Get<ulong[]>(partial.Reference, "adaptiveSupportRosterSeeds")[0] == 0
            && access.Get<long>(partial.Actual, prefix + "UnionPasses") == 0
            && !access.Get<bool>(partial.Actual, "adaptiveSupportVelocityTrackingValid")); calls++; overflow++;
        // Reset is unconditional in both Physics variants, including after an
        // interrupted pass. Seed nonzero diagnostics to test the reset itself.
        foreach (var world in new[] { partial.Actual, partial.Reference })
        {
            foreach (string name in SupportUnionAuditFieldNames) access.Set(world, name, 17L);
            access.Invoke(world, "ResetAdaptiveSupportUnionWork");
        }
        Check("union-reset-all-seven-counters", partial.Same() && UnionAuditCountersZero(access, partial.Actual)
            && UnionAuditCountersZero(access, partial.Reference) && access.Get<bool>(partial.Actual, "adaptiveSupportUnionEnabled"));

        // Known late outer-Step refusal after two accepted Ticks. This checks
        // public authority retention separately from the proved private-path
        // failure above. The report explicitly records whether this scene
        // actually reached union work inside the rejected outer Step.
        var refusedBody = new FixtureBody(new(64 * s - 3 * s / 4, 20 * s, 0), new(0, 0, s), new(20 * s, 0, 0));
        byte[] input = ColdSphereSnapshot(RiceSolverMode.SphereAdaptive, [refusedBody]);
        var late = RiceGrainWorld.Load(input); var lateReference = RiceGrainWorld.Load(input);
        access.Set(late, "adaptiveSupportUnionEnabled", true);
        int accepted = 0;
        for (int tick = 0; tick < 2; tick++)
        {
            string? a = UnionStepError(late), b = UnionStepError(lateReference);
            bool exact = a is null && b is null && UnionPublicSame(late, lateReference);
            Check("union-late-prefix-" + tick, exact); if (!exact) break; accepted++;
        }
        byte[] authority = late.Save(); var statistics = late.LastStatistics; var timings = late.LastTimings;
        var work = late.LastAdaptiveWork; var coverage = late.LastAdaptiveCoverageWork;
        var geometry = late.LastAdaptiveGeometryWork; var diagnostics = late.LastCcdSubdivisionDiagnostics;
        string? lateError = UnionStepError(late), lateReferenceError = UnionStepError(lateReference);
        bool? refusalReached = auditCompiled ? access.Get<long>(late, prefix + "UnionCandidateEdges") > 0 : null;
        Check("union-late-refusal-public-retention", accepted == 2 && lateError == "RICE_POSITION" && lateError == lateReferenceError
            && UnionPublicSame(late, lateReference) && late.Save().AsSpan().SequenceEqual(authority) && late.Tick == 2
            && late.LastStatistics == statistics && late.LastTimings == timings && late.LastAdaptiveWork == work
            && late.LastAdaptiveCoverageWork == coverage && late.LastAdaptiveGeometryWork == geometry
            && ReferenceEquals(late.LastCcdSubdivisionDiagnostics, diagnostics)
            && !access.Get<bool>(late, "adaptiveSupportUnionPassActive")
            && (auditCompiled || UnionAuditCountersZero(access, late) && UnionAuditCountersZero(access, lateReference)));
        var loaded = RiceGrainWorld.Load(chain.Authority);
        Check("union-load-cold-default-on", access.Get<bool>(loaded, "adaptiveSupportUnionEnabled")
            && !access.Get<bool>(loaded, "adaptiveSupportUnionPassActive") && loaded.Save().AsSpan().SequenceEqual(chain.Authority)
            && UnionAuditCountersZero(access, loaded));
        var full = RunAdaptiveSupportFixture(); Check("union-existing-full-row-reference", full.Passed);
        var report = new RiceAdaptiveSupportUnionFixtureReport(failures.Count == 0,
            "OFF/ON canonical support, rounded rows, generations, cutoff, pending bitsets and old work exact. "
            + "RosterSeeds alone is consumed private scratch; its actual bits prove the Primary chain/partial path. "
            + "AuditCompiled reflects the Physics DLL. RefusalUnionPathReached=null means audit disabled and outer-refusal reach uncounted; "
            + "false means audit enabled without observed reach. No timing claim.",
            auditCompiled, cases, graphs, graphs * 6, calls - graphs * 6, fourPass, receipts, overflow, accepted, 1, refusalReached,
            linked, candidates, unique, duplicates, words, passes, clears, full, failures.ToArray());
        string json = JsonSerializer.Serialize(report, RiceSupportUnionJson.Default.RiceAdaptiveSupportUnionFixtureReport);
        File.WriteAllText(Path.Combine(output, "support-union-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    private static string? UnionStepError(RiceGrainWorld world)
    {
        try { world.Step(); return null; }
        catch (RigidBodyException exception) { return exception.Code; }
    }

    private static bool UnionPublicSame(RiceGrainWorld actual, RiceGrainWorld reference)
        => actual.Save().AsSpan().SequenceEqual(reference.Save()) && actual.LastStatistics == reference.LastStatistics
            && actual.LastAdaptiveWork == reference.LastAdaptiveWork
            && actual.LastAdaptiveCoverageWork == reference.LastAdaptiveCoverageWork
            && actual.LastAdaptiveGeometryWork == reference.LastAdaptiveGeometryWork;
}
