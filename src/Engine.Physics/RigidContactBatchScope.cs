using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;

namespace Engine.Physics;

internal readonly record struct RigidContactBatchStatistics(int Windows, int JobRanges, long BodyPairJobs);

// Only a StepJobs coordinator installs this scope. Dedicated workers do not
// inherit it or any coordinator validation/timing receipt. Body-pair workers
// read value snapshots and immutable Geometry; Plane/Mesh owners stay serial.
internal sealed class RigidContactBatchScope : IDisposable
{
    internal const int WindowSize = 256, MinimumPairCount = 32;
    [ThreadStatic] private static RigidContactBatchScope? s_current;
    private readonly RigidContactBatchScope? _previous;
    private readonly JobScheduler _scheduler;
    private PairInput[]? _inputs;
    private PairOutput[]? _outputs;
    private int _windows, _jobRanges;
    private long _bodyPairJobs;
    private bool _disposed;

    internal static RigidContactBatchScope? Current => s_current;
    internal RigidContactBatchStatistics Statistics => new(_windows, _jobRanges, _bodyPairJobs);

    private RigidContactBatchScope(JobScheduler scheduler)
    {
        _scheduler = scheduler;
        _previous = s_current;
        s_current = this;
    }

    internal static RigidContactBatchScope Begin(JobScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        return new(scheduler);
    }

    internal bool TryAppendPairs(CollisionPair[] pairs, ContactBody[] bodies,
        Dictionary<uint, int> indices, IReadOnlySet<(uint, uint)>? excluded,
        List<RigidContact> contacts, bool boundedShapes, int contactCapacity)
    {
        // An arbitrary set can run caller code from Contains. Preserve that
        // implementation's original interleaving with Narrowphase and guards.
        if (RigidSolverPreparationPolicy.Legacy || _scheduler.WorkerCount < 2
            || pairs.Length < MinimumPairCount
            || excluded is not null && (excluded.GetType() != typeof(HashSet<(uint, uint)>)
                || !ReferenceEquals(((HashSet<(uint, uint)>)excluded).Comparer, EqualityComparer<(uint, uint)>.Default))) return false;

        var inputs = _inputs ??= new PairInput[WindowSize];
        var outputs = _outputs ??= new PairOutput[WindowSize];
        for (int start = 0; start < pairs.Length; start += WindowSize)
        {
            int count = Math.Min(WindowSize, pairs.Length - start), prepared = count, workCount = 0;
            try
            {
                // Keep selection and Body A then Body B reads on the owner.
                // A selection failure occupies its old ordinal, so an earlier
                // Narrow failure or contact-capacity guard still wins.
                for (int i = 0; i < count; i++)
                {
                    var pair = pairs[start + i];
                    try
                    {
                        if (excluded?.Contains((pair.BodyA, pair.BodyB)) == true) continue;
                        var a = bodies[indices[pair.BodyA]];
                        var b = bodies[indices[pair.BodyB]];
                        inputs[i] = new(a, b, true);
                        workCount++;
                    }
                    catch (Exception failure)
                    {
                        outputs[i] = new(null, ExceptionDispatchInfo.Capture(failure));
                        prepared = i + 1;
                        break;
                    }
                }

                int ranges = 0;
                if (workCount >= MinimumPairCount)
                {
                    ranges = Math.Min(_scheduler.WorkerCount, prepared);
                    var graph = new JobGraph();
                    for (int range = 0; range < ranges; range++)
                    {
                        int first = range * prepared / ranges, end = (range + 1) * prepared / ranges;
                        graph.Add(() => ComputeRange(inputs, outputs, first, end));
                    }
                    // Item failures are private outputs, not callback failures.
                    // Complete drains every range before any authoritative guard.
                    _scheduler.Schedule(graph).Complete();
                }
                else ComputeRange(inputs, outputs, 0, prepared);

                for (int i = 0; i < prepared; i++)
                {
                    outputs[i].Failure?.Throw();
                    if (!inputs[i].Included) continue;
                    contacts.AddRange(outputs[i].Contacts!);
                    // This is deliberately after each original pair, rather
                    // than after the window or after selecting all failures.
                    if ((boundedShapes || contactCapacity != RigidDynamicsWorld.MaximumCache)
                        && contacts.Count > contactCapacity)
                        throw new RigidBodyException(boundedShapes ? "SHAPE_CONTACT_COUNT" : "WORLD_SCALE_CONTACT_COUNT");
                }
                if (ranges != 0)
                {
                    _windows++;
                    _jobRanges += ranges;
                    _bodyPairJobs += workCount;
                }
            }
            finally
            {
                // Scratch is reused only after completion; release Geometry,
                // row arrays, and exceptions even when the owner rejects a row.
                Array.Clear(inputs, 0, count);
                Array.Clear(outputs, 0, count);
            }
        }
        return true;
    }

    private static void ComputeRange(PairInput[] inputs, PairOutput[] outputs, int first, int end)
    {
        for (int i = first; i < end; i++)
        {
            var input = inputs[i];
            if (!input.Included) continue;
            try
            {
                var rows = input.First.Geometry is null && input.Second.Geometry is null
                    ? RigidCollision.Between(input.First.State, input.Second.State)
                    : RigidShapeCollision.BetweenOverlappingRoots(input.First, input.Second);
                outputs[i] = new(rows, null);
            }
            catch (Exception failure)
            {
                outputs[i] = new(null, ExceptionDispatchInfo.Capture(failure));
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        s_current = _previous;
        if (_inputs is not null) Array.Clear(_inputs);
        if (_outputs is not null) Array.Clear(_outputs);
    }

    private readonly record struct PairInput(ContactBody First, ContactBody Second, bool Included);
    private readonly record struct PairOutput(RigidContact[]? Contacts, ExceptionDispatchInfo? Failure);
}
