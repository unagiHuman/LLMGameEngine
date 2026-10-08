using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.CostProbe;

public static partial class CoupledProjectionChecks
{
    // Keep the old scalar LDL preparation independent of the new traversal.
    // Symbolic order itself is unchanged by this optimization; only its numeric
    // visits are replaced, so the oracle receives that immutable order/pattern.
    public static string RunFactor()
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }

        void CompareFactor((int A, int B)[] topology, long[,] matrix, string name)
        {
            var factor = CreateFactor(Metric(topology, 4 * S, S / 8), topology);
            var permutation = (int[])Field(factor, "_permutation")!;
            var pattern = (bool[])Field(factor, "_pattern")!;
            var expectedLower = (long[])((long[])Field(factor, "_lower")!).Clone();
            var expectedDiagonal = (long[])((long[])Field(factor, "_diagonal")!).Clone();
            string expectedStatus = "";
            string expectedFailure = Failure(() => expectedStatus = DenseFactorOracle(matrix, permutation, pattern, expectedLower, expectedDiagonal) ? "accepted" : "pivot");
            object?[] args = [matrix, Rows(topology), null, null, factor];
            string actualStatus = "";
            string actualFailure = Failure(() => actualStatus = (bool)Call(FactorType.GetMethod("TryCreate", Members)!, null, args)! ? "accepted" : "pivot");
            Check(expectedFailure == actualFailure && expectedStatus == actualStatus,
                name + "-dense-factor-status-and-exception");
            Check(((long[])Field(factor, "_lower")!).SequenceEqual(expectedLower)
                && ((long[])Field(factor, "_diagonal")!).SequenceEqual(expectedDiagonal),
                name + "-dense-factor-full-and-partial-raw-scratch");
            Check(actualStatus == "accepted" ? ReferenceEquals(args[2], factor) : args[2] is null,
                name + "-success-adopts-failure-leaves-output-null");
        }

        (int A, int B)[] chain = Enumerable.Range(0, 8).Select(i => (i, i + 1)).ToArray();
        CompareFactor(chain, Metric(chain, 4 * S, S / 4), "factor-sparse-chain");
        (int A, int B)[] branch = [(0, 1), (0, 2), (0, 3), (3, 4), (4, 5)];
        CompareFactor(branch, Metric(branch, 4 * S, S / 8), "factor-sparse-branch-permutation");
        (int A, int B)[] complete = Enumerable.Range(1, 6).Select(i => (0, i)).ToArray();
        CompareFactor(complete, Metric(complete, 4 * S, S / 8), "factor-dense");
        CompareFactor(complete, Metric(complete, 3 * S, 0), "factor-structural-numeric-zero");
        (int A, int B)[] maximum = Enumerable.Range(0, 64).Select(i => (i, i + 1)).ToArray();
        CompareFactor(maximum, Metric(maximum, 4 * S, S / 16), "factor-maximum64-sparse-chain");
        (int A, int B)[] two = [(0, 1), (0, 2)];
        CompareFactor(two, new long[,] { { S, S / 2 }, { S / 2, S } }, "factor-halfway-rounded-products");
        CompareFactor(two, new long[,] { { S, S }, { S, S } }, "factor-second-pivot-rejection");
        CompareFactor(two, new long[,] { { 64, 0 }, { 0, S } }, "factor-first-pivot-guard-boundary");
        CompareFactor(two, new long[,] { { 65, long.MaxValue }, { long.MaxValue, long.MaxValue } }, "factor-divide-overflow");
        CompareFactor(two, new long[,] { { S, long.MaxValue }, { long.MaxValue, long.MaxValue } }, "factor-product-overflow");
        return PreparationResult("coupled-exact-sparse-factor-v1", checks,
            "Private numeric factor preparation compared with the original full ascending scalar loops. Includes accepted lower/diagonal and failed pivot/overflow partial scratch; no timing or general World quality claim.");
    }

    private static bool DenseFactorOracle(long[,] matrix, int[] permutation, bool[] pattern, long[] lower, long[] diagonal)
    {
        int n = permutation.Length;
        Array.Clear(lower);
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < i; j++)
            {
                if (!pattern[i * n + j]) continue;
                var value = Fix64.FromRaw(matrix[permutation[i], permutation[j]]);
                for (int k = 0; k < j; k++)
                {
                    long left = lower[i * n + k], right = lower[j * n + k];
                    if (left == 0 || right == 0) continue;
                    value -= Fix64.FromRaw(left) * Fix64.FromRaw(diagonal[k]) * Fix64.FromRaw(right);
                }
                lower[i * n + j] = (value / Fix64.FromRaw(diagonal[j])).Raw;
            }
            var pivot = Fix64.FromRaw(matrix[permutation[i], permutation[i]]);
            for (int k = 0; k < i; k++)
            {
                long value = lower[i * n + k]; if (value == 0) continue;
                pivot -= Fix64.FromRaw(value) * Fix64.FromRaw(diagonal[k]) * Fix64.FromRaw(value);
            }
            if (pivot.Raw <= 64) return false;
            diagonal[i] = pivot.Raw;
        }
        return true;
    }

    public static string RunContact()
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        var geometry = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
        ContactBody[] source = Enumerable.Range(0, 6).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1,
            S, geometry, new PhysicsVector3(i * S, 0, 0))).ToArray();
        JointDefinition[] joints = Enumerable.Range(0, 3).Select(i => new JointDefinition((uint)i + 1,
            JointKind.BallSocket, (uint)(2 * i + 1), (uint)(2 * i + 2), new(S / 2, 0, 0), new(-S / 2, 0, 0),
            default, default, default, default)).ToArray();
        var candidate = (ContactBody[])source.Clone();
        var actual = CreateProjection(candidate, joints, NewWorkspace());
        var dense = CreateProjection((ContactBody[])source.Clone(), joints, null);
        RigidContact[] contacts = [
            new(1, 3, 1, new(S / 7, S / 8, 0), PhysicsVector3.UnitY, S / 128),
            new(3, 1, 2, new(S / 7, S / 8, 0), -PhysicsVector3.UnitY, S / 128),
            new(1, 99, 3, new(S / 7, S / 8, 0), PhysicsVector3.UnitY, S / 128),
            new(5, 99, 4, new(4 * S + S / 7, 0, S / 8), PhysicsVector3.UnitZ, S / 128),
            new(1, 3, 5, new(-S / 9, 0, S / 11), PhysicsVector3.UnitZ, S / 128)];
        for (int i = 0; i < contacts.Length; i++)
        {
            var c = contacts[i];
            var expected = DenseContactOracle(dense, candidate, c, c.Point, c.Point);
            object projected = CallMethod(actual, "ProjectContact", candidate, c, c.Point, c.Point, null)!;
            Check(Equals(Field(projected, "Item1"), expected.Row)
                && ((Array)Field(projected, "Item2")!).Cast<object>().SequenceEqual(expected.Motion.Cast<object>())
                && (long)Field(projected, "Item3")! == expected.Effective,
                "contact-" + i + "-dense-row-motion-effective-raw");
            var rows = (Array)Field(actual, "_rows")!;
            var mass = Field(actual, "_mass")!;
            object sparse = RootMethod("SparseResponseFor", expected.Row, mass)!;
            var full = (Array)RootMethod("Response", expected.Row, mass)!;
            bool rhsExact = true;
            foreach (object row in rows)
                rhsExact &= (long)RootMethod("DotSparse", row, sparse)! == (long)RootMethod("Dot", row, full)!;
            Check(rhsExact, "contact-" + i + "-all-endpoint-and-disjoint-rhs-raw");
        }
        Check(candidate.SequenceEqual(source), "contact-projection-never-adopts-pose");

        var first = contacts[2];
        var expectedBodies = (ContactBody[])source.Clone();
        var oracle = DenseContactOracle(CreateProjection(expectedBodies, joints, null), expectedBodies,
            first, first.Point, first.Point);
        ScaleMotion(oracle.Motion, Fix64.FromRaw(first.PenetrationRaw) / Fix64.FromRaw(oracle.Effective));
        RootMethod("Apply", expectedBodies, oracle.Motion, null, null);
        var batchBodies = (ContactBody[])source.Clone();
        var batch = CreateProjection(batchBodies, joints, NewWorkspace());
        ContactBatch(batch, batchBodies, first);
        Check(batchBodies.SequenceEqual(expectedBodies), "contact-single-batch-dense-oracle-pose");

        bool reject = true;
        Action<ContactBody[], ContactBody[]> guard = (_, _) => { if (reject) throw new InvalidOperationException("diagnostic-contact-pose-rejection"); };
        var guardedBodies = (ContactBody[])source.Clone();
        var guarded = CreateProjection(guardedBodies, joints, NewWorkspace(), guard);
        Check(Failure(() => ContactBatch(guarded, guardedBodies, first)) == "InvalidOperationException"
            && guardedBodies.SequenceEqual(source), "contact-failed-apply-keeps-original-pose");
        reject = false;
        ContactBatch(guarded, guardedBodies, first);
        Check(guardedBodies.SequenceEqual(expectedBodies), "contact-failed-apply-retry-clears-scratch");
        return PreparationResult("coupled-endpoint-contact-preparation-v1", checks,
            "Endpoint response and full RHS/projected motion/effective mass compared to original dense Response and Dot preparation with the already verified factor/combine. Includes consecutive workspace contacts and one-contact pose adoption/failure retry; no new general batch convergence claim.");
    }

    private readonly record struct ContactOracleResult(object Row, Array Motion, long Effective);
    private static ContactOracleResult DenseContactOracle(object projection, ContactBody[] candidate,
        RigidContact contact, PhysicsVector3 pointA, PhysicsVector3 pointB)
    {
        var indices = (Dictionary<uint, int>)Field(projection, "_indices")!;
        int ai = indices[contact.BodyA], bi = indices.TryGetValue(contact.BodyB, out int b) ? b : -1;
        object row = RootMethod("PointRow", ai, bi, pointA - candidate[ai].State.Position,
            bi < 0 ? default(PhysicsVector3) : pointB - candidate[bi].State.Position, contact.Normal, 0L)!;
        var free = (Array)RootMethod("Response", row, Field(projection, "_mass"))!;
        var rows = (Array)Field(projection, "_rows")!;
        var rhs = rows.Cast<object>().Select(r => (long)RootMethod("Dot", r, free)!).ToArray();
        var amounts = (long[])CallMethod(projection, "SolveRows", rhs)!;
        var cancel = (Array)CallMethod(projection, "CombineRows", amounts, candidate.Length, null, null)!;
        var projected = Array.CreateInstance(free.GetType().GetElementType()!, free.Length);
        for (int i = 0; i < free.Length; i++)
        {
            object first = free.GetValue(i)!, second = cancel.GetValue(i)!;
            projected.SetValue(NewMotion(projected.GetType().GetElementType()!, MotionVector(first, "Linear") - MotionVector(second, "Linear"),
                MotionVector(first, "Angular") - MotionVector(second, "Angular")), i);
        }
        CallMethod(projection, "CheckCoupledNullspace", projected, rhs);
        return new(row, projected, (long)RootMethod("Dot", row, projected)!);
    }
    private static void ContactBatch(object projection, ContactBody[] candidate, RigidContact contact)
        => CallMethod(projection, "CorrectContactBatch", candidate, new[] { contact }, new[] { contact.Point },
            new[] { contact.Point }, new[] { contact.PenetrationRaw }, new long[] { 0 });
    private static object? RootMethod(string name, params object?[] args)
        => Call(ProjectionRoot.GetMethod(name, Members)!, null, args);
    private static PhysicsVector3 MotionVector(object motion, string name)
        => (PhysicsVector3)motion.GetType().GetProperty(name, Members)!.GetValue(motion)!;
    private static object NewMotion(Type type, PhysicsVector3 linear, PhysicsVector3 angular)
        => Activator.CreateInstance(type, Members, null, [linear, angular], null)!;
    private static void ScaleMotion(Array motions, Fix64 amount)
    {
        for (int i = 0; i < motions.Length; i++)
        {
            object m = motions.GetValue(i)!;
            motions.SetValue(NewMotion(m.GetType(), MotionVector(m, "Linear") * amount, MotionVector(m, "Angular") * amount), i);
        }
    }

    public static string RunBodyMath()
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        Type ownerType = typeof(RigidDynamicsWorld).Assembly.GetType("Engine.Physics.RigidBodyMathPreparation", true)!;
        object? Current() => ownerType.GetProperty("Current", Members)!.GetValue(null);
        object Begin(ContactBody[] bodies, bool eligible, ref object? owner)
        {
            object?[] args = [bodies, eligible, owner];
            object scope = Call(ownerType.GetMethod("BeginReusable", Members)!, null, args)!;
            owner = args[2];
            return scope;
        }
        void Dispose(object scope) => CallMethod(scope, "Dispose");
        bool Empty(object owner)
        {
            var entries = (Array)Field(owner, "_entries")!;
            return ((Dictionary<uint, int>)Field(owner, "_indices")!).Count == 0
                && entries.Cast<object>().All(e => !(bool)Field(e, "HasPose")! && !(bool)Field(e, "HasOmega")!
                    && ((ContactBody)Field(e, "PoseBody")!).Geometry is null);
        }
        void Warm(object owner, ContactBody body)
        {
            object?[] args = [body, default(PhysicsVector3)];
            if (!(bool)Call(ownerType.GetMethod("TryAngularVelocity", Members)!, owner, args)!)
                throw new InvalidOperationException("Body math diagnostic fixture must be dynamic.");
        }
        bool Roster(object owner, ContactBody[] bodies)
        {
            var indices = (Dictionary<uint, int>)Field(owner, "_indices")!;
            return indices.Count == bodies.Length && bodies.Select((b, i) => (b.State.Definition.Id, i))
                .All(pair => indices.TryGetValue(pair.Id, out int actual) && actual == pair.i);
        }
        var geometry = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
        var source = Enumerable.Range(1, 3).Select(i => RigidShapeMassProperties.CreateBody((uint)i, S, geometry, new(i * S, 0, 0))).ToArray();
        object? original = Current(), reuse = null;
        object first = Begin(source, true, ref reuse);
        object owner = reuse!;
        var firstEntries = (Array)Field(owner, "_entries")!;
        object firstIndices = Field(owner, "_indices")!;
        try
        {
            Check(ReferenceEquals(Current(), owner) && Roster(owner, source), "bodymath-first-owner-and-roster");
            Warm(owner, source[0]);
            object e = firstEntries.GetValue(0)!;
            Check((bool)Field(e, "HasPose")! && (bool)Field(e, "HasOmega")!, "bodymath-successful-math-publishes-local-receipt");
            object disabled = Begin(source, false, ref reuse);
            try { Check(Current() is null && ReferenceEquals(reuse, owner), "bodymath-disabled-nested-suspends-without-owner-change"); }
            finally { Dispose(disabled); }
            Check(ReferenceEquals(Current(), owner), "bodymath-disabled-dispose-restores-outer");
            object empty = Begin([], true, ref reuse);
            try { Check(Current() is null && ReferenceEquals(reuse, owner), "bodymath-empty-nested-suspends-without-owner-change"); }
            finally { Dispose(empty); }
            object nested = Begin(source, true, ref reuse);
            object nestedOwner = Current()!;
            try
            {
                Check(!ReferenceEquals(nestedOwner, owner) && ReferenceEquals(reuse, owner)
                    && !ReferenceEquals(Field(nestedOwner, "_entries"), firstEntries), "bodymath-active-owner-nesting-uses-independent-array");
                Warm(nestedOwner, source[1]);
            }
            finally { Dispose(nested); }
            Check(ReferenceEquals(Current(), owner) && Empty(nestedOwner)
                && (bool)Field(firstEntries.GetValue(0)!, "HasOmega")!, "bodymath-nested-dispose-scrubs-only-inner-and-restores-outer");
            Dispose(nested);
            Check(ReferenceEquals(Current(), owner), "bodymath-duplicate-dispose-does-not-clear-outer");
        }
        finally { Dispose(first); }
        Check(ReferenceEquals(Current(), original) && Empty(owner), "bodymath-success-dispose-scrubs-receipts-and-restores-parent");

        void ReuseRoster(ContactBody[] roster, bool expectSameArray, string name)
        {
            object scope = Begin(roster, true, ref reuse);
            try
            {
                Check(ReferenceEquals(reuse, owner) && ReferenceEquals(Field(owner, "_indices"), firstIndices)
                    && (expectSameArray ? ReferenceEquals(Field(owner, "_entries"), firstEntries) : ((Array)Field(owner, "_entries")!).Length >= roster.Length)
                    && Roster(owner, roster) && ((Array)Field(owner, "_entries")!).Cast<object>().All(e => !(bool)Field(e, "HasPose")! && !(bool)Field(e, "HasOmega")!),
                    name + "-capacity-and-fresh-roster-receipts");
                Warm(owner, roster[0]);
            }
            finally { Dispose(scope); }
            Check(Empty(owner) && ReferenceEquals(Current(), original), name + "-dispose-scrubs-all-used-references");
        }
        ReuseRoster(source, true, "bodymath-repeated-phase");
        ReuseRoster([source[2], source[0]], true, "bodymath-shrunk-reordered-phase");
        var grown = source.Concat(Enumerable.Range(4, 3).Select(i => RigidShapeMassProperties.CreateBody((uint)i, S, geometry, new(i * S, 0, 0)))).ToArray();
        ReuseRoster(grown, false, "bodymath-grown-phase");
        var grownEntries = Field(owner, "_entries");
        object failingScope = Begin(source, true, ref reuse);
        var failing = source[0] with { State = source[0].State with { AngularMomentum = new(long.MaxValue, 0, 0) } };
        try
        {
            Check(Failure(() => Warm(owner, failing)) == "OverflowException"
                && !(bool)Field(((Array)Field(owner, "_entries")!).GetValue(0)!, "HasOmega")!,
                "bodymath-transform-overflow-cannot-publish-omega");
        }
        finally { Dispose(failingScope); }
        Check(Empty(owner) && ReferenceEquals(Current(), original), "bodymath-failure-dispose-releases-and-scrubs");
        object retry = Begin(source, true, ref reuse);
        try
        {
            Warm(owner, source[0]);
            Check(ReferenceEquals(reuse, owner) && ReferenceEquals(Field(owner, "_entries"), grownEntries)
                && Roster(owner, source), "bodymath-after-failure-reuses-capacity-with-valid-fresh-receipt");
        }
        finally { Dispose(retry); }

        object outer = Begin(source, true, ref reuse);
        var workerOwners = new object?[2]; var failures = new Exception?[2];
        var workers = Enumerable.Range(0, 2).Select(index => new Thread(() =>
        {
            object? local = null; object? lease = null;
            try
            {
                if (Current() is not null) throw new InvalidOperationException("A new worker inherited the parent receipt.");
                lease = Begin(source, true, ref local);
                if (!ReferenceEquals(Current(), local) || ReferenceEquals(local, owner))
                    throw new InvalidOperationException("A worker did not own its independent receipt.");
                Warm(local!, source[index]); workerOwners[index] = local;
            }
            catch (Exception exception) { failures[index] = exception; }
            finally
            {
                try { if (lease is not null) Dispose(lease); }
                catch (Exception exception) { failures[index] = exception; }
            }
            try
            {
                if (Current() is not null || local is not null && !Empty(local))
                    failures[index] = new InvalidOperationException("A worker leaked its receipt after Dispose.");
            }
            catch (Exception exception) { failures[index] = exception; }
        }) { IsBackground = true }).ToArray();
        try
        {
            foreach (var worker in workers) worker.Start();
            foreach (var worker in workers) if (!worker.Join(5000)) throw new InvalidOperationException("Body math diagnostic worker did not complete.");
            Check(failures.All(f => f is null) && workerOwners.All(w => w is not null)
                && !ReferenceEquals(workerOwners[0], workerOwners[1])
                && !ReferenceEquals(Field(workerOwners[0]!, "_entries"), Field(workerOwners[1]!, "_entries"))
                && ReferenceEquals(Current(), owner), "bodymath-workers-private-owners-and-threadstatic-cleanup");
        }
        finally { Dispose(outer); }
        Check(ReferenceEquals(Current(), original) && Empty(owner), "bodymath-final-parent-restore-and-release");
        return PreparationResult("bodymath-step-capacity-reuse-v1", checks,
            "Private reusable phase scope/capacity and receipt ownership: roster changes, enabled/disabled/empty nesting, two worker threads, transform-overflow failure and retry, and deterministic Dispose scrubbing. The overflow is a diagnostic arithmetic fault injection; World acceptance is covered separately.");
    }

    private static string PreparationResult(string fixture, IReadOnlyCollection<string> checks, string scope)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed");
            writer.WriteString("fixture", fixture); writer.WriteString("scope", scope);
            writer.WriteNumber("checks", checks.Count); writer.WriteStartArray("passed");
            foreach (string check in checks) writer.WriteStringValue(check);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
