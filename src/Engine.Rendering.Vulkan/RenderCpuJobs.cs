using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Engine.Core.Jobs;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>CPU preparation policy. Zero workers preserves the inline execution path.</summary>
public sealed record RenderCpuJobOptions
{
    public int WorkerCount { get; }
    public int MinimumVertexCount { get; }
    public int InstanceBatchSize { get; }

    public RenderCpuJobOptions(int WorkerCount = 0, int MinimumVertexCount = 8192, int InstanceBatchSize = 8)
    {
        if (WorkerCount is < 0 or > JobScheduler.MaximumWorkers || MinimumVertexCount < 0 || InstanceBatchSize <= 0)
            throw new RenderContractException("RENDER_CPU_JOBS_OPTIONS");
        this.WorkerCount = WorkerCount;
        this.MinimumVertexCount = MinimumVertexCount;
        this.InstanceBatchSize = InstanceBatchSize;
    }
}

/// <summary>Owned CPU preparation counters. These do not certify GPU timing or image quality.</summary>
public sealed record RenderCpuJobObservation(int OwnerThreadId, int WorkerCount, bool Closed,
    long MeshCopyCalls, long CopiedMeshes, long CopiedVertices, long CullingCalls, long CullingInstances,
    long InlineRuns, long ParallelRuns, long JobBatches, long FailedRuns, long MeshCopyTicks, long CullingTicks,
    int[] WorkerThreadIds)
{
    public long ClockFrequency => Stopwatch.Frequency;
}

// Construct, submit, inspect and dispose on the permanent render owner. Workers receive only
// immutable/private Engine values and disjoint outputs: no Vulkan, owner cache or authoring delegate.
internal sealed class RenderCpuJobService : IDisposable
{
    private readonly int ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly RenderCpuJobOptions options;
    private readonly JobScheduler? scheduler;
    private readonly HashSet<int> workerThreadIds = [];
    private bool closed;
    private long meshCopyCalls, copiedMeshes, copiedVertices, cullingCalls, cullingInstances;
    private long inlineRuns, parallelRuns, jobBatches, failedRuns, meshCopyTicks, cullingTicks;

    internal RenderCpuJobService(RenderCpuJobOptions? options = null)
    {
        this.options = options ?? new RenderCpuJobOptions();
        scheduler = this.options.WorkerCount == 0 ? null : new JobScheduler(this.options.WorkerCount);
    }

    // Input arrays must already belong to a private immutable frame. This copies storage and does
    // not issue an asset-validation proof; existing validation/token checks remain at their boundary.
    internal ForwardMesh[] CopyFrames(ForwardMesh[] immutable)
    {
        Own();
        ArgumentNullException.ThrowIfNull(immutable);
        if (immutable.Any(mesh => mesh is null || mesh.Vertices is null || mesh.Indices is null))
            throw new RenderContractException("CPU_PREPARATION_INPUT");
        long vertices = immutable.Sum(mesh => (long)mesh.Vertices.Length);
        var output = new ForwardMesh[immutable.Length];
        meshCopyCalls++;
        long started = Stopwatch.GetTimestamp();
        try
        {
            // Mesh copies are independently owned jobs. Instance batch policy belongs to culling;
            // applying its default eight here would serialize a typical four-mesh scene into one job.
            ExecuteRanges(immutable.Length, vertices, 1, (start, count) =>
            {
                for (int i = start; i < start + count; i++)
                {
                    var mesh = immutable[i];
                    output[i] = mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() };
                }
            });
            copiedMeshes += immutable.Length;
            copiedVertices += vertices;
            return output;
        }
        finally { meshCopyTicks += Stopwatch.GetTimestamp() - started; }
    }

    // The owner resolves dynamic geometry/legacy visibility before calling. Lists, meshes and flags
    // remain private and unchanged until the join. Each worker writes only its own indexed bools.
    internal bool[] Cull(ForwardScene scene, IReadOnlyList<ForwardInstance> instances, bool[] forceVisible)
    {
        Own();
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(instances);
        ArgumentNullException.ThrowIfNull(forceVisible);
        if (scene.DeviceBudget is null && instances.Count > 4096 || forceVisible.Length != instances.Count || scene.Meshes is null
            || scene.Camera is null || instances.Any(instance => instance is null || instance.MeshIndex < 0
                || instance.MeshIndex >= scene.Meshes.Length || scene.Meshes[instance.MeshIndex]?.Vertices is null))
            throw new RenderContractException("RENDER_CPU_JOBS_CULL_INPUT");
        long vertices = 0;
        for (int i = 0; i < instances.Count; i++)
            if (!forceVisible[i]) vertices += scene.Meshes[instances[i].MeshIndex].Vertices.Length;
        var visible = new bool[instances.Count];
        cullingCalls++;
        long started = Stopwatch.GetTimestamp();
        try
        {
            ExecuteRanges(instances.Count, vertices, options.InstanceBatchSize, (start, count) =>
            {
                for (int i = start; i < start + count; i++)
                    visible[i] = forceVisible[i] || PreparedRenderWorld.IsVisible(scene, instances[i], 1e-5f);
            });
            cullingInstances += instances.Count;
            return visible;
        }
        finally { cullingTicks += Stopwatch.GetTimestamp() - started; }
    }

    private void ExecuteRanges(int length, long vertexWork, int batchSize, Action<int, int> execute)
    {
        if (scheduler is null || length == 0 || vertexWork < options.MinimumVertexCount)
        {
            inlineRuns++;
            try { execute(0, length); }
            catch { failedRuns++; throw; }
            return;
        }
        batchSize=Math.Max(batchSize,(int)(((long)length+JobGraph.MaximumJobs-2)/(JobGraph.MaximumJobs-1))); int batchCount = (length - 1) / batchSize + 1;
        if (batchCount + 1 > JobGraph.MaximumJobs)
            throw new RenderContractException("RENDER_CPU_JOBS_CAPACITY");
        var threads = new int[batchCount];
        var graph = new JobGraph();
        graph.AddParallelFor(length, batchSize, (start, count) =>
        {
            threads[start / batchSize] = Environment.CurrentManagedThreadId;
            execute(start, count);
        });
        parallelRuns++;
        jobBatches += batchCount;
        try { scheduler.Schedule(graph).Complete(); }
        catch (JobExecutionException error)
        {
            failedRuns++;
            // Complete drained all independent work. Keep the original ordinary contract diagnostic
            // instead of turning CPU preparation failure into GPU poison or a fabricated success.
            ExceptionDispatchInfo.Capture(error.InnerException!).Throw();
            throw;
        }
        finally
        {
            foreach (int thread in threads)
                if (thread != 0) workerThreadIds.Add(thread);
        }
    }

    internal RenderCpuJobObservation Inspect()
    {
        Own(allowClosed: true);
        return new(ownerThreadId, options.WorkerCount, closed, meshCopyCalls, copiedMeshes, copiedVertices,
            cullingCalls, cullingInstances, inlineRuns, parallelRuns, jobBatches, failedRuns, meshCopyTicks,
            cullingTicks, workerThreadIds.Order().ToArray());
    }

    private void Own(bool allowClosed = false)
    {
        if (Environment.CurrentManagedThreadId != ownerThreadId)
            throw new RenderContractException("RENDER_CPU_JOBS_OWNER_THREAD");
        if (closed && !allowClosed) throw new RenderContractException("RENDER_CPU_JOBS_CLOSED");
    }

    public void Dispose()
    {
        Own(allowClosed: true);
        if (closed) return;
        scheduler?.Dispose(); // Drains and joins the reusable workers before returning.
        closed = true;
    }
}
