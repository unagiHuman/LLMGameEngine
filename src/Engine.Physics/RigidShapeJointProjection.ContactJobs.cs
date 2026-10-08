using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;

namespace Engine.Physics;

internal static partial class RigidShapeJointProjection
{
    private const int MinimumContactPreparationJobContacts = 16;
    internal const int MaximumContactPreparationJobRanges = 4;

    internal sealed partial class Projection
    {
        private bool PrepareContactBatchJobs(ContactBody[] candidate, RigidContact[] contacts,
            PhysicsVector3[] pointsA, PhysicsVector3[] pointsB, long[] depths, long[] activations,
            Row[] rows, Motion[][] responses, long[] target, long[,] metric,
            CoupledBatchBuffers? buffers, JobScheduler? scheduler)
        {
            int n = contacts.Length;
            if (n < MinimumContactPreparationJobContacts || scheduler is null || scheduler.WorkerCount < 2
                || buffers is null || _workspacePreparation is null || _coupledFactor is null)
                return false;

            // Keep the eligibility path free of captured callbacks. Ordinary
            // Step and small batches must not allocate a job display class.
            return PrepareEligibleContactBatchJobs(candidate, contacts, pointsA, pointsB, depths, activations,
                rows, responses, target, metric, buffers, scheduler, _coupledFactor);
        }

        private bool PrepareEligibleContactBatchJobs(ContactBody[] candidate, RigidContact[] contacts,
            PhysicsVector3[] pointsA, PhysicsVector3[] pointsB, long[] depths, long[] activations,
            Row[] rows, Motion[][] responses, long[] target, long[,] metric,
            CoupledBatchBuffers buffers, JobScheduler scheduler, CoupledFactor factor)
        {
            int n = contacts.Length;
            // The caller owns the workspace lease throughout both phases. Each
            // fixed range owns its RHS, factor solve and Motion accumulation;
            // no worker changes a Body, factor generation or shared receipt.
            var scratches = buffers.ContactJobScratches(_rows.Length);
            int batchSize = (n + MaximumContactPreparationJobRanges - 1) / MaximumContactPreparationJobRanges;
            int rangeCount = (n + batchSize - 1) / batchSize;
            _firstJointSolution = null;
            factor.InvalidateSolveResult();
            ClearFaults();

            try
            {
                var graph = new JobGraph();
                var projections = graph.AddParallelFor(n, batchSize, (start, count) =>
                {
                    var scratch = scratches[start / batchSize];
                    for (int i = start; i < start + count; i++)
                    {
                        try
                        {
                            var projected = ProjectContactCore(candidate, contacts[i], pointsA[i], pointsB[i],
                                buffers.Responses[i], scratch);
                            rows[i] = projected.Row; responses[i] = projected.Motion;
                            target[i] = depths[i] > activations[i] ? Math.Min(PoseCapRaw, depths[i]) : 0;
                            if (projected.Effective <= PivotGuardRaw && target[i] > 0)
                                throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
                        }
                        catch (Exception exception)
                        {
                            scratch.Fault = ExceptionDispatchInfo.Capture(exception);
                            scratch.FaultIndex = i;
                            return;
                        }
                    }
                });
                bool contactFailed = false;
                var prepared = graph.Add(() =>
                {
                    // Publish one immutable gate after every contact callback
                    // has completed; metric workers never read another range's
                    // fault fields while those fields can be written again.
                    for (int range = 0; range < rangeCount; range++)
                        contactFailed |= scratches[range].Fault is not null;
                }, projections);
                graph.AddParallelFor(n, batchSize, (start, count) =>
                {
                    // The dependency join completes every projection range.
                    // A partial response is never read after a preparation
                    // failure, even if a different range succeeded earlier.
                    if (contactFailed) return;
                    var scratch = scratches[start / batchSize];
                    for (int i = start; i < start + count; i++)
                        for (int j = 0; j < n; j++)
                        {
                            try { metric[i, j] = DotExactNonzero(rows[i], responses[j]); }
                            catch (Exception exception)
                            {
                                scratch.Fault = ExceptionDispatchInfo.Capture(exception);
                                // Contacts precede the original row-major
                                // metric loop in the canonical failure order.
                                scratch.FaultIndex = n + i * n + j;
                                return;
                            }
                        }
                }, prepared);

                try { scheduler.Schedule(graph).Complete(); }
                catch (JobExecutionException exception)
                {
                    ExceptionDispatchInfo.Capture(exception.InnerException!).Throw();
                    throw;
                }

                ExceptionDispatchInfo? first = null;
                int firstIndex = int.MaxValue;
                for (int range = 0; range < rangeCount; range++)
                {
                    var scratch = scratches[range];
                    if (scratch.Fault is null || scratch.FaultIndex >= firstIndex) continue;
                    first = scratch.Fault; firstIndex = scratch.FaultIndex;
                }
                first?.Throw();
                return true;
            }
            finally { ClearFaults(); }

            void ClearFaults()
            {
                foreach (var scratch in scratches)
                { scratch.Fault = null; scratch.FaultIndex = int.MaxValue; }
            }
        }
    }
}
