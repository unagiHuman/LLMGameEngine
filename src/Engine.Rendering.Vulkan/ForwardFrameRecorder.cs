using System.Diagnostics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

[assembly: InternalsVisibleTo("Engine.Rendering.WebGL2")]

namespace Engine.Rendering.Vulkan;

/// <summary>
/// An opt-in recorder that writes its own commands into each threaded window frame, after the Forward
/// graph and before the UI overlay and the shared-GPU publication. Only engine backends can implement it
/// (its members are internal). Null (the default) leaves device creation and every frame unchanged.
/// </summary>
public abstract class ForwardFrameRecorder
{
    internal ForwardFrameRecorder() { }
    /// <summary>Device features requested by this recorder. Enabled only when a recorder is attached.</summary>
    internal abstract ForwardRecorderDeviceRequest DeviceRequest { get; }
    /// <summary>Called once on the render thread after the renderer is constructed.</summary>
    internal abstract void Attach(ForwardRenderer renderer);
    /// <summary>Called inside the frame recording. The frame output is in ColorAttachmentOptimal and must be left so.</summary>
    internal abstract void Record(ForwardRenderer renderer, in ForwardRecorderFrame frame);
    /// <summary>The frame previously recorded into <paramref name="slot"/> completed its engine fence.</summary>
    internal abstract void Complete(ForwardRenderer renderer, int slot);
    /// <summary>The device is idle; release everything owned by the recorder.</summary>
    internal abstract void Detach(ForwardRenderer renderer);
}

/// <summary>Vulkan features requested only by an attached recorder.</summary>
internal sealed record ForwardRecorderDeviceRequest(string Name, bool Vulkan13DynamicRendering, bool PushDescriptor, bool DepthClipControl);

/// <summary>The engine output of the frame being recorded.</summary>
internal readonly record struct ForwardRecorderFrame(CommandBuffer Command, int Slot, Image Output, uint Width, uint Height, Format Format);

public sealed unsafe partial class ForwardRenderer
{
    private ForwardFrameRecorder? _frameRecorder;
    private bool _recorderPushDescriptorCore;
    private readonly Dictionary<ulong, (Guid Owner, RenderMemoryAllocation Allocation)> _recorderAllocations = new();

    internal Vk RecorderVk => _vk;
    internal Device RecorderDevice => _device;
    internal PhysicalDevice RecorderPhysicalDevice => _physical;
    internal Instance RecorderInstance => _instance;
    internal bool RecorderPushDescriptorCore => _recorderPushDescriptorCore;
    internal PipelineCache RecorderPipelineCache => _driverPipelineCache;
    internal object RecorderPipelineCacheAccess => _driverPipelineCacheAccess;
    internal string RecorderDeviceKey => _memoryDeviceKey;
    internal int RecorderOwnerThread => _ownerThread;

    /// <summary>Records the attached recorder into the current threaded frame (no-op without a recorder).</summary>
    private void RecordFrameRecorder(NativeImage output)
    {
        if (_frameRecorder is null) return;
        if (_recordingGpuFrame is not { } slot)
            throw new RenderContractException("FRAME_RECORDER_THREADED_PRESENTER_REQUIRED",
                $"{_frameRecorder.DeviceRequest.Name} records only in RenderThreadWindowPresenter frames (two GPU frame slots).");
        _frameRecorder.Record(this, new ForwardRecorderFrame(_command, _gpuFrames.IndexOf(slot), output.Handle, output.Width, output.Height, output.Format));
    }
    private void CompleteFrameRecorder(GpuFrameSlot slot) => _frameRecorder?.Complete(this, _gpuFrames.IndexOf(slot));

