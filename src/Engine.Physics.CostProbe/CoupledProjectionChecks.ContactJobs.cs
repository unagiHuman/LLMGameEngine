using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.CostProbe;

public static partial class CoupledProjectionChecks
{
    public static string RunContactJobs()
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }

        Type solveScratchType = ProjectionRoot.GetNestedType("CoupledSolveScratch", Members)!;
        object Scratch(int count) => Activator.CreateInstance(solveScratchType, Members, null, [count], null)!;
        Outcome ReadOnlySolve(object factor, long[] rhs, object scratch)
        {
            object?[] args = [rhs, scratch, null];
            bool accepted = (bool)Call(FactorType.GetMethod("TrySolveReadOnly", Members)!, factor, args)!;
            return new(accepted ? "accepted" : "residual", (long[])((long[])args[2]!).Clone());
        }
        void CompareReadOnly(object factor, long[,] matrix, long[] rhs, object scratch, string name)
        {
            uint generation = Generation(factor);
            var fields = new[] { "_forward", "_backward", "_solution" };
            var original = fields.Select(f => Field(factor, f) is long[] a ? (long[])a.Clone() : null).ToArray();
            Outcome expected = Observe(() => DenseOracle(factor, matrix, rhs));
            Outcome actual = Observe(() => ReadOnlySolve(factor, rhs, scratch));
            Check(actual.Status == expected.Status && actual.Values.SequenceEqual(expected.Values), name + "-dense-scalar-raw-and-failure");
            Check(Generation(factor) == generation && fields.Select((f, i) => (Field(factor, f), i)).All(p =>
                p.Item1 is long[] a ? original[p.i] is not null && a.SequenceEqual(original[p.i]!) : original[p.i] is null),
                name + "-factor-generation-and-shared-scratch-unchanged");
        }

        (int A, int B)[] chain = Enumerable.Range(0, 8).Select(i => (i, i + 1)).ToArray();
        var chainMetric = Metric(chain, 4 * S, S / 4);
        object chainFactor = CreateFactor(chainMetric, chain), chainScratch = Scratch(chain.Length);
        CompareReadOnly(chainFactor, chainMetric, [S / 3, -S / 5, 1, -1, 0, S / 7, -S / 11, S / 13], chainScratch, "readonly-sparse-signed");
        CompareReadOnly(chainFactor, chainMetric, new long[chain.Length], chainScratch, "readonly-sparse-zero-reuse");
        CompareReadOnly(chainFactor, chainMetric, [1], chainScratch, "readonly-wrong-rhs-size");
        Check(Failure(() => ReadOnlySolve(chainFactor, new long[chain.Length], Scratch(1)))
            == "RigidBodyException:DYNAMICS_POSITION_LINEAR_SIZE", "readonly-wrong-private-scratch-size-rejects");
        CompareReadOnly(chainFactor, chainMetric, [1, -1, 3, -3, 5, -5, 7, -7], chainScratch, "readonly-after-size-failure");
        (int A, int B)[] complete = Enumerable.Range(1, 5).Select(i => (0, i)).ToArray();
        var denseMetric = Metric(complete, 4 * S, S / 8);
        object denseFactor = CreateFactor(denseMetric, complete), denseScratch = Scratch(complete.Length);
        CompareReadOnly(denseFactor, denseMetric, [S / 7, 1, -1, -S / 9, 0], denseScratch, "readonly-dense-signed");
        (int A, int B)[] one = [(0, 1)];
        var tinyMetric = new long[,] { { S / 1024 } };
        object tinyFactor = CreateFactor(tinyMetric, one), tinyScratch = Scratch(1);
        CompareReadOnly(tinyFactor, tinyMetric, [long.MaxValue], tinyScratch, "readonly-division-overflow");
        CompareReadOnly(tinyFactor, tinyMetric, [1], tinyScratch, "readonly-after-overflow");
        var identity = new long[,] { { S } };
        object residualFactor = CreateFactor(identity, one), residualScratch = Scratch(1);
        var inconsistent = new long[,] { { 2 * S } };
        ResetMetric(residualFactor, inconsistent);
        CompareReadOnly(residualFactor, inconsistent, [S], residualScratch, "readonly-injected-residual-rejection");
        ResetMetric(residualFactor, identity);
        CompareReadOnly(residualFactor, identity, [S], residualScratch, "readonly-after-residual-failure");

        var geometry = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
        ContactBody[] source = Enumerable.Range(0, 6).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1,
            S, geometry, new PhysicsVector3(i * S, 0, 0))).ToArray();
        JointDefinition[] joints = Enumerable.Range(0, 3).Select(i => new JointDefinition((uint)i + 1,
            JointKind.BallSocket, (uint)(2 * i + 1), (uint)(2 * i + 2), new(S / 2, 0, 0), new(-S / 2, 0, 0),
            default, default, default, default)).ToArray();
        RigidContact[] contacts = Enumerable.Range(0, 16).Select(i =>
        {
            uint bodyA = (uint)(2 * (i % 3) + 1);
            uint bodyB = i % 4 == 0 ? (uint)(2 * ((i + 1) % 3) + 1) : 99;
            var point = new PhysicsVector3((bodyA - 1) * S + S / (7 + i), S / (8 + i), -S / (11 + i));
            var normal = i % 3 == 0 ? PhysicsVector3.UnitX : i % 3 == 1 ? PhysicsVector3.UnitY : PhysicsVector3.UnitZ;
            return new RigidContact(bodyA, bodyB, (uint)i + 1, point, normal, S / 128);
        }).ToArray();
        var pointsA = contacts.Select(c => c.Point).ToArray();
        var pointsB = (PhysicsVector3[])pointsA.Clone();
        var depths = contacts.Select(c => c.PenetrationRaw).ToArray();
        var activations = new long[contacts.Length];
        // The original dense free-response preparation is an independent oracle
        // for every directed matrix cell; no symmetry shortcut is assumed.
        var oracleBodies = (ContactBody[])source.Clone();
        var oracleProjection = CreateProjection(oracleBodies, joints, null);
        ContactOracleResult[] expected = contacts.Select(c => DenseContactOracle(oracleProjection, oracleBodies, c, c.Point, c.Point)).ToArray();
        var expectedMetric = new long[contacts.Length, contacts.Length];
        for (int i = 0; i < contacts.Length; i++) for (int j = 0; j < contacts.Length; j++)
            expectedMetric[i, j] = (long)RootMethod("DotExactNonzero", expected[i].Row, expected[j].Motion)!;
        Check(Enumerable.Range(0, contacts.Length).Any(i => Enumerable.Range(0, contacts.Length)
            .Any(j => expectedMetric[i, j] != expectedMetric[j, i])), "jobs-fixture-has-directed-rounded-metric-asymmetry");

        object Buffers(object workspace) => CallMethod(workspace, "Batch", contacts.Length)!;
        bool Prepare(object projection, ContactBody[] bodies, RigidContact[] batchContacts, PhysicsVector3[] a, PhysicsVector3[] b,
            long[] batchDepths, long[] batchActivations, object? buffers, JobScheduler? scheduler)
        {
            var rowArray = buffers is null ? Array.CreateInstance(RowType, batchContacts.Length) : (Array)Field(buffers, "Rows")!;
            Type motionType = ProjectionRoot.GetNestedType("Motion", Members)!;
            var responses = buffers is null ? Array.CreateInstance(motionType.MakeArrayType(), batchContacts.Length) : (Array)Field(buffers, "Responses")!;
            var target = buffers is null ? new long[batchContacts.Length] : (long[])Field(buffers, "Target")!;
            var metric = buffers is null ? new long[batchContacts.Length, batchContacts.Length] : (long[,])Field(buffers, "Matrix")!;
            return (bool)CallMethod(projection, "PrepareContactBatchJobs", bodies, batchContacts, a, b,
                batchDepths, batchActivations, rowArray, responses, target, metric, buffers, scheduler)!;
        }
        bool FaultsCleared(object projection, object buffers)
        {
            int rowCount = ((Array)Field(projection, "_rows")!).Length;
            var scratches = (Array)CallMethod(buffers, "ContactJobScratches", rowCount)!;
            return scratches.Cast<object>().All(s => Field(s, "Fault") is null && (int)Field(s, "FaultIndex")! == int.MaxValue);
        }
        bool PreparedExact(object buffers)
        {
            var rows = (Array)Field(buffers, "Rows")!;
            var responses = (Array)Field(buffers, "Responses")!;
            var target = (long[])Field(buffers, "Target")!;
            var matrix = (long[,])Field(buffers, "Matrix")!;
            return Enumerable.Range(0, contacts.Length).All(i => Equals(rows.GetValue(i), expected[i].Row)
                && ((Array)responses.GetValue(i)!).Cast<object>().SequenceEqual(expected[i].Motion.Cast<object>())
                && target[i] == depths[i]) && matrix.Cast<long>().SequenceEqual(expectedMetric.Cast<long>());
        }

        foreach (int workerCount in new[] { 2, 4 })
        {
            using var scheduler = new JobScheduler(workerCount);
            var bodies = (ContactBody[])source.Clone(); object workspace = NewWorkspace();
            object projection = CreateProjection(bodies, joints, workspace), buffers = Buffers(workspace);
            uint generation = Generation(Field(projection, "_coupledFactor")!);
            Check(Prepare(projection, bodies, contacts, pointsA, pointsB, depths, activations, buffers, scheduler)
                && PreparedExact(buffers), "jobs" + workerCount + "-all-rows-response-target-directed-metric-raw");
            Check(bodies.SequenceEqual(source) && Generation(Field(projection, "_coupledFactor")!) == unchecked(generation + 1)
                && FaultsCleared(projection, buffers), "jobs" + workerCount + "-no-pose-publication-and-caller-invalidates-receipt-once");
            var scratches = (Array)CallMethod(buffers, "ContactJobScratches", ((Array)Field(projection, "_rows")!).Length)!;
            Check(scratches.Length == 4 && new[] { "Rhs", "Cancel", "Sums", "Solve" }.All(name =>
                scratches.Cast<object>().Select(s => Field(s, name)).Distinct(ReferenceEqualityComparer.Instance).Count() == scratches.Length),
                "jobs" + workerCount + "-fixed-ranges-have-independent-scratch");
            Check(Prepare(projection, bodies, contacts, pointsA, pointsB, depths, activations, buffers, scheduler)
                && PreparedExact(buffers) && ReferenceEquals(scratches, CallMethod(buffers, "ContactJobScratches", ((Array)Field(projection, "_rows")!).Length)),
                "jobs" + workerCount + "-repeat-reuses-private-capacity-and-overwrites-results");
        }

        using (var scheduler = new JobScheduler(4))
        {
            var bodies = (ContactBody[])source.Clone(); object workspace = NewWorkspace();
            object projection = CreateProjection(bodies, joints, workspace), buffers = Buffers(workspace);
            var failureContacts = (RigidContact[])contacts.Clone();
            failureContacts[1] = failureContacts[1] with { BodyA = 1999 };
            var failurePoints = (PhysicsVector3[])pointsA.Clone();
            failurePoints[13] = new(long.MinValue, 0, 0);
            Check(Failure(() => Prepare(projection, bodies, failureContacts, failurePoints, pointsB, depths, activations, buffers, scheduler))
                == "RigidBodyException:DYNAMICS_POSITION_BODY" && bodies.SequenceEqual(source) && FaultsCleared(projection, buffers),
                "jobs-low-body-fault-precedes-later-overflow-after-drain");
            failureContacts = (RigidContact[])contacts.Clone();
            failureContacts[13] = failureContacts[13] with { BodyA = 1999 };
            failurePoints = (PhysicsVector3[])pointsA.Clone();
            failurePoints[1] = new(long.MinValue, 0, 0);
            Check(Failure(() => Prepare(projection, bodies, failureContacts, failurePoints, pointsB, depths, activations, buffers, scheduler))
                == "OverflowException" && bodies.SequenceEqual(source) && FaultsCleared(projection, buffers),
                "jobs-low-overflow-precedes-later-body-fault-after-drain");
            Check(Prepare(projection, bodies, contacts, pointsA, pointsB, depths, activations, buffers, scheduler)
                && PreparedExact(buffers) && FaultsCleared(projection, buffers), "jobs-failed-preparation-retry-overwrites-scratch");

            using var started = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            var busyGraph = new JobGraph();
            busyGraph.Add(() => { started.Set(); if (!release.Wait(5000)) throw new TimeoutException("diagnostic-release"); });
            var busy = scheduler.Schedule(busyGraph);
            try
            {
                if (!started.Wait(5000)) throw new TimeoutException("diagnostic-started");
                Check(Failure(() => Prepare(projection, bodies, contacts, pointsA, pointsB, depths, activations, buffers, scheduler))
                    == "InvalidOperationException" && bodies.SequenceEqual(source) && FaultsCleared(projection, buffers), "jobs-busy-scheduler-rejection-keeps-pose-and-releases-faults");
            }
            finally { release.Set(); busy.Complete(); }
            Check(Prepare(projection, bodies, contacts, pointsA, pointsB, depths, activations, buffers, scheduler)
                && PreparedExact(buffers), "jobs-after-busy-scheduler-retry-exact");
            string workerFailure = "";
            var workerGraph = new JobGraph();
            workerGraph.Add(() => workerFailure = Failure(() => Prepare(projection, bodies, contacts, pointsA, pointsB, depths, activations, buffers, scheduler)));
            scheduler.Schedule(workerGraph).Complete();
            Check(workerFailure == "InvalidOperationException" && bodies.SequenceEqual(source) && FaultsCleared(projection, buffers),
                "jobs-worker-cannot-nest-schedule-and-leaves-pose-unchanged");
        }

        var eligibleBodies = (ContactBody[])source.Clone(); object eligibleWorkspace = NewWorkspace();
        object eligibleProjection = CreateProjection(eligibleBodies, joints, eligibleWorkspace), eligibleBuffers = Buffers(eligibleWorkspace);
        using (var single = new JobScheduler(1))
            Check(!Prepare(eligibleProjection, eligibleBodies, contacts, pointsA, pointsB, depths, activations, eligibleBuffers, single), "jobs-one-worker-uses-serial-route");
        using (var scheduler = new JobScheduler(2))
        {
            Check(!Prepare(eligibleProjection, eligibleBodies, contacts, pointsA, pointsB, depths, activations, eligibleBuffers, null)
                && !Prepare(eligibleProjection, eligibleBodies, contacts, pointsA, pointsB, depths, activations, null, scheduler), "jobs-no-scheduler-or-workspace-uses-serial-route");
            Check(!Prepare(eligibleProjection, eligibleBodies, contacts[..15], pointsA[..15], pointsB[..15], depths[..15], activations[..15], eligibleBuffers, scheduler),
                "jobs-below-sixteen-uses-serial-route");
        }
        var disposed = new JobScheduler(2); disposed.Dispose();
        Check(Failure(() => Prepare(eligibleProjection, eligibleBodies, contacts, pointsA, pointsB, depths, activations, eligibleBuffers, disposed))
            == "ObjectDisposedException" && eligibleBodies.SequenceEqual(source) && FaultsCleared(eligibleProjection, eligibleBuffers),
            "jobs-disposed-scheduler-keeps-pose-and-releases-faults");

        // Identical constraints remain a valid semidefinite contact batch: the
        // original cold canonical PGS certifies it after its first sweep.
        RigidContact first = new(1, 99, 1, new(S / 7, S / 8, 0), PhysicsVector3.UnitY, S / 128);
        var batch = Enumerable.Range(0, 16).Select(i => first with { FeatureId = (uint)i + 1 }).ToArray();
        var batchPoints = batch.Select(c => c.Point).ToArray(); var batchDepths = batch.Select(c => c.PenetrationRaw).ToArray();
        var serialBodies = (ContactBody[])source.Clone();
        var serial = CreateProjection(serialBodies, joints, NewWorkspace());
        CallMethod(serial, "CorrectContactBatch", serialBodies, batch, batchPoints, batchPoints, batchDepths, new long[16]);
        Check(!serialBodies.SequenceEqual(source), "jobs-batch-fixture-adopts-a-nonzero-certified-pose");
        foreach (int workers in new[] { 2, 4 })
        {
            using var scheduler = new JobScheduler(workers);
            var bodies = (ContactBody[])source.Clone(); object workspace = NewWorkspace();
            object projection = CreateProjection(bodies, joints, workspace);
            CallMethod(projection, "CorrectContactBatchJobs", bodies, batch, batchPoints, batchPoints, batchDepths, new long[16], scheduler);
            Check(bodies.SequenceEqual(serialBodies) && !(bool)Field(workspace, "_busy")!, "jobs" + workers + "-complete-batch-pose-exact-and-workspace-released");
        }
        bool reject = true;
        Action<ContactBody[], ContactBody[]> guard = (_, _) => { if (reject) throw new InvalidOperationException("diagnostic-jobs-pose-rejection"); };
        var guardedBodies = (ContactBody[])source.Clone(); object guardedWorkspace = NewWorkspace();
        object guarded = CreateProjection(guardedBodies, joints, guardedWorkspace, guard);
        using (var scheduler = new JobScheduler(4))
        {
            Check(Failure(() => CallMethod(guarded, "CorrectContactBatchJobs", guardedBodies, batch, batchPoints, batchPoints, batchDepths, new long[16], scheduler))
                == "InvalidOperationException" && guardedBodies.SequenceEqual(source) && !(bool)Field(guardedWorkspace, "_busy")!, "jobs-apply-failure-keeps-original-pose-and-releases-workspace");
            reject = false;
            CallMethod(guarded, "CorrectContactBatchJobs", guardedBodies, batch, batchPoints, batchPoints, batchDepths, new long[16], scheduler);
            Check(guardedBodies.SequenceEqual(serialBodies) && !(bool)Field(guardedWorkspace, "_busy")!, "jobs-apply-failure-retry-is-serial-pose-exact");
        }
        return PreparationResult("coupled-contact-job-preparation-v1", checks,
            "Private read-only factor solve compared with the original dense scalar oracle; 16 same-pose contacts compare all directed cells and 2/4-worker raw preparation, scratch ownership/reuse, canonical contact-failure order and drained scheduler rejection/retry. One accepted semidefinite batch and Apply failure/retry compare complete pose. Residual and arithmetic failures are explicit private fault injection; general World save/event acceptance is measured separately.");
    }
}
