using System.Reflection;
using System.Runtime.Intrinsics.X86;
using Engine.Physics.Grains;

internal sealed record RiceSphereBoundsSimdFixture(bool Passed, bool Avx2Available, int Cases, int VectorCases,
    int CapacityCases, int OverflowCases, int BuildCases);

internal static partial class Program
{
    private readonly record struct SphereBoundsFixtureBox(GrainVector Minimum, GrainVector Maximum);

    // The oracle keeps the old scalar nested loop and append arithmetic. It
    // does not read SoA columns, vector masks, or the production append helper.
    private static RiceSphereBoundsSimdFixture RunSphereBoundsSimdFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const long s = FixtureUnit;
        Type type = typeof(RiceGrainWorld);
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        var initialize = type.GetMethod("InitializeSphereSweeps", flags)!;
        var build = type.GetMethod("BuildSphereSweeps", flags)!;
        Type boxType = type.GetNestedType("GrainSweepBox", BindingFlags.NonPublic)!;
        var minimumField = boxType.GetField("Minimum", flags)!;
        var maximumField = boxType.GetField("Maximum", flags)!;
        bool passed = true; int cases = 0, vectorCases = 0, capacityCases = 0, overflowCases = 0, buildCases = 0;

        GrainVector[] Positions(RiceGrainWorld world) => (GrainVector[])Field("candidatePosition").GetValue(world)!;
        (int A, int B)[] Pairs(RiceGrainWorld world) => ((int A, int B)[])Field("pairs").GetValue(world)!;
        ulong[] Members(RiceGrainWorld world) => (ulong[])Field("sphereSweepMembers").GetValue(world)!;
        int[] Order(RiceGrainWorld world) => (int[])Field("sphereSweepOrder").GetValue(world)!;
        int PairCount(RiceGrainWorld world) => (int)Field("pairCount").GetValue(world)!;

        void WriteBoxes(RiceGrainWorld world, SphereBoundsFixtureBox[] boxes)
        {
            var target = (Array)Field("sphereSweeps").GetValue(world)!;
            var order = Order(world);
            for (int body = 0; body < boxes.Length; body++)
            {
                object box = Activator.CreateInstance(boxType)!;
                minimumField.SetValue(box, boxes[body].Minimum); maximumField.SetValue(box, boxes[body].Maximum);
                target.SetValue(box, body); order[body] = body;
            }
            Array.Sort(order, (a, b) =>
            {
                int comparison = boxes[a].Minimum.XRaw.CompareTo(boxes[b].Minimum.XRaw);
                return comparison == 0 ? a.CompareTo(b) : comparison;
            });
        }

        void Seed(RiceGrainWorld world, GrainVector[] positions, int freeSlots, bool duplicate)
        {
            positions.CopyTo(Positions(world), 0);
            Array.Clear(Pairs(world)); Array.Clear(Members(world));
            int initial = freeSlots < 0 ? 0 : Pairs(world).Length - freeSlots;
            if (duplicate && positions.Length > 1)
            {
                if (initial == 0) initial = 1;
                Pairs(world)[0] = (0, 1); Members(world)[1 / 64] |= 1UL << (1 % 64);
            }
            Field("pairCount").SetValue(world, initial);
            Field("pairRevision").SetValue(world, int.MaxValue);
            Field("sphereSweptPairs").SetValue(world, false);
        }

        bool SameState(RiceGrainWorld actual, RiceGrainWorld reference)
            => PairCount(actual) == PairCount(reference)
                && Pairs(actual).AsSpan().SequenceEqual(Pairs(reference))
                && Members(actual).AsSpan().SequenceEqual(Members(reference))
                && Order(actual).AsSpan().SequenceEqual(Order(reference))
                && (int)Field("pairRevision").GetValue(actual)! == (int)Field("pairRevision").GetValue(reference)!
                && (bool)Field("sphereSweptPairs").GetValue(actual)! == (bool)Field("sphereSweptPairs").GetValue(reference)!;

