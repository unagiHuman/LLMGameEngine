using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Built-in effect outputs that use one allocation in turn while frames go straight to a window.</summary>
/// <param name="Shared">False when every output has its own allocation, as in captures.</param>
/// <param name="Outputs">How many outputs take turns.</param>
/// <param name="Allocations">How many allocations they use.</param>
/// <param name="SavedBytes">Memory the sharing leaves unallocated.</param>
/// <param name="Reason">Why the outputs are shared, or why they are not.</param>
public sealed record SharedEffectBufferObservation(bool Shared, int Outputs, int Allocations, ulong SavedBytes, string Reason);

// A chain of full-screen effects needs two images at a time, but every effect kept its own (16 bytes per pixel).
// On Mac and iPhone, frames that only go to a window let the outputs take turns. Captures, tensor reads and color
// schedules look at outputs after the frame, so the first of them gives every output its own allocation again.
public sealed unsafe partial class ForwardRenderer
{
    private readonly Dictionary<string, List<string>> _sharedEffectWriters = new(StringComparer.Ordinal);
    private readonly List<List<string>> _sharedEffectGroups = [];
    private ulong _sharedEffectSavedBytes;
    private string _sharedEffectReason = "not-a-windowed-apple-chain";
    private bool SharesEffectBuffers => _sharedEffectGroups.Count != 0;

    public SharedEffectBufferObservation InspectSharedEffectBuffers()
    {
        Own();
        return new(SharesEffectBuffers, _sharedEffectGroups.Sum(g => g.Count), _sharedEffectGroups.Count, _sharedEffectSavedBytes, _sharedEffectReason);
    }

    private bool CanShareEffectBuffers()
    {
        if (!AppleHost.IsCurrent || !_gpuPresentation || _legacyOutputSharedCopy || _fullFrameValidation || IsDeferred || _neuralModel is not null ||
            _threeDirectMode is not null || _frameRecorder is not null || _transientBufferIds.Count != 0 || _computeReuseOrder.Count != 0 ||
            DevelopmentNonfiniteMarkers || _developmentDonor is not null || _pipelinePaths is not { AuthoredPost: null } paths) return false;
        // Anything else that can name an effect output, or keep one for a later frame, stays as it is.
        return paths.ColorPipeline is not { } plan || plan.Buffers.Count == 0 && plan.Histories.Count == 0 && plan.Images.Count == 0 &&
            plan.MaterialInputs.Count == 0 && plan.GeometryInputs.Count == 0 && _targetCopies.Count == 0 &&
            plan.Passes.All(p => p.Kind is "shader" or "bloom" or "tone" or "fxaa" or "copy");
    }

    private void ConfigureSharedEffectBuffers()
    {
        if (!CanShareEffectBuffers()) return;
        if (Environment.GetEnvironmentVariable("ENGINE_RENDER_SHARE_EFFECT_BUFFERS") == "0") { _sharedEffectReason = "switched-off"; return; }
        var graph = BuildPipelineGraph(gpuOnly: true);
        var lives = graph.Lifetimes.ToDictionary(l => l.ResourceId, StringComparer.Ordinal);
        var groups = new List<(ulong Bytes, int LastPass, List<string> Outputs)>();
        foreach (string id in _effectSteps.Select(s => s.Output).Append("scaled").Distinct(StringComparer.Ordinal)
            .Where(id => id != "packed" && _pipelineBuffers.ContainsKey(id) && lives.TryGetValue(id, out var life) && life.FirstPass >= 0)
            .OrderBy(id => lives[id].FirstPass))
        {
            var life = lives[id];
            ulong bytes = _pipelineBuffers[id].Bytes;
            // Strictly before: a pass never reads and writes one allocation.
            int found = groups.FindIndex(g => g.Bytes == bytes && g.LastPass < life.FirstPass);
            if (found < 0) groups.Add((bytes, life.LastPass, [id]));
            else { groups[found].Outputs.Add(id); groups[found] = groups[found] with { LastPass = life.LastPass }; }
        }
        foreach (var (bytes, _, outputs) in groups.Where(g => g.Outputs.Count > 1))
        {
            var shared = EffectBuffer(bytes);
            foreach (string id in outputs)
            {
                var own = _pipelineBuffers[id];
                _sharedEffectSavedBytes += own.Allocation;
                _pipelineBuffers[id] = shared;
                Free(own);
                string writer = graph.Passes[lives[id].FirstPass].Id;
                if (!_sharedEffectWriters.TryGetValue(writer, out var written)) _sharedEffectWriters.Add(writer, written = []);
                written.Add(id);
            }
            _sharedEffectSavedBytes -= shared.Allocation;
            _sharedEffectGroups.Add(outputs);
        }
        _sharedEffectReason = SharesEffectBuffers ? "windowed-frames" : "no-outputs-to-share";
    }