    /// <summary>Rejects a recorder on paths that do not run the threaded window frame.</summary>
    private static void ValidateFrameRecorderArguments(ForwardFrameRecorder? recorder, RenderPipelineSettings? settings, bool gpuPresentation, ForwardRenderer? donor)
    {
        if (recorder is null) return;
        if (settings is not null)
            throw new RenderContractException("FRAME_RECORDER_PIPELINE_UNSUPPORTED",
                $"{recorder.DeviceRequest.Name}: RenderPipelineSettings (ExecutePipelineCore) is not supported; use the default Forward window presenter.");
        if (!gpuPresentation)
            throw new RenderContractException("FRAME_RECORDER_PRESENTATION_REQUIRED", $"{recorder.DeviceRequest.Name}: a GPU-presentation renderer is required.");
        if (donor is not null)
            throw new RenderContractException("FRAME_RECORDER_DEVELOPMENT_DEVICE_UNSUPPORTED", $"{recorder.DeviceRequest.Name}: a borrowed development device is not supported.");
    }

    /// <summary>Instance API version: unchanged (1.2 cap) without a recorder.</summary>
    private uint FrameRecorderInstanceApi(uint loaderVersion)
    {
        if (_frameRecorder is null) return Math.Min(loaderVersion, Vk.MakeVersion(1, 2, 0));
        if (loaderVersion < Vk.MakeVersion(1, 3, 0))
            throw new RenderContractException("FRAME_RECORDER_VULKAN13_LOADER",
                $"{_frameRecorder.DeviceRequest.Name} needs a Vulkan 1.3 loader; found {VersionText(loaderVersion)}.");
        return Math.Min(loaderVersion, Vk.MakeVersion(1, 4, 0));
    }

    /// <summary>Checks and chains the recorder's features. Returns the extension names to add.</summary>
    private string[] FrameRecorderDeviceFeatures(uint deviceApi, ISet<string> extensions,
        PhysicalDeviceVulkan13Features* f13, PhysicalDeviceVulkan14Features* f14, PhysicalDeviceDepthClipControlFeaturesEXT* clip,
        ref DeviceCreateInfo create, string deviceName)
    {
        var request = _frameRecorder!.DeviceRequest;
        var missing = new List<string>();
        var names = new List<string>();
        var q13 = new PhysicalDeviceVulkan13Features { SType = StructureType.PhysicalDeviceVulkan13Features };
        var q14 = new PhysicalDeviceVulkan14Features { SType = StructureType.PhysicalDeviceVulkan14Features };
        var qClip = new PhysicalDeviceDepthClipControlFeaturesEXT { SType = StructureType.PhysicalDeviceDepthClipControlFeaturesExt };
        bool core14 = deviceApi >= Vk.MakeVersion(1, 4, 0);
        bool clipExt = extensions.Contains("VK_EXT_depth_clip_control");
        q13.PNext = core14 ? &q14 : null;
        if (clipExt) { if (core14) q14.PNext = &qClip; else q13.PNext = &qClip; }
        var features2 = new PhysicalDeviceFeatures2 { SType = StructureType.PhysicalDeviceFeatures2, PNext = &q13 };
        if (deviceApi >= Vk.MakeVersion(1, 3, 0)) _vk.GetPhysicalDeviceFeatures2(_physical, &features2);
        if (deviceApi < Vk.MakeVersion(1, 3, 0)) missing.Add("Vulkan 1.3 (device " + VersionText(deviceApi) + ")");
        if (request.Vulkan13DynamicRendering && !q13.DynamicRendering) missing.Add("dynamicRendering");
        if (request.PushDescriptor)
        {
            if (core14 && q14.PushDescriptor) _recorderPushDescriptorCore = true;
            else if (extensions.Contains("VK_KHR_push_descriptor")) names.Add("VK_KHR_push_descriptor");
            else missing.Add("pushDescriptor (Vulkan 1.4 or VK_KHR_push_descriptor)");
        }
        if (request.DepthClipControl)
        {
            if (clipExt && qClip.DepthClipControl) names.Add("VK_EXT_depth_clip_control");
            else missing.Add("VK_EXT_depth_clip_control");
        }
        if (missing.Count != 0)
            throw new RenderContractException("FRAME_RECORDER_DEVICE_UNSUPPORTED",
                $"{request.Name} needs {string.Join(", ", missing)} on {deviceName}. No fallback is used.");
        *f13 = new PhysicalDeviceVulkan13Features { SType = StructureType.PhysicalDeviceVulkan13Features, DynamicRendering = request.Vulkan13DynamicRendering };
        *f14 = new PhysicalDeviceVulkan14Features { SType = StructureType.PhysicalDeviceVulkan14Features, PushDescriptor = _recorderPushDescriptorCore };
        *clip = new PhysicalDeviceDepthClipControlFeaturesEXT { SType = StructureType.PhysicalDeviceDepthClipControlFeaturesExt, DepthClipControl = request.DepthClipControl };
        void* next = create.PNext;
        if (request.DepthClipControl) { clip->PNext = next; next = clip; }
        if (_recorderPushDescriptorCore) { f14->PNext = next; next = f14; }
        f13->PNext = next;
        create.PNext = f13;
        return names.ToArray();
    }

