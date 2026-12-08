using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A capture generation's actual native owner. Retained resources are live, never a teardown receipt.</summary>
public sealed record DynamicProbeCaptureLifetime(Guid ContextId, long RendererGeneration, string DeviceGeneration,
    bool Reused, bool Retained, ForwardNativeResources Resources);
/// <summary>One unique disposed capture renderer; the bounded ledger never repeats a generation.</summary>
public sealed record DynamicProbeCaptureRetirement(long RendererGeneration, string DeviceGeneration, string Reason,
    ForwardNativeResources Resources, bool DeviceDestroyed, int? DeviceWaitIdleResult);
public sealed record DynamicProbeCaptureContextObservation(Guid ContextId, bool Retained, bool Busy, bool Closing,
    long CreatedRenderers, long ReusedGenerations, long Reinitializations, ForwardNativeResources? Resources,
    DynamicProbeCaptureRetirement[] Retirements, int DroppedRetirements, string? Code);

/// <summary>
/// Opt-in capture-only native owner. The device survives successful compatible generations while each background
/// generation releases the global worker lane. No shared GPU producer or partial Cube is exposed.
/// Dispose is nonblocking; Completion includes retained-device teardown. A scheduler takes exclusive ownership
/// of a supplied context. Standalone background updates borrow it and the caller must close it.
/// </summary>
public sealed class DynamicProbeCaptureContext : IDisposable
{
    public const int MaximumRetirementReceipts = 16;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly object gate = new();
    private readonly RenderBackgroundOptions options;
    private readonly CancellationTokenSource cancellation = new();
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Queue<DynamicProbeCaptureRetirement> retirements = new();
    private readonly Guid id = Guid.NewGuid();
    private ForwardRenderer.IdleTransfer? idle;
    // A failed teardown keeps its actual owner reachable and observable; it is never converted into an empty receipt.
    private ForwardRenderer? failedOwner;
    private object? schedulerOwner;
    private bool busy, closing, cleanupStarted;
    private string? key, code;
    private StaticDiffuseProbeCaptureOptions? recipe;
    private StaticSpecularProbeCaptureOptions? specular;
    private long generations, reused, reinitializations;
    private int dropped;
    private DynamicProbeCaptureContextObservation observation;
    public Task Completion => completion.Task;