    private NativeBuffer EffectBuffer(ulong bytes) => Buffer(bytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit |
        BufferUsageFlags.TransferDstBit, BufferMemoryRole.GpuStorage, memoryKind: RenderMemoryKind.EngineTargets);

    /// <summary>The frame graph knows outputs, not allocations: finish every use of the previous output, also in earlier frames.</summary>
    private void RecordSharedEffectBarrier(string passId)
    {
        if (!SharesEffectBuffers || !_sharedEffectWriters.TryGetValue(passId, out var outputs)) return;
        const AccessFlags access = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit;
        foreach (string id in outputs)
        {
            var buffer = _pipelineBuffers[id];
            FiniteValidationBarrier(buffer, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit, access, access);
            var barrier = new GraphBarrier(passId, id, "shared-effect-prior-use", "shared-effect-overwrite", "buffer", "buffer",
                "all-commands", "all-commands", "memory-read-write", "memory-read-write");
            _executedBarriers.Add(new(barrier, 0, buffer.Handle.Handle, (uint)PipelineStageFlags.AllCommandsBit, (uint)PipelineStageFlags.AllCommandsBit,
                (uint)access, (uint)access, "vkCmdPipelineBarrier-shared-effect"));
        }
    }

    private void SeparateEffectBuffers(string reason)
    {
        if (!SharesEffectBuffers) return;
        while (_pendingGpuFrames.Count != 0) WaitForOldestGpuFrame("separate-effect-buffers");
        Wait();
        var separate = new Dictionary<string, NativeBuffer>(StringComparer.Ordinal);
        try
        {
            foreach (string id in _sharedEffectGroups.SelectMany(g => g.Skip(1))) separate.Add(id, EffectBuffer(_pipelineBuffers[id].Bytes));
        }
        catch { foreach (var buffer in separate.Values) Free(buffer); throw; }
        foreach (var (id, buffer) in separate) _pipelineBuffers[id] = buffer;
        _sharedEffectGroups.Clear(); _sharedEffectWriters.Clear(); _sharedEffectSavedBytes = 0; _sharedEffectReason = reason;
        RefreshSceneBufferDescriptors();
        if (_presentation is { Source: null } plan)
        {
            var pixels = _pipelineBuffers[plan.Input];
            var info = new DescriptorBufferInfo(pixels.Handle, 0, pixels.Bytes);
            foreach (var set in plan.Sets)
            {
                if (set.Handle == 0) continue;
                var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1,
                    DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &info };
                _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
            }
        }
    }

    /// <summary>The outputs of a windowed frame are gone when it ends. Say so instead of returning a later effect's pixels.</summary>
    private void RequireEffectOutputs()
    {
        if (!SharesEffectBuffers || !_pipelineFrameAvailable) return;
        SeparateEffectBuffers("output-requested");
        _pipelineFrameAvailable = false;
        throw new RenderContractException("PIPELINE_OUTPUT_NOT_KEPT",
            "Frames drawn to a window reuse the memory of their effect outputs on this device. Every output is kept from now on: draw one more frame and ask again.");
    }
}
