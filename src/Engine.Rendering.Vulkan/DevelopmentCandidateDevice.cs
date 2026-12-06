using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // One window owner submits to this queue. Commands and descriptors belong to each candidate.
    private sealed class DevelopmentDevice(SystemVulkanContext context, Vk api, Instance instance, Device device)
    {
        private int owners = 1;
        public void Retain() => owners++;
        public bool Release()
        {
            if (--owners != 0) return false;
            api.DestroyDevice(device, null);
            api.DestroyInstance(instance, null);
            api.Dispose();
            context.Dispose();
            return true;
        }
    }

    private DevelopmentDevice? _developmentDevice;
    private ForwardRenderer? _developmentDonor;
    private bool _developmentTrialPending;
    private readonly bool _borrowsDevelopmentContext;
    private readonly HashSet<NativeBuffer> _developmentBorrowedBuffers = [];
    private readonly HashSet<NativeImage> _developmentBorrowedImages = [];
    // Retiring material descriptors can still reference an image whose native
    // ownership moved to the accepted candidate. Those descriptors own no image.
    private readonly HashSet<NativeBuffer> _developmentTransferredBuffers = [];
    private readonly HashSet<NativeImage> _developmentTransferredImages = [];
#if SHADER_DEVELOPMENT_WORKER
    private readonly HashSet<string> _developmentBorrowedColorPipelines = new(StringComparer.Ordinal);
    private int _developmentReusedColorPipelines;
    private readonly Dictionary<NativeImage, (string Hash, Format Format)> _developmentSampledImages = [];
    private int _developmentReusedMeshes, _developmentReusedTextures;
    private string[] _developmentInheritedHistories = [], _developmentResetHistories = [];

    /// <summary>Describe immutable asset and History reuse for the current candidate frame.</summary>
    public DevelopmentCandidateReuse InspectDevelopmentCandidateReuse() => new(_developmentDevice is not null,
        _developmentReusedMeshes, _developmentReusedTextures, _developmentReusedColorPipelines, _developmentInheritedHistories.ToArray(), _developmentResetHistories.ToArray());

#endif

    private void BorrowDevelopmentDevice(ForwardRenderer donor)
    {
        donor.Own();
        if (!OperatingSystem.IsWindows() || !_gpuPresentation || !donor._gpuPresentation ||
            (!_resizeCandidate && _pipelineSettings != donor._pipelineSettings) || IsDeferred || donor.IsDeferred ||
            _usesMotion != donor._usesMotion || _usesSurfaceData != donor._usesSurfaceData ||
            _requestedPhysicalDeviceIndex != donor._requestedPhysicalDeviceIndex ||
            donor._developmentTrialPending || (_resizeCandidate ? donor.HasPendingGpuFrames : donor.HasLocalSlots || donor._gpuFrames.Count != 0))
            throw new RenderContractException(_resizeCandidate ? "GPU_PRESENT_RESIZE_DEVICE_PROFILE" : "SHADER_DEV_SHARED_DEVICE_PROFILE");

        donor.Wait();
        var lease = donor._developmentDevice ??= new(donor._context, donor._vk, donor._instance, donor._device);
        lease.Retain();
        _developmentDevice = lease;
        _developmentDonor = donor;
        donor._developmentTrialPending = true;
        _instance = donor._instance;
        _physical = donor._physical;
        _device = donor._device;
        _queue = donor._queue;
        _memoryBudgetSupported = donor._memoryBudgetSupported;
        _memoryDeviceKey = donor._memoryDeviceKey;
        _deviceLimits = donor._deviceLimits;
        _depthFormat = donor._depthFormat;
        _mainDepthFormat = donor._mainDepthFormat;
        _timestampBits = donor._timestampBits;
        _timestampPeriod = donor._timestampPeriod;
        _subPixelPrecisionBits = donor._subPixelPrecisionBits;
        _gpuSharingSupported = donor._gpuSharingSupported;
        _independentBlendEnabled = donor._independentBlendEnabled;
        _hdrBlendSupported = donor._hdrBlendSupported;
        _wireframeSupported = donor._wireframeSupported;
        _blockCompressionEnabled = donor._blockCompressionEnabled;
        _gpuFrameCalibrated = donor._gpuFrameCalibrated;
        _pipelineStatsEnabled = donor._pipelineStatsEnabled;
        _pipelineStatsUnavailable = donor._pipelineStatsUnavailable;
        _gpuProfilePreciseCoverage = donor._gpuProfilePreciseCoverage;
#if SHADER_DEVELOPMENT_WORKER
        _windowProfileStatisticsSupported = donor._windowProfileStatisticsSupported;
#endif
        _shadowStatisticsSupported = donor._shadowStatisticsSupported;
        _colorStatisticsSupported = donor._colorStatisticsSupported;
        _gpuWorkStatisticsSupported = donor._gpuWorkStatisticsSupported;
        DeviceInfo = donor.DeviceInfo;
        Capabilities = donor.Capabilities;
        // Account for the reference to the device and instance on each renderer.
        Created();
        Created();
    }

