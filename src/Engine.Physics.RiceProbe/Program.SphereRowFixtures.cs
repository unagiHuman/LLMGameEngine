using System.Reflection;
using Engine.Physics.Grains;

internal sealed record RiceSphereRowFixture(bool Passed, int ApplyCases, int FilterRows, int FilterEligible);

internal static partial class Program
{
    // Compare raw incremental state with the old generic application, including
    // negative half ties. The filter reference visits every canonical row and
    // retains the old prepare-before-gap-test friction kernel.
    private static RiceSphereRowFixture RunSphereRowFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const long s = FixtureUnit;
        Type type = typeof(RiceGrainWorld);
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        var apply = type.GetMethod("ApplySphereFrictionPrepared", flags)!;
        var legacy = type.GetMethod("ApplyPrepared", flags)!;
        var factory = type.GetMethod("SphereFrictionAxis", flags)!;
        var actual = new RiceGrainWorld(2, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        var reference = new RiceGrainWorld(2, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        string[] vectors = ["candidateVelocity", "candidateMomentum", "solverOmega"];
        bool passed = true; int applyCases = 0;
        var random = new Random(0x53504852);
        GrainVector[] normals = [GrainVector.UnitX, -GrainVector.UnitY, new(46341, 46341, 0), new(-37837, 37837, 37837)];
        GrainVector[] directions = [GrainVector.UnitZ, -GrainVector.UnitX, new(46341, -46341, 0)];
        long[] changes = [0, 1, -1, s / 2, -s / 2, 3 * s / 2, -3 * s / 2, 153 * s + 1, -307 * s];
        long radius = actual.RadiusRaw >> 16;
        for (int b = -1; b <= 1; b += 2)
        foreach (var normal in normals)
        foreach (var direction in directions)
        foreach (long change in changes)
        {
            var axis = (GrainVelocityAxis)factory.Invoke(actual, [b, normal * new GrainScalar(radius), direction])!;
            Check(axis, b, change);
        }
        // Odd coefficients guarantee positive and negative half ties, rather
        // than relying on a normalized factory frame to happen to contain one.
        foreach (long change in changes)
            Check(new() { Direction = new(1, -3, 5), JacobianA = new(7, -9, 11),
                JacobianB = new(-7, 9, -11), ResponseA = new(-13, 15, -17), ResponseB = new(13, -15, 17) }, 1, change);

        void Check(GrainVelocityAxis axis, int b, long change)
        {
            foreach (string name in vectors)
            {
                var a = (GrainVector[])Field(name).GetValue(actual)!;
                var r = (GrainVector[])Field(name).GetValue(reference)!;
                for (int body = 0; body < 2; body++)
                    a[body] = r[body] = new(random.Next(-32, 33) * s + 1, random.Next(-32, 33) * s - 1, random.Next(-32, 33) * s);
            }
            bool actualOverflow = false, referenceOverflow = false;
            try { apply.Invoke(actual, [0, b, axis, new GrainScalar(change)]); }
            catch (TargetInvocationException exception) when (exception.InnerException is OverflowException) { actualOverflow = true; }
            try { legacy.Invoke(reference, [0, b, axis, new GrainScalar(change)]); }
            catch (TargetInvocationException exception) when (exception.InnerException is OverflowException) { referenceOverflow = true; }
            passed &= actualOverflow == referenceOverflow;
            foreach (string name in vectors)
                passed &= ((GrainVector[])Field(name).GetValue(actual)!).AsSpan()
                    .SequenceEqual((GrainVector[])Field(name).GetValue(reference)!);
            applyCases++;
        }

        Check(new() { JacobianA = new(2, 0, 0), JacobianB = new(-2, 0, 0) }, 1, -(1L << 62));
        Check(new() { ResponseA = new(0, 2, 0), ResponseB = new(0, -2, 0) }, 1, -(1L << 62));

        const int count = 73, rows = 137;
        actual = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        reference = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        Type rowType = type.GetNestedType("GrainSphereNormalRow", BindingFlags.NonPublic)!;
        FieldInfo Row(string name) => rowType.GetField(name, flags)!;
        long slop = (long)type.GetField("PositionSlop", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        var actualRows = (Array)Field("sphereNormalRows").GetValue(actual)!;
        var referenceRows = (Array)Field("sphereNormalRows").GetValue(reference)!;
        foreach (string name in vectors)
        {
            var a = (GrainVector[])Field(name).GetValue(actual)!;
            var r = (GrainVector[])Field(name).GetValue(reference)!;
            for (int body = 0; body < count; body++)
                a[body] = r[body] = new(random.Next(-3, 4) * s, random.Next(-3, 4) * s, random.Next(-3, 4) * s);
        }
        for (int rank = 0; rank < rows; rank++)
        {
            int index = rank * 73 % rows, a = index % count, b = index % 7 == 0 ? -1 : (a + 1) % count;
            GrainVector normal = normals[index % normals.Length], arm = normal * new GrainScalar(radius);
            object row = Activator.CreateInstance(rowType)!;
            Row("A").SetValue(row, a); Row("B").SetValue(row, b); Row("Direction").SetValue(row, normal);
            Row("ImpulseRaw").SetValue(row, index % 3 == 0 ? 0L : 2 * s);
            Row("TargetRaw").SetValue(row, index % 5 == 0 ? -4 * s : 3 * s);
            actualRows.SetValue(row, index); referenceRows.SetValue(row, index);
            foreach (var world in new[] { actual, reference })
            {
                ((int[])Field("activePersistent").GetValue(world)!)[rank] = index;
                ((long[])Field("persistentGaps").GetValue(world)!)[index] = (index % 4) switch
                    { 0 => slop + 1, 1 => slop, 2 => -128, _ => slop + s };
                ((GrainContactPlane[])Field("contactPlanes").GetValue(world)!)[index] = new()
                    { A = a, B = b, Normal = normal, ArmA = arm, ArmB = b >= 0 ? -arm : default };
                ((GrainSphereTangentRow[])Field("sphereTangentVelocity0").GetValue(world)!)[index].Impulse = new(index % 6 == 0 ? s / 4 : 0);
                ((GrainSphereTangentRow[])Field("sphereTangentVelocity1").GetValue(world)!)[index].Impulse = new(index % 9 == 0 ? -s / 3 : 0);
            }
        }
        Field("activePersistentCount").SetValue(actual, rows); Field("activePersistentCount").SetValue(reference, rows);
        var dt = new GrainScalar(s / 64);
        type.GetMethod("SolveSphereCcdNormals", flags)!.Invoke(actual, [dt]);
        var legacyNormal = type.GetMethod("SolveSphereNormal", flags)!;
        var value = dt * new GrainScalar(1024 * s); var mass = value * (new GrainScalar(2 * s) + value);
        mass /= GrainScalar.One + mass;
        var ranks = (int[])Field("activePersistent").GetValue(reference)!;
        for (int rank = 0; rank < rows; rank++) legacyNormal.Invoke(reference, [ranks[rank], mass, true]);
        type.GetMethod("SolveSphereCcdFriction", flags)!.Invoke(actual, null);
        var ensure = type.GetMethod("EnsurePersistentFriction", flags)!;
        var clamp = type.GetMethod("ClampSphereCcdFriction", flags)!;
        var t0 = (GrainSphereTangentRow[])Field("sphereTangentVelocity0").GetValue(reference)!;
        var t1 = (GrainSphereTangentRow[])Field("sphereTangentVelocity1").GetValue(reference)!;
        // The old generic Apply reads ResponseB but not Denominator. Factory
        // coefficients are bounded here, and sphere B is the exact -A response.
        GrainVelocityAxis FullApplyAxis(GrainSphereTangentRow row, int b) => new()
        { Direction = row.Direction, JacobianA = row.JacobianA, JacobianB = row.JacobianB, ResponseA = row.ResponseA,
            ResponseB = b >= 0 ? -row.ResponseA : default, InverseMass = row.InverseMass, Impulse = row.Impulse };
        var velocity = (GrainVector[])Field("candidateVelocity").GetValue(reference)!;
        var omega = (GrainVector[])Field("solverOmega").GetValue(reference)!;
        for (int rank = 0; rank < rows; rank++)
        {
            int index = ranks[rank]; object normal = referenceRows.GetValue(index)!;
            long impulse = (long)Row("ImpulseRaw").GetValue(normal)!;
            var old0 = t0[index].Impulse; var old1 = t1[index].Impulse;
            if (impulse == 0 && old0.Raw == 0 && old1.Raw == 0) continue;
            ensure.Invoke(reference, [index]);
            int a = (int)Row("A").GetValue(normal)!, b = (int)Row("B").GetValue(normal)!;
            if (((long[])Field("persistentGaps").GetValue(reference)!)[index] <= slop)
            {
                var wall = (GrainVector)Row("WallVelocity").GetValue(normal)!;
                GrainScalar Speed(GrainSphereTangentRow axis) => GrainVector.Dot((b >= 0 ? velocity[b] : wall) - velocity[a], axis.Direction)
                    + (b >= 0 ? GrainVector.Dot(omega[b], axis.JacobianB) : GrainScalar.Zero) - GrainVector.Dot(omega[a], axis.JacobianA);
                t0[index].Impulse -= Speed(t0[index]) * t0[index].InverseMass;
                t1[index].Impulse -= Speed(t1[index]) * t1[index].InverseMass;
                clamp.Invoke(reference, [index]);
            }
            else t0[index].Impulse = t1[index].Impulse = GrainScalar.Zero;
            var change = t0[index].Impulse - old0;
            if (change.Raw != 0) legacy.Invoke(reference, [a, b, FullApplyAxis(t0[index], b), change]);
            change = t1[index].Impulse - old1;
            if (change.Raw != 0) legacy.Invoke(reference, [a, b, FullApplyAxis(t1[index], b), change]);
        }
        foreach (string name in vectors)
            passed &= ((GrainVector[])Field(name).GetValue(actual)!).AsSpan().SequenceEqual((GrainVector[])Field(name).GetValue(reference)!);
        foreach (string name in new[] { "sphereTangentVelocity0", "sphereTangentVelocity1" })
        {
            var a = (GrainSphereTangentRow[])Field(name).GetValue(actual)!;
            var r = (GrainSphereTangentRow[])Field(name).GetValue(reference)!;
            for (int index = 0; index < rows; index++) passed &= a[index].Impulse == r[index].Impulse;
        }
        passed &= (int)Field("velocitySolveCount").GetValue(actual)! == (int)Field("velocitySolveCount").GetValue(reference)!;
        int eligible = (int)Field("sphereFrictionCount").GetValue(actual)!;
        passed &= eligible > 0 && eligible < rows;
        return new(passed, applyCases, rows, eligible);
    }
}
