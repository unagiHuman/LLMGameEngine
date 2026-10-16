using System.Reflection;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveSubsetFixture(bool Passed, int Cases, int SparseCases, int DenseCases);

internal static partial class Program
{
    // The oracle visits all synthetic slots without consulting endpoint minima,
    // adjacency, active lists or bitsets. Roster ranks cross both word levels.
    private static RiceAdaptiveSubsetFixture RunAdaptiveSubsetFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(RiceGrainWorld);
        Type pairType = type.GetNestedType("AdaptivePairSlot", BindingFlags.NonPublic)!;
        Type stateType = type.GetNestedType("AdaptivePairState", BindingFlags.NonPublic)!;
        Type cursorType = type.GetNestedType("AdaptiveSubsetCursor", BindingFlags.NonPublic)!;
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        FieldInfo Pair(string name) => pairType.GetField(name, flags)!;
        var gather = type.GetMethod("PrepareAdaptivePairSubset", flags)!;
        var next = type.GetMethod("NextAdaptiveSubsetPair", flags)!;
        var begin = type.GetMethod("BeginAdaptivePairFrontier", flags)!;
        var world = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        bool passed = true; int cases = 0, sparse = 0, dense = 0;
        int[] ranks = [0, 63, 64, 4095, 4096, 65535];
        int[] aBodies = [0, 1, 2, 3, 0, 6], bBodies = [1, 2, 3, 4, 5, 7];
        string[] states = ["Unknown", "Active", "Active", "Separated", "Separated", "Separated"];
        foreach (bool future in new[] { true, false })
        for (int scenario = 0; scenario < 4; scenario++)
        {
            begin.Invoke(world, [true]);
            var slots = (Array)Field("adaptivePairSlots").GetValue(world)!;
            var heads = (int[])Field("adaptiveIncidentHeads").GetValue(world)!;
            var active = (int[])Field("adaptiveActivePairs").GetValue(world)!;
            var clocks = (long[])Field("adaptiveMovementClocks").GetValue(world)!;
            var pending = (long[])Field("adaptivePendingMovement").GetValue(world)!;
            var minimum = (long[])Field("adaptiveMinimumExpiry").GetValue(world)!;
            var prepared = (bool[])Field("activePersistentFlags").GetValue(world)!;
            Array.Clear(prepared); prepared[0] = true;
            Array.Fill(pending, 8L);
            Field("adaptiveRosterGeneration").SetValue(world, 1);
            Field("adaptiveActiveCount").SetValue(world, 3);
            Field("adaptivePairCount").SetValue(world, ranks.Length);
            Field("pairCount").SetValue(world, 65536);
            for (int slot = 0; slot < ranks.Length; slot++)
            {
                int a = aBodies[slot], b = bBodies[slot];
                long expiryA = slot == 4 ? 8 : 50, expiryB = slot == 5 ? 100 : 50;
                object pair = Activator.CreateInstance(pairType)!;
                Pair("A").SetValue(pair, a); Pair("B").SetValue(pair, b);
                Pair("State").SetValue(pair, Enum.Parse(stateType, states[slot]));
                Pair("Roster").SetValue(pair, 1); Pair("RosterIndex").SetValue(pair, ranks[slot]);
                Pair("ContactSlot").SetValue(pair, slot == 1 ? 0 : slot == 2 ? 1 : -2);
                Pair("ExpiryA").SetValue(pair, expiryA); Pair("ExpiryB").SetValue(pair, expiryB);
                Pair("NextA").SetValue(pair, heads[a]); Pair("NextB").SetValue(pair, heads[b]);
                heads[a] = heads[b] = slot; slots.SetValue(pair, slot);
                if (slot < 3) active[slot] = slot;
                else
                {
                    minimum[a] = Math.Min(minimum[a], expiryA);
                    minimum[b] = Math.Min(minimum[b], expiryB);
                }
            }
            if (scenario == 1) pending[7] = 100; // B expiry equality, highest rank.
            if (scenario == 2) { minimum[4] = 0; pending[4] = 50; } // Stale minimum and group boundary equality.
            if (scenario == 3) pending[3] = pending[4] = pending[7] = 100; // Dense fallback.
            var expected = new List<int>();
            for (int slot = 0; slot < ranks.Length; slot++)
            {
                object pair = slots.GetValue(slot)!;
                bool separated = states[slot] == "Separated";
                if (separated)
                {
                    if (checked(clocks[aBodies[slot]] + pending[aBodies[slot]]) < (long)Pair("ExpiryA").GetValue(pair)!
                        && checked(clocks[bBodies[slot]] + pending[bBodies[slot]]) < (long)Pair("ExpiryB").GetValue(pair)!) continue;
                }
                else if (future && states[slot] == "Active" && slot == 1 && prepared[0]) continue;
                expected.Add(ranks[slot]);
            }
            gather.Invoke(world, [future]); cases++;
            bool fallback = (bool)Field("adaptiveSubsetDense").GetValue(world)!;
            if (scenario == 3) { dense++; passed &= fallback; continue; }
            sparse++; passed &= !fallback;
            object cursor = Activator.CreateInstance(cursorType)!;
            cursorType.GetField("Root", flags)!.SetValue(cursor, Field("adaptiveSubsetRoot").GetValue(world));
            var observed = new List<int>();
            while (true)
            {
                object?[] arguments = [cursor, 0];
                bool found = (bool)next.Invoke(world, arguments)!; cursor = arguments[0]!;
                if (!found) break;
                observed.Add((int)arguments[1]!);
            }
            passed &= observed.SequenceEqual(expected);
            if (scenario == 2) passed &= minimum[4] == 50;
        }
        return new(passed, cases, sparse, dense);
    }
}
