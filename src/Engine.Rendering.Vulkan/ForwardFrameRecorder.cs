using System.Diagnostics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

[assembly: InternalsVisibleTo("Engine.Rendering.WebGL2")]

namespace Engine.Rendering.Vulkan;

/// <summary>
/// An opt-in recorder that writes its own commands into each window frame (render-thread GPU2 frames, and the
/// owner-thread GPU1 renderer from <see cref="ForwardRenderer.CreateWindowRenderer(ForwardShaderPaths, int, int, ForwardFrameRecorder, string?)"/>), after the Forward graph and
/// before the UI overlay and the shared-GPU publication. A recorder that owns the whole frame replaces the scene passes.
/// Only engine backends can implement it (its members are internal). Null (the default) leaves device creation and
/// every frame unchanged.
/// </summary>
public abstract class ForwardFrameRecorder
{
    internal ForwardFrameRecorder() { }
    internal string[] XrInstanceExtensions { get; set; } = [];
    internal bool RequestXrFoveation { get; set; }
    internal bool RequestXrDensity { get; set; }
    internal virtual bool SupportsXrShading => false;
    internal virtual double XrGpuMs => 0;
    internal bool RequestXrMultiview { get; set; }
    /// <summary>Device features requested by this recorder. Enabled only when a recorder is attached.</summary>
    internal abstract ForwardRecorderDeviceRequest DeviceRequest { get; }
    /// <summary>True: the engine records no scene pass (shadow, forward, FXAA) and the recorder writes the whole output.
    /// It then receives the output in <see cref="ForwardRecorderFrame.OutputLayout"/> (Undefined on its first frame).</summary>
    internal virtual bool OwnsWholeFrame => false;
    /// <summary>Called once on the renderer's owner thread after the renderer is constructed.</summary>
    internal abstract void Attach(ForwardRenderer renderer);
    /// <summary>Called inside the frame recording. The frame output is in ColorAttachmentOptimal and must be left so.</summary>
    internal abstract void Record(ForwardRenderer renderer, in ForwardRecorderFrame frame);
    /// <summary>The frame previously recorded into <paramref name="slot"/> completed its engine fence (-1: the synchronous
    /// GPU1 frame, completed before its draw call returns).</summary>
    internal abstract void Complete(ForwardRenderer renderer, int slot);
    /// <summary>The device is idle; release everything owned by the recorder.</summary>
    internal abstract void Detach(ForwardRenderer renderer);
}

/// <summary>Vulkan features requested only by an attached recorder. Extensions: further device extensions it needs
/// (each must be offered by the device, else FRAME_RECORDER_DEVICE_UNSUPPORTED).</summary>
internal sealed record ForwardRecorderDeviceRequest(string Name, bool Vulkan13DynamicRendering, bool PushDescriptor, bool DepthClipControl,
    IReadOnlyList<string>? Extensions = null, bool DebugLabels = false);

/// <summary>The engine output of the frame being recorded. Slot -1: a synchronous GPU1 frame.</summary>
internal readonly record struct ForwardRecorderFrame(CommandBuffer Command, int Slot, Image Output, uint Width, uint Height, Format Format, ImageLayout OutputLayout, uint ViewMask = 0, XrShading Shading = default);

public sealed unsafe partial class ForwardRenderer
{
    internal bool XrMultiviewEnabled { get; private set; }
    private ForwardFrameRecorder? _frameRecorder;
    private bool _recorderPushDescriptorCore, _recorderOutputDefined, _recorderSynchronousPending;
    private bool RecorderOwnsWholeFrame => _frameRecorder?.OwnsWholeFrame == true;

    /// <summary>GPU1: an owner-thread window renderer (use <see cref="CreateWindowPresenter(nint, RenderPresentMode)"/>)
    /// whose frames carry <paramref name="frameRecorder"/>. A recorder that owns the whole frame allows outputs from 16x16.</summary>
    public static ForwardRenderer CreateWindowRenderer(ForwardShaderPaths paths, int width, int height, ForwardFrameRecorder frameRecorder, string? pipelineCacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(frameRecorder);
        return new(paths, null, null, null, true, false, pipelineCacheDirectory, null, (width, height), frameRecorder: frameRecorder);
    }

    /// <summary>As <see cref="CreateWindowRenderer(ForwardShaderPaths,int,int,ForwardFrameRecorder,string?)"/>, with the device that
    /// presents to the window (<see cref="WindowPresentPath.RendererDevice"/>: the renderer's own device and queue).</summary>
    public static ForwardRenderer CreateWindowRenderer(ForwardShaderPaths paths, int width, int height, ForwardFrameRecorder frameRecorder,
        WindowPresentPath presentPath, string? pipelineCacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(frameRecorder);
        return new(paths, null, null, null, true, false, pipelineCacheDirectory, null, (width, height), frameRecorder: frameRecorder, requestedPresentPath: presentPath);
    }
    private readonly Dictionary<ulong, (Guid Owner, RenderMemoryAllocation Allocation)> _recorderAllocations = new();

