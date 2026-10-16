using System.Reflection;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveFutureRankFixture(bool Passed, int Cases, int BoundaryCases,
    int LifetimeCases, int OverflowCases, int ZeroRowCases, bool ScratchAuthority, string[] Failures);

internal static partial class Program
{
    // The reference is the previous ordered linear Future loop. The wide rank
    // cases exercise collection primitives; legal small rosters additionally
    // exercise mapping/state hooks and the actual zero-row Future/guard phases.
    private static RiceAdaptiveFutureRankFixture RunAdaptiveFutureRankFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(RiceGrainWorld);
        Type pairType = type.GetNestedType("AdaptivePairSlot", BindingFlags.NonPublic)!;
        Type stateType = type.GetNestedType("AdaptivePairState", BindingFlags.NonPublic)!;
        Type cursorType = type.GetNestedType("AdaptiveSubsetCursor", BindingFlags.NonPublic)!;
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        FieldInfo Pair(string name) => pairType.GetField(name, flags)!;
        var methods = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
        MethodInfo Method(string name)
        {
            if (!methods.TryGetValue(name, out var method))
                methods.Add(name, method = type.GetMethod(name, flags)!);
            return method;
        }
        var world = new RiceGrainWorld(16, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        // StepPersistent seeds this generation before any FindPersistent call.
        // Generation zero would mistake every empty hash slot for a live slot.
        Method("BeginPersistentContacts").Invoke(world, null);
        Method("BeginAdaptivePairFrontier").Invoke(world, [true]);
        byte[] accepted = world.Save(); var statistics = world.LastStatistics;
        var acceptedWork = world.LastAdaptiveWork;
        var failures = new List<string>();
        int cases = 0, boundaries = 0, lifetimes = 0, overflows = 0, zeroRows = 0;
        void Check(string label, bool passed)
        {
            cases++; if (!passed) failures.Add(label);
            if (!label.StartsWith("boundary-", StringComparison.Ordinal))
                Console.Error.WriteLine($"Future-rank fixture completed: {label}, passed={passed}");
        }
        var ranks = (ulong[])Field("adaptivePreparedPairRanks").GetValue(world)!;
        var slots = (Array)Field("adaptivePairSlots").GetValue(world)!;
        var mapping = (int[])Field("adaptivePairMapping").GetValue(world)!;
        var pairs = ((int A, int B)[])Field("pairs").GetValue(world)!;
        var prepared = (bool[])Field("activePersistentFlags").GetValue(world)!;
        var clocks = (long[])Field("adaptiveMovementClocks").GetValue(world)!;
        var pending = (long[])Field("adaptivePendingMovement").GetValue(world)!;
        var minimum = (long[])Field("adaptiveMinimumExpiry").GetValue(world)!;
        var positions = (GrainVector[])Field("candidatePosition").GetValue(world)!;
        var velocities = (GrainVector[])Field("candidateVelocity").GetValue(world)!;
        var working = (GrainPersistentContact[])Field("workingPersistentContacts").GetValue(world)!;
        long Counter(string name) => (long)Field(name).GetValue(world)!;
        bool Bit(int p) => (ranks[p >> 6] & (1UL << (p & 63))) != 0;
        void Refresh(int p)
        {
            object?[] args = [slots.GetValue(mapping[p])];
            Method("UpdateAdaptivePreparedPairRank").Invoke(world, args);
            slots.SetValue(args[0], mapping[p]);
        }
        void SlotField(int p, string name, object value)
        {
            object slot = slots.GetValue(mapping[p])!;
            Pair(name).SetValue(slot, value); slots.SetValue(slot, mapping[p]);
        }
        void StartSubset()
        {
            Field("adaptiveSubsetGeneration").SetValue(world, (int)Field("adaptiveSubsetGeneration").GetValue(world)! + 1);
            Field("adaptiveSubsetRoot").SetValue(world, 0UL);
            Field("adaptiveFuturePreparedSkips").SetValue(world, 0L);
            Field("adaptiveFutureRankWords").SetValue(world, 0L);
        }
        List<int> DrainSubset()
        {
            object cursor = Activator.CreateInstance(cursorType)!;
            cursorType.GetField("Root", flags)!.SetValue(cursor, Field("adaptiveSubsetRoot").GetValue(world));
            var result = new List<int>();
            while (true)
            {
                object?[] args = [cursor, 0];
                bool found = (bool)Method("NextAdaptiveSubsetPair").Invoke(world, args)!;
                cursor = args[0]!;
                if (!found) return result;
                result.Add((int)args[1]!);
            }
        }
        static bool Prepared(FutureRankSeed seed) => seed.State == "Active" && seed.ContactSlot >= 0 && seed.Flag;
        static bool Retained(FutureRankSeed seed, long clockA, long pendingA, long clockB, long pendingB)
            => seed.State != "Separated" || !(checked(clockA + pendingA) < seed.ExpiryA
                && checked(clockB + pendingB) < seed.ExpiryB);
        (List<int> Visits, List<int> Guard, bool Overflow) Reference(FutureRankSeed[] seeds, long ca = 0, long pa = 8, long cb = 0, long pb = 8)
        {
            var visits = new List<int>(); var guard = new List<int>();
            try
            {
                for (int p = 0; p < seeds.Length; p++)
                {
                    if (!Prepared(seeds[p])) visits.Add(p);
                    if (Retained(seeds[p], ca, pa, cb, pb)) guard.Add(p);
                }
                return (visits, guard, false);
            }
            catch (OverflowException) { return (visits, guard, true); }
        }
        (List<int> Visits, List<int> Guard, bool Overflow) Candidate(FutureRankSeed[] seeds, long ca = 0, long pa = 8, long cb = 0, long pb = 8)
        {
            Field("pairCount").SetValue(world, seeds.Length); StartSubset();
            int word = -1; ulong remaining = 0; var visits = new List<int>();
            try
            {
                while (true)
                {
                    object?[] args = [word, remaining, 0];
                    bool found = (bool)Method("NextAdaptiveDenseFutureRank").Invoke(world, args)!;
                    word = (int)args[0]!; remaining = (ulong)args[1]!;
                    if (!found) break;
                    int p = (int)args[2]!; visits.Add(p);
                    if (Retained(seeds[p], ca, pa, cb, pb)) Method("AddAdaptiveSubsetPair").Invoke(world, [p]);
                }
                return (visits, DrainSubset(), false);
            }
            catch (OverflowException) { return (visits, DrainSubset(), true); }
        }
        void SeedBits(FutureRankSeed[] seeds)
        {
            // Deliberately leave stale high words and last-word tail bits set.
            Array.Fill(ranks, ulong.MaxValue);
            Array.Clear(ranks, 0, (seeds.Length + 63) / 64);
            for (int p = 0; p < seeds.Length; p++) if (Prepared(seeds[p])) ranks[p >> 6] |= 1UL << (p & 63);
            if ((seeds.Length & 63) != 0) ranks[seeds.Length >> 6] |= ulong.MaxValue << (seeds.Length & 63);
        }
        foreach (int count in new[] { 0, 1, 63, 64, 65, 127, 128, 129, 4095, 4096, 4097, 65535, 65536 })
        for (int scenario = 0; scenario < 3; scenario++)
        {
            var seeds = new FutureRankSeed[count];
            for (int p = 0; p < count; p++) seeds[p] = scenario switch
            {
                0 => new("Active", 0, true, 9, 9),
                1 => new("Unknown", -2, false, 9, 9),
                _ => (p & 7) switch
                {
                    0 => new("Active", 0, true, 9, 9),
                    1 => new("Active", 1, false, 9, 9),
                    2 => new("Active", -2, true, 9, 9),
                    3 => new("Unknown", 0, true, 9, 9),
                    4 => new("Separated", -2, false, 9, 9),
                    5 => new("Separated", -2, false, 8, 9),
                    6 => new("Separated", -2, false, 9, 8),
                    _ => new("Separated", -2, false, 7, 7)
                }
            };
            SeedBits(seeds); var expected = Reference(seeds); var actual = Candidate(seeds);
            Check($"boundary-{count}-{scenario}", actual.Visits.SequenceEqual(expected.Visits)
                && actual.Guard.SequenceEqual(expected.Guard) && !actual.Overflow
                && Counter("adaptiveFuturePreparedSkips") == seeds.Count(Prepared)
                && Counter("adaptiveFutureRankWords") == (count + 63) / 64);
            boundaries++;
            Console.Error.WriteLine($"adaptive-future-ranks boundary {count} scenario {scenario} completed; visits={actual.Visits.Count}, guard={actual.Guard.Count}");
        }
        // These cases compare the exception and ordered failing prefix, rather
        // than allowing a Separated pair to disappear behind a prepared bit.
        FutureRankSeed[] overflowSeeds = [new("Active", 0, true, 9, 9), new("Unknown", -2, false, 9, 9), new("Separated", -2, false, 9, 9)];
        foreach (var values in new[] { (long.MaxValue, 1L, 0L, 8L), (0L, 8L, long.MaxValue, 1L), (0L, 9L, long.MaxValue, 1L) })
        {
            SeedBits(overflowSeeds);
            var expected = Reference(overflowSeeds, values.Item1, values.Item2, values.Item3, values.Item4);
            var actual = Candidate(overflowSeeds, values.Item1, values.Item2, values.Item3, values.Item4);
            // On failure the collector may already union later prepared bits;
            // authority is not committed until a completed zero-row phase.
            Check("checked-short-circuit-" + overflows, actual.Overflow == expected.Overflow
                && actual.Visits.SequenceEqual(expected.Visits)
                && (actual.Overflow || actual.Guard.SequenceEqual(expected.Guard)));
            if (actual.Overflow) overflows++;
        }

        void NewRoster(int count)
        {
            Method("BeginAdaptivePairFrontier").Invoke(world, [true]); Array.Clear(prepared);
            int p = 0;
            for (int a = 0; a < world.Count && p < count; a++)
                for (int b = a + 1; b < world.Count && p < count; b++) pairs[p++] = (a, b);
            Field("pairCount").SetValue(world, count);
            Method("SyncAdaptivePairMapping").Invoke(world, null);
        }
        void Activate(int p, int contactSlot, bool flag)
        {
            SlotField(p, "ContactSlot", contactSlot);
            if (contactSlot >= 0) prepared[contactSlot] = flag;
            Method("SetAdaptiveActive").Invoke(world, [mapping[p], Enum.Parse(stateType, "Active")]);
        }
        Console.Error.WriteLine("adaptive-future-ranks lifetime hooks starting");
        NewRoster(65);
        Activate(63, 0, true); Activate(64, 1, false); Activate(0, -2, true);
        Check("activated-and-inactive-hooks", Bit(63) && !Bit(64) && !Bit(0)); lifetimes++;
        Method("SetAdaptiveActive").Invoke(world, [mapping[63], Enum.Parse(stateType, "Unknown")]);
        Check("unknown-clears-prepared", !Bit(63)); lifetimes++;
        Activate(63, 0, true);
        long reach = 2 * (world.RadiusRaw >> 16) + FixtureUnit / 10;
        Method("CertifyAdaptiveSeparatedPair").Invoke(world, [mapping[63], new GrainVector(reach + 1024, 0, 0), reach]);
        Check("separated-clears-prepared", !Bit(63)); lifetimes++;
        Activate(63, 0, true);
        var prefixBits = (ulong[])ranks.Clone(); pairs[65] = (5, 6);
        Field("pairCount").SetValue(world, 66); Method("SyncAdaptivePairMapping").Invoke(world, null);
        Check("mapping-prefix-append", ranks.SequenceEqual(prefixBits) && !Bit(65)); lifetimes++;
        var retainedPair = pairs[63]; pairs[0] = retainedPair;
        Array.Fill(ranks, ulong.MaxValue); Field("pairCount").SetValue(world, 1);
        Field("adaptiveMappingValid").SetValue(world, false); Method("SyncAdaptivePairMapping").Invoke(world, null);
        Check("mapping-reset-reseed", Bit(0) && ranks[0] == 1 && ranks.Skip(1).All(x => x == 0)); lifetimes++;
        prepared[0] = false; Field("adaptiveMappingValid").SetValue(world, false);
        Method("SyncAdaptivePairMapping").Invoke(world, null);
        Check("mapping-reset-inactive-retained", !Bit(0)); lifetimes++;
        // A stale generation's slot must not rewrite the new rank's bit.
        object stale = slots.GetValue(mapping[0])!;
        Pair("Roster").SetValue(stale, (int)Field("adaptiveRosterGeneration").GetValue(world)! - 1);
        Pair("State").SetValue(stale, Enum.Parse(stateType, "Active")); Pair("ContactSlot").SetValue(stale, 0);
        prepared[0] = true; Method("UpdateAdaptivePreparedPairRank").Invoke(world, [stale]);
        Check("stale-roster-ignored", !Bit(0)); lifetimes++;

        // A retained Separated pair is not rechecked. This catches stale bits
        // that only the current-discovery clear, rather than state hooks, removes.
        Console.Error.WriteLine("adaptive-future-ranks current-clear starting");
        for (int body = 0; body < world.Count; body++) positions[body] = new(body * (reach + 1024), 0, 0);
        NewRoster(1); Array.Clear(velocities); Array.Fill(pending, 8L);
        Method("CertifyAdaptiveSeparatedPair").Invoke(world, [mapping[0], positions[1] - positions[0], reach]);
        ranks[0] = 1; Array.Clear(prepared);
        object?[] currentArgs = [0]; Method("PrepareAdaptivePairContacts").Invoke(world, currentArgs);
        Check("current-clear-with-retained-proof", !Bit(0) && (int)currentArgs[0]! == 0); lifetimes++;

        // Actual completed zero-row Future -> guard. Contact rows are distinct;
        // no accepted authority is modified by these private phase calls.
        Console.Error.WriteLine("adaptive-future-ranks actual zero-row Future starting");
        NewRoster(65); Array.Clear(velocities); Array.Fill(pending, 8L); Array.Fill(minimum, 0L);
        var active = (int[])Field("adaptiveActivePairs").GetValue(world)!;
        int activeCount = 0, separatedCount = 0, contacts = 0;
        var phaseSeeds = new FutureRankSeed[65];
        for (int p = 0; p < phaseSeeds.Length; p++)
        {
            FutureRankSeed seed = p is 0 or 63 or 64 ? new("Active", contacts++, true, 9, 9)
                : p == 1 ? new("Active", contacts++, false, 9, 9)
                : p == 2 ? new("Unknown", -2, false, 9, 9)
                : new("Separated", -2, false, p == 3 ? 8 : 9, p == 4 ? 8 : 9);
            phaseSeeds[p] = seed;
            SlotField(p, "State", Enum.Parse(stateType, seed.State)); SlotField(p, "ContactSlot", seed.ContactSlot);
            SlotField(p, "ExpiryA", seed.ExpiryA); SlotField(p, "ExpiryB", seed.ExpiryB);
            SlotField(p, "ActiveIndex", seed.State == "Separated" ? -1 : activeCount);
            if (seed.State == "Separated") separatedCount++; else active[activeCount++] = mapping[p];
            if (seed.ContactSlot >= 0)
            {
                prepared[seed.ContactSlot] = seed.Flag; var (a, b) = pairs[p];
                working[seed.ContactSlot] = new() { A = a, B = b, Normal = GrainVector.UnitX,
                    PositionA = positions[a], PositionB = positions[b], AxisA = GrainVector.UnitZ, AxisB = GrainVector.UnitZ };
            }
            Refresh(p);
        }
        Field("adaptiveActiveCount").SetValue(world, activeCount);
        Field("adaptiveCurrentSeparated").SetValue(world, separatedCount);
        Field("workingPersistentContactCount").SetValue(world, contacts);
        var oldRows = working.AsSpan(0, contacts).ToArray();
        var expectedPhase = Reference(phaseSeeds); var dt = new GrainScalar(1024);
        GrainBowlPose pose = new(default, FixtureUnit, 0, default, default);
        object?[] futureArgs = [pose, dt, 17, true];
        bool added = (bool)Method("PrepareAdaptiveFutureRows").Invoke(world, futureArgs)!;
        Check("actual-zero-row-guard-union", !added && (int)futureArgs[2]! == 17
            && DrainSubset().SequenceEqual(expectedPhase.Guard)
            && oldRows.SequenceEqual(working.AsSpan(0, contacts).ToArray())
            && (bool)Field("adaptiveFutureSubsetReady").GetValue(world)!
            && (bool)Field("adaptiveFutureSubsetIncludesActive").GetValue(world)!); zeroRows++;
        Console.Error.WriteLine("adaptive-future-ranks actual immediate guard starting");
        long beforeProof = Counter("adaptiveGuardProofReuses"), beforeVisits = Counter("adaptiveGuardPairVisits");
        bool fits = (bool)Method("AdaptiveSphereMotionFits").Invoke(world, [dt, 0L, -1L, true])!;
        Check("actual-immediate-guard-reuse", fits && Counter("adaptiveGuardProofReuses") - beforeProof == phaseSeeds.Length - expectedPhase.Guard.Count
            && Counter("adaptiveGuardPairVisits") - beforeVisits == expectedPhase.Guard.Count
            && Counter("adaptiveGuardSubsetReuses") == 1); zeroRows++;

        // A freshly appended/prepared row changes only its visited rank. The
        // iterator already copied this word and cannot skip an unrelated suffix.
        Console.Error.WriteLine("adaptive-future-ranks partial activation cursor starting");
        NewRoster(65); StartSubset(); int denseWord = -1; ulong remainingRanks = 0;
        object?[] firstArgs = [denseWord, remainingRanks, 0];
        bool first = (bool)Method("NextAdaptiveDenseFutureRank").Invoke(world, firstArgs)!;
        Activate(0, 0, true);
        var suffix = new List<int>(); denseWord = (int)firstArgs[0]!; remainingRanks = (ulong)firstArgs[1]!;
        while (true)
        {
            object?[] nextArgs = [denseWord, remainingRanks, 0];
            bool found = (bool)Method("NextAdaptiveDenseFutureRank").Invoke(world, nextArgs)!;
            denseWord = (int)nextArgs[0]!; remainingRanks = (ulong)nextArgs[1]!;
            if (!found) break; suffix.Add((int)nextArgs[2]!);
        }
        Check("partial-activation-private-cursor", first && (int)firstArgs[2]! == 0 && Bit(0)
            && suffix.SequenceEqual(Enumerable.Range(1, 64)) && ranks[0] == 1 && ranks[1] == 0); lifetimes++;
        bool authority = world.Save().SequenceEqual(accepted) && world.LastStatistics == statistics && world.LastAdaptiveWork == acceptedWork;
        Check("scratch-authority", authority);
        return new(failures.Count == 0, cases, boundaries, lifetimes, overflows, zeroRows, authority, failures.ToArray());
    }

    private readonly record struct FutureRankSeed(string State, int ContactSlot, bool Flag, long ExpiryA, long ExpiryB);
}