        bool OracleEnumerate(RiceGrainWorld world, SphereBoundsFixtureBox[] boxes, ref bool added, ref bool replay)
        {
            int count = boxes.Length, stride = (count + 63) / 64;
            var order = Order(world); var positions = Positions(world); var members = Members(world); var pairs = Pairs(world);
            int pairCount = PairCount(world);
            long radius = world.RadiusRaw >> 16;
            try
            {
                for (int at = 0; at < count; at++)
                {
                    int i = order[at]; var a = boxes[i];
                    for (int next = at + 1; next < count; next++)
                    {
                        int j = order[next]; var b = boxes[j];
                        if (b.Minimum.XRaw > a.Maximum.XRaw) break;
                        if (b.Minimum.YRaw > a.Maximum.YRaw || a.Minimum.YRaw > b.Maximum.YRaw
                            || b.Minimum.ZRaw > a.Maximum.ZRaw || a.Minimum.ZRaw > b.Maximum.ZRaw) continue;
                        int first = Math.Min(i, j), second = Math.Max(i, j), slot = first * stride + second / 64;
                        ulong bit = 1UL << (second % 64);
                        if ((members[slot] & bit) != 0) continue;
                        if (pairCount == pairs.Length) return false;
                        members[slot] |= bit; pairs[pairCount++] = (first, second); added = true;
                        var delta = positions[second] - positions[first];
                        long reach = 2 * radius + s / 10 + 4;
                        replay |= world.SolverMode == RiceSolverMode.SphereAdaptive
                            || Math.Abs(delta.XRaw) <= reach && Math.Abs(delta.YRaw) <= reach && Math.Abs(delta.ZRaw) <= reach;
                    }
                }
                return true;
            }
            finally { Field("pairCount").SetValue(world, pairCount); }
        }

        void Check(RiceGrainWorld actual, RiceGrainWorld reference, SphereBoundsFixtureBox[] boxes,
            GrainVector[] positions, int freeSlots = -1, bool duplicate = false, bool expectOverflow = false)
        {
            foreach (bool simd in new[] { false, true })
            {
                Seed(actual, positions, freeSlots, duplicate); Seed(reference, positions, freeSlots, duplicate);
                WriteBoxes(actual, boxes); WriteBoxes(reference, boxes);
                bool added = false, replay = false, expectedAdded = false, expectedReplay = false;
                bool complete = false, expectedComplete = false, overflow = false, expectedOverflow = false;
                long batchesBefore = (long)Field("sphereBoundsSimdBatches").GetValue(actual)!;
                try { complete = actual.EnumerateSphereSweepBounds(simd, ref added, ref replay); }
                catch (OverflowException) { overflow = true; }
                try { expectedComplete = OracleEnumerate(reference, boxes, ref expectedAdded, ref expectedReplay); }
                catch (OverflowException) { expectedOverflow = true; }
                passed &= overflow == expectedOverflow && overflow == expectOverflow
                    && complete == expectedComplete && added == expectedAdded && replay == expectedReplay
                    && SameState(actual, reference);
                cases++;
                if ((long)Field("sphereBoundsSimdBatches").GetValue(actual)! > batchesBefore) vectorCases++;
                if (freeSlots >= 0) capacityCases++;
                if (expectedOverflow) overflowCases++;
            }
        }

        SphereBoundsFixtureBox Box(long minX, long minY, long minZ, long maxX, long maxY, long maxZ)
            => new(new(minX, minY, minZ), new(maxX, maxY, maxZ));

