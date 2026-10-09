using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.WorldProbe;

// Stage17.2 is a pure kernel trial. Initial contacts below are representatives,
// not captured operands from a running velocity phase. No World uses the trial.
internal static class WorldPreparedDivisionChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const int Repetitions = 1024;
    private const string Predecessor = "2b83d8795fda4084fc60ac8da852ed9bb2628fbe";
    private const string SourceSha = "70e3383da3e405f8705cf83573b7f4259c7b87f5a6e292e9cdd6026d6ae314bc";
    private const string MethodSha = "6b9f7858426b0946d916e2b5fadac2f19c6a381f738a1c107ce8cc3d98a33f39";
    private readonly record struct Operand(string Fixture, uint A, uint B, ulong Feature,
        long Kxx, long Kyy, long Kxy, long Vx, long Vy, Int128 Nx, Int128 Ny, Int128 D);
    private readonly record struct Case(string Label, Int128 N, Int128 D);
    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2);
    private static string Raw(Int128 value) => value.ToString(CultureInfo.InvariantCulture);
    private static BigInteger Big(Int128 value) => BigInteger.Parse(Raw(value), CultureInfo.InvariantCulture);
    private static string Outcome(Func<long> compute)
    {
        try { return "value:" + compute().ToString(CultureInfo.InvariantCulture); }
        catch (RigidBodyException error) { return "RigidBodyException:" + error.Code; }
        catch (OverflowException) { return "OverflowException"; }
    }
    private static long Oracle(Int128 numerator, Int128 denominator)
    {
        if (denominator <= 0) throw new RigidBodyException("DYNAMICS_DENOMINATOR");
        var n = Big(numerator); var d = Big(denominator);
        var q = BigInteger.DivRem(BigInteger.Abs(n), d, out var r);
        if (2 * r > d || 2 * r == d && !q.IsEven) q++;
        return checked((long)(n.Sign < 0 ? -q : q));
    }
    private static long Trial(Int128 n, Int128 d)
    {
#if WORLD_PREPARED_DIVISION
        return new RigidPreparedDivision128(d).Divide(n);
#else
        return PredecessorDynamicsMath.Divide(n, d);
#endif
    }
    private static IEnumerable<Case> Cases()
    {
        var denominators = new SortedSet<Int128> { 3, 5, 7, 11, 65535, 4294967291,
            ((Int128)3 << 32), ((Int128)4294967291 << 32), ((Int128)long.MaxValue << 32),
            ((Int128)1 << 126) - 1, Int128.MaxValue };
        for (int shift = 0; shift <= 126; shift++) denominators.Add((Int128)1 << shift);
        foreach (Int128 d in denominators)
        {
            foreach (Int128 n in new Int128[] { 0, 1, -1, long.MaxValue, long.MinValue,
                (Int128)long.MaxValue + 1, (Int128)long.MinValue - 1, Int128.MaxValue, Int128.MinValue,
                d - 1, -(d - 1), d, -d }) yield return new("signed-boundaries", n, d);
            foreach (long quotient in new long[] { 0, 1, 2, 3, long.MaxValue - 1, long.MaxValue })
            {
                var center = (BigInteger)quotient * Big(d);
                foreach (var n in new[] { center - 1, center, center + Big(d) / 2, center + Big(d) / 2 + 1 })
                    foreach (var signed in new[] { n, -n })
                        if (signed >= Big(Int128.MinValue) && signed <= Big(Int128.MaxValue))
                            yield return new("quotient-boundary-and-tie", Int128.Parse(signed.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), d);
            }
            if ((d & uint.MaxValue) == 0)
                foreach (Int128 n in new Int128[] { (Int128)7 << 32, -((Int128)7 << 32), ((Int128)7 << 32) + 1, -(((Int128)7 << 32) + 1) })
                    yield return new("common32-and-full-fallback", n, d);
        }
        ulong random = 0x68f743912ac5d0e7;
        ulong Next() { random ^= random << 13; random ^= random >> 7; random ^= random << 17; return random; }
        for (int i = 0; i < 256; i++)
        {
            var n = unchecked((Int128)(((UInt128)Next() << 64) | Next()));
            var d = (Int128)((((UInt128)Next() << 64) | Next()) & (UInt128)Int128.MaxValue) | 1;
            yield return new("fixed-signed-wide", n, d);
        }
        foreach (Int128 d in new Int128[] { 0, -1, -3, Int128.MinValue }) yield return new("invalid-denominator", Int128.MinValue, d);
    }
    private static PhysicsQuaternion Orientation(long x, long y, long z)
    {
        var q = new PhysicsQuaternion(x, y, z, S);
        Program.Require(q.TryNormalize(out q), "division17-rotation-normalize"); return q.Canonicalize();
    }
    private static Operand[] Corpus()
    {
        var worlds = new List<(string Name, RigidDynamicsWorld World)> { ("dense64-moving-initial", WorldColumnMemoryChecks.Fixture("dense64-moving")) };
        var half = new PhysicsVector3(S / 2, S / 4, S / 8); var geometry = RigidGeometry.Box(half);
        var qa = Orientation(S / 4, S / 5, S / 7); var qb = Orientation(-S / 5, S / 7, S / 4);
        long Height(PhysicsQuaternion q) { var m = q.ToMatrix3(); return PhysicsVector3.Dot(new(Math.Abs(m.M21Raw), Math.Abs(m.M22Raw), Math.Abs(m.M23Raw)), half).Raw - 4 * RigidContactWorld.SlopRaw; }
        var a = RigidShapeMassProperties.CreateBody(17, 2 * S, geometry, new(0, Height(qa), 0), new(S / 32, -S / 64, S / 48), qa, new(S / 8192, S / 12288, S / 16384));
        var b = RigidShapeMassProperties.CreateBody(37, 3 * S, geometry, new(2 * S, Height(qb), S), new(-S / 48, -S / 128, S / 64), qb);
        worlds.Add(("rotated-unequalmass-box-plane-initial", new([a, b], [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2))));
        var result = new List<Operand>();
        foreach (var fixture in worlds)
        {
            var bodies = fixture.World.Bodies.ToDictionary(body => body.State.Definition.Id);
            var distinct = new HashSet<(Int128, Int128, Int128)>(); int added = 0;
            ContactBody Read(uint id) => bodies.TryGetValue(id, out var body) ? body
                : new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), default, default, PhysicsQuaternion.Identity, default), true);
            foreach (var c in fixture.World.Contacts)
            {
                var ba = Read(c.BodyA); var bb = Read(c.BodyB); var (x, y) = RigidFrictionSolver.Tangents(c.Normal);
                long Metric(PhysicsVector3 first, PhysicsVector3 second)
                {
                    var xa = PhysicsVector3.Cross(c.Point - ba.State.Position, first); var xb = PhysicsVector3.Cross(c.Point - bb.State.Position, first);
                    var ya = PhysicsVector3.Cross(c.Point - ba.State.Position, second); var yb = PhysicsVector3.Cross(c.Point - bb.State.Position, second);
                    var inverseMass = (ba.IsStatic ? Fix64.Zero : Fix64.One / Fix64.FromRaw(ba.State.Definition.MassRaw))
                        + (bb.IsStatic ? Fix64.Zero : Fix64.One / Fix64.FromRaw(bb.State.Definition.MassRaw));
                    return (inverseMass * PhysicsVector3.Dot(first, second)
                        + PhysicsVector3.Dot(xa, RigidContactSolver.WorldInverseInertia(ba, ya))
                        + PhysicsVector3.Dot(xb, RigidContactSolver.WorldInverseInertia(bb, yb))).Raw;
                }
                var relative = bb.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(bb), c.Point - bb.State.Position)
                    - ba.State.Velocity - PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(ba), c.Point - ba.State.Position);
                long kxx = Metric(x, x), kyy = Metric(y, y), kxy = Metric(x, y), vx = PhysicsVector3.Dot(relative, x).Raw, vy = PhysicsVector3.Dot(relative, y).Raw;
                Int128 d = checked((Int128)kxx * kyy - (Int128)kxy * kxy);
                Int128 nx = checked(((Int128)vy * kxy - (Int128)vx * kyy) * S), ny = checked(((Int128)vx * kxy - (Int128)vy * kxx) * S);
                Program.Require(d > 0, "division17-initial-representative-positive-determinant");
                if (!distinct.Add((nx, ny, d))) continue;
                result.Add(new(fixture.Name, c.BodyA, c.BodyB, c.FeatureId, kxx, kyy, kxy, vx, vy, nx, ny, d));
                if (++added == 12) break;
            }
            Program.Require(added > 0, "division17-real-initial-contacts-" + fixture.Name);
        }
        Program.Require(result.Any(row => row.Nx != 0 || row.Ny != 0), "division17-nonzero-slip-representatives"); return result.ToArray();
    }
    private static string Class(Int128 n, Int128 d)
        => (d & (d - 1)) == 0 ? "powerOfTwo" : (d & uint.MaxValue) == 0
            ? (n & uint.MaxValue) == 0 ? "reduced32" : "full32Fallback" : "fullNonPowerOfTwo";
    private static SortedDictionary<string, int> Classes(Operand[] corpus)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal)
            { ["powerOfTwo"] = 0, ["reduced32"] = 0, ["full32Fallback"] = 0, ["fullNonPowerOfTwo"] = 0 };
        foreach (var row in corpus) foreach (Int128 n in new[] { row.Nx, row.Ny })
        { string name = Class(n, row.D); counts[name] = counts.GetValueOrDefault(name) + 1; }
        return counts;
    }
    private static string CorpusDigest(Operand[] corpus)
        => Program.Hash(Encoding.UTF8.GetBytes(string.Join("\n", corpus.Select(row => string.Join("|", row.Fixture, row.A, row.B, row.Feature, row.Kxx, row.Kyy, row.Kxy, row.Vx, row.Vy, Raw(row.Nx), Raw(row.Ny), Raw(row.D)))) + "\n"));
    private static string ResultDigest(Operand[] corpus, int iterations)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var row in corpus) for (int i = 0; i < iterations; i++)
        {
            long x = Trial(row.Nx, row.D), y = Trial(row.Ny, row.D);
            Program.Require(x == Oracle(row.Nx, row.D) && y == Oracle(row.Ny, row.D), "division17-corpus-result-oracle");
            hash.AppendData(Encoding.UTF8.GetBytes(x.ToString(CultureInfo.InvariantCulture) + "|" + y.ToString(CultureInfo.InvariantCulture) + "\n"));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static void WriteCorpus(Utf8JsonWriter writer, Operand[] corpus)
    {
        writer.WriteString("corpusSha256", CorpusDigest(corpus)); writer.WriteNumber("corpusCount", corpus.Length);
        writer.WriteString("corpusScope", "First12 distinct initial-pose Box-contact numerator pairs/determinants per fixture, canonical contact order. Public exact metric formulas; fixed friction-like representatives, NOT per-phase operand capture or measured solver distribution.");
        writer.WriteStartArray("corpus"); foreach (var row in corpus)
        {
            writer.WriteStartObject(); writer.WriteString("fixture", row.Fixture); writer.WriteNumber("bodyA", row.A); writer.WriteNumber("bodyB", row.B); writer.WriteString("feature", row.Feature.ToString(CultureInfo.InvariantCulture));
            writer.WriteNumber("kxx", row.Kxx); writer.WriteNumber("kyy", row.Kyy); writer.WriteNumber("kxy", row.Kxy); writer.WriteNumber("vx", row.Vx); writer.WriteNumber("vy", row.Vy);
            writer.WriteString("numeratorX", Raw(row.Nx)); writer.WriteString("numeratorY", Raw(row.Ny)); writer.WriteString("denominator", Raw(row.D)); writer.WriteEndObject();
        } writer.WriteEndArray();
        writer.WriteStartObject("classCounts"); foreach (var pair in Classes(corpus)) writer.WriteNumber(pair.Key, pair.Value); writer.WriteEndObject();
    }
    internal static bool Verify(Utf8JsonWriter writer)
    {
        var checks = new List<string>(); var authority = new SortedDictionary<string, string>(StringComparer.Ordinal); string? failure = null; int cases = 0;
        void Check(bool valid, string name) { Program.Require(valid, name); checks.Add(name); }
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var item in Cases())
            {
                string expected = Outcome(() => Oracle(item.N, item.D)), old = Outcome(() => PredecessorDynamicsMath.Divide(item.N, item.D)), actual = Outcome(() => Trial(item.N, item.D));
                Program.Require(old == expected && actual == expected, "division17-oracle-" + item.Label + "-n" + Raw(item.N) + "-d" + Raw(item.D)); cases++;
                hash.AppendData(Encoding.UTF8.GetBytes(item.Label + "|" + Raw(item.N) + "|" + Raw(item.D) + "|" + expected + "\n"));
            }
            Check(cases > 1000, "division17-complete-signed-boundary-oracle"); authority["boundaryCases"] = cases.ToString(CultureInfo.InvariantCulture); authority["boundaryOutcomeDigest"] = Convert.ToHexStringLower(hash.GetHashAndReset());
#if WORLD_PREPARED_DIVISION
            Check(Outcome(() => default(RigidPreparedDivision128).Divide(1)) == "RigidBodyException:DYNAMICS_DENOMINATOR", "division17-default-preparation-rejects");
            var firstPreparation = new RigidPreparedDivision128(3); var secondPreparation = new RigidPreparedDivision128(5);
            Check(firstPreparation.Divide(7) == 2 && secondPreparation.Divide(7) == 1 && firstPreparation.Divide(7) == 2, "division17-preparations-retain-independent-denominators");
            Check(Outcome(() => firstPreparation.Divide(Int128.MaxValue)) == "OverflowException" && firstPreparation.Divide(7) == 2, "division17-overflow-does-not-poison-preparation");
            UInt128[] limbs = [0, 1, ulong.MaxValue, (UInt128)1 << 64, ((UInt128)ulong.MaxValue << 64), UInt128.MaxValue - 1, UInt128.MaxValue];
            int highProducts = 0; using var highHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (UInt128 a in limbs) foreach (UInt128 b in limbs)
            {
                var expected = (BigInteger.Parse(a.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) * BigInteger.Parse(b.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)) >> 128;
                Program.Require(RigidPreparedDivision128.MultiplyHigh(a, b).ToString(CultureInfo.InvariantCulture) == expected.ToString(CultureInfo.InvariantCulture), "division17-four-limb-carry-high-product-" + a + "-" + b); highProducts++;
                highHash.AppendData(Encoding.UTF8.GetBytes(a.ToString(CultureInfo.InvariantCulture) + "|" + b.ToString(CultureInfo.InvariantCulture) + "|" + expected.ToString(CultureInfo.InvariantCulture) + "\n"));
            }
            Check(highProducts == 49, "division17-four-limb-carry-high-product49"); writer.WriteNumber("actualHighProductCases", highProducts); writer.WriteString("actualHighProductOracleDigest", Convert.ToHexStringLower(highHash.GetHashAndReset()));
#endif
            var corpus = Corpus(); WriteCorpus(writer, corpus); authority["initialCorpus"] = CorpusDigest(corpus); authority["initialCorpusCount"] = corpus.Length.ToString(CultureInfo.InvariantCulture);
            authority["initialClassCounts"] = string.Join("|", Classes(corpus).Select(pair => pair.Key + ":" + pair.Value));
            authority["results2"] = ResultDigest(corpus, 2); authority["results12"] = ResultDigest(corpus, 12);
            Check(true, "division17-initial-representatives-exact-result-oracle");
        }
        catch (Exception error) { failure = error.GetType().Name + ": " + error.Message; }
        writer.WriteString("failure", failure); writer.WriteNumber("oracleCases", cases); writer.WriteStartArray("checks"); foreach (var check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteString("predecessor", Predecessor); writer.WriteString("predecessorDivideSourceSha256", SourceSha); writer.WriteString("predecessorDivideMethodLfSha256", MethodSha);
#if WORLD_PREPARED_DIVISION
        writer.WriteBoolean("actualPreparedDivisionHelperLinked", true);
#else
        writer.WriteBoolean("actualPreparedDivisionHelperLinked", false);
#endif
        writer.WriteStartObject("authorityHashes"); foreach (var pair in authority) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Stage17.2 pure prepared integer division only, independent BigInteger signed nearest-even oracle and unchanged predecessor Divide, legal output overflow and invalid denominator equality, actual source-linked helper default/carry contract. Initial-pose Boxcontact representatives are not phase captures. No World integration or previous case/suite."); return failure is null;
    }
    private static ulong Run(Operand[] corpus, int iterations)
    {
        ulong checksum = 0;
        for (int repeat = 0; repeat < Repetitions; repeat++) foreach (var row in corpus)
        {
#if WORLD_PREPARED_DIVISION
            var prepared = new RigidPreparedDivision128(row.D);
#endif
            for (int i = 0; i < iterations; i++)
            {
#if WORLD_PREPARED_DIVISION
                long x = prepared.Divide(row.Nx), y = prepared.Divide(row.Ny);
#else
                long x = PredecessorDynamicsMath.Divide(row.Nx, row.D), y = PredecessorDynamicsMath.Divide(row.Ny, row.D);
#endif
                checksum = unchecked(checksum + (ulong)x + ((ulong)y << 1));
            }
        }
        return checksum;
    }
    internal static void Measure(Utf8JsonWriter writer)
    {
        const int warm = 32, count = 32; var corpus = Corpus(); WriteCorpus(writer, corpus);
#if WORLD_PREPARED_DIVISION
        writer.WriteBoolean("actualPreparedDivisionHelperLinked", true);
#else
        writer.WriteBoolean("actualPreparedDivisionHelperLinked", false);
#endif
        writer.WriteNumber("warmWindows", warm); writer.WriteNumber("measuredWindows", count); writer.WriteNumber("repetitions", Repetitions); writer.WriteStartArray("windows");
        foreach (int iterations in new[] { 2, 12 })
        {
            ulong expected = 0; foreach (var row in corpus) expected = unchecked(expected + (ulong)Oracle(row.Nx, row.D) + ((ulong)Oracle(row.Ny, row.D) << 1)); expected = unchecked(expected * (ulong)(iterations * Repetitions));
            for (int i = 0; i < warm; i++) Program.Require(Run(corpus, iterations) == expected, "division17-warm-result");
            var samples = new Sample[count]; long allocated = GC.GetTotalAllocatedBytes(true); int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)]; ulong checksum = 0; long window = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long before = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long started = Stopwatch.GetTimestamp(); ulong actual = Run(corpus, iterations);
                samples[i] = new(Stopwatch.GetElapsedTime(started).TotalMilliseconds, GC.GetTotalAllocatedBytes(false) - before, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
                Program.Require(actual == expected, "division17-measured-result"); checksum = actual;
            }
            double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocation = GC.GetTotalAllocatedBytes(true) - allocated; int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
            string result = ResultDigest(corpus, iterations); var ordered = samples.Select(sample => sample.Wall).Order().ToArray(); writer.WriteStartObject(); writer.WriteNumber("iterations", iterations); writer.WriteNumber("repetitions", Repetitions);
            writer.WriteNumber("denominatorReuseGroupsPerSample", corpus.Length * Repetitions);