    public DynamicProbeCaptureContext(RenderBackgroundOptions? options = null)
    {
        this.options = options ?? new(); this.options.Validate();
        observation = new(id, false, false, false, 0, 0, 0, null, [], 0, null);
    }
    public DynamicProbeCaptureContextObservation Inspect() => Volatile.Read(ref observation);
    internal CancellationToken RequireAvailable(object? authority)
    {
        Own(); lock (gate)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            if (failedOwner is not null) throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_TEARDOWN_INCOMPLETE");
            if (schedulerOwner is not null && !ReferenceEquals(schedulerOwner, authority))
                throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_CONTEXT_OWNED");
            if (busy) throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_CONTEXT_BUSY");
            return cancellation.Token;
        }
    }
    internal void AttachScheduler(object authority)
    {
        Own(); lock (gate)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            if (failedOwner is not null) throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_TEARDOWN_INCOMPLETE");
            if (busy || schedulerOwner is not null) throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_CONTEXT_OWNED");
            schedulerOwner = authority;
        }
    }
    internal sealed record Lease(ForwardRenderer Renderer, long Generation, string DeviceGeneration, bool Reused);
    internal Lease Acquire(DynamicProbeUpdatePreparation prepared, object? authority)
    {
        ForwardRenderer.IdleTransfer? transfer; long generation;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            if (failedOwner is not null) throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_TEARDOWN_INCOMPLETE");
            if (schedulerOwner is not null && !ReferenceEquals(schedulerOwner, authority))
                throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_CONTEXT_OWNED");
            if (busy) throw new RenderContractException("DYNAMIC_PROBE_CAPTURE_CONTEXT_BUSY");
            busy = true; transfer = idle; idle = null; generation = generations; Publish(observation.Resources);
        }
        ForwardRenderer? renderer = null;
        try
        {
            // Once removed from the context, even a just-canceled idle ticket must be adopted and retired by this worker.
            if (transfer is not null) { renderer = transfer.Renderer; renderer.AdoptIdle(transfer); }
            cancellation.Token.ThrowIfCancellationRequested();
            string nextKey = CompatibilityKey(prepared.Input);
            if (renderer is not null)
            {
                bool compatible = key == nextKey && recipe == prepared.Options && specular == prepared.Specular && !renderer.Resources().Poisoned;
                if (!compatible)
                { Retire(renderer, generation, "capture-dependency-change"); renderer = null; lock (gate) reinitializations++; }
            }
            cancellation.Token.ThrowIfCancellationRequested();
            bool didReuse = renderer is not null;
            if (renderer is null)
            {
                renderer = options.Create(prepared.Input.Package);
                lock (gate) { generation = ++generations; key = nextKey; recipe = prepared.Options; specular = prepared.Specular; }
            }
            else lock (gate) reused++;
            cancellation.Token.ThrowIfCancellationRequested();
            string device = renderer.DevelopmentObservation().DeviceGeneration.ToString();
            lock (gate) { code = null; Publish(renderer.Resources()); }
            return new(renderer, generation, device, didReuse);
        }
        catch
        {
            try { if (renderer is not null) Retire(renderer, generation, "capture-setup-failed"); }
            finally { lock (gate) { busy = false; key = null; recipe = null; specular = null; Publish(null); FinishIfClosing(); } }
            throw;
        }
    }
    internal DynamicProbeCaptureLifetime Release(Lease lease, bool successful)
    {
        var renderer = lease.Renderer; ForwardNativeResources resources; bool retained = false, released = false;
        try
        {
            bool keep;
            lock (gate) keep = successful && !closing && !renderer.Resources().Poisoned;
            if (keep)
            {
                renderer.ClearResidentProbeCapture();
                var transfer = renderer.DetachIdle(); resources = renderer.Resources();
                lock (gate)
                {
                    // Dispose may have arrived during the fence/ownership checks.
                    if (!closing) { idle = transfer; retained = true; busy = false; released = true; Publish(resources); }
                }
                if (!retained) { renderer.AdoptIdle(transfer); Retire(renderer, lease.Generation, "context-closed"); resources = renderer.Resources(); }
            }
            else { Retire(renderer, lease.Generation, successful ? "context-closed" : "capture-failed"); resources = renderer.Resources(); }
            return new(id, lease.Generation, lease.DeviceGeneration, lease.Reused, retained, resources);
        }
        catch (Exception error)
        {
            // An unsafe / poisoned generation must not become a reusable idle ticket.
            try { Retire(renderer, lease.Generation, "capture-release-failed"); }
            catch (Exception teardown) { lock (gate) code = "DYNAMIC_PROBE_CAPTURE_TEARDOWN: " + teardown.GetType().Name; }
            lock (gate) code ??= error is RenderContractException contract ? contract.Code : error.GetType().Name;
            throw;
        }
        finally
        {
            if (!released) lock (gate)
            {
                busy = false;
                if (!retained) { key = null; recipe = null; specular = null; }
                Publish(retained ? renderer.Resources() : null); FinishIfClosing();
            }
        }
    }
    internal DynamicProbeCaptureLifetime? InvalidateIdle(long generation, string reason)
    {
        ForwardRenderer.IdleTransfer? transfer;
        lock (gate)
        {
            if (busy || generation != generations || idle is null) return null;
            transfer = idle; idle = null; busy = true; Publish(observation.Resources);
        }
        try
        {
            transfer.Renderer.AdoptIdle(transfer); Retire(transfer.Renderer, generation, reason);
            return new(id, generation, transfer.Renderer.DevelopmentObservation().DeviceGeneration.ToString(), false, false, transfer.Renderer.Resources());
        }
        finally
        {
            lock (gate) { busy = false; key = null; recipe = null; specular = null; Publish(null); FinishIfClosing(); }
        }
    }
    private void Retire(ForwardRenderer renderer, long generation, string reason)
    {
        try { renderer.Dispose(); }
        catch (Exception error) { lock (gate) code = "DYNAMIC_PROBE_CAPTURE_TEARDOWN: " + error.GetType().Name; throw; }
        finally
        {
            var native = renderer.Resources(); var diagnostic = renderer.DevelopmentObservation();
            lock (gate)
            {
                // Release failure can revisit the same disposed owner. It is one retirement, not another capture.
                if (!retirements.Any(r => r.RendererGeneration == generation))
                {
                    if (retirements.Count == MaximumRetirementReceipts) { retirements.Dequeue(); dropped++; }
                    retirements.Enqueue(new(generation, diagnostic.DeviceGeneration.ToString(), reason, native,
                        diagnostic.DeviceDestroyed, diagnostic.DeviceWaitIdleResult));
                }
                if (native.Live != 0 || native.AllocationBytes != 0 || !diagnostic.DeviceDestroyed)
                { failedOwner = renderer; code = "DYNAMIC_PROBE_CAPTURE_TEARDOWN_INCOMPLETE"; }
            }
        }
    }
    public void Dispose()
    {
        Own(); ForwardRenderer.IdleTransfer? transfer;
        lock (gate)
        {
            if (closing) return;
            closing = true; schedulerOwner = null; cancellation.Cancel(); Publish(observation.Resources);
            if (busy) return;
            transfer = idle; idle = null;
            if (transfer is null) { FinishIfClosing(); return; }
            busy = true; cleanupStarted = true; Publish(observation.Resources);
        }
        try { options.Start(() => Cleanup(transfer), "Engine Probe Capture Teardown"); }
        catch (Exception error)
        {
            // Thread creation failure does not revoke the detached owner or claim that native cleanup succeeded.
            lock (gate) { idle = transfer; busy = false; code = "DYNAMIC_PROBE_CAPTURE_CLOSE_START: " + error.GetType().Name; Publish(transfer.Renderer.Resources()); }
            completion.TrySetException(error);
        }
    }
    private void Cleanup(ForwardRenderer.IdleTransfer transfer)
    {
        RenderBackgroundLane? lane = null;
        try
        {
            // A candidate may still own the one lane. Close waits off the author thread without claiming another device.
            while (lane is null)
            {
                try { lane = RenderBackgroundLane.Acquire(); }
                catch (RenderContractException error) when (error.Code == "RENDER_BACKGROUND_BUSY") { Thread.Sleep(1); }
            }
            transfer.Renderer.AdoptIdle(transfer); Retire(transfer.Renderer, generations, "context-closed");
        }
        catch (Exception error)
        {
            lock (gate) { failedOwner = transfer.Renderer; code = "DYNAMIC_PROBE_CAPTURE_TEARDOWN: " + error.GetType().Name; Publish(transfer.Renderer.Resources()); }
            completion.TrySetException(error);
        }
        finally
        {
            lane?.Dispose();
            lock (gate) { busy = false; key = null; recipe = null; specular = null; Publish(null); FinishIfClosing(); }
        }
    }
    private void FinishIfClosing()
    {
        if (!closing || busy || idle is not null) return;
        if (!cleanupStarted) cleanupStarted = true;
        cancellation.Dispose();
        if (failedOwner is not null || code is "DYNAMIC_PROBE_CAPTURE_TEARDOWN_INCOMPLETE" || code?.StartsWith("DYNAMIC_PROBE_CAPTURE_TEARDOWN:", StringComparison.Ordinal) == true)
            completion.TrySetException(new RenderContractException(code ?? "DYNAMIC_PROBE_CAPTURE_TEARDOWN_INCOMPLETE"));
        else completion.TrySetResult();
    }
    private void Publish(ForwardNativeResources? resources)
        => Volatile.Write(ref observation, new(id, idle is not null, busy, closing, generations, reused, reinitializations,
            resources ?? failedOwner?.Resources(), retirements.ToArray(), dropped, code));
    private void Own() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }

    // Geometry/resource dependencies are compared once per frozen generation, never per displayed frame.
    // Uniform/material scalars, Lighting values, World pose and instance enablement are draw inputs and are deliberately omitted.
    private static string CompatibilityKey(StaticProbeCaptureInput input)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Integer(int value) { Span<int> data = stackalloc int[1]; data[0] = value; hash.AppendData(MemoryMarshal.AsBytes(data)); }
        void Text(string value) { Integer(value.Length); hash.AppendData(MemoryMarshal.AsBytes(value.AsSpan())); }
        Text("capture-resident-dependencies-v1"); Text(input.Package.PayloadSha256);
        var binding = input.Source.Binding;
        Text(binding.RunId); Text(binding.BuildHash); Text(binding.AssetHash); Integer(unchecked((int)binding.SimEpoch)); Integer(unchecked((int)binding.RenderEpoch));
        Text(input.Source.Profile);
        var scene = input.Source.Scene; Integer(scene.Meshes.Length);
        foreach (var mesh in scene.Meshes.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            Text(mesh.Id); Text(mesh.AssetSha256); Integer(mesh.Vertices.Length); hash.AppendData(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));
            Integer(mesh.Indices.Length); hash.AppendData(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));
        }
        Integer(scene.Materials.Length);
        foreach (var material in scene.Materials.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            Text(material.Id); Text(material.BaseTexture?.ContentSha256 ?? "");
            // The fallback one-pixel texture is an image dependency, distinct from the linear material factor.
            if (material.BaseTexture is null) hash.AppendData(material.BaseColorSrgbRgba);
            var program = input.Package.MaterialPrograms?.Resolve(material);
            Text(program?.ProgramId ?? "");
            if (program is null) continue;
            Integer(program.Textures.Count); foreach (var pair in program.Textures.OrderBy(p => p.Key, StringComparer.Ordinal)) { Text(pair.Key); Text(pair.Value.ContentSha256); }
            Integer(program.Cubes.Count); foreach (var pair in program.Cubes.OrderBy(p => p.Key, StringComparer.Ordinal)) { Text(pair.Key); Text(pair.Value.ContentSha256); }
            Integer(program.Shadows.Count); foreach (var pair in program.Shadows.OrderBy(p => p.Key, StringComparer.Ordinal)) { Text(pair.Key); Text(pair.Value.ContentSha256); }
        }
        Text(input.Shadow?.ContentSha256 ?? "");
        if (input.Shadow is not null)
        {
            var selection = scene.DirectionalShadowSelectionCamera ?? scene.Camera;
            Text(StaticDiffuseProbeBakeJob.SelectionHash(selection)); Integer(selection.Orthographic ? 1 : 0);
            Span<System.Numerics.Matrix4x4> projection = stackalloc System.Numerics.Matrix4x4[1]; projection[0] = selection.ViewProjection;
            hash.AppendData(MemoryMarshal.AsBytes(projection));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

public sealed unsafe partial class ForwardRenderer
{
    // Capture-only idle reset: ordinary development Reload keeps its strict previous-frame contract.
    // Native resources remain owned and all input validation / finite GPU scans run again next generation.
    internal void ClearResidentProbeCapture()
    {
        RequireIdleTransfer();
        _developmentInput = null; _developmentFrame = null; _preparedPreview = null;
        _developmentEpoch = 0; _developmentManifest = "";
        _pipelineDevelopmentCapture = null; _pipelineRetainedInput = null; _pipelineDevelopmentNeedsDiagnostics = false;
        _pipelineFrameAvailable = false; _pipelineDepth = []; _pipelineIds = []; _pipelineShadow = [];
        _pipelineInstanceSelection = null;
        _pipelineInstances.Clear(); _pipelineUsedIds.Clear();
    }
}
