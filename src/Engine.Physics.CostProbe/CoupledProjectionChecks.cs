using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.CostProbe;

// Diagnostic-only reflection. The oracle retains the original dense scalar
// solve and independently rounds the full metric row; it adds no public API.
public static partial class CoupledProjectionChecks
{
    private const long S = Fix64.Scale;
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Type ProjectionRoot = typeof(RigidDynamicsWorld).Assembly.GetType("Engine.Physics.RigidShapeJointProjection", true)!;
    private static readonly Type RowType = ProjectionRoot.GetNestedType("Row", Members)!;
    private static readonly Type FactorType = ProjectionRoot.GetNestedType("CoupledFactor", Members)!;
    private static readonly Type WorkspaceType = ProjectionRoot.GetNestedType("CoupledWorkspace", Members)!;
    private static readonly ConstructorInfo RowConstructor = RowType.GetConstructors(Members).Single(c => c.GetParameters().Length == 7);
    private readonly record struct Outcome(string Status, long[] Values);

    public static string Run()
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }

        void Compare(object factor, long[,] matrix, long[] rhs, string name)
        {
            var expected = Observe(() => DenseOracle(factor, matrix, rhs));
            uint generation = Generation(factor);
            var actual = Observe(() => Solve(factor, rhs));
            Check(actual.Status == expected.Status && actual.Values.SequenceEqual(expected.Values), name + "-dense-raw-and-failure");
            Check(Generation(factor) == unchecked(generation + 1), name + "-attempt-invalidates-receipt");
        }

        void Traversal(object factor, bool dense, string name)
        {
            var traversal = Field(factor, "_solveTraversal")!;
            bool actualDense = (bool)traversal.GetType().GetProperty("IsDense", Members)!.GetValue(traversal)!;
            Check(actualDense == dense, name + "-selected-traversal");
            var pattern = (bool[])Field(factor, "_pattern")!;
            int count = ((long[])Field(factor, "_diagonal")!).Length;
            var forward = (int[])Field(traversal, "ForwardColumns")!;
            var backward = (int[])Field(traversal, "BackwardRows")!;
            if (dense)
            {
                Check(forward.Length == 0 && backward.Length == 0, name + "-dense-no-index-arrays");
                return;
            }
            var forwardOffsets = (int[])Field(traversal, "ForwardOffsets")!;
            var backwardOffsets = (int[])Field(traversal, "BackwardOffsets")!;
            bool exact = forwardOffsets.Length == count + 1 && backwardOffsets.Length == count + 1;
            for (int i = 0; i < count && exact; i++)
            {
                int[] expectedForward = Enumerable.Range(0, i).Where(j => pattern[i * count + j]).ToArray();
                int[] expectedBackward = Enumerable.Range(i + 1, count - i - 1).Where(j => pattern[j * count + i]).ToArray();
                exact = forward.AsSpan(forwardOffsets[i], forwardOffsets[i + 1] - forwardOffsets[i]).SequenceEqual(expectedForward)
                    && backward.AsSpan(backwardOffsets[i], backwardOffsets[i + 1] - backwardOffsets[i]).SequenceEqual(expectedBackward);
            }
            Check(exact && forwardOffsets[^1] == forward.Length && backwardOffsets[^1] == backward.Length,
                name + "-canonical-forward-backward-visits");
        }

        (int A, int B)[] chain = Enumerable.Range(0, 8).Select(i => (i, i + 1)).ToArray();
        var chainMatrix = Metric(chain, 4 * S, S / 4);
        var chainFactor = CreateFactor(chainMatrix, chain);
        Traversal(chainFactor, false, "sparse-chain");
        Compare(chainFactor, chainMatrix, [S / 3, -S / 5, 1, -1, 0, S / 7, -S / 11, S / 13], "sparse-chain");
        Compare(chainFactor, chainMatrix, new long[8], "sparse-all-zero-rhs");
        Compare(chainFactor, chainMatrix, [1, -1, 3, -3, 5, -5, 7, -7], "sparse-small-signed-rhs");

        (int A, int B)[] branch = [(0, 1), (0, 2), (0, 3), (3, 4), (4, 5)];
        var branchMatrix = Metric(branch, 4 * S, S / 8);
        var branchFactor = CreateFactor(branchMatrix, branch);
        Traversal(branchFactor, false, "sparse-branch");
        Check(!((int[])Field(branchFactor, "_permutation")!).SequenceEqual(Enumerable.Range(0, 5)), "sparse-noncanonical-factor-permutation");
        Compare(branchFactor, branchMatrix, [S / 4, 0, -S / 3, 17, -19], "sparse-branch-permuted-rhs");

        (int A, int B)[] complete = Enumerable.Range(1, 5).Select(i => (0, i)).ToArray();
        var denseMatrix = Metric(complete, 4 * S, S / 8);
        var denseFactor = CreateFactor(denseMatrix, complete);
        Traversal(denseFactor, true, "dense");
        Compare(denseFactor, denseMatrix, [S / 3, -S / 5, 1, -1, 0], "dense-signed-rhs");
        var numericZeroMatrix = Metric(complete, 3 * S, 0);
        uint beforeRefactor = Generation(denseFactor);
        Check(ReferenceEquals(CreateFactor(numericZeroMatrix, complete, denseFactor), denseFactor)
            && Generation(denseFactor) == unchecked(beforeRefactor + 1), "refactor-invalidates-and-reuses-factor");
        Traversal(denseFactor, true, "dense-symbolic-numeric-zero");
        Compare(denseFactor, numericZeroMatrix, [0, 1, -1, S / 3, -S / 7], "dense-numeric-zero-lower");

        var halfMatrix = new long[,] { { S, S / 2 }, { S / 2, S } };
        (int A, int B)[] two = [(0, 1), (0, 2)];
        var halfFactor = CreateFactor(halfMatrix, two);
        Compare(halfFactor, halfMatrix, [1, -1], "positive-negative-halfway-rne");
        Compare(halfFactor, halfMatrix, [3, -3], "odd-halfway-rne");
        Compare(halfFactor, halfMatrix, [0], "wrong-rhs-size");
        Compare(halfFactor, halfMatrix, [S / 8, -S / 16], "size-failure-good-retry");

        (int A, int B)[] one = [(0, 1)];
        var smallMatrix = new long[,] { { S / 1024 } };
        var smallFactor = CreateFactor(smallMatrix, one);
        Compare(smallFactor, smallMatrix, [long.MaxValue], "scalar-division-overflow");
        Compare(smallFactor, smallMatrix, [long.MinValue], "scalar-negative-division-overflow");
        Compare(smallFactor, smallMatrix, [1], "overflow-good-retry");

        var identity = new long[,] { { S } };
        var residualFactor = CreateFactor(identity, one);
        var inconsistent = new long[,] { { 2 * S } };
        ResetMetric(residualFactor, inconsistent);
        Compare(residualFactor, inconsistent, [S], "injected-residual-certificate-rejection");
        Check(!Solve(residualFactor, [S]).Status.Equals("accepted", StringComparison.Ordinal), "injected-residual-rejects");
        ResetMetric(residualFactor, identity);
        Compare(residualFactor, identity, [S], "residual-failure-good-retry");
        uint beforeRejectedFactor = Generation(residualFactor);
        object?[] rejected = [new long[,] { { 64 } }, Rows(one), null, null, residualFactor];
        Check(!(bool)Call(FactorType.GetMethod("TryCreate", Members)!, null, rejected)!
            && rejected[2] is null && Generation(residualFactor) == unchecked(beforeRejectedFactor + 1), "rejected-refactor-invalidates-first");

        // A shared immutable Geometry reference lets full ContactBody equality
        // compare the cached correction against a forced original SolveRows.
        var geometry = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
        ContactBody[] source = [
            RigidShapeMassProperties.CreateBody(1, S, geometry, default),
            RigidShapeMassProperties.CreateBody(2, S, geometry, new(S + S / 32, 0, 0))];
        JointDefinition[] joints = [new(1, JointKind.BallSocket, 1, 2, new(S / 2, 0, 0), new(-S / 2, 0, 0), default, default, default, default)];
        var expectedBodies = (ContactBody[])source.Clone();
        var uncached = CreateProjection(expectedBodies, joints, null);
        CallMethod(uncached, "SolveRows", new long[3]);
        CallMethod(uncached, "CorrectJoints", expectedBodies);

        var onceBodies = (ContactBody[])source.Clone();
        var once = CreateProjection(onceBodies, joints, null);
        var onceFactor = Field(once, "_coupledFactor")!;
        uint onceGeneration = Generation(onceFactor);
        Check(Field(once, "_firstJointSolution") is not null, "create-retains-successful-first-solution");
        CallMethod(once, "CorrectJoints", onceBodies);
        Check(Generation(onceFactor) == onceGeneration && Field(once, "_firstJointSolution") is null
            && onceBodies.SequenceEqual(expectedBodies), "first-solution-one-consumption-raw-pose-exact");
        CallMethod(once, "CorrectJoints", onceBodies);
        Check(Generation(onceFactor) == unchecked(onceGeneration + 1), "second-correction-performs-fresh-solve");

        var changedRhsBodies = (ContactBody[])source.Clone();
        var changedRhs = CreateProjection(changedRhsBodies, joints, null);
        var changedRhsFactor = Field(changedRhs, "_coupledFactor")!;
        CallMethod(changedRhs, "SolveRows", new long[] { S / 128, -S / 256, 0 });
        uint changedGeneration = Generation(changedRhsFactor);
        Check(Field(changedRhs, "_firstJointSolution") is null, "different-rhs-clears-first-receipt");
        CallMethod(changedRhs, "CorrectJoints", changedRhsBodies);
        Check(Generation(changedRhsFactor) == unchecked(changedGeneration + 1) && changedRhsBodies.SequenceEqual(expectedBodies),
            "different-rhs-fresh-joint-correction");

        var failedBodies = (ContactBody[])source.Clone();
        var failedWorkspace = NewWorkspace();
        var failed = CreateProjection(failedBodies, joints, failedWorkspace);
        var failedFactor = Field(failed, "_coupledFactor")!;
        var originalMetric = (long[,])Field(Field(failed, "_workspaceBuffers")!, "Matrix")!;
        var failedMetric = (long[,])originalMetric.Clone();
        failedMetric[0, 0] = checked(failedMetric[0, 0] + S);
        ResetMetric(failedFactor, failedMetric);
        uint failureGeneration = Generation(failedFactor);
        Check(Solve(failedFactor, [S, 0, 0]).Status == "residual"
            && Generation(failedFactor) == unchecked(failureGeneration + 1) && failedBodies.SequenceEqual(source),
            "failed-direct-solve-invalidates-without-pose-adoption");
        ResetMetric(failedFactor, originalMetric);
        uint retryGeneration = Generation(failedFactor);
        CallMethod(failed, "CorrectJoints", failedBodies);
        Check(Generation(failedFactor) == unchecked(retryGeneration + 1) && failedBodies.SequenceEqual(expectedBodies),
            "failed-direct-solve-overwritten-scratch-not-reused");

        var failedRhsBodies = (ContactBody[])source.Clone();
        var failedRhs = CreateProjection(failedRhsBodies, joints, null);
        Check(Failure(() => CallMethod(failedRhs, "SolveRows", Array.Empty<long>())) == "RigidBodyException:DYNAMICS_POSITION_LINEAR_SIZE"
            && Field(failedRhs, "_firstJointSolution") is null && failedRhsBodies.SequenceEqual(source), "failed-other-rhs-clears-first-receipt");
        CallMethod(failedRhs, "CorrectJoints", failedRhsBodies);
        Check(failedRhsBodies.SequenceEqual(expectedBodies), "failed-other-rhs-joint-retry-exact");

        var staleBodies = (ContactBody[])source.Clone();
        var workspace = NewWorkspace();
        var stale = CreateProjection(staleBodies, joints, workspace);
        CreateProjection(staleBodies, joints, workspace);
        CreateProjection(staleBodies, joints, workspace);
        Check(Failure(() => CallMethod(stale, "CorrectJoints", staleBodies)) == "RigidBodyException:DYNAMICS_POSITION_WORKSPACE"
            && staleBodies.SequenceEqual(source), "workspace-generation-rejects-stale-first-receipt");

        bool rejectPose = true;
        Action<ContactBody[], ContactBody[]> poseGuard = (_, _) => { if (rejectPose) throw new InvalidOperationException("diagnostic-pose-rejection"); };
        var guardedBodies = (ContactBody[])source.Clone();
        var guarded = CreateProjection(guardedBodies, joints, NewWorkspace(), poseGuard);
        var guardedFactor = Field(guarded, "_coupledFactor")!;
        uint guardedGeneration = Generation(guardedFactor);
        Check(Failure(() => CallMethod(guarded, "CorrectJoints", guardedBodies)) == "InvalidOperationException"
            && Field(guarded, "_firstJointSolution") is null && guardedBodies.SequenceEqual(source), "failed-apply-consumes-first-without-pose-adoption");
        rejectPose = false;
        CallMethod(guarded, "CorrectJoints", guardedBodies);
        Check(Generation(guardedFactor) == unchecked(guardedGeneration + 1) && guardedBodies.SequenceEqual(expectedBodies),
            "failed-apply-retry-solves-and-matches-pose");

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed");
            writer.WriteString("fixture", "coupled-projection-sparse-solve-and-first-rhs-v1");
            writer.WriteString("scope", "Diagnostic-only private kernel boundaries, original dense scalar solve/raw metric oracle, first-RHS ownership and failure invalidation. Residual rejection uses explicit inconsistent-metric fault injection; no timing or general World acceptance claim.");
            writer.WriteNumber("checks", checks.Count); writer.WriteStartArray("passed");
            foreach (string check in checks) writer.WriteStringValue(check);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static long[,] Metric((int A, int B)[] topology, long diagonal, long coupling)
    {
        int n = topology.Length; var matrix = new long[n, n];
        for (int i = 0; i < n; i++)
        {
            matrix[i, i] = diagonal;
            for (int j = 0; j < i; j++)
            {
                var a = topology[i]; var b = topology[j];
                if (a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B)
                    matrix[i, j] = matrix[j, i] = (i + j) % 2 == 0 ? coupling : -coupling;
            }
        }
        return matrix;
    }

    private static Array Rows((int A, int B)[] topology)
    {
        var rows = Array.CreateInstance(RowType, topology.Length);
        for (int i = 0; i < topology.Length; i++)
            rows.SetValue(RowConstructor.Invoke([topology[i].A, topology[i].B, default(PhysicsVector3), default(PhysicsVector3), default(PhysicsVector3), default(PhysicsVector3), 0L]), i);
        return rows;
    }

    private static object CreateFactor(long[,] matrix, (int A, int B)[] topology, object? reusable = null)
    {
        object?[] args = [matrix, Rows(topology), null, null, reusable];
        if (!(bool)Call(FactorType.GetMethod("TryCreate", Members)!, null, args)! || args[2] is null)
            throw new InvalidOperationException("Diagnostic fixture must have a positive accepted factor.");
        return args[2]!;
    }

    private static object NewWorkspace() => Activator.CreateInstance(WorkspaceType, nonPublic: true)!;
    private static object CreateProjection(ContactBody[] bodies, JointDefinition[] joints, object? workspace, Action<ContactBody[], ContactBody[]>? guard = null)
    {
        object?[] args = [bodies, joints, null, guard, false, true, null, workspace];
        if (!(bool)Call(ProjectionRoot.GetMethod("TryCreate", Members)!, null, args)! || args[2] is null)
            throw new InvalidOperationException("Diagnostic Joint fixture must have an accepted projection.");
        return args[2]!;
    }

    private static Outcome Solve(object factor, long[] rhs)
    {
        object?[] args = [rhs, null];
        bool accepted = (bool)Call(FactorType.GetMethod("TrySolve", Members)!, factor, args)!;
        return new(accepted ? "accepted" : "residual", (long[])((long[])args[1]!).Clone());
    }

    private static Outcome DenseOracle(object factor, long[,] matrix, long[] rhs)
    {
        var lower = (long[])Field(factor, "_lower")!;
        var diagonal = (long[])Field(factor, "_diagonal")!;
        var permutation = (int[])Field(factor, "_permutation")!;
        var pattern = (bool[])Field(factor, "_pattern")!;
        int n = diagonal.Length;
        if (rhs.Length != n) throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_SIZE");
        var forward = new long[n]; var backward = new long[n]; var result = new long[n];
        for (int i = 0; i < n; i++)
        {
            var value = Fix64.FromRaw(rhs[permutation[i]]);
            for (int j = 0; j < i; j++)
            {
                long coefficient = lower[i * n + j];
                if (!pattern[i * n + j] || coefficient == 0) continue;
                value -= Fix64.FromRaw(coefficient) * Fix64.FromRaw(forward[j]);
            }
            forward[i] = value.Raw;
        }
        for (int i = n - 1; i >= 0; i--)
        {
            var value = Fix64.FromRaw(forward[i]) / Fix64.FromRaw(diagonal[i]);
            for (int j = i + 1; j < n; j++)
            {
                long coefficient = lower[j * n + i];
                if (!pattern[j * n + i] || coefficient == 0) continue;
                value -= Fix64.FromRaw(coefficient) * Fix64.FromRaw(backward[j]);
            }
            backward[i] = value.Raw; result[permutation[i]] = value.Raw;
        }
        Int128 magnitude = 0;
        foreach (long value in rhs) magnitude = checked(magnitude + Int128.Abs((Int128)value));
        Int128 tolerance = checked(1024 + checked(magnitude * 4096) / S);
        for (int i = 0; i < n; i++)
        {
            Int128 sum = 0;
            for (int j = 0; j < n; j++) sum = checked(sum + (Int128)matrix[i, j] * result[j]);
            if (Int128.Abs((Int128)RoundRaw(sum) - rhs[i]) > tolerance) return new("residual", result);
        }
        return new("accepted", result);
    }

    private static long RoundRaw(Int128 value)
    {
        var numerator = BigInteger.CreateChecked(value);
        var quotient = BigInteger.DivRem(BigInteger.Abs(numerator), S, out var remainder);
        int comparison = (remainder * 2).CompareTo(S);
        if (comparison > 0 || comparison == 0 && !quotient.IsEven) quotient++;
        return checked((long)(numerator.Sign < 0 ? -quotient : quotient));
    }

    private static Outcome Observe(Func<Outcome> action)
    {
        try { return action(); }
        catch (Exception exception) { return new(ExceptionName(exception), []); }
    }
    private static string Failure(Action action)
    {
        try { action(); return "success"; }
        catch (Exception exception) { return ExceptionName(exception); }
    }
    private static string ExceptionName(Exception exception) => exception is RigidBodyException rigid
        ? nameof(RigidBodyException) + ":" + rigid.Code : exception.GetType().Name;
    private static object? Field(object instance, string name) => instance.GetType().GetField(name, Members)!.GetValue(instance);
    private static uint Generation(object factor) => (uint)FactorType.GetProperty("SolveGeneration", Members)!.GetValue(factor)!;
    private static void ResetMetric(object factor, long[,] matrix) => CallMethod(Field(factor, "_matrix")!, "Reset", matrix);
    private static object? CallMethod(object instance, string name, params object?[] args) => Call(instance.GetType().GetMethod(name, Members)!, instance, args);
    private static object? Call(MethodInfo method, object? instance, object?[] args)
    {
        try { return method.Invoke(instance, args); }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        { ExceptionDispatchInfo.Capture(exception.InnerException).Throw(); throw; }
    }
}