#if WORLD_PREPARED_DIVISION
            writer.WriteNumber("actualPreparationsPerSample", corpus.Length * Repetitions);
#else
            writer.WriteNumber("actualPreparationsPerSample", 0);
#endif
            writer.WriteNumber("divisionsPerSample", 2L * corpus.Length * Repetitions * iterations); writer.WriteString("resultDigest", result); writer.WriteString("resultChecksum", checksum.ToString(CultureInfo.InvariantCulture)); writer.WriteString("corpusSha256", CorpusDigest(corpus)); writer.WriteNumber("corpusCount", corpus.Length);
            writer.WriteStartObject("classCounts"); foreach (var pair in Classes(corpus)) writer.WriteNumber(pair.Key, pair.Value); writer.WriteEndObject();
            writer.WriteNumber("windowMilliseconds", elapsed); writer.WriteNumber("meanMilliseconds", samples.Average(sample => sample.Wall)); writer.WriteNumber("medianMilliseconds", ordered[(count - 1) / 2]); writer.WriteNumber("p95Milliseconds", ordered[(int)Math.Ceiling(.95 * count) - 1]); writer.WriteNumber("maxMilliseconds", ordered[^1]); writer.WriteNumber("allocatedBytes", allocation);
            writer.WriteStartArray("collections"); foreach (int g in collections) writer.WriteNumberValue(g); writer.WriteEndArray(); writer.WriteStartArray("samples"); foreach (var sample in samples) { writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", sample.Wall); writer.WriteNumber("allocatedBytes", sample.Allocated); writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "One fixed old/new pure-kernel pair; iterations2/12, warm32/measured32, repetitions1024. Candidate prepares once per tuple per repetition, then dx followed by dy each iteration, with preparation included in measured Run. Same operand/checksum loops; initial corpus/BigInteger/oracle/resultDigest/JSON/statistics outside timing. NaturalGC/JIT. No phase-captured distribution, World speed or broad certification.");
    }
}

