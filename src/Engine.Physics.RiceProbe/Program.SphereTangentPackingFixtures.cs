using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceSphereTangentPackingFixture(bool Passed, int GenericRowBytes, int SphereRowBytes,
    long SavedPayloadBytes, int AllocationCases, int FactoryCases, int RefusalCases, int PreparationCases,
    int ApplyCases, bool ScratchAuthority, string[] Failures);
internal sealed record RiceSphereTangentPackingReport(string Contract, bool Passed,
    RiceSphereTangentPackingFixture Packing, RiceSphereRowFixture SphereRows, RiceAdaptiveGeometryFixture GeometryCache,
    int CheckedOrderCases, string[] CheckedOrderFailures);
[JsonSerializable(typeof(RiceSphereTangentPackingReport))]
internal partial class RiceTangentPackingJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunSphereTangentPackingFixtures(string output)
    {
        var packing = RunSphereTangentPackingFixture();
        var rows = RunSphereRowFixture();
        var geometry = RunAdaptiveGeometryFixture();
        List<string> orderFailures = [];
        int orderCases = PreparationFrictionOrderCases(orderFailures);
        var report = new RiceSphereTangentPackingReport("physics-rice-sphere-tangent-packing-fixtures-v1",
            packing.Passed && rows.Passed && geometry.Passed && orderFailures.Count == 0,
            packing, rows, geometry, orderCases, orderFailures.ToArray());
        string json = JsonSerializer.Serialize(report, RiceTangentPackingJson.Default.RiceSphereTangentPackingReport);
        File.WriteAllText(Path.Combine(output, "tangent-packing-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    private static RiceSphereTangentPackingFixture RunSphereTangentPackingFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const long s = FixtureUnit;
        Type type = typeof(RiceGrainWorld);
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        var factory = type.GetMethod("SphereTangentAxis", flags)!;
        var oldFactory = type.GetMethod("SphereFrictionAxis", flags)!;
        var ensure = type.GetMethod("EnsurePersistentFriction", flags)!;
        var apply = type.GetMethod("ApplySphereTangentPrepared", flags)!;
        var oldApply = type.GetMethod("ApplyPrepared", flags)!;
        var resetTracking = type.GetMethod("ResetAdaptiveSupportVelocityTracking", flags)!;
        List<string> failures = [];
        void Check(string name, bool value) { if (!value) failures.Add(name); }
        string? Error(Action action)
        {
            try { action(); return null; }
            catch (TargetInvocationException error) when (error.InnerException is ArithmeticException or RigidBodyException)
            { return error.InnerException!.GetType().Name + ":" + error.InnerException.Message; }
            catch (ArithmeticException error) { return error.GetType().Name + ":" + error.Message; }
            catch (RigidBodyException error) { return error.GetType().Name + ":" + error.Message; }
        }
        bool SameRow(GrainSphereTangentRow row, GrainVelocityAxis full)
            => row.Direction == full.Direction && row.JacobianA == full.JacobianA && row.JacobianB == full.JacobianB
                && row.ResponseA == full.ResponseA && row.InverseMass == full.InverseMass && row.Impulse == full.Impulse;
        GrainSphereTangentRow Pack(GrainVelocityAxis row) => new()
        { Direction = row.Direction, JacobianA = row.JacobianA, JacobianB = row.JacobianB, ResponseA = row.ResponseA,
            InverseMass = row.InverseMass, Impulse = row.Impulse };
        GrainSphereTangentRow[] Rows(RiceGrainWorld world, int axis)
            => (GrainSphereTangentRow[])Field("sphereTangentVelocity" + axis).GetValue(world)!;
        GrainVector[] Vectors(RiceGrainWorld world, string name) => (GrainVector[])Field(name).GetValue(world)!;
        int allocations = 0, factories = 0, refusals = 0, preparations = 0, applies = 0;
        int genericBytes = Unsafe.SizeOf<GrainVelocityAxis>(), sphereBytes = Unsafe.SizeOf<GrainSphereTangentRow>();
        Check("managed-row-size", genericBytes == 144 && sphereBytes == 112);
        var layout = new GrainSphereTangentRow[2];
        static long Offset<T>(ref GrainSphereTangentRow row, ref T field)
            => (long)Unsafe.ByteOffset(ref Unsafe.As<GrainSphereTangentRow, byte>(ref row), ref Unsafe.As<T, byte>(ref field));
        Check("managed-row-offsets", Offset(ref layout[0], ref layout[0].Direction) == 0
            && Offset(ref layout[0], ref layout[0].JacobianA) == 24 && Offset(ref layout[0], ref layout[0].JacobianB) == 48
            && Offset(ref layout[0], ref layout[0].ResponseA) == 72 && Offset(ref layout[0], ref layout[0].InverseMass) == 96
            && Offset(ref layout[0], ref layout[0].Impulse) == 104 && (long)Unsafe.ByteOffset(ref layout[0], ref layout[1]) == sphereBytes);
        foreach (var solver in Enum.GetValues<RiceSolverMode>())
        {
            bool family = solver is RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive;
            var shape = solver is RiceSolverMode.Legacy or RiceSolverMode.CachedContacts ? RiceCollisionShape.Capsule : RiceCollisionShape.Sphere;
            var world = new RiceGrainWorld(1, solver, shape, 64);
            var generic0 = (GrainVelocityAxis[])Field("tangentVelocity0").GetValue(world)!;
            var generic1 = (GrainVelocityAxis[])Field("tangentVelocity1").GetValue(world)!;
            int capacity = solver is RiceSolverMode.Legacy or RiceSolverMode.CachedContacts ? 2 * 65536 + 4 : 32768;
            Check("allocation-" + solver, family
                ? generic0.Length == 0 && generic1.Length == 0 && Rows(world, 0).Length == capacity && Rows(world, 1).Length == capacity
                    && !ReferenceEquals(Rows(world, 0), Rows(world, 1))
                : generic0.Length == capacity && generic1.Length == capacity && !ReferenceEquals(generic0, generic1)
                    && Rows(world, 0).Length == 0 && Rows(world, 1).Length == 0);
            allocations++;
        }
        long savedPayload = 2L * 32768 * (genericBytes - sphereBytes);
        Check("two-axis-payload", savedPayload == 2 * 1024 * 1024);
        var actual = new RiceGrainWorld(2, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        var reference = new RiceGrainWorld(2, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64);
        byte[] accepted = actual.Save(); var acceptedStatistics = actual.LastStatistics; var acceptedTimings = actual.LastTimings;
        var acceptedAdaptive = actual.LastAdaptiveWork; var acceptedCoverage = actual.LastAdaptiveCoverageWork;
        var acceptedGeometry = actual.LastAdaptiveGeometryWork;
        long radius = actual.RadiusRaw >> 16;
        GrainVector[] arms = [new(radius, 0, 0), new(-radius, 1, 2), new GrainVector(46341, -46341, 0) * new GrainScalar(radius), new(1, 3, -5), default];
        GrainVector[] directions = [GrainVector.UnitX, -GrainVector.UnitY, GrainVector.UnitZ, new(46341, 46341, 0), new(1, -3, 5), default];
        void FactoryCase(GrainVector arm, GrainVector direction, int b)
        {
            GrainSphereTangentRow row = default; GrainVelocityAxis full = default;
            string? error = Error(() => row = (GrainSphereTangentRow)factory.Invoke(actual, [b, arm, direction])!);
            string? oldError = Error(() => full = (GrainVelocityAxis)oldFactory.Invoke(reference, [b, arm, direction])!);
            Check("factory-" + factories, error == oldError && (error is not null || SameRow(row, full)));
            factories++; if (error is not null) refusals++;
        }
        foreach (int b in new[] { -1, 1 })
        foreach (var arm in arms)
        foreach (var direction in directions) FactoryCase(arm, direction, b);
        foreach (int b in new[] { -1, 1 })
        {
            FactoryCase(new(long.MaxValue, 0, 0), GrainVector.UnitY, b);
            FactoryCase(new(1L << 32, 0, 0), GrainVector.UnitY, b);
            FactoryCase(default, new(long.MaxValue, 0, 0), b);
        }

        // Independent old preparation keeps full rows in fixture-local storage.
        // Fault injection distinguishes first-axis, second-axis and normalize
        // failures, including which old Impulse has already been replaced.
        var contacts = (GrainContactPlane[])Field("contactPlanes").GetValue(actual)!;
        var prepared = (bool[])Field("frictionPrepared").GetValue(actual)!;
        GrainVelocityAxis full0 = default, full1 = default; bool oldPrepared = false;
        GrainVector NormalizeOld(GrainVector value)
        { if (!value.TryNormalize(out var normal)) throw new RigidBodyException("RICE_AXIS"); return normal; }
        void OldEnsure()
        {
            if (oldPrepared) return;
            var contact = contacts[0]; var old0 = full0.Impulse; var old1 = full1.Impulse;
            var basis = Math.Abs(contact.Normal.XRaw) < s / 2 ? GrainVector.UnitX : GrainVector.UnitY;
            var t0 = NormalizeOld(GrainVector.Cross(contact.Normal, basis)); var t1 = NormalizeOld(GrainVector.Cross(contact.Normal, t0));
            full0 = (GrainVelocityAxis)oldFactory.Invoke(reference, [contact.B, contact.ArmA, t0])!;
            full1 = (GrainVelocityAxis)oldFactory.Invoke(reference, [contact.B, contact.ArmA, t1])!;
            full0.Impulse = old0; full1.Impulse = old1; oldPrepared = true;
        }
        void PreparationCase(string name, GrainVector normal, GrainVector arm, int b, bool warmPrepared = false)
        {
            full0 = new() { Direction = GrainVector.UnitX, JacobianA = new(7, -9, 11), JacobianB = new(-7, 9, -11),
                ResponseA = new(13, 15, -17), ResponseB = new(-13, -15, 17), InverseMass = new(23), Impulse = new(s / 4) };
            full1 = new() { Direction = GrainVector.UnitY, JacobianA = new(-19, 21, 23), JacobianB = new(19, -21, -23),
                ResponseA = new(-29, 31, 37), ResponseB = new(29, -31, -37), InverseMass = new(41), Impulse = new(-s / 3) };
            Rows(actual, 0)[0] = Pack(full0); Rows(actual, 1)[0] = Pack(full1);
            prepared[0] = oldPrepared = warmPrepared;
            contacts[0] = new() { A = 0, B = b, Normal = normal, ArmA = arm, ArmB = b >= 0 ? -arm : default };
            string? error = Error(() => ensure.Invoke(actual, [0])), oldError = Error(OldEnsure);
            Check(name, error == oldError && SameRow(Rows(actual, 0)[0], full0) && SameRow(Rows(actual, 1)[0], full1)
                && prepared[0] == oldPrepared);
            if (name == "prepare-second-axis-overflow")
                Check("prepare-second-axis-partial", error is not null && Rows(actual, 0)[0].Impulse.Raw == 0
                    && Rows(actual, 1)[0].Impulse.Raw == -s / 3 && !prepared[0]);
            preparations++; if (error is not null) refusals++;
        }
        PreparationCase("prepare-pair-warm", -GrainVector.UnitY, new(0, -radius, 0), 1);
        PreparationCase("prepare-wall-warm", -GrainVector.UnitY, new(0, -radius, 0), -1);
        PreparationCase("prepare-first-axis-overflow", -GrainVector.UnitY, new(long.MaxValue, 0, 0), 1);
        PreparationCase("prepare-second-axis-overflow", -GrainVector.UnitY, new(0, 0, long.MaxValue), 1);
        PreparationCase("prepare-normalize-refusal", default, new(0, -radius, 0), 1);
        PreparationCase("prepare-already-prepared", default, new(long.MaxValue, 0, 0), 1, true);

        void ApplyCase(GrainVelocityAxis full, int b, long change, ulong expectedTouched = 0)
        {
            resetTracking.Invoke(actual, [true]);
            foreach (string name in new[] { "candidateVelocity", "candidateMomentum", "solverOmega" })
            {
                Vectors(actual, name)[0] = Vectors(reference, name)[0] = new(s + 1, -2 * s - 1, 3 * s + 3);
                Vectors(actual, name)[1] = Vectors(reference, name)[1] = new(-4 * s - 1, 5 * s + 1, -6 * s - 3);
            }
            string? error = Error(() => apply.Invoke(actual, [0, b, Pack(full), new GrainScalar(change)]));
            string? oldError = Error(() => oldApply.Invoke(reference, [0, b, full, new GrainScalar(change)]));
            Check("apply-" + applies, error == oldError && new[] { "candidateVelocity", "candidateMomentum", "solverOmega" }
                .All(name => Vectors(actual, name).SequenceEqual(Vectors(reference, name))));
            ulong touched = ((ulong[])Field("adaptiveSupportVelocityTouched").GetValue(actual)!)[0];
            Check("apply-tracking-" + applies, touched == (expectedTouched != 0 ? expectedTouched : b >= 0 ? 3UL : 1UL));
            applies++; if (error is not null) refusals++;
        }
        foreach (int b in new[] { -1, 1 })
        foreach (long change in new[] { 0L, 1, -1, s / 2, -s / 2, 153 * s + 1, -307 * s })
            ApplyCase(new() { Direction = new(1, -3, 5), JacobianA = new(7, -9, 11),
                JacobianB = new(-7, 9, -11), ResponseA = new(-13, 15, -17), ResponseB = new(13, -15, 17) }, b, change);
        ApplyCase(new() { JacobianA = new(2, 0, 0), JacobianB = new(-2, 0, 0) }, 1, -(1L << 62));
        ApplyCase(new() { ResponseA = new(0, 2, 0), ResponseB = new(0, -2, 0) }, 1, -(1L << 62));
        ApplyCase(new() { Direction = GrainVector.UnitX, JacobianA = new(long.MaxValue, 0, 0), JacobianB = new(-long.MaxValue, 0, 0) }, 1, 2, 1);
        ApplyCase(new() { Direction = GrainVector.UnitX, ResponseA = new(long.MaxValue, 0, 0), ResponseB = new(-long.MaxValue, 0, 0) }, 1, 2, 1);
        bool scratchAuthority = actual.Save().AsSpan().SequenceEqual(accepted) && actual.LastStatistics == acceptedStatistics
            && actual.LastTimings == acceptedTimings && actual.LastAdaptiveWork == acceptedAdaptive
            && actual.LastAdaptiveCoverageWork == acceptedCoverage && actual.LastAdaptiveGeometryWork == acceptedGeometry;
        Check("scratch-authority", scratchAuthority);
        return new(failures.Count == 0, genericBytes, sphereBytes, savedPayload, allocations, factories, refusals,
            preparations, applies, scratchAuthority, failures.ToArray());
    }
}