        foreach (int count in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 17, 73 })
        {
            var actual = new RiceGrainWorld(count, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64);
            var reference = new RiceGrainWorld(count, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64);
            initialize.Invoke(actual, null); initialize.Invoke(reference, null);
            var boxes = new SphereBoundsFixtureBox[count];
            var positions = Enumerable.Range(0, count).Select(i => new GrainVector(i * 31, -i * 17, i * 5)).ToArray();
            for (int pattern = 0; pattern < 16; pattern++)
            {
                boxes[0] = Box(0, -1, -1, 100, 1, 1);
                for (int i = 1; i < count; i++)
                    boxes[i] = Box(0, (pattern & (1 << ((i - 1) & 3))) != 0 ? 1 : 2, -1, 100, 3, 1);
                Check(actual, reference, boxes, positions, duplicate: pattern == 7);
            }
            long[] extremes = [long.MinValue, long.MinValue + 1, -2, -1, 0, 1, 2, long.MaxValue - 1, long.MaxValue];
            for (int shift = 0; shift < 4; shift++)
            {
                for (int i = 0; i < count; i++)
                {
                    long x = extremes[(i * 5 + shift) % extremes.Length];
                    long y = extremes[(i + shift) % extremes.Length], z = extremes[(i * 7 + shift) % extremes.Length];
                    boxes[i] = Box(x, y, z, long.MaxValue, y, z);
                }
                Check(actual, reference, boxes, positions);
            }
            for (int cutoff = 0; cutoff <= 4; cutoff++)
            {
                boxes[0] = Box(-1, -1, -1, 0, 1, 1);
                for (int i = 1; i < count; i++) boxes[i] = Box(i <= cutoff ? 0 : 1, -1, -1, 1, 1, 1);
                Check(actual, reference, boxes, positions);
            }
            Array.Fill(boxes, Box(0, -1, -1, 100, 1, 1));
            for (int slots = 0; slots <= 5; slots++) Check(actual, reference, boxes, positions, slots, duplicate: slots % 2 == 0);
            if (count >= 5)
            {
                for (int lane = 1; lane <= 4; lane++)
                {
                    var bad = (GrainVector[])positions.Clone(); bad[0] = default;
                    bad[lane] = new(long.MinValue, 0, 0);
                    Check(actual, reference, boxes, bad, expectOverflow: true); // checked Math.Abs after partial append
                }
                var subtraction = (GrainVector[])positions.Clone(); subtraction[0] = new(long.MinValue, 0, 0);
                Check(actual, reference, boxes, subtraction, expectOverflow: true); // checked delta before replay
            }

            // Full preparation oracle retains checked mean accumulation and the
            // original per-component Q16 products, then the independent scan.
            bool OracleBuild(GrainScalar dt, bool reset, ref bool added, ref bool replay)
            {
                var velocity = (GrainVector[])Field("candidateVelocity").GetValue(reference)!;
                var p = Positions(reference); long x = 0, y = 0, z = 0;
                if (reset)
                {
                    Array.Clear(Members(reference)); Field("pairCount").SetValue(reference, 0);
                    Field("pairRevision").SetValue(reference, unchecked((int)Field("pairRevision").GetValue(reference)! + 1));
                }
                for (int i = 0; i < count; i++)
                { x = checked(x + velocity[i].XRaw); y = checked(y + velocity[i].YRaw); z = checked(z + velocity[i].ZRaw); }
                var common = new GrainVector(x / count, y / count, z / count);
                long extent = (reference.RadiusRaw >> 16) + s / 20 + 16;
                for (int i = 0; i < count; i++)
                {
                    var q = p[i] + (velocity[i] - common) * dt;
                    boxes[i] = Box(Math.Min(p[i].XRaw, q.XRaw) - extent, Math.Min(p[i].YRaw, q.YRaw) - extent,
                        Math.Min(p[i].ZRaw, q.ZRaw) - extent, Math.Max(p[i].XRaw, q.XRaw) + extent,
                        Math.Max(p[i].YRaw, q.YRaw) + extent, Math.Max(p[i].ZRaw, q.ZRaw) + extent);
                }
                WriteBoxes(reference, boxes);
                if (!OracleEnumerate(reference, boxes, ref added, ref replay)) return false;
                if (added && !reset)
                    Field("pairRevision").SetValue(reference, unchecked((int)Field("pairRevision").GetValue(reference)! + 1));
                Field("sphereSweptPairs").SetValue(reference, true); return true;
            }

            foreach (long dtRaw in new[] { s / 64, s / 2048, s / 2, s / 64 - 1 })
            foreach (bool reset in new[] { false, true })
            {
                Seed(actual, positions, -1, duplicate: true); Seed(reference, positions, -1, duplicate: true);
                foreach (var world in new[] { actual, reference })
                {
                    var velocity = (GrainVector[])Field("candidateVelocity").GetValue(world)!;
                    for (int i = 0; i < count; i++) velocity[i] = new((i % 3 - 1) * 7 * s + i, -9 * s - i, (i % 2 == 0 ? 3 : -3) * s);
                }
                object?[] arguments = [new GrainScalar(dtRaw), reset, false, false];
                bool complete = (bool)build.Invoke(actual, arguments)!;
                bool added = false, replay = false, expected = OracleBuild(new(dtRaw), reset, ref added, ref replay);
                passed &= complete == expected && (bool)arguments[2]! == added && (bool)arguments[3]! == replay && SameState(actual, reference);
                buildCases++;
            }
        }

        // Adaptive short-circuits Math.Abs, but still evaluates the checked
        // delta after append. Check that the vector path keeps both distinctions.
        {
            const int count = 9;
            var actual = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
            var reference = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
            var boxes = Enumerable.Repeat(Box(0, -1, -1, 100, 1, 1), count).ToArray();
            var positions = new GrainVector[count]; positions[count - 1] = new(long.MinValue, 0, 0);
            Check(actual, reference, boxes, positions);
            positions[0] = new(long.MinValue, 0, 0); positions[count - 1] = default;
            Check(actual, reference, boxes, positions, expectOverflow: true);
        }
        passed &= cases > 0 && capacityCases > 0 && overflowCases > 0 && buildCases > 0
            && (!Avx2.IsSupported || vectorCases > 0);
        return new(passed, Avx2.IsSupported, cases, vectorCases, capacityCases, overflowCases, buildCases);
    }
}