#if SHADER_DEVELOPMENT_WORKER
    private MeshTarget? BorrowDevelopmentMesh(ForwardMesh mesh, ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> indices)
    {
        if (_developmentDonor is not { } donor || RequiresMutableMesh(mesh) || mesh.HasVertexStreams ||
            !donor._meshes.TryGetValue(mesh.Id, out var existing) || existing.MutableGeometry ||
            existing.VertexStreams is not null || existing.Placement == MeshMemoryPlacement.HostMapped ||
            !vertices.SequenceEqual(existing.VertexBytes) || !indices.SequenceEqual(existing.IndexBytes) ||
            !MemoryMarshal.AsBytes(mesh.TangentData).SequenceEqual(existing.TangentBytes))
            return null;

        var target = existing.CopyReceipt();
        target.OwnedSource = null;
        target.LocalShadowGeometry = null;
        target.LocalShadowBounds = null;
        _developmentBorrowedBuffers.Add(target.Vertices);
        _developmentBorrowedBuffers.Add(target.Indices);
        if (target.Tangents is not null) _developmentBorrowedBuffers.Add(target.Tangents);
        _developmentReusedMeshes++;
        return target;
    }

    private NativeImage? BorrowDevelopmentTexture(Texture2DAsset texture, Format format)
    {
        if (_developmentDonor is not { } donor) return null;
        foreach (var (image, key) in donor._developmentSampledImages)
        {
            if (key.Hash != texture.ContentSha256 || key.Format != format || !_developmentBorrowedImages.Add(image)) continue;
            _developmentSampledImages.Add(image, key);
            _developmentReusedTextures++;
            return image;
        }
        return null;
    }

    private void RegisterDevelopmentTexture(NativeImage image, Texture2DAsset texture, Format format)
    {
        if (_gpuPresentation && _pipelinePaths?.ColorPipeline?.Composition is not null)
            _developmentSampledImages.Add(image, (texture.ContentSha256, format));
    }

    // Color descriptor layouts use one set without immutable samplers and the fixed
    // EffectParameters push range. Match all bindings and the actual binary.
    private Pipeline? BorrowDevelopmentColorPipeline(string id, SpirvAsset shader, PipelineLayout layout)
    {
        if (_developmentDonor is not { } donor || !donor._colorPipelines.TryGetValue(id, out var pipeline))
            return null;
        var previous = donor._effectSteps.FirstOrDefault(step => step.Id == id)?.Custom?.Shader;
        if (previous?.Manifest.BinarySha256 != shader.Sha256) return null;
        var priorLayout = donor._colorLayouts.GetValueOrDefault(id, donor._effectLayout);
        var a = _devicePipelineLayouts[layout.Handle];
        var b = donor._devicePipelineLayouts[priorLayout.Handle];
        if (a.Sets != b.Sets || a.PushEnd != b.PushEnd || !a.Bindings.SequenceEqual(b.Bindings)) return null;
        _developmentBorrowedColorPipelines.Add(id);
        _developmentReusedColorPipelines++;
        return pipeline;
    }

    internal void CopyDevelopmentHistories(ForwardBinding binding)
    {
        _developmentResetHistories = _colorHistories.Keys.ToArray();
        if (_developmentDonor is not { } donor || _colorHistories.Count == 0) return;

        var preserved = _colorHistories.Values.Where(next =>
            donor._colorHistories.TryGetValue(next.Id, out var previous) && previous == next).ToArray();
        if (preserved.Length == 0) return;
        using var timing = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.History);
        var copied = new List<(NativeBuffer Source, NativeBuffer Target)>(preserved.Length * 2);
        foreach (var history in preserved)
        {
            foreach (var id in new[] { history.Resource, history.NextResource })
            {
                var source = donor._pipelineBuffers[id];
                var target = _pipelineBuffers[id];
                if (source.Bytes != target.Bytes) throw new RenderContractException("SHADER_DEV_HISTORY_COPY_LAYOUT");
                copied.Add((source, target));
            }
        }

        Begin();
        foreach (var (source, target) in copied)
        {
            const AccessFlags prior = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit;
            FiniteValidationBarrier(source, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit, prior, AccessFlags.TransferReadBit);
            FiniteValidationBarrier(target, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit, prior, AccessFlags.TransferWriteBit);
            var copy = new BufferCopy(0, 0, target.Bytes);
            _vk.CmdCopyBuffer(_command, source.Handle, target.Handle, 1, in copy);
            FiniteValidationBarrier(target, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit, AccessFlags.TransferWriteBit, prior);
        }
        Submit();

        foreach (var history in preserved)
        {
            var before = donor._historyReceipts[history.Id];
            var after = _historyReceipts[history.Id];
            after.Valid = before.Valid;
            after.Frames = before.Frames;
            after.Generation = before.Generation;
            after.Reason = before.Reason;
        }
        _developmentInheritedHistories = preserved.Select(history => history.Id).ToArray();
        _developmentResetHistories = _colorHistories.Keys.Except(_developmentInheritedHistories, StringComparer.Ordinal).ToArray();
        if (_developmentResetHistories.Length == 0)
        {
            _historyValid = donor._historyValid;
            _historyFrames = donor._historyFrames;
            _historyGeneration = donor._historyGeneration;
            _historyResetReason = donor._historyResetReason;
            _motionPrevious = donor._motionPrevious;
            _motionFrames = donor._motionFrames;
            _motionGeneration = donor._motionGeneration;
            _motionResetReason = donor._motionResetReason;
            _completedTemporalBinding = new(binding.RunId, binding.BuildHash, binding.AssetHash, binding.Tick,
                binding.SimEpoch, binding.RenderEpoch);
        }
    }