    internal Vk RecorderVk => _vk;
    internal Device RecorderDevice => _device;
    internal PhysicalDevice RecorderPhysicalDevice => _physical;
    internal Instance RecorderInstance => _instance;
    /// <summary>J23: the device's BC texture formats are enabled (textureCompressionBC).</summary>
    internal bool RecorderBlockCompression => _blockCompressionEnabled;
    /// <summary>The device's ASTC texture formats (LDR) are enabled.</summary>
    internal bool RecorderAstc => _astcEnabled;
#if ENGINE_ANDROID
    internal bool RecorderTimestamps => _timestampBits != 0;
#endif
    internal bool RecorderPushDescriptorCore => _recorderPushDescriptorCore;
    /// <summary>Instance divisors above 1 and 8-bit indices: taken where the device has them, never required.</summary>
    internal bool RecorderDivisors { get; private set; }
    internal bool RecorderUint8Indices { get; private set; }
    /// <summary>VK_EXT_graphics_pipeline_library with fast linking and independent stages.</summary>
    internal bool RecorderPipelineLibraries { get; private set; }
    internal uint RecorderQueueFamily => DeviceInfo.QueueFamily;
    internal PipelineCache RecorderPipelineCache => _driverPipelineCache;
    internal object RecorderPipelineCacheAccess => _driverPipelineCacheAccess;
    internal string RecorderDeviceKey => _memoryDeviceKey;
    internal int RecorderOutputHeight => (int)_renderHeight;
    internal int RecorderOwnerThread => _ownerThread;

    /// <summary>Records the attached recorder into the current window frame (no-op without a recorder).</summary>
    private void RecordFrameRecorder(NativeImage output, bool gpuOnly)
    {
        if (_frameRecorder is null) return;
        if (!gpuOnly)
            throw new RenderContractException("FRAME_RECORDER_CAPTURE_UNSUPPORTED",
                $"{_frameRecorder.DeviceRequest.Name}: CPU capture frames (Capture, CaptureColor) are not recorded; use the window presenter and its diagnostic capture.");
        int slot = _recordingGpuFrame is { } frame ? _gpuFrames.IndexOf(frame) : -1;
        var layout = RecorderOwnsWholeFrame && !_recorderOutputDefined ? ImageLayout.Undefined : ImageLayout.ColorAttachmentOptimal;
        _frameRecorder.Record(this, new ForwardRecorderFrame(_command, slot, output.Handle, output.Width, output.Height, output.Format, layout));
        _recorderOutputDefined = true;
        _recorderSynchronousPending = slot < 0;
    }
    private void CompleteFrameRecorder(GpuFrameSlot slot) => _frameRecorder?.Complete(this, _gpuFrames.IndexOf(slot));
    /// <summary>The synchronous frame's Submit waited for its fence.</summary>
    private void CompleteSynchronousFrameRecorder()
    {
        if (!_recorderSynchronousPending) return;
        _recorderSynchronousPending = false;
        _frameRecorder!.Complete(this, -1);
    }

    /// <summary>Rejects a recorder on paths that do not run a window frame.</summary>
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

