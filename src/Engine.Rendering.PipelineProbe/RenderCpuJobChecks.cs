using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderCpuJobsApiRun()
    {
        var report = new PipelineReport { GpuStatus = "not-requested", Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT" };
        try
        {
            RenderCpuJobOptionsChecks();
            RenderCpuJobPrivateOutputChecks();
            RenderCpuJobBuilderOwnershipChecks();
            RenderCpuJobFailureAndOwnerChecks();
            RenderCpuJobRuntimeDrainChecks();
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        report.Checks = Checks.ToArray();
        Console.WriteLine(JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        return report.Status == "passed" ? 0 : 1;
    }

    private static void CpuJobsReject(string name, string code, Action action)
    {
        try { action(); }
        catch (RenderContractException error) when (error.Code == code) { Check(name, true, code); return; }
        throw new RenderContractException("VERIFY_" + name);
    }

    private static void RenderCpuJobOptionsChecks()
    {
        var options = new RenderCpuJobOptions();
        Check("cpu-jobs-default-inline", options.WorkerCount == 0 && options.MinimumVertexCount == 8192 && options.InstanceBatchSize == 8,
            "Existing inline execution remains the default.");
        CpuJobsReject("cpu-jobs-negative-workers", "RENDER_CPU_JOBS_OPTIONS", () => _ = new RenderCpuJobOptions(-1));
        CpuJobsReject("cpu-jobs-excess-workers", "RENDER_CPU_JOBS_OPTIONS", () => _ = new RenderCpuJobOptions(33));
        CpuJobsReject("cpu-jobs-negative-threshold", "RENDER_CPU_JOBS_OPTIONS", () => _ = new RenderCpuJobOptions(1, -1));
        CpuJobsReject("cpu-jobs-empty-batch", "RENDER_CPU_JOBS_OPTIONS", () => _ = new RenderCpuJobOptions(1, 0, 0));
    }

    private static ForwardScene CpuJobScene()
    {
        var source = Input(Hash("cpu-jobs-private-input"u8)).Scene;
        return source with
        {
            Meshes = [ForwardGeometry.Quad("cpu-left"), ForwardGeometry.Quad("cpu-right")],
            Instances = [new(1, 0, 0, Matrix4x4.Identity, true, "cpu-visible"),
                new(2, 1, 0, Matrix4x4.CreateTranslation(4, 0, 0), true, "cpu-culled"),
                new(3, 0, 0, Matrix4x4.CreateTranslation(4, 0, 0), true, "cpu-forced")],
            Camera = ForwardCamera.Patch
        };
    }

    private static byte[] CpuJobVertexBytes(ForwardMesh mesh) => MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()).ToArray();

    private static void RenderCpuJobPrivateOutputChecks()
    {
        var scene = CpuJobScene();
        var beforeVertices = scene.Meshes.Select(CpuJobVertexBytes).ToArray();
        var beforeIndices = scene.Meshes.Select(mesh => mesh.Indices.ToArray()).ToArray();
        bool[] force = [false, false, true];
        bool[] expected = [true, false, true];
        foreach (int workers in new[] { 0, 1, 2 })
        {
            using var service = new RenderCpuJobService(new(workers, 0, 1));
            var copies = service.CopyFrames(scene.Meshes);
            var visible = service.Cull(scene, scene.Instances, force);
            Check($"cpu-jobs-{workers}-ordered-output", visible.SequenceEqual(expected) && copies.Length == scene.Meshes.Length
                && copies.Select(mesh => mesh.Id).SequenceEqual(scene.Meshes.Select(mesh => mesh.Id)),
                "Fixed index ranges preserve mesh order, culling result and generated-geometry force visibility.");
            Check($"cpu-jobs-{workers}-copy-bytes", copies.Select((mesh, i) => CpuJobVertexBytes(mesh).AsSpan().SequenceEqual(beforeVertices[i])
                && mesh.Indices.SequenceEqual(beforeIndices[i])).All(equal => equal), "Sequential/worker1/worker2 preserve exact vertex and index bytes.");
            var vertex = copies[0].Vertices[0]; vertex.Position.X = float.NaN; copies[0].Vertices[0] = vertex;
            copies[0].Indices[0] = uint.MaxValue;
            visible[0] = false;
            Check($"cpu-jobs-{workers}-private-input", scene.Meshes.Select((mesh, i) => CpuJobVertexBytes(mesh).AsSpan().SequenceEqual(beforeVertices[i])
                && mesh.Indices.SequenceEqual(beforeIndices[i])).All(equal => equal) && force.SequenceEqual(new[] { false, false, true })
                && !ReferenceEquals(copies[0].Vertices, scene.Meshes[0].Vertices) && !ReferenceEquals(copies[0].Indices, scene.Meshes[0].Indices),
                "Prepared output arrays cannot mutate the source frame or force flags.");
            var observation = service.Inspect();
            Check($"cpu-jobs-{workers}-owner-observation", observation.OwnerThreadId == Environment.CurrentManagedThreadId
                && observation.WorkerCount == workers && observation.CopiedMeshes == 2 && observation.CullingInstances == 3
                && (workers == 0 ? observation.ParallelRuns == 0 && observation.InlineRuns == 2
                    : observation.ParallelRuns == 2 && observation.WorkerThreadIds.Length >= 1
                        && observation.WorkerThreadIds.All(id => id != observation.OwnerThreadId)),
                "Workers perform CPU ranges; owner publishes counters and completed outputs after join.");
            service.Dispose();
            Check($"cpu-jobs-{workers}-closed-observation", service.Inspect().Closed, "Dispose drains and joins workers; closed ownership remains inspectable.");
            CpuJobsReject($"cpu-jobs-{workers}-closed-reject", "RENDER_CPU_JOBS_CLOSED", () => service.CopyFrames(scene.Meshes));
        }
        using var threshold = new RenderCpuJobService(new(2, int.MaxValue, 1));
        threshold.CopyFrames(scene.Meshes); threshold.Cull(scene, scene.Instances, force);
        Check("cpu-jobs-small-input-inline", threshold.Inspect().InlineRuns == 2 && threshold.Inspect().ParallelRuns == 0,
            "Small input stays inline under the constructor-fixed vertex-work threshold.");
        using var separateBatches = new RenderCpuJobService(new(2, 0, 8));
        separateBatches.CopyFrames(scene.Meshes);
        Check("cpu-jobs-one-mesh-per-batch", separateBatches.Inspect().JobBatches == scene.Meshes.Length,
            "Copy work uses one independent mesh per batch even when InstanceBatchSize is eight.");
        separateBatches.Cull(scene, scene.Instances, force);
        Check("cpu-jobs-instance-batch-policy", separateBatches.Inspect().JobBatches == scene.Meshes.Length + 1,
            "Culling continues to use the explicit fixed instance batch, with its join counted separately from work batches.");
    }

    private static bool CpuJobFrameMeshEquals(RenderSceneFrame frame, byte[] vertices, uint[] indices)
    {
        var mesh = frame.ToForwardFrameInput().Scene.Meshes[0];
        return CpuJobVertexBytes(mesh).AsSpan().SequenceEqual(vertices) && mesh.Indices.SequenceEqual(indices);
    }

    private static void RenderCpuJobBuilderOwnershipChecks()
    {
        var binding = Input(Hash("cpu-jobs-builder-ownership"u8)).Binding;
        var builder = new RenderSceneBuilder();
        var registered = ForwardGeometry.Quad("shared-private-mesh");
        byte[] originalVertices = CpuJobVertexBytes(registered);
        uint[] originalIndices = registered.Indices.ToArray();
        var geometry = builder.CreateGeometry(registered);
        var material = builder.CreateOpaqueMaterial("owned-material", Vector4.One);
        var camera = builder.CreateCamera("owned-camera", ForwardCamera.Patch);
        builder.CreateInstance("owned-instance", geometry, material, Matrix4x4.Identity, 1);
        var original = builder.BuildFrame(binding, camera);
        registered.Vertices[0].Position.X = float.NaN;
        registered.Indices[0] = uint.MaxValue;
        Check("cpu-jobs-builder-registration-owned", CpuJobFrameMeshEquals(original, originalVertices, originalIndices)
            && CpuJobFrameMeshEquals(builder.BuildFrame(binding, camera), originalVertices, originalIndices),
            "Caller registration arrays cannot mutate the immutable current or previously built frame.");
        var exported = original.ToForwardFrameInput();
        exported.Scene.Meshes[0].Vertices[0].Position.Y = float.NaN;
        exported.Scene.Meshes[0].Indices[0] = uint.MaxValue;
        exported.Scene.Meshes[0] = ForwardGeometry.Quad("public-export-replacement");
        Check("cpu-jobs-builder-export-owned", CpuJobFrameMeshEquals(original, originalVertices, originalIndices)
            && CpuJobFrameMeshEquals(builder.BuildFrame(binding, camera), originalVertices, originalIndices),
            "Public export arrays and entries are copies; edits cannot reach private shared meshes.");
        var replacement = ForwardGeometry.Quad("shared-private-mesh", .5f);
        byte[] replacementVertices = CpuJobVertexBytes(replacement);
        uint[] replacementIndices = replacement.Indices.ToArray();
        builder.SetGeometry(geometry, replacement);
        var current = builder.BuildFrame(binding, camera);
        replacement.Vertices[0].Position.Z = float.NaN;
        replacement.Indices[0] = uint.MaxValue;
        Check("cpu-jobs-builder-replace-old-frame", CpuJobFrameMeshEquals(original, originalVertices, originalIndices)
            && CpuJobFrameMeshEquals(current, replacementVertices, replacementIndices)
            && CpuJobFrameMeshEquals(builder.BuildFrame(binding, camera), replacementVertices, replacementIndices),
            "Successful SetGeometry installs a private replacement; old frames retain their previous mesh incarnation.");
        long revision = builder.Revision;
        var rejectedGeometry = ForwardGeometry.Quad("shared-private-mesh", .75f);
        var rejected = builder.TryEdit(revision, edits =>
        {
            edits.SetGeometry(geometry, rejectedGeometry);
            throw new RenderContractException("CPU_JOBS_EXPECTED_EDIT_REJECT");
        });
        rejectedGeometry.Vertices[0].Position.Z = float.NaN;
        rejectedGeometry.Indices[0] = uint.MaxValue;
        Check("cpu-jobs-builder-failed-edit-retains", !rejected.Applied && builder.Revision == revision
            && rejected.Diagnostics.Single().Code == "CPU_JOBS_EXPECTED_EDIT_REJECT"
            && CpuJobFrameMeshEquals(original, originalVertices, originalIndices)
            && CpuJobFrameMeshEquals(current, replacementVertices, replacementIndices)
            && CpuJobFrameMeshEquals(builder.BuildFrame(binding, camera), replacementVertices, replacementIndices),
            "Failed staging geometry and its caller arrays cannot replace or modify accepted mesh generations.");
    }

    private static void RenderCpuJobFailureAndOwnerChecks()
    {
        var scene = CpuJobScene();
        using var service = new RenderCpuJobService(new(2, 0, 1));
        var invalid = scene.Instances.ToArray();
        var badTransform = Matrix4x4.Identity; badTransform.M11 = float.NaN;
        invalid[0] = invalid[0] with { World = badTransform };
        CpuJobsReject("cpu-jobs-original-contract", "EXTRACTION_NONFINITE", () => service.Cull(scene, invalid, [false, false, true]));
        Check("cpu-jobs-after-failed-graph", service.Cull(scene, scene.Instances, [false, false, true]).SequenceEqual(new[] { true, false, true })
            && service.Inspect().FailedRuns == 1, "Failure drains private CPU work, preserves the original diagnostic and permits the next graph.");
        string? foreignError = null;
        var other = new Thread(() =>
        {
            try { service.Inspect(); }
            catch (RenderContractException error) { foreignError = error.Code; }
        });
        other.Start();
        if (!other.Join(TimeSpan.FromSeconds(10))) throw new TimeoutException("VERIFY_CPU_JOBS_OWNER_TIMEOUT");
        Check("cpu-jobs-owner-thread-required", foreignError == "RENDER_CPU_JOBS_OWNER_THREAD", "The public host must route service access through its owner.");
        CpuJobsReject("cpu-jobs-cull-shape", "RENDER_CPU_JOBS_CULL_INPUT", () => service.Cull(scene, scene.Instances, []));
        using var bounded = new RenderCpuJobService(new(2, 0, 1));
        var tooManyBatches = Enumerable.Range(0, 1024).Select(i => scene.Instances[0] with { ObjectId = (uint)i + 1 }).ToArray();
        CpuJobsReject("cpu-jobs-graph-capacity", "RENDER_CPU_JOBS_CAPACITY", () => bounded.Cull(scene, tooManyBatches, new bool[1024]));
        Check("cpu-jobs-capacity-before-admission", bounded.Inspect().ParallelRuns == 0,
            "Fixed batches plus join exceeding 1024 nodes are rejected before any worker callback is admitted.");
    }

    private static void RenderCpuJobRuntimeDrainChecks()
    {
        using var scheduler = new JobScheduler(2);
        var graph = new JobGraph();
        var original = new RenderContractException("CPU_JOBS_ORIGINAL_FAILURE");
        int independentFinished = 0, descendantRan = 0;
        var failed = graph.Add(() => throw original);
        graph.Add(() => Interlocked.Increment(ref independentFinished));
        graph.Add(() => descendantRan++, failed);
        JobExecutionException? observed = null;
        try { scheduler.Schedule(graph).Complete(); }
        catch (JobExecutionException error) { observed = error; }
        Check("cpu-jobs-runtime-failure-drain", observed is { JobIndex: 0 } && ReferenceEquals(observed.InnerException, original)
            && independentFinished == 1 && descendantRan == 0, "Independent work completes; failed dependencies skip descendants without rewriting the original exception.");
        var resumed = new JobGraph(); int result = 0; resumed.Add(() => result = 42);
        scheduler.Schedule(resumed).Complete();
        Check("cpu-jobs-runtime-next-graph", result == 42, "The unchanged shared JobScheduler is reusable after a failed graph.");
        using var started = new CountdownEvent(2);
        using var release = new ManualResetEventSlim();
        var workers = new Thread?[2];
        var parallel = new JobGraph();
        for (int i = 0; i < 2; i++)
        {
            int index = i;
            parallel.Add(() =>
            {
                workers[index] = Thread.CurrentThread; started.Signal();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("VERIFY_CPU_JOBS_WORKER_TIMEOUT");
            });
        }
        var running = scheduler.Schedule(parallel);
        try
        {
            if (!started.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("VERIFY_CPU_JOBS_OVERLAP_TIMEOUT");
            Check("cpu-jobs-runtime-real-overlap", workers.All(worker => worker is not null && worker.ManagedThreadId != Environment.CurrentManagedThreadId)
                && workers[0]!.ManagedThreadId != workers[1]!.ManagedThreadId, "Two callbacks are simultaneously blocked on two dedicated CPU workers.");
        }
        finally { release.Set(); }
        running.Complete(); scheduler.Dispose();
        Check("cpu-jobs-runtime-worker-join", workers.All(worker => worker is not null && !worker.IsAlive), "Dispose returns after the actual reusable worker threads have exited.");
    }
}