#endif

    internal void PrepareDevelopmentAssetTransfer(ForwardRenderer previous)
    {
        if (_developmentDonor is null) return;
        if (!ReferenceEquals(previous, _developmentDonor) ||
            _developmentBorrowedBuffers.Any(buffer => !previous._buffers.Contains(buffer)) ||
            _developmentBorrowedImages.Any(image => !previous._images.Contains(image))
#if SHADER_DEVELOPMENT_WORKER
            || _developmentBorrowedColorPipelines.Any(id => previous._colorPipelines.GetValueOrDefault(id).Handle != _colorPipelines[id].Handle)
#endif
            )
            throw new RenderContractException("SHADER_DEV_CANDIDATE_ASSET_OWNER");
        _buffers.EnsureCapacity(_buffers.Count + _developmentBorrowedBuffers.Count);
        _images.EnsureCapacity(_images.Count + _developmentBorrowedImages.Count);
        _budgetAllocations.EnsureCapacity(_budgetAllocations.Count + _developmentBorrowedBuffers.Count + _developmentBorrowedImages.Count);
        previous._developmentTransferredBuffers.EnsureCapacity(_developmentBorrowedBuffers.Count);
        previous._developmentTransferredImages.EnsureCapacity(_developmentBorrowedImages.Count);
    }

    internal void AdoptDevelopmentAssets(ForwardRenderer previous)
    {
        if (!ReferenceEquals(previous, _developmentDonor)) return;
        foreach (var buffer in _developmentBorrowedBuffers)
        {
            previous._buffers.Remove(buffer);
            previous._developmentTransferredBuffers.Add(buffer);
            _buffers.Add(buffer);
            TransferAllocation(previous, buffer.Memory, buffer.Allocation, handles: 2);
        }
        foreach (var image in _developmentBorrowedImages)
        {
#if SHADER_DEVELOPMENT_WORKER
            previous._developmentSampledImages.Remove(image);
#endif
            previous._images.Remove(image);
            previous._developmentTransferredImages.Add(image);
            _images.Add(image);
            TransferAllocation(previous, image.Memory, image.Allocation,
                handles: image.AttachmentView.Handle != 0 && image.AttachmentView.Handle != image.View.Handle ? 4 : 3);
        }
#if SHADER_DEVELOPMENT_WORKER
        foreach (var id in _developmentBorrowedColorPipelines)
        {
            previous._colorPipelines.Remove(id);
            previous.Destroyed();
            Created();
        }
        _developmentBorrowedColorPipelines.Clear();
#endif
        _developmentBorrowedBuffers.Clear();
        _developmentBorrowedImages.Clear();
        ReleaseDevelopmentDonor();
    }

    private void TransferAllocation(ForwardRenderer previous, DeviceMemory memory, ulong bytes, int handles)
    {
        lock (RenderDeviceMemoryLedger.Sync)
        {
            if (previous._budgetAllocations.Remove(memory.Handle, out long reserved))
            {
                _budgetAllocations.Add(memory.Handle, reserved);
                RenderDeviceMemoryLedger.Add(_memoryDeviceKey, previous._budgetOwner, -reserved);
                RenderDeviceMemoryLedger.Add(_memoryDeviceKey, _budgetOwner, reserved);
            }
        }
        previous._allocation -= (long)bytes;
        AddAllocation(bytes);
        for (int i = 0; i < handles; i++)
        {
            previous.Destroyed();
            Created();
        }
    }

    private void ReleaseDevelopmentDonor()
    {
        if (_developmentDonor is { } donor) donor._developmentTrialPending = false;
        _developmentDonor = null;
    }
}

#if SHADER_DEVELOPMENT_WORKER
/// <summary>Reuse observed for a private development candidate on the window's logical device.</summary>
public sealed record DevelopmentCandidateReuse(bool SameDevice, int Meshes, int Textures,
    int ColorPipelines, string[] InheritedHistories, string[] ResetHistories);
#endif
