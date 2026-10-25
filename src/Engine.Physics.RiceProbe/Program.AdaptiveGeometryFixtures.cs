using System.Reflection;
using Engine.Physics.Grains;

internal sealed record RiceAdaptiveGeometryFixture(bool Passed, int GapCases, int Reuses, int Invalidations,
    int OverflowCases, int NormalRowBytes, bool ScratchAuthority, int BowlCases = 0);

internal static partial class Program
{
    // The pair oracle retains the old checked, left-associated endpoint/arm
    // expression and its one final Q16 rounding. The CCD world also runs the
    // legacy preparation/relaxation path, so warm, target and partial failures
    // are compared without invoking the candidate gap helper as a reference.
    private static RiceAdaptiveGeometryFixture RunAdaptiveGeometryFixture()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const long s = FixtureUnit;
        Type type = typeof(RiceGrainWorld);
        Type rowType = type.GetNestedType("GrainSphereNormalRow", BindingFlags.NonPublic)!;
        FieldInfo Field(string name) => type.GetField(name, flags)!;
        FieldInfo Row(string name) => rowType.GetField(name, flags)!;
        var prepare = type.GetMethod("PrepareSphereCcdRow", flags)!;
        var relax = type.GetMethod("RelaxSphereCcdRows", flags)!;
        var begin = type.GetMethod("BeginAdaptiveGeometry", flags)!;
        var advance = type.GetMethod("AdvanceAdaptiveGeometryPosition", flags)!;
        var publish = type.GetMethod("PublishAdaptiveGeometryWork", flags)!;
        var backup = type.GetMethod("BackupAdaptiveTrialWarm", flags)!;
        var restore = type.GetMethod("RestoreAdaptiveTrialWarm", flags)!;
        var actual = new RiceGrainWorld(3, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        var reference = new RiceGrainWorld(3, RiceSolverMode.SphereCcd, RiceCollisionShape.Sphere, 64);
        var actualRows = (Array)Field("sphereNormalRows").GetValue(actual)!;
        var referenceRows = (Array)Field("sphereNormalRows").GetValue(reference)!;
        long radius = actual.RadiusRaw >> 16;
        bool passed = true; int cases = 0, reuses = 0, invalidations = 0, overflows = 0;
        byte[] accepted = actual.Save(); var acceptedStatistics = actual.LastStatistics;
        var acceptedTimings = actual.LastTimings; var acceptedWork = actual.LastAdaptiveGeometryWork;
        GrainBowlPose pose = new(default, s, 0, new(13, -17, 19), new(0, 0, 23));
        GrainVector[] Positions(RiceGrainWorld world) => (GrainVector[])Field("candidatePosition").GetValue(world)!;
        GrainPersistentContact[] Contacts(RiceGrainWorld world) => (GrainPersistentContact[])Field("workingPersistentContacts").GetValue(world)!;
        long Counter(string name) => (long)Field(name).GetValue(actual)!;
        void SetRow(Array rows, int index, string name, object value)
        {
            object row = rows.GetValue(index)!; Row(name).SetValue(row, value); rows.SetValue(row, index);
        }
        void Contact(int a, int b, GrainVector normal, int feature = 0)
        {
            foreach (var world in new[] { actual, reference })
            {
                Contacts(world)[0] = new() { A = a, B = b, Feature = feature, Normal = normal,
                    AxisA = GrainVector.UnitZ, AxisB = GrainVector.UnitZ,
                    PositionA = Positions(world)[a], PositionB = b < 0 ? default : Positions(world)[b],
                    NormalImpulse = s, TangentImpulse0 = s / 8, TangentImpulse1 = -s / 16 };
                Field("workingPersistentContactCount").SetValue(world, 1);
                ((int[])Field("activePersistent").GetValue(world)!)[0] = 0;
                Field("activePersistentCount").SetValue(world, 1);
            }
        }
        void Position(int body, GrainVector value)
        { Positions(actual)[body] = Positions(reference)[body] = value; }
        long OracleGap()
        {
            var contact = Contacts(reference)[0];
            if (contact.B < 0) return Positions(reference)[contact.A].YRaw - radius + 4 * s;
            var plane = ((GrainContactPlane[])Field("contactPlanes").GetValue(reference)!)[0];
            var a = Positions(reference)[contact.A]; var b = Positions(reference)[contact.B];
            long x = checked(checked(checked(b.XRaw + plane.ArmB.XRaw) - a.XRaw) - plane.ArmA.XRaw);
            long y = checked(checked(checked(b.YRaw + plane.ArmB.YRaw) - a.YRaw) - plane.ArmA.YRaw);
            long z = checked(checked(checked(b.ZRaw + plane.ArmB.ZRaw) - a.ZRaw) - plane.ArmA.ZRaw);
            return GrainScalar.Round(checked(checked(checked(x * contact.Normal.XRaw)
                + checked(y * contact.Normal.YRaw)) + checked(z * contact.Normal.ZRaw)));
        }
        bool SameState()
        {
            foreach (string name in new[] { "candidateVelocity", "candidateMomentum", "solverOmega" })
                if (!((GrainVector[])Field(name).GetValue(actual)!).SequenceEqual((GrainVector[])Field(name).GetValue(reference)!)) return false;
            foreach (string name in new[] { "sphereTangentVelocity0", "sphereTangentVelocity1" })
                if (!((GrainSphereTangentRow[])Field(name).GetValue(actual)!)[0].Equals(((GrainSphereTangentRow[])Field(name).GetValue(reference)!)[0])) return false;
            foreach (string name in new[] { "A", "B", "Direction", "WallVelocity", "TargetRaw", "ImpulseRaw", "InverseMassRaw", "Prepared" })
                if (!Equals(Row(name).GetValue(actualRows.GetValue(0)), Row(name).GetValue(referenceRows.GetValue(0)))) return false;
            return ((long[])Field("persistentGaps").GetValue(actual)!)[0] == ((long[])Field("persistentGaps").GetValue(reference)!)[0]
                && Contacts(actual)[0].Equals(Contacts(reference)[0])
                && ((GrainContactPlane[])Field("contactPlanes").GetValue(actual)!)[0].Equals(((GrainContactPlane[])Field("contactPlanes").GetValue(reference)!)[0])
                && (int)Field("warmStartedContacts").GetValue(actual)! == (int)Field("warmStartedContacts").GetValue(reference)!
                && (int)Field("velocitySolveCount").GetValue(actual)! == (int)Field("velocitySolveCount").GetValue(reference)!;
        }
        bool Invoke(MethodInfo method, RiceGrainWorld world, object?[] arguments)
        {
            try { method.Invoke(world, arguments); return false; }
            catch (TargetInvocationException error) when (error.InnerException is OverflowException) { return true; }
        }
        void Prepare(long dtRaw, long ratioRaw, int expectedEvaluation, int expectedReuse, bool expectedOverflow = false)
        {
            long evaluations = Counter("adaptiveGeometryGapEvaluations"), hits = Counter("adaptiveGeometryGapReuses");
            var dt = new GrainScalar(dtRaw);
            var response = new GrainScalar(1024 * s) / (new GrainScalar(2 * s) + dt * new GrainScalar(1024 * s));
            object?[] arguments = [0, pose, dt, new GrainScalar(ratioRaw), response, s / dtRaw];
            bool failed = Invoke(prepare, actual, arguments), oldFailed = Invoke(prepare, reference, arguments);
            passed &= failed == oldFailed && failed == expectedOverflow && SameState()
                && Counter("adaptiveGeometryGapEvaluations") == evaluations + expectedEvaluation
                && Counter("adaptiveGeometryGapReuses") == hits + expectedReuse;
            if (!failed) passed &= ((long[])Field("persistentGaps").GetValue(actual)!)[0] == OracleGap();
            cases++; reuses += expectedReuse;
            if (expectedEvaluation != 0) invalidations++;
            if (failed) overflows++;
        }

        // Epoch zero never certifies a reuse. Begin gives the first owned epoch.
        Position(0, new(-s, 8 * s, 0)); Position(1, new(-s + 2 * radius + 37, 8 * s, 0)); Position(2, new(s, 8 * s, 0));
        Contact(0, 1, GrainVector.UnitX);
        Prepare(1024, 0, 1, 0); Prepare(512, 0, 1, 0);
        begin.Invoke(actual, [true]);
        Prepare(1024, 0, 1, 0); Prepare(512, s / 2, 0, 1);

        GrainVector[] normals = [GrainVector.UnitX, -GrainVector.UnitY, new(46341, 46341, 0), new(-37837, 37837, 37837)];
        foreach (var normal in normals)
        foreach (long distance in new[] { 2 * radius - 127, 2 * radius + 129 })
        {
            Position(0, new(-3 * s, s, -2 * s)); Position(1, Positions(actual)[0] + normal * new GrainScalar(distance));
            advance.Invoke(actual, null); Contact(0, 1, normal);
            Prepare(1024, 0, 1, 0);
            // Velocity, spin, wall velocity and dt changes leave pair geometry
            // untouched; its target and warm application still run every time.
            foreach (var world in new[] { actual, reference })
            {
                ((GrainVector[])Field("candidateVelocity").GetValue(world)!)[0] = new(17, -31, 23);
                ((GrainVector[])Field("candidateMomentum").GetValue(world)!)[0] = new(3, -5, 7);
                ((GrainVector[])Field("solverOmega").GetValue(world)!)[0] = new(11, -13, 19);
            }
            pose = pose with { LinearVelocity = new(-29, 31, -37), AngularVelocity = new(0, 0, -41) };
            Prepare(512, s / 2, 0, 1);
            backup.Invoke(actual, null); backup.Invoke(reference, null);
            var changed = normal == GrainVector.UnitX ? -GrainVector.UnitY : GrainVector.UnitX;
            Contact(0, 1, changed); Prepare(512, 0, 1, 0);
            restore.Invoke(actual, null); restore.Invoke(reference, null);
            Prepare(256, 0, 1, 0); Prepare(128, 0, 0, 1);
        }

        // Identity and pair/wall kind changes must invalidate independently of
        // normal changes. Existing coefficient reset behavior stays unchanged.
        Contact(0, 1, -GrainVector.UnitY); Prepare(512, 0, 1, 0);
        Contact(0, 2, -GrainVector.UnitY); Prepare(256, 0, 1, 0);
        Contact(1, 2, -GrainVector.UnitY); Prepare(128, 0, 1, 0);
        Contact(1, -1, -GrainVector.UnitY, 2); Prepare(128, 0, 0, 0);
        Contact(1, 2, -GrainVector.UnitY); Prepare(128, 0, 1, 0);
        Position(2, Positions(actual)[2] + new GrainVector(19, -23, 29));
        advance.Invoke(actual, null); Prepare(128, 0, 1, 0);
        long previousHits = Counter("adaptiveGeometryGapReuses");
        bool relaxedFailed = Invoke(relax, actual, [pose, new GrainScalar(128)]);
        bool oldRelaxedFailed = Invoke(relax, reference, [pose, new GrainScalar(128)]);
        passed &= !relaxedFailed && !oldRelaxedFailed && SameState()
            && Counter("adaptiveGeometryGapReuses") == previousHits + 1;
        cases++; reuses++;

        long workBeforeBegin = Counter("adaptiveGeometryGapEvaluations");
        begin.Invoke(actual, [false]);
        passed &= Counter("adaptiveGeometryGapEvaluations") == workBeforeBegin;
        Prepare(64, 0, 1, 0);
        begin.Invoke(actual, [true]);
        passed &= Counter("adaptiveGeometryGapEvaluations") == 0 && Counter("adaptiveGeometryGapReuses") == 0;
        Prepare(32, 0, 1, 0);
        Field("adaptiveGeometryPositionEpoch").SetValue(actual, int.MaxValue);
        SetRow(actualRows, 0, "GapEpoch", int.MaxValue); SetRow(actualRows, 1, "GapEpoch", 1);
        SetRow(actualRows, actualRows.Length - 1, "GapEpoch", 1);
        advance.Invoke(actual, null);
        passed &= (int)Field("adaptiveGeometryPositionEpoch").GetValue(actual)! == 1
            && (int)Row("GapEpoch").GetValue(actualRows.GetValue(0))! == 0
            && (int)Row("GapEpoch").GetValue(actualRows.GetValue(1))! == 0
            && (int)Row("GapEpoch").GetValue(actualRows.GetValue(actualRows.Length - 1))! == 0;
        Prepare(32, 0, 1, 0);

        // A miss may fail before any gap exists. Use the real preparation
        // entrypoint so reflection ref/out copyback on exceptions cannot mask
        // partial row/plane mutations. The value/stamp commit must not happen.
        foreach (var item in new[]
        {
            (Normal: -GrainVector.UnitX, Point: new GrainVector(long.MaxValue, 0, 0)),
            (Normal: GrainVector.UnitX, Point: new GrainVector(long.MinValue, 0, 0)),
            (Normal: GrainVector.UnitX, Point: new GrainVector(1L << 48, 0, 0)),
            (Normal: new GrainVector(37837, 37837, 37837), Point: new GrainVector(1L << 47, 1L << 47, 1L << 47))
        })
        {
            Position(0, default); Position(1, item.Point); Contact(0, 1, item.Normal);
            advance.Invoke(actual, null);
            ((long[])Field("persistentGaps").GetValue(actual)!)[0] = ((long[])Field("persistentGaps").GetValue(reference)!)[0] = 97;
            Prepare(32, 0, 1, 0, expectedOverflow: true);
            passed &= (int)Row("GapEpoch").GetValue(actualRows.GetValue(0))! != (int)Field("adaptiveGeometryPositionEpoch").GetValue(actual)!
                && ((long[])Field("persistentGaps").GetValue(actual)!)[0] == 97;
        }
        bool scratchAuthority = actual.Save().AsSpan().SequenceEqual(accepted)
            && actual.LastStatistics == acceptedStatistics && actual.LastTimings == acceptedTimings
            && actual.LastAdaptiveGeometryWork == acceptedWork;
        publish.Invoke(actual, null);
        int bytes = actual.LastAdaptiveGeometryWork.NormalRowBytes;
        passed &= scratchAuthority && bytes == 88 && cases > 0 && reuses > 0 && overflows == 4
            && Counter("adaptiveGeometryGapEvaluations") > 0
            && ((GrainVector[])Field("adaptiveGeometryBowlNormals").GetValue(reference)!).Length == 0;

        // Force the second adaptive world to discard its discovery sample on
        // each call. Its old geometry expression is also checked independently
        // below; dynamic future admission and wall velocity are never cached.
        var bowl = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        var oldBowl = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
        var discover = type.GetMethod("PreparePersistentContacts", flags)!;
        var prepareRows = type.GetMethod("PrepareSphereCcdRows", flags)!;
        var beginPersistent = type.GetMethod("BeginPersistentContacts", flags)!;
        var beginTickPreparation = type.GetMethod("BeginSphereTickPreparation", flags)!;
        // Discovery runs inside a Tick-owned persistent trial. Initialize its
        // wall slots and canonical roster through the same production entry,
        // rather than treating the constructor's scratch arrays as a trial.
        foreach (var world in new[] { bowl, oldBowl })
        {
            beginPersistent.Invoke(world, null);
            passed &= ((int[])Field("sphereWallContactSlots").GetValue(world)!).All(slot => slot == -1)
                && (int)Field("workingPersistentContactCount").GetValue(world)! == 0
                && (int)Field("sphereCanonicalCount").GetValue(world)! == 0
                && ((bool[])Field("activePersistentFlags").GetValue(world)!).All(active => !active);
        }
        GrainBowlPose bowlPose = new(default, s, 0, default, default);
        byte[] bowlAccepted = bowl.Save(); var bowlStats = bowl.LastStatistics; var bowlTimes = bowl.LastTimings;
        var bowlWork = bowl.LastAdaptiveGeometryWork; int bowlCases = 0;
        long BowlCounter(string name) => (long)Field(name).GetValue(bowl)!;
        void BowlPosition(GrainVector point)
        { Positions(bowl)[0] = Positions(oldBowl)[0] = point; }
        void BowlVelocity(GrainVector velocity)
        {
            ((GrainVector[])Field("candidateVelocity").GetValue(bowl)!)[0]
                = ((GrainVector[])Field("candidateVelocity").GetValue(oldBowl)!)[0] = velocity;
        }
        void CheckBowl(long dtRaw, int evaluations, int geometryHits, int normalEvaluations, int normalHits)
        {
            long beforeEval = BowlCounter("adaptiveGeometryBowlEvaluations"), beforeHit = BowlCounter("adaptiveGeometryBowlReuses");
            long beforeNormal = BowlCounter("adaptiveGeometryBowlNormalEvaluations"), beforeNormalHit = BowlCounter("adaptiveGeometryBowlNormalReuses");
            var dt = new GrainScalar(dtRaw); var point = Positions(bowl)[0];
            var local = bowlPose.InverseRotate(point - bowlPose.Position);
            var radial = local - new GrainVector(0, 10 * s, 0); long length = radial.LengthRaw();
            foreach (var world in new[] { bowl, oldBowl })
            {
                Field("sphereSweptPairs").SetValue(world, true);
                Field("adaptiveDiscoveryStep").SetValue(world, dt);
                Field("adaptiveDiscoveryEndPose").SetValue(world, bowlPose);
                Field("adaptiveDiscoveryCurve").SetValue(world, 0L);
            }
            Field("sphereBowlSamplesValid").SetValue(oldBowl, false);
            object?[] currentArguments = [bowlPose, 0, 0], oldArguments = [bowlPose, 0, 0];
            discover.Invoke(bowl, currentArguments); discover.Invoke(oldBowl, oldArguments);
            passed &= currentArguments[1]!.Equals(oldArguments[1]) && currentArguments[2]!.Equals(oldArguments[2])
                && (int)Field("workingPersistentContactCount").GetValue(bowl)! == (int)Field("workingPersistentContactCount").GetValue(oldBowl)!
                && Contacts(bowl).SequenceEqual(Contacts(oldBowl))
                && ((int[])Field("activePersistent").GetValue(bowl)!).SequenceEqual((int[])Field("activePersistent").GetValue(oldBowl)!)
                && ((bool[])Field("activePersistentFlags").GetValue(bowl)!).SequenceEqual((bool[])Field("activePersistentFlags").GetValue(oldBowl)!)
                && ((long[])Field("sphereBowlSampleY").GetValue(bowl)!)[0] == local.YRaw
                && ((long[])Field("sphereBowlSampleLength").GetValue(bowl)!)[0] == length
                && BowlCounter("adaptiveGeometryBowlEvaluations") == beforeEval + evaluations
                && BowlCounter("adaptiveGeometryBowlReuses") == beforeHit + geometryHits
                && BowlCounter("adaptiveGeometryBowlNormalEvaluations") == beforeNormal + normalEvaluations
                && BowlCounter("adaptiveGeometryBowlNormalReuses") == beforeNormalHit + normalHits;
            int slot = ((int[])Field("sphereWallContactSlots").GetValue(bowl)!)[0];
            if (slot >= 0 && ((bool[])Field("activePersistentFlags").GetValue(bowl)!)[slot])
            {
                bool normalized = bowlPose.Rotate(radial).TryNormalize(out var expectedNormal);
                passed &= normalized && Contacts(bowl)[slot].Normal == expectedNormal;
            }
            prepareRows.Invoke(bowl, [bowlPose, dt]); prepareRows.Invoke(oldBowl, [bowlPose, dt]);
            var aRows = (Array)Field("sphereNormalRows").GetValue(bowl)!;
            var bRows = (Array)Field("sphereNormalRows").GetValue(oldBowl)!;
            int count = (int)Field("workingPersistentContactCount").GetValue(bowl)!;
            for (int index = 0; index < count; index++)
                foreach (string name in new[] { "A", "B", "Direction", "WallVelocity", "TargetRaw", "ImpulseRaw", "InverseMassRaw", "Prepared" })
                    passed &= Equals(Row(name).GetValue(aRows.GetValue(index)), Row(name).GetValue(bRows.GetValue(index)));
            passed &= ((long[])Field("persistentGaps").GetValue(bowl)!).SequenceEqual((long[])Field("persistentGaps").GetValue(oldBowl)!)
                && (int)Field("sphereBowlGeometryReuses").GetValue(bowl)! == (int)Field("sphereBowlGeometryReuses").GetValue(oldBowl)!;
            bowlCases++;
        }
        BowlPosition(new(0, radius, 0)); BowlVelocity(default);
        CheckBowl(1024, 1, 0, 1, 0);
        bowlPose = bowlPose with { LinearVelocity = new(3 * s, -2 * s, s), AngularVelocity = new(0, 0, 2 * s) };
        CheckBowl(512, 0, 1, 0, 1); // Physical pose agrees, wall velocity changes.
        bowlPose = bowlPose with { Position = new(1, 0, 0) };
        CheckBowl(512, 1, 0, 1, 0);
        bowlPose = bowlPose with { CosRaw = s - 1, SinRaw = 1 };
        CheckBowl(256, 1, 0, 1, 0);
        BowlPosition(new(1, radius, 0)); CheckBowl(128, 1, 0, 1, 0);
        bowlPose = new(default, s, 0, default, default);
        BowlPosition(new(0, 2 * radius, 0)); BowlVelocity(default);
        CheckBowl(1024, 1, 0, 0, 0); // Ineligible samples must not normalize eagerly.
        BowlVelocity(new(0, -4 * s, 0));
        CheckBowl(1024, 0, 1, 1, 0); // Future admission now lazily creates the normal.
        CheckBowl(512, 0, 1, 0, 0); // Halving changes admission even with the same sample.
        CheckBowl(1024, 0, 1, 0, 1);
        beginTickPreparation.Invoke(bowl, null); beginTickPreparation.Invoke(oldBowl, null);
        CheckBowl(1024, 1, 0, 1, 0); // A whole trial discards old discovery ownership.
        beginTickPreparation.Invoke(bowl, null); beginTickPreparation.Invoke(oldBowl, null);
        BowlPosition(new(long.MaxValue, 0, 0)); BowlVelocity(default);
        long beforeFailure = BowlCounter("adaptiveGeometryBowlEvaluations");
        bool bowlFailed = Invoke(discover, bowl, [bowlPose, 0, 0]);
        bool oldBowlFailed = Invoke(discover, oldBowl, [bowlPose, 0, 0]);
        passed &= bowlFailed && oldBowlFailed && BowlCounter("adaptiveGeometryBowlEvaluations") == beforeFailure + 1
            && !(bool)Field("sphereBowlSamplesValid").GetValue(bowl)!
            && ((GrainVector[])Field("sphereBowlSamplePositions").GetValue(bowl)!).SequenceEqual((GrainVector[])Field("sphereBowlSamplePositions").GetValue(oldBowl)!);
        bowlCases++;
        scratchAuthority &= bowl.Save().AsSpan().SequenceEqual(bowlAccepted) && bowl.LastStatistics == bowlStats
            && bowl.LastTimings == bowlTimes && bowl.LastAdaptiveGeometryWork == bowlWork;
        passed &= scratchAuthority;
        // This is a kernel/cache oracle. Public Step replay, full Save/29-stat
        // equality and late-refusal retention are checked by the CCD fixtures
        // and the paired comparison probe, rather than inferred from this case.
        return new(passed, cases, reuses, invalidations, overflows, bytes, scratchAuthority, bowlCases);
    }
}