// Literal predecessor method copied from RigidFrictionSolver.cs at Predecessor;
// its LF method SHA is recorded above. No reciprocal facsimile is tested here.
internal static class PredecessorDynamicsMath
{
    internal static long Divide(Int128 numerator, Int128 denominator)
    {
        if (denominator <= 0) throw new RigidBodyException("DYNAMICS_DENOMINATOR");
        bool negative = numerator < 0;
        UInt128 n = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator, d = (UInt128)denominator;
        UInt128 q, r;
        if ((d & (d - 1)) == 0)
        {
            ulong high = (ulong)(d >> 64);
            int shift = high != 0 ? 64 + System.Numerics.BitOperations.Log2(high)
                : System.Numerics.BitOperations.Log2((ulong)d);
            q = n >> shift; r = n & (d - 1);
        }
        else
        {
            // Contact determinants and their Q32 numerators often share an
            // exact 2^32 factor. Cancel it before the wide division: the
            // rational value, quotient and nearest-even decision are identical.
            // The unsigned magnitude also covers Int128.MinValue safely.
            if ((n & uint.MaxValue) == 0 && (d & uint.MaxValue) == 0)
            {
                n >>= 32;
                d >>= 32;
            }
            q = n / d;
            // q*d <= n, so this exact remainder needs no second wide divide.
            r = n - q * d;
        }
        if (r > d - r || r == d - r && (q & 1) != 0) q++;
        if (negative && q == (UInt128)1 << 63) return long.MinValue;
        long magnitude = checked((long)q); return negative ? checked(-magnitude) : magnitude;
    }
}
