using System.Reflection;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveInitialGridFixture(bool Passed, int Cases, int Reuses, int Invalidations,
    int RefusalCases, bool ScratchAuthority);

internal static partial class Program
{
    // The reference always executes the unchanged static BuildPairs kernel.
    // Compare its complete ordered roster, revision, origin and grid links;
    // the reference never reads or seals the new cache marker.
    private static RiceAdaptiveInitialGridFixture RunAdaptiveInitialGridFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const long s = FixtureUnit, cell = 3 * s / 5;
        Type type = typeof(RiceGrainWorld);
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        var begin = type.GetMethod("BeginAdaptiveInitialGrid", flags)!;
        var initial = type.GetMethod("BuildAdaptiveInitialGrid", flags)!;
        var seal = type.GetMethod("SealAdaptiveInitialGrid", flags)!;
        var build = type.GetMethod("BuildPairs", flags)!;
        var actual = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        var reference = new RiceGrainWorld(8, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        bool passed = true; int cases = 0, reuses = 0, invalidations = 0, refusals = 0;
        GrainVector[] Positions(RiceGrainWorld world, string name = "candidatePosition")
            => (GrainVector[])Field(name).GetValue(world)!;
        (int A, int B)[] Pairs(RiceGrainWorld world) => ((int A, int B)[])Field("pairs").GetValue(world)!;
        bool Bool(RiceGrainWorld world, string name) => (bool)Field(name).GetValue(world)!;
        int Integer(RiceGrainWorld world, string name) => (int)Field(name).GetValue(world)!;
        void Scene(GrainVector[] positions)
        {
            foreach (var world in new[] { actual, reference })
            {
                positions.CopyTo(Positions(world), 0);
                positions.CopyTo(Positions(world, "position"), 0);
            }
        }
        string? Invoke(MethodInfo method, RiceGrainWorld world, object?[] arguments)
        {
            try { method.Invoke(world, arguments); return null; }
            catch (TargetInvocationException error) when (error.InnerException is RigidBodyException rigid) { return rigid.Code; }
            catch (TargetInvocationException error) when (error.InnerException is OverflowException) { return "OVERFLOW"; }
        }
        bool SameGrid()
        {
            int count = Integer(actual, "pairCount");
            return count == Integer(reference, "pairCount")
                && Pairs(actual).AsSpan(0, count).SequenceEqual(Pairs(reference).AsSpan(0, count))
                && Integer(actual, "pairRevision") == Integer(reference, "pairRevision")
                && Positions(actual, "pairOrigin").SequenceEqual(Positions(reference, "pairOrigin"))
                && ((GrainGrid)Field("grid").GetValue(actual)!).Next.SequenceEqual(((GrainGrid)Field("grid").GetValue(reference)!).Next);
        }
        void Prepare(bool expectedReuse, string? expectedFailure = null)
        {
            bool reuse = (bool)begin.Invoke(actual, null)!;
            passed &= reuse == expectedReuse && !Bool(actual, "adaptiveInitialGridValid");
            string? failure = Invoke(initial, actual, [reuse]);
            string? otherFailure = Invoke(build, reference, [Positions(reference)]);
            passed &= failure == otherFailure && failure == expectedFailure && SameGrid()
                && Bool(actual, "adaptiveInitialGridReusedThisTrial") == expectedReuse;
            cases++;
            if (expectedReuse) reuses++; else invalidations++;
            if (failure is not null) refusals++;
        }

        Scene([new(-cell + 2, 8 * s, 0), new(2, 8 * s, 0), new(-cell + 3, 8 * s, 1),
            new(cell - 1, 8 * s, 0), new(cell + 1, 8 * s, 0), new(-1, 8 * s, 1),
            new(-2 * cell + 1, 8 * s, 0), new(cell, 8 * s, cell)]);
        Prepare(false); // First build has no accepted static source.
        Field("pairRevision").SetValue(actual, int.MaxValue);
        Field("pairRevision").SetValue(reference, int.MaxValue);
        seal.Invoke(actual, null); Prepare(true); // Success revision wraps identically.
        Prepare(false); // A consumed marker cannot survive an unaccepted trial.

        seal.Invoke(actual, null);
        foreach (var world in new[] { actual, reference })
        {
            Positions(world)[0] += new GrainVector(1, 0, 0);
            Positions(world, "position")[0] = Positions(world)[0];
        }
        Prepare(false); // Changed input cannot consume an old exact-origin proof.
        foreach (var world in new[] { actual, reference }) Positions(world)[1] += new GrainVector(0, 1, 0);
        seal.Invoke(actual, null);
        passed &= !Bool(actual, "adaptiveInitialGridValid"); // Repair changed final COM.
        foreach (var world in new[] { actual, reference }) Positions(world).CopyTo(Positions(world, "position"), 0);
        Prepare(false);

        Field("sphereSweptPairs").SetValue(actual, true);
        seal.Invoke(actual, null);
        passed &= !Bool(actual, "adaptiveInitialGridValid");
        Field("sphereSweptPairs").SetValue(actual, false); Prepare(false);
        seal.Invoke(actual, null);
        foreach (var world in new[] { actual, reference })
            Field("pairRevision").SetValue(world, unchecked(Integer(world, "pairRevision") + 1));
        Prepare(false); // A different roster revision cannot use the marker.

        // The fallback preserves the old boundary/overflow interleaving and
        // partial roster. These synthetic positions are private kernel inputs.
        var boundary = Enumerable.Range(0, 8).Select(i => new GrainVector(1023 * cell + i, 8 * s, 0)).ToArray();
        Scene(boundary); Prepare(false, "RICE_GRID_BOUNDS");
        boundary[0] = new(long.MaxValue, 8 * s, 0);
        Scene(boundary); Prepare(false, "OVERFLOW");

        // Real accepted suffix: the continuing world reuses its grid, while
        // Load executes a cold build. Save, statistics and all public work must
        // remain equal despite their intentionally different private diagnostic.
        long radius = actual.RadiusRaw >> 16;
        var live = RiceGrainWorld.Load(ColdSphereSnapshot(RiceSolverMode.SphereAdaptive,
            [new(new(12 * s, -4 * s + radius, 0), new(0, 0, s))]));
        live.Step();
        byte[] accepted = live.Save();
        var statistics = live.LastStatistics; var adaptiveWork = live.LastAdaptiveWork;
        var coverageWork = live.LastAdaptiveCoverageWork; var geometryWork = live.LastAdaptiveGeometryWork;
        var loaded = RiceGrainWorld.Load(accepted);
        bool scratchAuthority = !Bool(loaded, "adaptiveInitialGridValid") && Bool(live, "adaptiveInitialGridValid");
        seal.Invoke(live, null);
        scratchAuthority &= live.Save().AsSpan().SequenceEqual(accepted) && live.LastStatistics == statistics
            && live.LastAdaptiveWork == adaptiveWork && live.LastAdaptiveCoverageWork == coverageWork
            && live.LastAdaptiveGeometryWork == geometryWork;
        bool SameAccepted(RiceGrainWorld a, RiceGrainWorld b)
            => a.Save().AsSpan().SequenceEqual(b.Save()) && a.LastStatistics == b.LastStatistics
                && a.LastAdaptiveWork == b.LastAdaptiveWork && a.LastAdaptiveCoverageWork == b.LastAdaptiveCoverageWork
                && a.LastAdaptiveGeometryWork == b.LastAdaptiveGeometryWork;
        live.Step(); loaded.Step();
        passed &= SameAccepted(live, loaded) && Bool(live, "adaptiveInitialGridReusedThisTrial")
            && !Bool(loaded, "adaptiveInitialGridReusedThisTrial");
        cases++; reuses++;

        var velocities = Positions(live, "velocity"); var savedVelocity = velocities[0];
        velocities[0] = new(long.MaxValue, savedVelocity.YRaw, savedVelocity.ZRaw);
        byte[] beforeRefusal = live.Save(); var beforeStatistics = live.LastStatistics; var beforeTimings = live.LastTimings;
        var beforeAdaptive = live.LastAdaptiveWork; var beforeCoverage = live.LastAdaptiveCoverageWork;
        var beforeGeometry = live.LastAdaptiveGeometryWork;
        bool overflow = false;
        try { live.Step(); } catch (OverflowException) { overflow = true; }
        passed &= overflow && !Bool(live, "adaptiveInitialGridValid")
            && live.Save().AsSpan().SequenceEqual(beforeRefusal) && live.LastStatistics == beforeStatistics
            && live.LastTimings == beforeTimings && live.LastAdaptiveWork == beforeAdaptive
            && live.LastAdaptiveCoverageWork == beforeCoverage && live.LastAdaptiveGeometryWork == beforeGeometry;
        cases++; refusals++;
        velocities[0] = savedVelocity;
        var coldRetry = RiceGrainWorld.Load(live.Save());
        live.Step(); coldRetry.Step();
        passed &= SameAccepted(live, coldRetry) && !Bool(live, "adaptiveInitialGridReusedThisTrial");
        cases++; invalidations++;
        return new(passed && scratchAuthority, cases, reuses, invalidations, refusals, scratchAuthority);
    }
}
