using System.Numerics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceAdaptivePreparationFixtureReport(bool Passed, string Scope,
    RiceAdaptiveSupportFixture Support, RiceSphereRowFixture SphereRows, int NormalCases,
    int AllowanceCases, int PairSquareCases, int FrictionOrderCases, int TopologyCalls, string[] Failures);
[JsonSerializable(typeof(RiceAdaptivePreparationFixtureReport))]
internal partial class RicePreparationJson : JsonSerializerContext { }

internal static partial class Program
{
    // Standalone focused entry: retain the old full-scan and two-axis oracles,
    // rather than repeating the complete adaptive scene suite.
    private static int RunAdaptivePreparationFixtures(string output)
    {
        var failures = new List<string>();
        var support = RunAdaptiveSupportFixture();
        if (!support.Passed) failures.Add("existing-support-full-scan-and-cutoff");
        var sphereRows = RunSphereRowFixture();
        if (!sphereRows.Passed) failures.Add("existing-sphere-row-two-axis-reference");
        int normals = PreparationNormalCases(failures);
        int allowances = PreparationAllowanceCases(failures);
        int squares = PreparationPairSquareCases(failures);
        int friction = PreparationFrictionOrderCases(failures);
        int topology = PreparationTopologyCases(failures);
        var report = new RiceAdaptivePreparationFixtureReport(failures.Count == 0,
            "Focused raw-integer differential fixtures; no timing or whole-scene quality claim.",
            support, sphereRows, normals, allowances, squares, friction, topology, failures.ToArray());
        string json = JsonSerializer.Serialize(report, RicePreparationJson.Default.RiceAdaptivePreparationFixtureReport);
        File.WriteAllText(Path.Combine(output, "preparation-fixtures.json"), json);
        Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    // Cache metadata once per fixture. Every world uses StepPersistent's hash
    // generation initialization before a frontier or persistent lookup.
    private sealed class PreparationAccess
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        private readonly Type type = typeof(RiceGrainWorld);
        private readonly Dictionary<string, FieldInfo> fields = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, int), MethodInfo> methods = new();
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        internal Type RowType { get; } = typeof(RiceGrainWorld).GetNestedType("GrainSphereNormalRow", BindingFlags.NonPublic)!;
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        internal Type PairType { get; } = typeof(RiceGrainWorld).GetNestedType("AdaptivePairSlot", BindingFlags.NonPublic)!;
        internal FieldInfo Field(string name)
        {
            if (!fields.TryGetValue(name, out var field)) fields.Add(name, field = type.GetField(name, Flags)!);
            return field;
        }
        internal T Get<T>(RiceGrainWorld world, string name) => (T)Field(name).GetValue(world)!;
        internal void Set(RiceGrainWorld world, string name, object value) => Field(name).SetValue(world, value);
        internal MethodInfo Method(string name, int arguments)
        {
            var key = (name, arguments);
            if (!methods.TryGetValue(key, out var method))
                methods.Add(key, method = type.GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == arguments));
            return method;
        }
        internal object? Invoke(RiceGrainWorld world, string name, params object?[] args) => Method(name, args.Length).Invoke(world, args);
        internal FieldInfo Row(string name) => RowType.GetField(name, Flags)!;
        internal RiceGrainWorld World(int count)
        {
            var world = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 64);
            Invoke(world, "BeginPersistentContacts");
            Invoke(world, "BeginAdaptivePairFrontier", true);
            return world;
        }
    }

    private static string? PreparationError(Action action)
    {
        try { action(); return null; }
        catch (TargetInvocationException e) when (e.InnerException is OverflowException or DivideByZeroException)
        { return e.InnerException!.GetType().Name; }
        catch (Exception e) when (e is OverflowException or DivideByZeroException) { return e.GetType().Name; }
    }

    private static void PreparationCheck(List<string> failures, string name, bool passed)
    {
        if (!passed) failures.Add(name);
    }

    // Reproduce the old checked Int64 operation boundaries, while deriving RNE
    // and division independently with BigInteger. No production scalar helper.
    private static long PreparationChecked(BigInteger value)
    {
        if (value < long.MinValue || value > long.MaxValue) throw new OverflowException();
        return (long)value;
    }

    private static long PreparationRound(BigInteger value)
    {
        BigInteger floor = BigInteger.DivRem(value, FixtureUnit, out var remainder);
        if (remainder < 0) { floor--; remainder += FixtureUnit; }
        if (2 * remainder > FixtureUnit || 2 * remainder == FixtureUnit && !floor.IsEven) floor++;
        return PreparationChecked(floor);
    }

    private static long PreparationNormalOracle(GrainVector direction, int b, out long norm)
    {
        long x = PreparationChecked((BigInteger)direction.XRaw * direction.XRaw);
        long y = PreparationChecked((BigInteger)direction.YRaw * direction.YRaw);
        long xy = PreparationChecked((BigInteger)x + y);
        long z = PreparationChecked((BigInteger)direction.ZRaw * direction.ZRaw);
        norm = PreparationRound(PreparationChecked((BigInteger)xy + z));
        long denominator = PreparationRound(PreparationChecked((BigInteger)(b >= 0 ? 2 * FixtureUnit : FixtureUnit) * norm));
        if (denominator == 0) throw new DivideByZeroException();
        BigInteger numerator = (BigInteger)FixtureUnit * FixtureUnit;
        BigInteger divisor = BigInteger.Abs(denominator);
        BigInteger quotient = BigInteger.DivRem(numerator, divisor, out var remainder);
        if (2 * remainder > divisor || 2 * remainder == divisor && !quotient.IsEven) quotient++;
        return PreparationChecked(denominator < 0 ? -quotient : quotient);
    }

    private static int PreparationNormalCases(List<string> failures)
    {
        var access = new PreparationAccess();
        var prepare = access.Method("EnsureSphereNormalPrepared", 1);
        int cases = 0;
        void Check(GrainVector direction, int b, bool alreadyPrepared = false)
        {
            object row = Activator.CreateInstance(access.RowType)!;
            access.Row("Direction").SetValue(row, direction); access.Row("B").SetValue(row, b);
            access.Row("InverseMassRaw").SetValue(row, 12345L); access.Row("Prepared").SetValue(row, alreadyPrepared);
            long expected = 12345, norm = 0;
            string? expectedError = alreadyPrepared ? null : PreparationError(() => expected = PreparationNormalOracle(direction, b, out norm));
            object?[] args = [row]; bool fast = false;
            string? actualError = PreparationError(() => fast = (bool)prepare.Invoke(null, args)!);
            object actual = args[0]!;
            bool prepared = (bool)access.Row("Prepared").GetValue(actual)!;
            long inverse = (long)access.Row("InverseMassRaw").GetValue(actual)!;
            bool expectedFast = !alreadyPrepared && expectedError is null && norm >= FixtureUnit - 32 && norm <= FixtureUnit + 32;
            PreparationCheck(failures, $"normal-{cases}", expectedError == actualError
                && prepared == (alreadyPrepared || expectedError is null)
                && inverse == (expectedError is null ? expected : 12345) && fast == expectedFast);
            cases++;
        }
        // For every d the independently rounded squared norm is exactly S+d.
        // Odd d uses a second component, including both fast-range endpoints.
        for (int d = -33; d <= 33; d++)
        {
            var direction = new GrainVector(FixtureUnit + (d >> 1), (d & 1) != 0 ? 182 : 0, 0);
            foreach (int b in new[] { -1, 1 })
            {
                _ = PreparationNormalOracle(direction, b, out long norm);
                PreparationCheck(failures, $"normal-generated-norm-{d}-{b}", norm == FixtureUnit + d);
                Check(direction, b);
            }
        }
        foreach (var direction in new GrainVector[] { default, new(1, 0, 0), new(2 * FixtureUnit, 0, 0),
                     new(3_037_000_000, 0, 0), new(long.MaxValue, 0, 0) })
            foreach (int b in new[] { -1, 1 }) Check(direction, b);
        Check(new(long.MinValue, 0, 0), 1, true);
        Check(default, -1, true);
        // Reflection may omit ref-argument copy-back when the callee throws.
        // Observe failure state through the actual world array as well.
        foreach (var (direction, b) in new (GrainVector, int)[]
                 { (default, -1), (new(long.MaxValue, 0, 0), -1), (new(3_037_000_000, 0, 0), 1) })
        {
            var world = access.World(2); object row = Activator.CreateInstance(access.RowType)!;
            access.Row("Direction").SetValue(row, direction); access.Row("B").SetValue(row, b);
            access.Row("TargetRaw").SetValue(row, FixtureUnit); access.Row("ImpulseRaw").SetValue(row, 1L);
            access.Row("InverseMassRaw").SetValue(row, 12345L);
            var rows = access.Get<Array>(world, "sphereNormalRows"); rows.SetValue(row, 0);
            string? expectedError = PreparationError(() => PreparationNormalOracle(direction, b, out _));
            string? actualError = PreparationError(() => access.Invoke(world, "SolveSphereNormal", 0, GrainScalar.One, false));
            object after = rows.GetValue(0)!;
            PreparationCheck(failures, $"normal-world-array-failure-{cases}", expectedError is not null && actualError == expectedError
                && !(bool)access.Row("Prepared").GetValue(after)!
                && (long)access.Row("InverseMassRaw").GetValue(after)! == 12345
                && (long)access.Row("ImpulseRaw").GetValue(after)! == 1
                && access.Get<int>(world, "velocitySolveCount") == 0
                && access.Get<GrainVector[]>(world, "candidateVelocity").All(v => v == default));
            cases++;
        }
        return cases;
    }

    private static int PreparationAllowanceCases(List<string> failures)
    {
        var access = new PreparationAccess(); var world = access.World(8);
        var clocks = access.Get<long[]>(world, "adaptiveMovementClocks");
        var pending = access.Get<long[]>(world, "adaptivePendingMovement");
        var valid = access.Get<bool[]>(world, "adaptiveCurrentAllowanceValid");
        int cases = 0;
        void Check(string label, bool passed) { PreparationCheck(failures, label, passed); cases++; }
        clocks[0] = 17; pending[0] = 8;
        long first = (long)access.Invoke(world, "CurrentAdaptiveAllowance", 0)!;
        clocks[0] = 40; pending[0] = 9;
        long second = (long)access.Invoke(world, "CurrentAdaptiveAllowance", 0)!;
        Check("allowance-one-call-reuse", first == 25 && second == first
            && access.Get<long>(world, "adaptiveCurrentAllowanceEvaluations") == 1
            && access.Get<long>(world, "adaptiveCurrentAllowanceReuses") == 1);
        // A body without an expiry witness remains lazy even if its pending
        // addition would overflow. Current discovery clears stale receipts.
        clocks[0] = long.MaxValue;
        Array.Clear(access.Get<GrainVector[]>(world, "candidateVelocity"));
        object?[] currentArgs = [0];
        string? clearError = PreparationError(() => access.Method("PrepareAdaptivePairContacts", 1).Invoke(world, currentArgs));
        Check("allowance-current-reset-and-nonparticipating-lazy", clearError is null && !valid.Any(v => v)
            && access.Get<long>(world, "adaptiveCurrentAllowanceEvaluations") == 1);
        clocks[0] = 25; pending[0] = 7;
        Check("allowance-next-call-fresh", (long)access.Invoke(world, "CurrentAdaptiveAllowance", 0)! == 32);
        valid[0] = false; clocks[0] = long.MaxValue; pending[0] = 1;
        string? overflow = PreparationError(() => access.Invoke(world, "CurrentAdaptiveAllowance", 0));
        Check("allowance-checked-failure-not-cached", overflow == nameof(OverflowException) && !valid[0]);

        foreach (bool aUnexpired in new[] { false, true })
        {
            var dense = access.World(8);
            var positions = access.Get<GrainVector[]>(dense, "candidatePosition"); Array.Clear(positions);
            Array.Fill(access.Get<GrainVector[]>(dense, "candidateAxis"), GrainVector.UnitY);
            access.Get<(int A, int B)[]>(dense, "pairs")[0] = (0, 1); access.Set(dense, "pairCount", 1);
            access.Invoke(dense, "SyncAdaptivePairMapping");
            var slots = access.Get<Array>(dense, "adaptivePairSlots"); object pair = slots.GetValue(0)!;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void SetPair(string name, object value) => access.PairType.GetField(name, flags)!.SetValue(pair, value);
            Type state = access.PairType.GetField("State", flags)!.FieldType;
            SetPair("State", Enum.Parse(state, "Separated")); SetPair("ExpiryA", aUnexpired ? 100L : 0L);
            SetPair("ExpiryB", 100L); SetPair("ActiveIndex", -1); SetPair("Margin", 0L); slots.SetValue(pair, 0);
            access.Set(dense, "adaptiveActiveCount", 0); access.Set(dense, "adaptiveCurrentSeparated", 1);
            access.Get<long[]>(dense, "adaptiveMovementClocks")[1] = long.MaxValue;
            Array.Fill(access.Get<long[]>(dense, "adaptivePendingMovement"), 8L);
            object?[] args = [0, 2];
            string? error = PreparationError(() => access.Method("PrepareDenseAdaptivePairs", 2).Invoke(dense, args));
            var receipts = access.Get<bool[]>(dense, "adaptiveCurrentAllowanceValid");
            Check(aUnexpired ? "allowance-dense-A-then-B-overflow" : "allowance-dense-A-short-circuits-B",
                error == (aUnexpired ? nameof(OverflowException) : null) && receipts[0] && !receipts[1]
                && access.Get<long>(dense, "adaptiveCurrentAllowanceEvaluations") == (aUnexpired ? 2 : 1)
                && access.Get<int>(dense, "workingPersistentContactCount") == (aUnexpired ? 0 : 1));
        }
        return cases;
    }

    private static int PreparationPairSquareCases(List<string> failures)
    {
        var access = new PreparationAccess(); int cases = 0;
        var oldAppend = access.Method("AppendPersistentPair", 7); var newAppend = access.Method("AppendPersistentPair", 8);
        GrainVector[] deltas = [default, new(4, 0, 0), new(5, 0, 0), new(FixtureUnit / 4, 0, 0),
            new(10001, -12003, 9007), new(-10001, 12003, -9007)];
        foreach (var delta in deltas)
        {
            var actual = access.World(2); var reference = access.World(2);
            foreach (var world in new[] { actual, reference })
            {
                var positions = access.Get<GrainVector[]>(world, "candidatePosition"); positions[0] = default; positions[1] = delta;
                Array.Fill(access.Get<GrainVector[]>(world, "candidateAxis"), GrainVector.UnitY);
            }
            ulong square = checked((ulong)PreparationChecked((BigInteger)delta.XRaw * delta.XRaw
                + (BigInteger)delta.YRaw * delta.YRaw + (BigInteger)delta.ZRaw * delta.ZRaw));
            object?[] oldArgs = [0, 1, 0, default(GrainVector), delta, delta, -1];
            object?[] newArgs = [0, 1, 0, default(GrainVector), delta, delta, -1, (ulong?)square];
            string? oldError = PreparationError(() => oldAppend.Invoke(reference, oldArgs));
            string? newError = PreparationError(() => newAppend.Invoke(actual, newArgs));
            // Re-enter a known slot to check warm-transfer as well as creation.
            if (oldError is null && newError is null)
            {
                foreach (var world in new[] { actual, reference })
                {
                    ref var contact = ref access.Get<GrainPersistentContact[]>(world, "workingPersistentContacts")[0];
                    contact.NormalImpulse = FixtureUnit + 3; contact.TangentImpulse0 = 17;
                    contact.TangentImpulse1 = -19; contact.PreviousStep = FixtureUnit / 64;
                }
                oldArgs[6] = newArgs[6] = 0;
                oldError = PreparationError(() => oldAppend.Invoke(reference, oldArgs));
                newError = PreparationError(() => newAppend.Invoke(actual, newArgs));
            }
            PreparationCheck(failures, $"pair-square-old-length-{cases}", oldError == newError
                && access.Get<GrainPersistentContact[]>(actual, "workingPersistentContacts")[0]
                    .Equals(access.Get<GrainPersistentContact[]>(reference, "workingPersistentContacts")[0])
                && access.Get<int>(actual, "workingPersistentContactCount") == access.Get<int>(reference, "workingPersistentContactCount")
                && access.Get<int>(actual, "activePersistentCount") == access.Get<int>(reference, "activePersistentCount")
                && access.Get<long>(actual, "adaptivePairLengthSquareReuses") == 2
                && access.Get<long>(reference, "adaptivePairLengthSquareReuses") == 0);
            cases++;
        }
        // The original Math.Abs basis rejection precedes Root even when a
        // successful squared magnitude was supplied by current discovery.
        foreach (bool prepared in new[] { false, true })
        {
            var world = access.World(2); access.Get<GrainVector[]>(world, "candidateAxis")[0] = new(long.MinValue, 0, 0);
            var delta = new GrainVector(long.MaxValue, 0, 0);
            string? error = PreparationError(() =>
            {
                if (prepared) newAppend.Invoke(world, [0, 1, 0, default(GrainVector), delta, delta, -1, (ulong?)0]);
                else oldAppend.Invoke(world, [0, 1, 0, default(GrainVector), delta, delta, -1]);
            });
            PreparationCheck(failures, $"pair-square-basis-before-root-{prepared}", error == nameof(OverflowException)
                && access.Get<long>(world, "adaptivePairLengthSquareReuses") == 0
                && access.Get<int>(world, "workingPersistentContactCount") == 0);
            cases++;
        }
        foreach (bool drifted in new[] { false, true })
        {
            var actual = access.World(2); var reference = access.World(2);
            long radius = actual.RadiusRaw >> 16;
            var initialDelta = new GrainVector(radius, 0, 0);
            var delta = new GrainVector(radius + (drifted ? FixtureUnit / 20 : 0), 0, 0);
            foreach (var world in new[] { actual, reference })
            {
                var positions = access.Get<GrainVector[]>(world, "candidatePosition");
                positions[0] = default; positions[1] = initialDelta;
                Array.Fill(access.Get<GrainVector[]>(world, "candidateAxis"), GrainVector.UnitY);
                oldAppend.Invoke(world, [0, 1, 0, default(GrainVector), initialDelta, initialDelta, -1]);
                ref var contact = ref access.Get<GrainPersistentContact[]>(world, "workingPersistentContacts")[0];
                contact.NormalImpulse = FixtureUnit + 3; contact.TangentImpulse0 = 17;
                contact.TangentImpulse1 = -19; contact.PreviousStep = FixtureUnit / 64;
                positions[1] = delta;
                access.Get<bool[]>(world, "activePersistentFlags")[0] = false;
                access.Set(world, "activePersistentCount", 0);
                access.Get<(int A, int B)[]>(world, "pairs")[0] = (0, 1); access.Set(world, "pairCount", 1);
                access.Invoke(world, "SyncAdaptivePairMapping");
                var slots = access.Get<Array>(world, "adaptivePairSlots"); object pair = slots.GetValue(0)!;
                access.PairType.GetField("ContactSlot", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pair, 0);
                slots.SetValue(pair, 0);
            }
            object?[] recheckArgs = [0, 0]; access.Method("RecheckAdaptivePair", 2).Invoke(actual, recheckArgs);
            // Independent old correspondence branch followed by the original
            // Append overload on a miss; no precomputed square in the oracle.
            if (drifted) oldAppend.Invoke(reference, [0, 1, 0, default(GrainVector), delta, delta, 0]);
            else access.Invoke(reference, "ActivatePersistent", 0);
            PreparationCheck(failures, $"pair-square-current-correspondence-{drifted}",
                access.Get<GrainPersistentContact[]>(actual, "workingPersistentContacts")[0]
                    .Equals(access.Get<GrainPersistentContact[]>(reference, "workingPersistentContacts")[0])
                && access.Get<bool[]>(actual, "activePersistentFlags")[0]
                && access.Get<int>(actual, "activePersistentCount") == access.Get<int>(reference, "activePersistentCount")
                && access.Get<long>(actual, "adaptivePairLengthSquareReuses") == (drifted ? 1 : 0)
                && access.Get<int>(actual, "reusedManifolds") == (drifted ? 0 : 1)
                && access.Get<int>(actual, "manifoldRefreshes") == (drifted ? 1 : 0)
                && (int)recheckArgs[1]! == (drifted ? 1 : 0));
            cases++;
        }
        return cases;
    }

    private static int PreparationFrictionOrderCases(List<string> failures)
    {
        var access = new PreparationAccess(); int cases = 0;
        foreach (int scenario in new[] { 0, 1, 2, 3 })
        {
            var actual = access.World(2); var reference = access.World(2);
            int b = scenario == 3 ? -1 : 1;
            foreach (var world in new[] { actual, reference })
            {
                object normal = Activator.CreateInstance(access.RowType)!;
                access.Row("A").SetValue(normal, 0); access.Row("B").SetValue(normal, b);
                access.Row("ImpulseRaw").SetValue(normal, FixtureUnit);
                access.Row("WallVelocity").SetValue(normal, new GrainVector(-FixtureUnit, 0, 0));
                access.Get<Array>(world, "sphereNormalRows").SetValue(normal, 0);
                access.Get<bool[]>(world, "frictionPrepared")[0] = true;
                Array.Clear(access.Get<GrainVector[]>(world, "candidateVelocity"));
                Array.Clear(access.Get<GrainVector[]>(world, "candidateMomentum"));
                Array.Clear(access.Get<GrainVector[]>(world, "solverOmega"));
                access.Get<GrainVector[]>(world, "candidateVelocity")[1] = new(-FixtureUnit, 0, 0);
                var t0 = access.Get<GrainSphereTangentRow[]>(world, "sphereTangentVelocity0");
                var t1 = access.Get<GrainSphereTangentRow[]>(world, "sphereTangentVelocity1");
                t0[0] = new() { Direction = GrainVector.UnitX, InverseMass = GrainScalar.One,
                    Impulse = new(scenario == 0 ? long.MaxValue : 0) };
                t1[0] = new() { Direction = GrainVector.UnitX, InverseMass = GrainScalar.One,
                    Impulse = new(scenario == 1 ? long.MaxValue : 0), JacobianB = new(scenario == 0 || scenario == 3 ? long.MaxValue : 0, 0, 0) };
                if (scenario == 0 || scenario == 3) access.Get<GrainVector[]>(world, "solverOmega")[1] = new(2, 0, 0);
                if (scenario == 2)
                {
                    access.Get<GrainVector[]>(world, "candidateVelocity")[0] = new(long.MaxValue, 0, 0);
                    access.Get<GrainVector[]>(world, "candidateVelocity")[1] = new(-2, 0, 0);
                }
            }
            string? actualError = PreparationError(() => access.Invoke(actual, "SolveSphereCcdFrictionRow", 0));
            string? oldError = PreparationError(() =>
            {
                var velocities = access.Get<GrainVector[]>(reference, "candidateVelocity");
                var omega = access.Get<GrainVector[]>(reference, "solverOmega");
                var t0 = access.Get<GrainSphereTangentRow[]>(reference, "sphereTangentVelocity0");
                var t1 = access.Get<GrainSphereTangentRow[]>(reference, "sphereTangentVelocity1");
                GrainScalar Speed(GrainSphereTangentRow row) => GrainVector.Dot(
                    (b >= 0 ? velocities[b] : new GrainVector(-FixtureUnit, 0, 0)) - velocities[0], row.Direction)
                    + (b >= 0 ? GrainVector.Dot(omega[b], row.JacobianB) : GrainScalar.Zero) - GrainVector.Dot(omega[0], row.JacobianA);
                var old0 = t0[0].Impulse; var old1 = t1[0].Impulse;
                GrainVelocityAxis FullApplyAxis(GrainSphereTangentRow row) => new()
                { Direction = row.Direction, JacobianA = row.JacobianA, JacobianB = row.JacobianB, ResponseA = row.ResponseA,
                    ResponseB = b >= 0 ? -row.ResponseA : default, InverseMass = row.InverseMass, Impulse = row.Impulse };
                t0[0].Impulse -= Speed(t0[0]) * t0[0].InverseMass;
                t1[0].Impulse -= Speed(t1[0]) * t1[0].InverseMass;
                access.Invoke(reference, "ClampSphereCcdFriction", 0);
                var change = t0[0].Impulse - old0;
                if (change.Raw != 0) access.Invoke(reference, "ApplyPrepared", 0, b, FullApplyAxis(t0[0]), change);
                change = t1[0].Impulse - old1;
                if (change.Raw != 0) access.Invoke(reference, "ApplyPrepared", 0, b, FullApplyAxis(t1[0]), change);
            });
            bool passed = actualError == oldError && (scenario == 3 ? actualError is null : actualError == nameof(OverflowException));
            foreach (string name in new[] { "candidateVelocity", "candidateMomentum", "solverOmega" })
                passed &= access.Get<GrainVector[]>(actual, name).AsSpan().SequenceEqual(access.Get<GrainVector[]>(reference, name));
            foreach (string name in new[] { "sphereTangentVelocity0", "sphereTangentVelocity1" })
                passed &= access.Get<GrainSphereTangentRow[]>(actual, name)[0].Impulse == access.Get<GrainSphereTangentRow[]>(reference, name)[0].Impulse;
            PreparationCheck(failures, $"friction-checked-order-{scenario}", passed); cases++;
        }
        return cases;
    }

    private static int PreparationTopologyCases(List<string> failures)
    {
        var access = new PreparationAccess(); int calls = 0;
        const long s = FixtureUnit;
        long depth = (long)access.Field("InternalDepth").GetRawConstantValue()!;
        long h = -depth / 2;
        var legacySolve = access.Method("SolveSphereNormal", 3);
        foreach (bool lifecycle in new[] { false, true })
        {
            int count = lifecycle ? 4 : 6, activeCount = lifecycle ? 3 : 66;
            var actual = access.World(count); var reference = access.World(count);
            byte[] authority = actual.Save(); var acceptedStatistics = actual.LastStatistics;
            var acceptedWork = actual.LastAdaptiveWork;
            var actualRows = access.Get<Array>(actual, "sphereNormalRows");
            var referenceRows = access.Get<Array>(reference, "sphereNormalRows");
            var actualRanks = access.Get<int[]>(actual, "activePersistent");
            var referenceRanks = access.Get<int[]>(reference, "activePersistent");
            var actualVelocity = access.Get<GrainVector[]>(actual, "candidateVelocity");
            var referenceVelocity = access.Get<GrainVector[]>(reference, "candidateVelocity");
            var actualGaps = access.Get<long[]>(actual, "persistentGaps");
            var referenceGaps = access.Get<long[]>(reference, "persistentGaps");
            Array.Clear(actualVelocity); Array.Clear(referenceVelocity);
            var allSlots = new List<int>(); long referenceSolves = 0;

            void Seed(int slot, int a, int b, GrainVector direction, long target, long gap)
            {
                object row = Activator.CreateInstance(access.RowType)!;
                access.Row("A").SetValue(row, a); access.Row("B").SetValue(row, b);
                access.Row("Direction").SetValue(row, direction); access.Row("TargetRaw").SetValue(row, target);
                access.Row("InverseMassRaw").SetValue(row, PreparationNormalOracle(direction, b, out _));
                access.Row("Prepared").SetValue(row, true);
                actualRows.SetValue(row, slot); referenceRows.SetValue(row, slot);
                actualGaps[slot] = referenceGaps[slot] = gap;
                var arm = direction * new GrainScalar(actual.RadiusRaw >> 16);
                foreach (var world in new[] { actual, reference })
                    access.Get<GrainContactPlane[]>(world, "contactPlanes")[slot] = new()
                        { A = a, B = b, Normal = direction, ArmA = arm, ArmB = b >= 0 ? -arm : default };
                if (!allSlots.Contains(slot)) allSlots.Add(slot);
            }
            for (int rank = 0; rank < activeCount; rank++)
            {
                int slot = rank * 3 + 7; actualRanks[rank] = referenceRanks[rank] = slot;
                if (lifecycle)
                    Seed(slot, rank, rank == 0 ? -1 : rank + 1, rank == 2 ? GrainVector.UnitZ : GrainVector.UnitX, 0, h);
                else if (rank == 63) Seed(slot, 0, 1, GrainVector.UnitX, s, -128);
                else if (rank == 64) Seed(slot, 1, -1, GrainVector.UnitY, s, -128);
                else Seed(slot, rank % count, -1, GrainVector.UnitY, -s, 0);
            }
            if (lifecycle) actualVelocity[0] = referenceVelocity[0] = new(1, 0, 0);

            void Insert(int rank, int slot, int a, int b, GrainVector direction)
            {
                Array.Copy(actualRanks, rank, actualRanks, rank + 1, activeCount - rank);
                Array.Copy(referenceRanks, rank, referenceRanks, rank + 1, activeCount - rank);
                actualRanks[rank] = referenceRanks[rank] = slot; activeCount++;
                Seed(slot, a, b, direction, 2 * s, -128);
                access.Get<bool[]>(actual, "adaptiveSupportDirty")[slot] = true;
                actualVelocity[a] += direction * new GrainScalar(3 * s);
                referenceVelocity[a] = actualVelocity[a];
            }

            bool TopologyMatches()
            {
                var heads = access.Get<int[]>(actual, "adaptiveSupportHeads");
                var nextA = access.Get<int[]>(actual, "adaptiveSupportNextA");
                var nextB = access.Get<int[]>(actual, "adaptiveSupportNextB");
                var ranks = access.Get<int[]>(actual, "adaptiveSupportRanks");
                var membership = access.Get<int[]>(actual, "adaptiveSupportTopologyMembership");
                int generation = access.Get<int>(actual, "adaptiveSupportTopologyGeneration");
                bool passed = access.Get<bool>(actual, "adaptiveSupportTopologyValid");
                for (int rank = 0; rank < activeCount; rank++)
                    passed &= ranks[actualRanks[rank]] == rank && membership[actualRanks[rank]] == generation;
                // Old full-scan endpoint union: derive membership from current
                // rows, without consulting the candidate's adjacency or stamps.
                for (int body = 0; body < count; body++)
                {
                    var expected = new HashSet<int>();
                    for (int rank = 0; rank < activeCount; rank++)
                    {
                        int slot = actualRanks[rank]; object row = actualRows.GetValue(slot)!;
                        if ((int)access.Row("A").GetValue(row)! == body || (int)access.Row("B").GetValue(row)! == body) expected.Add(slot);
                    }
                    var seen = new HashSet<int>(); int cursor = heads[body];
                    // A cycle or foreign edge is a fixture failure, never an
                    // unbounded diagnostic traversal.
                    while (cursor >= 0)
                    {
                        if (!seen.Add(cursor) || !expected.Contains(cursor)) { passed = false; break; }
                        object row = actualRows.GetValue(cursor)!;
                        cursor = (int)access.Row("A").GetValue(row)! == body ? nextA[cursor] : nextB[cursor];
                    }
                    passed &= seen.SetEquals(expected);
                }
                return passed;
            }

            void Call(string label, GrainScalar dt, int expectedBuild, int expectedReuse, bool sparse)
            {
                access.Set(actual, "activePersistentCount", activeCount); access.Set(reference, "activePersistentCount", activeCount);
                long build = access.Get<long>(actual, "adaptiveSupportTopologyBuildRows");
                long reuse = access.Get<long>(actual, "adaptiveSupportTopologyReuseRows");
                long graph = access.Get<long>(actual, "adaptiveSupportGraphRows");
                for (int pass = 0; pass < 4; pass++)
                {
                    bool changed = false;
                    for (int rank = 0; rank < activeCount; rank++)
                    {
                        int slot = referenceRanks[rank]; object row = referenceRows.GetValue(slot)!;
                        int a = (int)access.Row("A").GetValue(row)!, b = (int)access.Row("B").GetValue(row)!;
                        long speed = GrainVector.Dot((b >= 0 ? referenceVelocity[b] : (GrainVector)access.Row("WallVelocity").GetValue(row)!)
                            - referenceVelocity[a], (GrainVector)access.Row("Direction").GetValue(row)!).Raw;
                        if (speed >= (long)access.Row("TargetRaw").GetValue(row)!
                            || checked(referenceGaps[slot] + (new GrainScalar(speed) * dt).Raw) >= h) continue;
                        long before = (long)access.Row("ImpulseRaw").GetValue(row)!;
                        legacySolve.Invoke(reference, [slot, GrainScalar.One, false]); referenceSolves++;
                        changed |= before != (long)access.Row("ImpulseRaw").GetValue(referenceRows.GetValue(slot)!)!;
                    }
                    if (!changed) break;
                }
                access.Invoke(actual, "SolveAdaptiveSupport", dt);
                bool passed = actualVelocity.AsSpan().SequenceEqual(referenceVelocity)
                    && access.Get<int>(actual, "velocitySolveCount") == access.Get<int>(reference, "velocitySolveCount")
                    && access.Get<long>(actual, "adaptiveSupportSolves") == referenceSolves
                    && access.Get<long>(actual, "adaptiveSupportTopologyBuildRows") - build == expectedBuild
                    && access.Get<long>(actual, "adaptiveSupportTopologyReuseRows") - reuse == expectedReuse
                    && access.Get<long>(actual, "adaptiveSupportGraphRows") - graph == (sparse ? activeCount : 0);
                foreach (int slot in allSlots)
                    passed &= (long)access.Row("ImpulseRaw").GetValue(actualRows.GetValue(slot)!)!
                        == (long)access.Row("ImpulseRaw").GetValue(referenceRows.GetValue(slot)!)!;
                passed &= sparse ? TopologyMatches() : !access.Get<bool>(actual, "adaptiveSupportTopologyValid");
                PreparationCheck(failures, label, passed); calls++;
            }

            if (!lifecycle)
            {
                Call("topology-append-dense", GrainScalar.One, 0, 0, false);
                Call("topology-append-first-sparse", GrainScalar.One, 66, 0, true);
                Insert(0, 200, 1, 2, GrainVector.UnitX);
                Call("topology-insert-rank-0", GrainScalar.One, 1, 66, true);
                Insert(64, 257, 2, -1, GrainVector.UnitY);
                Call("topology-insert-rank-64", GrainScalar.One, 1, 67, true);
                Insert(activeCount, 411, 2, 3, GrainVector.UnitZ);
                Call("topology-insert-tail", GrainScalar.One, 1, 68, true);
                Call("topology-append-stable", GrainScalar.One, 0, 69, true);
                actualVelocity[2] += new GrainVector(2 * s, 3 * s, 4 * s); referenceVelocity[2] = actualVelocity[2];
                Call("topology-new-edges-propagate-after-rank-shift", GrainScalar.One, 0, 69, true);
            }
            else
            {
                Call("topology-half-dense", new(s / 2), 0, 0, false);
                Call("topology-half-sparse", new(s / 2), 3, 0, true);
                Call("topology-dt-change-dense", GrainScalar.One, 0, 0, false);
                Call("topology-dt-change-sparse", GrainScalar.One, 3, 0, true);
                Call("topology-nondyadic-dense", new(3), 0, 0, false);
                Call("topology-nondyadic-sparse", new(3), 3, 0, true);
                // Real full preparation changes row endpoints and directions.
                // Apply it to both worlds before the independent support scan.
                foreach (var world in new[] { actual, reference })
                {
                    var contacts = access.Get<GrainPersistentContact[]>(world, "workingPersistentContacts");
                    contacts[actualRanks[0]] = new() { A = 1, B = 2, Normal = GrainVector.UnitX };
                    contacts[actualRanks[1]] = new() { A = 2, B = -1, Feature = 2, Normal = GrainVector.UnitY };
                    contacts[actualRanks[2]] = new() { A = 0, B = 3, Normal = GrainVector.UnitZ };
                    Array.Clear(access.Get<GrainVector[]>(world, "candidatePosition"));
                    access.Invoke(world, "PrepareSphereCcdRows", new GrainBowlPose(default, s, 0, default, default), new GrainScalar(3));
                }
                PreparationCheck(failures, "topology-full-prepare-invalidates", !access.Get<bool>(actual, "adaptiveSupportCacheValid")
                    && !access.Get<bool>(actual, "adaptiveSupportTopologyValid"));
                Call("topology-full-prepare-dense", new(3), 0, 0, false);
                Call("topology-full-prepare-sparse", new(3), 3, 0, true);
                foreach (var world in new[] { actual, reference }) access.Invoke(world, "BeginAdaptiveSupport");
                for (int rank = 0; rank < activeCount; rank++)
                    Seed(actualRanks[rank], (rank + 1) % count, -1, GrainVector.UnitX, 0, h);
                Array.Clear(actualVelocity); Array.Clear(referenceVelocity);
                Call("topology-begin-dense", new(3), 0, 0, false);
                Call("topology-begin-sparse", new(3), 3, 0, true);
                access.Set(actual, "adaptiveSupportTopologyGeneration", int.MaxValue);
                access.Set(actual, "adaptiveSupportTopologyValid", false);
                Array.Fill(access.Get<int[]>(actual, "adaptiveSupportTopologyMembership"), 1);
                actualVelocity[1] = referenceVelocity[1] = new(s, 0, 0);
                Call("topology-generation-wrap", new(3), 3, 0, true);
                PreparationCheck(failures, "topology-wrap-clears-stale-membership", access.Get<int>(actual, "adaptiveSupportTopologyGeneration") == 1
                    && access.Get<int[]>(actual, "adaptiveSupportTopologyMembership")[30000] == 0);
                Call("topology-wrap-stable", new(3), 0, 3, true);
            }
            PreparationCheck(failures, $"topology-scratch-authority-{lifecycle}", actual.Save().AsSpan().SequenceEqual(authority)
                && actual.LastStatistics == acceptedStatistics && actual.LastAdaptiveWork == acceptedWork);
        }
        return calls;
    }
}
