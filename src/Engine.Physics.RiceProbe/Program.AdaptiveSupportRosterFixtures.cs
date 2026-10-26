using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveSupportRosterFixtureReport(bool Passed, string Scope, int Cases,
    int ReuseCases, int FallbackCases, int InvalidationCases, int OverflowCases,
    long ReusedRows, long ReusedRankPrefix, string[] Failures);
[JsonSerializable(typeof(RiceAdaptiveSupportRosterFixtureReport))]
internal partial class RiceSupportRosterJson : JsonSerializerContext { }

internal static partial class Program
{
    // The twin always executes the original Order wrapper and full graph/rank/
    // seed registration. Both retain the separately checked touched-body path.
    private sealed class SupportRosterTwin
    {
        internal readonly PreparationAccess Access = new();
        internal readonly RiceGrainWorld Actual, Reference;
        internal readonly byte[] Authority;
        internal readonly GrainScalar Dt = new(FixtureUnit);
        internal bool Receipt, IntermediateSame;
        internal int Count;
        internal SupportRosterTwin(bool warmGraph = true)
        {
            Actual = Access.World(130); Reference = Access.World(130); Authority = Actual.Save();
            const int rows = 132; Count = rows;
            foreach (var world in new[] { Actual, Reference })
            {
                Array.Clear(Access.Get<GrainVector[]>(world, "candidateVelocity"));
                var contacts = Access.Get<GrainPersistentContact[]>(world, "workingPersistentContacts");
                var flags = Access.Get<bool[]>(world, "activePersistentFlags");
                for (int slot = 0; slot < rows; slot++)
                {
                    int a = 1 + slot / 2, b = slot % 2 == 0 ? -1 : a + 1;
                    contacts[slot] = new() { A = a, B = b, Normal = GrainVector.UnitX };
                    flags[slot] = true;
                    PrepareRow(world, slot, a, b, slot == 63 ? FixtureUnit : -FixtureUnit, slot == 63 ? -FixtureUnit : 0,
                        slot == 63 ? 512 * FixtureUnit : 0);
                }
                Access.Set(world, "workingPersistentContactCount", rows); Access.Set(world, "activePersistentCount", rows);
                Access.Invoke(world, "OrderSphereActiveContacts");
                Access.Invoke(world, "SolveAdaptiveSupportTracked", Dt);
                if (warmGraph) Access.Invoke(world, "SolveAdaptiveSupportTracked", Dt);
            }
        }
        internal void PrepareRow(RiceGrainWorld world, int slot, int a, int b, long target, long gap, long impulse = 0)
        {
            object row = Activator.CreateInstance(Access.RowType)!;
            Access.Row("A").SetValue(row, a); Access.Row("B").SetValue(row, b);
            Access.Row("Direction").SetValue(row, GrainVector.UnitX); Access.Row("TargetRaw").SetValue(row, target);
            Access.Row("ImpulseRaw").SetValue(row, impulse);
            Access.Row("InverseMassRaw").SetValue(row, b >= 0 ? FixtureUnit / 2 : FixtureUnit);
            Access.Row("Prepared").SetValue(row, true);
            Access.Get<Array>(world, "sphereNormalRows").SetValue(row, slot);
            Access.Get<long[]>(world, "persistentGaps")[slot] = gap;
            Access.Get<bool[]>(world, "adaptiveSupportDirty")[slot] = true;
        }
        internal void Insert(int a, int b, int declaredNewCount = 1)
        {
            int slot = Count++;
            foreach (var world in new[] { Actual, Reference })
            {
                Access.Get<GrainPersistentContact[]>(world, "workingPersistentContacts")[slot] = new()
                    { A = a, B = b, Normal = GrainVector.UnitX };
                Access.Get<bool[]>(world, "activePersistentFlags")[slot] = true;
                Access.Get<int[]>(world, "adaptiveNewRows")[0] = slot;
                Access.Set(world, "workingPersistentContactCount", Count); Access.Set(world, "activePersistentCount", Count);
            }
            Receipt = (bool)Access.Invoke(Actual, "OrderSphereActiveContactsWithSupportReceipt", Dt, declaredNewCount)!;
            Access.Invoke(Reference, "OrderSphereActiveContacts");
            // Capture alone must not change old support state or counters.
            IntermediateSame = Same();
            foreach (var world in new[] { Actual, Reference }) PrepareRow(world, slot, a, b, 0, -128);
        }
        internal void Impulse(int body, GrainVector direction, long value)
        {
            object row = Activator.CreateInstance(Access.RowType)!;
            Access.Row("A").SetValue(row, body); Access.Row("B").SetValue(row, -1);
            Access.Row("Direction").SetValue(row, direction);
            foreach (var world in new[] { Actual, Reference }) Access.Invoke(world, "ApplySphereNormal", row, new GrainScalar(value));
        }
        internal bool Same()
        {
            bool same = Actual.Save().AsSpan().SequenceEqual(Authority)
                && Reference.Save().AsSpan().SequenceEqual(Authority)
                && Actual.LastStatistics == Reference.LastStatistics && Actual.LastAdaptiveWork == Reference.LastAdaptiveWork;
            foreach (string name in new[] { "candidateVelocity", "candidateMomentum", "solverOmega", "adaptiveSupportLastVelocity" })
                same &= Access.Get<GrainVector[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<GrainVector[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportBodyGeneration", "adaptiveSupportGateGeneration", "adaptiveSupportCutoff" })
                same &= Access.Get<long[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<long[]>(Reference, name));
            foreach (string name in new[] { "activePersistent", "sphereCanonicalSlots", "adaptiveSupportRanks", "adaptiveSupportHeads",
                "adaptiveSupportNextA", "adaptiveSupportNextB", "adaptiveSupportTopologyMembership" })
                same &= Access.Get<int[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<int[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportCurrent", "adaptiveSupportNext", "adaptiveSupportVelocityTouched" })
                same &= Access.Get<ulong[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<ulong[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportDirty", "adaptiveSupportUnsafe", "adaptiveSupportCutoffValid", "activePersistentFlags" })
                same &= Access.Get<bool[]>(Actual, name).AsSpan().SequenceEqual(Access.Get<bool[]>(Reference, name));
            foreach (string name in new[] { "adaptiveSupportGeneration", "adaptiveSupportStepRaw", "adaptiveSupportRowChecks", "adaptiveSupportSolves",
                "adaptiveSupportSeeds", "adaptiveSupportGraphRows", "adaptiveSupportTopologyBuildRows", "adaptiveSupportTopologyReuseRows",
                "adaptiveSupportCutoffDivisorReuses", "adaptiveSupportVelocityBodyChecks", "adaptiveSupportVelocityCopyBodies", "adaptiveSupportVelocityTrackedCalls" })
                same &= Access.Get<long>(Actual, name) == Access.Get<long>(Reference, name);
            foreach (string name in new[] { "activePersistentCount", "workingPersistentContactCount", "sphereCanonicalCount", "velocitySolveCount",
                "adaptiveSupportTopologyGeneration", "adaptiveSupportRosterRankedCount" })
                same &= Access.Get<int>(Actual, name) == Access.Get<int>(Reference, name);
            foreach (string name in new[] { "adaptiveSupportCacheValid", "adaptiveSupportTopologyValid", "adaptiveSupportVelocityTrackingValid" })
                same &= Access.Get<bool>(Actual, name) == Access.Get<bool>(Reference, name);
            var actualRows = Access.Get<Array>(Actual, "sphereNormalRows"); var referenceRows = Access.Get<Array>(Reference, "sphereNormalRows");
            for (int slot = 0; slot < Count; slot++) same &= actualRows.GetValue(slot)!.Equals(referenceRows.GetValue(slot)!);
            return same;
        }
        internal bool Complete(bool expectedReuse, GrainScalar? dt = null, int newCount = 1, bool expectOverflow = false)
        {
            long before = Access.Get<long>(Actual, "adaptiveSupportRosterReceiptCalls");
            string? ae = PreparationError(() => Access.Invoke(Actual, "SolveAdaptiveSupportTrackedWithRosterReceipt", dt ?? Dt, newCount, Receipt));
            string? be = PreparationError(() => Access.Invoke(Reference, "SolveAdaptiveSupportTracked", dt ?? Dt));
            return IntermediateSame && Same() && ae == be && (expectOverflow ? ae == nameof(OverflowException) : ae is null)
                && Access.Get<long>(Actual, "adaptiveSupportRosterReceiptCalls") - before == (expectedReuse ? 1 : 0)
                && !Access.Get<bool>(Actual, "adaptiveSupportRosterReceiptValid");
        }
    }

    private static int RunAdaptiveSupportRosterFixtures(string output)
    {
        var failures = new List<string>(); int cases = 0, reuses = 0, fallback = 0, invalidations = 0, overflow = 0;
        long reusedRows = 0, prefixes = 0;
        void Check(string label, bool passed) { PreparationCheck(failures, label, passed); cases++; }
        void Accumulate(SupportRosterTwin twin)
        {
            reusedRows += twin.Access.Get<long>(twin.Actual, "adaptiveSupportRosterReceiptRows");
            prefixes += twin.Access.Get<long>(twin.Actual, "adaptiveSupportRankPrefixReuses");
        }
        foreach ((int a, int b, int prefix) in new[] { (129, -1, 132), (32, 100, 64), (0, -1, 0) })
        {
            var twin = new SupportRosterTwin(); twin.Insert(a, b);
            Check($"roster-insert-{a}-{b}", twin.Receipt == (prefix > 0) && twin.Complete(prefix > 0)
                && twin.Access.Get<long>(twin.Actual, "adaptiveSupportRankPrefixReuses") == prefix);
            if (prefix > 0) reuses++; else fallback++;
            Check($"roster-single-consumption-{a}-{b}", twin.Complete(false)); invalidations++;
            Accumulate(twin);
        }
        {
            var twin = new SupportRosterTwin(); twin.Insert(129, -1);
            long generation = twin.Access.Get<long>(twin.Actual, "adaptiveSupportGeneration");
            twin.Impulse(3, GrainVector.UnitY, 3 * FixtureUnit); twin.Impulse(3, GrainVector.UnitY, -3 * FixtureUnit);
            Check("roster-cancelled-velocity", twin.Receipt && twin.Complete(true)
                && twin.Access.Get<long>(twin.Actual, "adaptiveSupportGeneration") == generation); reuses++;
            Accumulate(twin);
        }
        {
            var twin = new SupportRosterTwin(); twin.Insert(32, 100);
            // Reverse registration must still invalidate Bodies in ascending
            // order after the complete canonical initial seed union.
            twin.Impulse(129, GrainVector.UnitY, 1); twin.Impulse(64, GrainVector.UnitY, 1); twin.Impulse(2, GrainVector.UnitY, 1);
            Check("roster-reverse-body-registration", twin.Receipt && twin.Complete(true)); reuses++;
            Accumulate(twin);
        }
        {
            var twin = new SupportRosterTwin(); twin.Insert(32, 100);
            twin.Impulse(32, GrainVector.UnitX, -4 * FixtureUnit);
            Check("roster-unsafe-dirty-generation-seeds", twin.Receipt && twin.Complete(true)); reuses++;
            Accumulate(twin);
        }
        {
            var twin = new SupportRosterTwin(false); twin.Insert(129, -1);
            Check("roster-cold-first-sparse-full-graph", !twin.Receipt && twin.Complete(false)); fallback++;
        }
        {
            var twin = new SupportRosterTwin(); twin.Insert(129, -1, 2);
            Check("roster-declared-delta-mismatch", !twin.Receipt && twin.Complete(false, newCount: 2)); fallback++;
        }
        foreach (string mutation in new[] { "generation", "topology", "tracking", "old-order", "invalidate", "dt", "new-count", "full-prepare", "begin" })
        {
            var twin = new SupportRosterTwin(); twin.Insert(129, -1);
            foreach (var world in new[] { twin.Actual, twin.Reference })
            {
                switch (mutation)
                {
                    case "generation": twin.Access.Set(world, "adaptiveSupportGeneration", twin.Access.Get<long>(world, "adaptiveSupportGeneration") + 1); break;
                    case "topology": twin.Access.Set(world, "adaptiveSupportTopologyValid", false); break;
                    case "tracking": twin.Access.Invoke(world, "ResetAdaptiveSupportVelocityTracking", false); break;
                    case "old-order": twin.Access.Invoke(world, "OrderSphereActiveContacts"); break;
                    case "invalidate": twin.Access.Invoke(world, "InvalidateAdaptiveSupportRosterReceipt"); break;
                    case "full-prepare":
                        twin.Access.Set(world, "activePersistentCount", 0);
                        twin.Access.Invoke(world, "PrepareSphereCcdRows", new GrainBowlPose(default, FixtureUnit, 0, default, default), twin.Dt);
                        twin.Access.Set(world, "activePersistentCount", twin.Count); break;
                    case "begin": twin.Access.Invoke(world, "BeginAdaptivePairFrontier", false); break;
                }
            }
            Check("roster-same-call-invalid-" + mutation, twin.Receipt && twin.Complete(false,
                mutation == "dt" ? new GrainScalar(FixtureUnit / 2) : null, mutation == "new-count" ? 2 : 1));
            invalidations++; fallback++;
        }
        {
            var twin = new SupportRosterTwin();
            foreach (var world in new[] { twin.Actual, twin.Reference }) twin.Access.Set(world, "adaptiveSupportGeneration", long.MaxValue - 1);
            twin.Insert(129, -1);
            twin.Impulse(129, GrainVector.UnitY, 1); twin.Impulse(64, GrainVector.UnitY, 1);
            Check("roster-checked-generation-partial-state", twin.Receipt && twin.Complete(true, expectOverflow: true)
                && !twin.Access.Get<bool>(twin.Actual, "adaptiveSupportVelocityTrackingValid")); overflow++;
            Accumulate(twin);
        }
        {
            var twin = new SupportRosterTwin(); var loaded = RiceGrainWorld.Load(twin.Authority);
            Check("roster-load-cold", !twin.Access.Get<bool>(loaded, "adaptiveSupportRosterReceiptValid")
                && twin.Access.Get<int>(loaded, "adaptiveSupportRosterRankedCount") == 0
                && loaded.Save().AsSpan().SequenceEqual(twin.Authority)); invalidations++;
        }
        var report = new RiceAdaptiveSupportRosterFixtureReport(failures.Count == 0,
            "Order-to-Support receipt versus original full graph registration; intermediate/partial old state exact, no timing claim.",
            cases, reuses, fallback, invalidations, overflow, reusedRows, prefixes, failures.ToArray());
        string json = JsonSerializer.Serialize(report, RiceSupportRosterJson.Default.RiceAdaptiveSupportRosterFixtureReport);
        File.WriteAllText(Path.Combine(output, "support-roster-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }
}