    /// <summary>Allocates recorder memory through the device ledger under the recorder's own owner.</summary>
    internal Result AllocateRecorderMemory(in MemoryAllocateInfo info, Guid owner, out DeviceMemory memory)
    {
        if (_ownerThread != Environment.CurrentManagedThreadId) throw new RenderContractException("RENDER_THREAD");
        lock (RenderDeviceMemoryLedger.Sync)
        {
            _vk.GetPhysicalDeviceMemoryProperties(_physical, out var properties);
            uint heapIndex = properties.MemoryTypes[(int)info.MemoryTypeIndex].HeapIndex;
            var heap = QueryDeviceMemory().Heaps.Single(h => h.Index == heapIndex);
            ulong available = heap.Budget is { } budget ? Math.Min(heap.Size, budget) - Math.Min(heap.ProcessUsage ?? 0, Math.Min(heap.Size, budget)) : heap.Size;
            if (info.AllocationSize > available)
                throw new RenderContractException("DEVICE_BUDGET_HEAP", $"資源={_frameRecorder?.DeviceRequest.Name}、必要量={info.AllocationSize} byte、heap[{heapIndex}]利用可能量={available} byte");
            int allocations = _budgetAllocations.Count + _recorderAllocations.Count;
            if ((ulong)allocations >= _deviceLimits.MaxMemoryAllocationCount)
                throw new RenderContractException("DEVICE_MEMORY_ALLOCATION_COUNT", $"必要件数={allocations + 1}、device上限={_deviceLimits.MaxMemoryAllocationCount}");
            var result = AllocateOnDevice(_device, in info, null, out memory, available, RenderMemoryKind.Other);
            if (result == Result.Success)
            {
                var allocation = new RenderMemoryAllocation((long)info.AllocationSize, (long)info.AllocationSize, RenderMemoryKind.Other);
                _recorderAllocations.Add(memory.Handle, (owner, allocation));
                RenderDeviceMemoryLedger.Add(_memoryDeviceKey, owner, allocation);
            }
            return result;
        }
    }
    internal void FreeRecorderMemory(DeviceMemory memory)
    {
        if (memory.Handle == 0) return;
        _vk.FreeMemory(_device, memory, null);
        lock (RenderDeviceMemoryLedger.Sync)
            if (_recorderAllocations.Remove(memory.Handle, out var entry))
                RenderDeviceMemoryLedger.Add(_memoryDeviceKey, entry.Owner, entry.Allocation, remove: true);
    }
    /// <summary>Native bytes recorded for <paramref name="owner"/> in the device ledger (all renderers of this process).</summary>
    internal static long RecorderLedgerBytes(string deviceKey, Guid owner)
    {
        lock (RenderDeviceMemoryLedger.Sync)
            return RenderDeviceMemoryLedger.Breakdown(deviceKey, owner, others: false).Sum(u => u.Bytes);
    }
}