    /// <summary>VK_EXT_debug_utils for a recorder that names its passes, where the system has it.</summary>
    private string[] RecorderInstanceExtensions()
    {
        if (_frameRecorder?.DeviceRequest.DebugLabels != true) return [];
        uint count = 0; if (_vk.EnumerateInstanceExtensionProperties((byte*)null, &count, null) != Result.Success) return [];
        var all = new ExtensionProperties[count];
        fixed (ExtensionProperties* p = all) if (_vk.EnumerateInstanceExtensionProperties((byte*)null, &count, p) != Result.Success) return [];
        foreach (var e in all) if (System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)e.ExtensionName) == "VK_EXT_debug_utils") return ["VK_EXT_debug_utils"];
        return [];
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
        PhysicalDeviceVertexAttributeDivisorFeaturesKHR* divisor, PhysicalDeviceIndexTypeUint8FeaturesKHR* uint8,
        PhysicalDeviceGraphicsPipelineLibraryFeaturesEXT* library, ref DeviceCreateInfo create, string deviceName)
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
        // Before Vulkan 1.4 these two are extensions (MoltenVK has them); the EXT and the KHR one take the same structures.
        string? divisorExt = core14 ? null : extensions.Contains("VK_KHR_vertex_attribute_divisor") ? "VK_KHR_vertex_attribute_divisor" : extensions.Contains("VK_EXT_vertex_attribute_divisor") ? "VK_EXT_vertex_attribute_divisor" : null;
        string? uint8Ext = core14 ? null : extensions.Contains("VK_KHR_index_type_uint8") ? "VK_KHR_index_type_uint8" : extensions.Contains("VK_EXT_index_type_uint8") ? "VK_EXT_index_type_uint8" : null;
        var qDivisor = new PhysicalDeviceVertexAttributeDivisorFeaturesKHR { SType = (StructureType)1000190002, PNext = q13.PNext }; if (divisorExt != null) q13.PNext = &qDivisor;
        var qUint8 = new PhysicalDeviceIndexTypeUint8FeaturesKHR { SType = (StructureType)1000265000, PNext = q13.PNext }; if (uint8Ext != null) q13.PNext = &qUint8;
        // Optional: only saves time (the shaders of a pipeline are prepared before the state of its first draw is known).
        bool libraryExt = extensions.Contains("VK_KHR_pipeline_library") && extensions.Contains("VK_EXT_graphics_pipeline_library");
        var qLibrary = new PhysicalDeviceGraphicsPipelineLibraryFeaturesEXT { SType = StructureType.PhysicalDeviceGraphicsPipelineLibraryFeaturesExt, PNext = q13.PNext }; if (libraryExt) q13.PNext = &qLibrary;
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
        foreach (var name in request.Extensions ?? [])
            if (extensions.Contains(name)) { if (!names.Contains(name)) names.Add(name); }
            else missing.Add(name);
        if (missing.Count != 0)
            throw new RenderContractException("FRAME_RECORDER_DEVICE_UNSUPPORTED",
                $"{request.Name} needs {string.Join(", ", missing)} on {deviceName}. No fallback is used.");
        if (request.PushDescriptor) {
            RecorderDivisors = core14 ? q14.VertexAttributeInstanceRateDivisor : divisorExt != null && qDivisor.VertexAttributeInstanceRateDivisor;
            RecorderUint8Indices = core14 ? q14.IndexTypeUint8 : uint8Ext != null && qUint8.IndexTypeUint8;
        }
        if (libraryExt && qLibrary.GraphicsPipelineLibrary)
        {
            var how = new PhysicalDeviceGraphicsPipelineLibraryPropertiesEXT { SType = StructureType.PhysicalDeviceGraphicsPipelineLibraryPropertiesExt };
            var properties2 = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &how }; _vk.GetPhysicalDeviceProperties2(_physical, &properties2);
            RecorderPipelineLibraries = how.GraphicsPipelineLibraryFastLinking && how.GraphicsPipelineLibraryIndependentInterpolationDecoration;
        }
        *library = new PhysicalDeviceGraphicsPipelineLibraryFeaturesEXT { SType = StructureType.PhysicalDeviceGraphicsPipelineLibraryFeaturesExt, GraphicsPipelineLibrary = true };
        *f13 = new PhysicalDeviceVulkan13Features { SType = StructureType.PhysicalDeviceVulkan13Features, DynamicRendering = request.Vulkan13DynamicRendering };
        *f14 = new PhysicalDeviceVulkan14Features { SType = StructureType.PhysicalDeviceVulkan14Features, PushDescriptor = _recorderPushDescriptorCore,
            VertexAttributeInstanceRateDivisor = core14 && RecorderDivisors, IndexTypeUint8 = core14 && RecorderUint8Indices };
        *divisor = new PhysicalDeviceVertexAttributeDivisorFeaturesKHR { SType = (StructureType)1000190002, VertexAttributeInstanceRateDivisor = true };
        *uint8 = new PhysicalDeviceIndexTypeUint8FeaturesKHR { SType = (StructureType)1000265000, IndexTypeUint8 = true };
        *clip = new PhysicalDeviceDepthClipControlFeaturesEXT { SType = StructureType.PhysicalDeviceDepthClipControlFeaturesExt, DepthClipControl = request.DepthClipControl };
        void* next = create.PNext;
        if (request.DepthClipControl) { clip->PNext = next; next = clip; }
        if (RecorderPipelineLibraries) { names.Add("VK_KHR_pipeline_library"); names.Add("VK_EXT_graphics_pipeline_library"); library->PNext = next; next = library; }
        if (!core14 && RecorderDivisors) { names.Add(divisorExt!); divisor->PNext = next; next = divisor; }
        if (!core14 && RecorderUint8Indices) { names.Add(uint8Ext!); uint8->PNext = next; next = uint8; }
        if (core14 && (_recorderPushDescriptorCore || RecorderDivisors || RecorderUint8Indices)) { f14->PNext = next; next = f14; }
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
        lock (RenderDeviceMemoryLedger.Sync)
        {
            if (!_recorderAllocations.Remove(memory.Handle, out var entry)) throw new RenderContractException("DEVICE_MEMORY_NOT_ALLOCATED", $"{_frameRecorder?.DeviceRequest.Name}: memory 0x{memory.Handle:X} is not (or no longer) allocated");
            RenderDeviceMemoryLedger.Add(_memoryDeviceKey, entry.Owner, entry.Allocation, remove: true);
        }
        _vk.FreeMemory(_device, memory, null);
    }
    /// <summary>Native bytes recorded for <paramref name="owner"/> in the device ledger (all renderers of this process).</summary>
    internal static long RecorderLedgerBytes(string deviceKey, Guid owner)
    {
        lock (RenderDeviceMemoryLedger.Sync)
            return RenderDeviceMemoryLedger.Breakdown(deviceKey, owner, others: false).Sum(u => u.Bytes);
    }
}
