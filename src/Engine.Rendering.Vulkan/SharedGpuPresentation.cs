using Engine.Rendering;
using System.Text;
using System.Runtime.InteropServices;
using Silk.NET.Core;
using Silk.NET.Vulkan;
using VkSemaphore=Silk.NET.Vulkan.Semaphore;

namespace Engine.Rendering.Vulkan;

/// <summary>Windows same-device external image consumer. Presentation never maps or copies an image to CPU memory.</summary>
public sealed unsafe partial class SharedGpuPresenter:IDisposable
{
    private readonly int _ownerThread=Environment.CurrentManagedThreadId;
    private RenderPresentMode _presentMode;
    internal bool IsImmediate => _presentMode == RenderPresentMode.Immediate;
    private readonly RenderPresentMode _swapchainBaseMode;
    private readonly bool _dynamicPresentModes, _localPresentation;
    private PresentModeKHR[] _compatiblePresentModes=[];
    private readonly List<RendererInitializationTiming> _initializationTimings=[];
    private SharedGpuConnection _connection;
    private readonly SystemVulkanContext? _context;
    // J7 WindowPresentPath.RendererDevice: the renderer's instance, device, queue and slots are borrowed, never destroyed here.
    private readonly bool _borrowedDevice;
    private readonly Vk _vk;
    // These device functions remain valid until this presenter's device is destroyed.
    private nint _acquireNextImage, _queuePresent;
    private Instance _instance;private PhysicalDevice _physical;private Device _device;private Queue _queue;private uint _family;
    private SurfaceKHR _surface;private SwapchainKHR _swapchain;private Image[] _swapImages=[];private bool[] _swapInitialized=[];private Extent2D _extent;private Format _surfaceFormat;
    private CommandPool _pool;private CommandBuffer _command;private Fence _fence;private VkSemaphore _acquired;
    private readonly HashSet<string> _enabledInstanceExtensions=[];
    private string _maintenanceExtension="";
    private readonly bool _presentWaitRequested;
    private bool _presentWaitAvailable;
    private ulong _lastPresentId;
    private long _lastPresentQueuedTicks;
    private long _presentWaitCompleted,_presentWaitTimeouts;
    private long _presentFenceWaits,_presentFenceCompletions,_queuedPresents,_lastCompletedSequence;
    private int _lastCompletedSlot=-1,_presentCursor,_pipelinedContextCount,_peakPendingPresents;
    private bool _lastPresentationPipelined;
    private bool _fatalPresentFailure, _fitOutputToSurface;
    internal void FitOutputToSurface() => _fitOutputToSurface = true;
    private readonly List<PresentContext> _presentContexts=[];
    private readonly SharedGpuPresentCompletion[] _presentCompletionRing=new SharedGpuPresentCompletion[512];
    private long _presentCompletionRecords;
    private sealed class PresentContext
    {
        internal VkSemaphore Rendered;internal Fence Fence;internal bool Pending,Countable;
        internal Guid ConnectionId;internal long Sequence;internal int SourceSlot;internal uint ImageIndex;internal Result PresentResult;
        internal CommandBuffer Command;internal Fence CopyFence;internal VkSemaphore Acquired;internal bool CopyPending;internal long CopySubmit;
    }
    private Silk.NET.Vulkan.Buffer _diagnosticBuffer;private DeviceMemory _diagnosticMemory;private ulong _diagnosticAllocation;private byte[]? _diagnosticRgba;private long _diagnosticSequence,_diagnosticBytes,_diagnosticCaptures;
    private List<ConsumerSlot> _slots=[];
    private HashSet<long> _pendingHandles=[];
    private long _created,_destroyed,_allocation,_peakAllocation,_submitted,_completed,_presents,_opened,_closed,_lastSequence;
    private int _lastSlot=-1,_idleResult;private bool _disposed,_deviceDestroyed;
    private sealed class ConsumerSlot{internal Image Image;internal DeviceMemory Memory;internal VkSemaphore Ready,Released;internal ulong Allocation;internal bool Borrowed;}
    public SharedGpuPresenter(nint hwnd,SharedGpuConnection connection)
        :this(hwnd,connection,false,RenderPresentMode.Fifo){}
    public SharedGpuPresenter(nint hwnd,SharedGpuConnection connection,RenderPresentMode presentMode)
        :this(hwnd,connection,false,presentMode){}
    internal SharedGpuPresenter(nint hwnd,SharedGpuConnection connection,bool localPresentation)
        :this(hwnd,connection,localPresentation,RenderPresentMode.Fifo){}
    internal SharedGpuPresenter(nint hwnd,SharedGpuConnection connection,bool localPresentation,RenderPresentMode presentMode)
        :this(hwnd,connection,localPresentation,presentMode,false){}
    internal SharedGpuPresenter(nint hwnd,SharedGpuConnection connection,bool localPresentation,RenderPresentMode presentMode,bool presentWaitRequested,bool dynamicPresentModes=false,bool profileInitialization=false)
    {
        if(!OperatingSystem.IsWindows())throw new NotSupportedException("GPU_SHARED_WINDOWS_ONLY");if(hwnd==0||connection.ConsumerProcessId!=Environment.ProcessId||connection.ProducerProcessId==Environment.ProcessId&&!localPresentation||connection.Id==Guid.Empty||connection.Slots.Length!=3||connection.DeviceUuid.Length!=32||connection.DriverUuid.Length!=32)throw new RenderContractException("GPU_SHARED_CONNECTION_METADATA");
        _localPresentation=localPresentation;_presentMode=presentMode;_swapchainBaseMode=presentMode;_dynamicPresentModes=dynamicPresentModes;_presentWaitRequested=presentWaitRequested;_connection=connection with{Slots=connection.Slots.ToArray()};for(int i=0;i<3;i++){var slot=connection.Slots[i];if(slot.Index!=i||slot.AllocationSize==0||slot.MemoryHandle<=0||slot.ReadyHandle<=0||slot.ReleasedHandle<=0)throw new RenderContractException("GPU_SHARED_SLOT_METADATA");foreach(long handle in new[]{slot.MemoryHandle,slot.ReadyHandle,slot.ReleasedHandle})if(!_pendingHandles.Add(handle))throw new RenderContractException("GPU_SHARED_DUPLICATE_HANDLE_METADATA");}_opened=_pendingHandles.Count;
        long stage=profileInitialization?System.Diagnostics.Stopwatch.GetTimestamp():0;
        try{_context=new();}catch{ClosePending();throw;}try{_vk=new(_context);}catch{ClosePending();_context.Dispose();throw;}StartupStage("presenter-vulkan-loader",ref stage);
        try{
            CreateInstance();StartupStage("presenter-vulkan-instance",ref stage);
            CreateSurface(hwnd);StartupStage("presenter-window-surface",ref stage);
            CreateDevice();StartupStage("presenter-vulkan-device",ref stage);
            ImportSlots();StartupStage("presenter-import-slots",ref stage);
            CreateCommands();StartupStage("presenter-commands",ref stage);
            CreateSwapchain(connection.Width,connection.Height,validateExtent:localPresentation);StartupStage("presenter-swapchain",ref stage);
        }catch{Dispose();throw;}
    }
    /// <summary>J7: present on the renderer's own device and queue (WindowPresentPath.RendererDevice). The slots are the
    /// renderer's plain images and semaphores; the copy and the present are submitted to the renderer's queue.</summary>
    internal SharedGpuPresenter(nint hwnd,SharedGpuConnection connection,RendererPresentContext device,RenderPresentMode presentMode,bool dynamicPresentModes=false,bool profileInitialization=false)
    {
        if(!OperatingSystem.IsWindows()&&!AppleHost.IsCurrent&&!AndroidHost.IsCurrent)throw new NotSupportedException("GPU_SHARED_WINDOWS_ONLY");
        if(hwnd==0||connection.ConsumerProcessId!=Environment.ProcessId||connection.ProducerProcessId!=Environment.ProcessId||connection.Id==Guid.Empty||connection.Slots.Length is not(2 or 3)||device.Slots.Length!=connection.Slots.Length)throw new RenderContractException("GPU_SHARED_CONNECTION_METADATA");
        _borrowedDevice=true;_localPresentation=true;_presentMode=presentMode;_swapchainBaseMode=presentMode;_dynamicPresentModes=dynamicPresentModes;_connection=connection with{Slots=connection.Slots.ToArray()};
        _vk=device.Vk;_instance=device.Instance;_physical=device.Physical;_device=device.Device;_queue=device.Queue;_family=device.Family;_maintenanceExtension=device.SwapchainMaintenance;
        long stage=profileInitialization?System.Diagnostics.Stopwatch.GetTimestamp():0;
        try{
            CreateSurface(hwnd);StartupStage("presenter-window-surface",ref stage);
            RequireRendererSurfaceSupport();
            foreach(var s in device.Slots)_slots.Add(new ConsumerSlot{Image=s.Image,Ready=s.Ready,Released=s.Released,Borrowed=true});
            CreateCommands();StartupStage("presenter-commands",ref stage);
            CreateSwapchain(connection.Width,connection.Height,validateExtent:true);StartupStage("presenter-swapchain",ref stage);
        }catch{Dispose();throw;}
    }
    /// <summary>J7 F2: present through a DXGI flip-model swapchain (WindowPresentPath.DxgiFlip). The renderer's slots are the
    /// swapchain's D3D11 shared textures; the Vulkan side only consumes each slot's Ready semaphore on the renderer's queue
    /// and signals Released once the D3D11 copy of that slot has finished.</summary>
    internal SharedGpuPresenter(nint hwnd,SharedGpuConnection connection,RendererPresentContext device,DxgiFlipSwapchain dxgi,RenderPresentMode presentMode,bool dynamicPresentModes=false,bool profileInitialization=false)
    {
        if(!OperatingSystem.IsWindows())throw new NotSupportedException("GPU_SHARED_WINDOWS_ONLY");
        if(hwnd==0||connection.ConsumerProcessId!=Environment.ProcessId||connection.ProducerProcessId!=Environment.ProcessId||connection.Id==Guid.Empty||connection.Slots.Length!=3||device.Slots.Length!=3)throw new RenderContractException("GPU_SHARED_CONNECTION_METADATA");
        _borrowedDevice=true;_dxgi=dxgi;_localPresentation=true;_presentMode=presentMode;_swapchainBaseMode=presentMode;_dynamicPresentModes=dynamicPresentModes;_connection=connection with{Slots=connection.Slots.ToArray()};
        _vk=device.Vk;_instance=device.Instance;_physical=device.Physical;_device=device.Device;_queue=device.Queue;_family=device.Family;_maintenanceExtension="DXGI";
        PresentModeKHR[] offered=dxgi.TearingSupported?[PresentModeKHR.FifoKhr,PresentModeKHR.MailboxKhr,PresentModeKHR.ImmediateKhr]:[PresentModeKHR.FifoKhr,PresentModeKHR.MailboxKhr];
        SelectPresentMode(presentMode,offered,_connection.DeviceUuid,_connection.DriverUuid);
        _compatiblePresentModes=dynamicPresentModes?offered:[];
        _extent=new(connection.Width,connection.Height);
        long stage=profileInitialization?System.Diagnostics.Stopwatch.GetTimestamp():0;
        try{
            foreach(var s in device.Slots)_slots.Add(new ConsumerSlot{Image=s.Image,Ready=s.Ready,Released=s.Released,Borrowed=true});
            CreateCommands();StartupStage("presenter-commands",ref stage);
        }catch{Dispose();throw;}
    }
    private readonly DxgiFlipSwapchain? _dxgi;
    internal DxgiFlipSwapchain? Dxgi => _dxgi;

    /// <summary>J7 step 3: drop the renderer's output slots before the renderer replaces them (in-place output resize).
    /// Waits for the device and the D3D11 copies; the next frame must come from <see cref="RebindBorrowedSlots"/>.</summary>
    internal void ReleaseBorrowedSlots()
    {
        Own();
        if(!_borrowedDevice)throw new RenderContractException("GPU_PRESENT_OUTPUT_RESIZE_UNSUPPORTED","The presenter owns imported slots (WindowPresentPath.SeparateDevice).");
        SharedGpuNative.Check(_vk.DeviceWaitIdle(_device),"OutputResizeIdle");_completed=_submitted;DrainPresentContexts();
        _dxgi?.Drain();Array.Clear(_dxgiReleasePending);
        _slots.Clear();
        if(_diagnosticBuffer.Handle!=0)
        {
            _vk.DestroyBuffer(_device,_diagnosticBuffer,null);Destroyed();_diagnosticBuffer=default;
            if(_diagnosticMemory.Handle!=0){_vk.FreeMemory(_device,_diagnosticMemory,null);Destroyed();_diagnosticMemory=default;}
            _allocation-=(long)_diagnosticAllocation;_diagnosticAllocation=0;
        }
        _lastSequence=0;_lastSlot=-1;_lastCompletedSequence=0;_lastCompletedSlot=-1;_diagnosticRgba=null;_diagnosticSequence=0;
    }
    /// <summary>J7 step 3: take the renderer's new output slots (same device) after an in-place output resize.</summary>
    internal void RebindBorrowedSlots(SharedGpuConnection connection,RendererPresentContext device)
    {
        Own();
        if(!_borrowedDevice||_slots.Count!=0)throw new RenderContractException("GPU_PRESENT_OUTPUT_RESIZE_STATE");
        if(connection.ConsumerProcessId!=Environment.ProcessId||connection.Slots.Length!=_connection.Slots.Length||device.Slots.Length!=connection.Slots.Length)throw new RenderContractException("GPU_SHARED_CONNECTION_METADATA");
        _connection=connection with{Slots=connection.Slots.ToArray()};
        foreach(var s in device.Slots)_slots.Add(new ConsumerSlot{Image=s.Image,Ready=s.Ready,Released=s.Released,Borrowed=true});
        if(_dxgi is not null)_extent=new(connection.Width,connection.Height);
    }
    private readonly bool[] _dxgiReleasePending=new bool[3];
    /// <summary>True when this presenter uses the renderer's device (WindowPresentPath.RendererDevice or DxgiFlip).</summary>
    internal bool RendererDevice => _borrowedDevice;
    // Plain same-device slots need no queue family transfer; D3D11 shared textures keep the external transfers.
    private uint SlotAcquireFamily => _borrowedDevice && _dxgi is null ? SharedGpuNative.IgnoredFamily : SharedGpuNative.ExternalFamily;
    private uint SlotOwnerFamily => _borrowedDevice && _dxgi is null ? SharedGpuNative.IgnoredFamily : _family;

    // Signal Released only after the D3D11 copy of that slot has finished, so the producer cannot overwrite it early.
    // The copies were queued at least one present earlier.
    private void ReleaseDxgiCopies()
    {
        VkSemaphore* signals=stackalloc VkSemaphore[3];uint count=0;
        for(int i=0;i<3;i++)if(_dxgiReleasePending[i]){_dxgi!.CopyFinished(i,wait:true);signals[count++]=_slots[i].Released;_dxgiReleasePending[i]=false;}
        if(count==0)return;
        var submit=new SubmitInfo{SType=StructureType.SubmitInfo,SignalSemaphoreCount=count,PSignalSemaphores=signals};
        SharedGpuNative.Check(_vk.QueueSubmit(_queue,1,in submit,default),"DxgiReleaseSubmit");_submitted++;_completed=_submitted;
    }

    private LocalGpuRelease PresentDxgi(LocalGpuFrame frame, bool captureDiagnostic,
        Action<LocalGpuRelease>? startNext, Action? recordNext)
    {
        _lastFrameTiming=null;ProfileStart();_lastPresentationPipelined=false;
        var release=new LocalGpuRelease(_connection.Id,frame.Slot,frame.Sequence,Environment.ProcessId);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? rejectedNext=null;
        try
        {
            ReleaseDxgiCopies();
            var slot=_slots[frame.Slot];
            VkSemaphore ready=slot.Ready;var stage=PipelineStageFlags.AllCommandsBit;CommandBuffer command=_command;Fence fence=default;
            var submit=new SubmitInfo{SType=StructureType.SubmitInfo,WaitSemaphoreCount=1,PWaitSemaphores=&ready,PWaitDstStageMask=&stage};
            if(captureDiagnostic)
            {
                SharedGpuNative.Check(_vk.ResetCommandBuffer(_command,0),"PresenterResetCommand");var begin=new CommandBufferBeginInfo{SType=StructureType.CommandBufferBeginInfo,Flags=CommandBufferUsageFlags.OneTimeSubmitBit};SharedGpuNative.Check(_vk.BeginCommandBuffer(_command,in begin),"PresenterBegin");
                SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.General,SlotAcquireFamily,SlotOwnerFamily,0,AccessFlags.TransferReadBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.TransferSrcOptimal,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,0,AccessFlags.TransferReadBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);
                EnsureDiagnosticBuffer();var region=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_connection.Width,_connection.Height,1)};_vk.CmdCopyImageToBuffer(_command,slot.Image,ImageLayout.TransferSrcOptimal,_diagnosticBuffer,1,in region);var hostBarrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=_diagnosticBuffer,Size=Vk.WholeSize,SrcQueueFamilyIndex=SharedGpuNative.IgnoredFamily,DstQueueFamilyIndex=SharedGpuNative.IgnoredFamily,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,&hostBarrier,0,null);
                SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.TransferSrcOptimal,ImageLayout.General,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,AccessFlags.TransferReadBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.General,SlotOwnerFamily,SlotAcquireFamily,AccessFlags.TransferReadBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);
                SharedGpuNative.Check(_vk.EndCommandBuffer(_command),"PresenterEnd");
                submit.CommandBufferCount=1;submit.PCommandBuffers=&command;fence=_fence;SharedGpuNative.Check(_vk.ResetFences(_device,1,in fence),"PresenterResetFence");
            }
            SharedGpuNative.Check(_vk.QueueSubmit(_queue,1,in submit,fence),"DxgiReadySubmit");_submitted++;
            if(captureDiagnostic)CompletePresentCopy(fence);else _completed=_submitted;
            ProfileMark("queue-submit");
            if(recordNext is not null){recordNext();ResumePresentProfile();}
            else if(startNext is not null){try{startNext(release);}catch(Exception error){rejectedNext=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);}ResumePresentProfile();}
            _dxgi!.Present(frame.Slot,_presentMode);_dxgiReleasePending[frame.Slot]=true;
            ProfileMark("queue-present-call");
            _queuedPresents++;if(++_presents==1)DistributionResourceAudit.FirstPresent();
            _lastSequence=frame.Sequence;_lastSlot=frame.Slot;_lastCompletedSequence=frame.Sequence;_lastCompletedSlot=frame.Slot;
            if(captureDiagnostic)ReadDiagnostic(frame.Sequence);
            ProfileMark("present-result");ProfileFinish(frame);
        }
        catch{_fatalPresentFailure=true;throw;}
        rejectedNext?.Throw();
        return release;
    }
    private void StartupStage(string name,ref long start)
    {if(start==0)return;_initializationTimings.Add(new(name,System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds));start=System.Diagnostics.Stopwatch.GetTimestamp();}
    /// <summary>Optional CPU wall-time observations of the presenter's startup stages.</summary>
    public RendererInitializationTiming[] InitializationTimings(){Own();return _initializationTimings.ToArray();}
    private void Own(bool allowPreparedConnection=false){ObjectDisposedException.ThrowIf(_disposed,this);if(Environment.CurrentManagedThreadId!=_ownerThread)throw new RenderContractException("GPU_SHARED_PRESENT_THREAD");if(_fatalPresentFailure)throw new RenderContractException("GPU_SHARED_PRESENTER_FATAL");if(!allowPreparedConnection&&_preparedConnection is not null)throw new RenderContractException("GPU_SHARED_RECONNECT_PENDING");}
    private void LatchFatalPresentFailure(Result result)
    {if(result is Result.ErrorOutOfHostMemory or Result.ErrorOutOfDeviceMemory or Result.ErrorDeviceLost)_fatalPresentFailure=true;}
    private void Created()=>_created++;private void Destroyed()=>_destroyed++;
    private void CreateInstance()
    {
        var available=SharedGpuNative.InstanceExtensions(_vk);_enabledInstanceExtensions.Add("VK_KHR_surface");_enabledInstanceExtensions.Add("VK_KHR_win32_surface");if(!available.Contains("VK_KHR_get_surface_capabilities2"))throw new NotSupportedException("GPU_SHARED_PRESENT_FENCE_INSTANCE_CAPABILITY");_enabledInstanceExtensions.Add("VK_KHR_get_surface_capabilities2");foreach(string name in new[]{"VK_EXT_surface_maintenance1","VK_KHR_surface_maintenance1"})if(available.Contains(name))_enabledInstanceExtensions.Add(name);if(!_enabledInstanceExtensions.Contains("VK_EXT_surface_maintenance1")&&!_enabledInstanceExtensions.Contains("VK_KHR_surface_maintenance1"))throw new NotSupportedException("GPU_SHARED_PRESENT_FENCE_SURFACE_CAPABILITY");
        nint[] names=_enabledInstanceExtensions.Select(Marshal.StringToCoTaskMemUTF8).ToArray();try{byte[] app=Encoding.UTF8.GetBytes("LLMGameEngine-GpuGameView\0");fixed(byte* appName=app)fixed(nint* pointers=names){var application=new ApplicationInfo{SType=StructureType.ApplicationInfo,PApplicationName=appName,PEngineName=appName,ApiVersion=Vk.MakeVersion(1,1,0)};var create=new InstanceCreateInfo{SType=StructureType.InstanceCreateInfo,PApplicationInfo=&application,EnabledExtensionCount=(uint)names.Length,PpEnabledExtensionNames=(byte**)pointers};SharedGpuNative.Check(_vk.CreateInstance(in create,null,out _instance),"PresenterInstance");Created();}}finally{foreach(nint name in names)Marshal.FreeCoTaskMem(name);}
    }
    private void CreateSurface(nint hwnd)
    {
#if ENGINE_ANDROID
        AndroidWindow = hwnd;
        _surface = AndroidVulkan.CreateSurface(_vk, _instance, hwnd);
        Created();
#else
        if(AppleHost.IsCurrent)
        {
            // macOS and iOS: the window handle is the window's CAMetalLayer.
            var metal=new MetalSurfaceCreateInfoEXT{SType=StructureType.MetalSurfaceCreateInfoExt,PLayer=(nint*)hwnd};
            var createMetal=(delegate* unmanaged<Instance,MetalSurfaceCreateInfoEXT*,AllocationCallbacks*,SurfaceKHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkCreateMetalSurfaceEXT");
            SurfaceKHR metalSurface=default;SharedGpuNative.Check(createMetal(_instance,&metal,null,&metalSurface),"MetalSurface");_surface=metalSurface;Created();return;
        }
        var create=new Win32SurfaceCreateInfoKHR{SType=StructureType.Win32SurfaceCreateInfoKhr,Hinstance=SharedGpuNative.GetModuleHandleW(null),Hwnd=hwnd};var fn=(delegate* unmanaged<Instance,Win32SurfaceCreateInfoKHR*,AllocationCallbacks*,SurfaceKHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkCreateWin32SurfaceKHR");SurfaceKHR surface=default;SharedGpuNative.Check(fn(_instance,&create,null,&surface),"Win32Surface");_surface=surface;Created();
#endif
    }
    private void RequireRendererSurfaceSupport()
    {
        var support=(delegate* unmanaged<PhysicalDevice,uint,SurfaceKHR,Bool32*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceSurfaceSupportKHR");
        Bool32 present=default;SharedGpuNative.Check(support(_physical,_family,_surface,&present),"SurfaceSupport");
        if(!present)throw new RenderContractException("GPU_PRESENT_RENDERER_QUEUE",$"The renderer's queue family {_family} cannot present to this window." + (AndroidHost.IsCurrent ? "" : " Use WindowPresentPath.SeparateDevice."));
    }
    private void DestroySurface()
    {
        if (_surface.Handle == 0) return;
        var destroy = (delegate* unmanaged<Instance, SurfaceKHR, AllocationCallbacks*, void>)SharedGpuNative.InstanceProc(_vk, _instance, "vkDestroySurfaceKHR");
        destroy(_instance, _surface, null);
        _surface = default;
        Destroyed();
    }
    private void CreateDevice()
    {
        uint count=0;SharedGpuNative.Check(_vk.EnumeratePhysicalDevices(_instance,ref count,null),"PresenterPhysicalCount");var devices=new PhysicalDevice[count];fixed(PhysicalDevice* p=devices)SharedGpuNative.Check(_vk.EnumeratePhysicalDevices(_instance,ref count,p),"PresenterPhysical");
        foreach(var physical in devices){var uuids=SharedGpuNative.Uuids(_vk,physical);if(uuids.Device==_connection.DeviceUuid&&uuids.Driver==_connection.DriverUuid){_physical=physical;break;}}if(_physical.Handle==0)throw new NotSupportedException("GPU_SHARED_DEVICE_UUID_MISMATCH");var extensions=SharedGpuNative.DeviceExtensions(_vk,_physical);if(!extensions.Contains(SharedGpuNative.MemoryExtension)||!extensions.Contains(SharedGpuNative.SemaphoreExtension)||!extensions.Contains("VK_KHR_swapchain"))throw new NotSupportedException("GPU_SHARED_PRESENTER_EXTENSIONS");SharedGpuNative.ValidateCapabilities(_vk,_physical,_connection.Width,_connection.Height,_localPresentation,_connection.StorageOutput,_connection.AttachmentOutput);
        uint familyCount=0;_vk.GetPhysicalDeviceQueueFamilyProperties(_physical,ref familyCount,null);var families=new QueueFamilyProperties[familyCount];fixed(QueueFamilyProperties* p=families)_vk.GetPhysicalDeviceQueueFamilyProperties(_physical,ref familyCount,p);var support=(delegate* unmanaged<PhysicalDevice,uint,SurfaceKHR,Bool32*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceSurfaceSupportKHR");bool found=false;for(uint i=0;i<familyCount;i++){if((families[i].QueueFlags&QueueFlags.GraphicsBit)==0)continue;Bool32 present=default;SharedGpuNative.Check(support(_physical,i,_surface,&present),"SurfaceSupport");if(present){_family=i;found=true;break;}}if(!found)throw new NotSupportedException("GPU_SHARED_PRESENT_QUEUE");
        _maintenanceExtension=extensions.Contains("VK_KHR_swapchain_maintenance1")&&_enabledInstanceExtensions.Contains("VK_KHR_surface_maintenance1")?"VK_KHR_swapchain_maintenance1":extensions.Contains("VK_EXT_swapchain_maintenance1")&&_enabledInstanceExtensions.Contains("VK_EXT_surface_maintenance1")?"VK_EXT_swapchain_maintenance1":throw new NotSupportedException("GPU_SHARED_PRESENT_FENCE_DEVICE_CAPABILITY");var maintenance=new PhysicalDeviceSwapchainMaintenance1FeaturesKHR{SType=StructureType.PhysicalDeviceSwapchainMaintenance1FeaturesKhr};var features=new PhysicalDeviceFeatures2{SType=StructureType.PhysicalDeviceFeatures2,PNext=&maintenance};_vk.GetPhysicalDeviceFeatures2(_physical,&features);if(!maintenance.SwapchainMaintenance1)throw new NotSupportedException("GPU_SHARED_PRESENT_FENCE_FEATURE");
        var presentIdFeature=new PhysicalDevicePresentIdFeaturesKHR{SType=StructureType.PhysicalDevicePresentIDFeaturesKhr};
        var presentWaitFeature=new PhysicalDevicePresentWaitFeaturesKHR{SType=StructureType.PhysicalDevicePresentWaitFeaturesKhr};
        if(_presentWaitRequested&&_presentMode==RenderPresentMode.Fifo&&extensions.Contains("VK_KHR_present_id")&&extensions.Contains("VK_KHR_present_wait"))
        {
            presentIdFeature.PNext=&presentWaitFeature;var query=new PhysicalDeviceFeatures2{SType=StructureType.PhysicalDeviceFeatures2,PNext=&presentIdFeature};
            _vk.GetPhysicalDeviceFeatures2(_physical,&query);_presentWaitAvailable=presentIdFeature.PresentId&&presentWaitFeature.PresentWait;
        }
        if(_presentWaitAvailable)maintenance.PNext=&presentIdFeature;
        float priority=1;var queue=new DeviceQueueCreateInfo{SType=StructureType.DeviceQueueCreateInfo,QueueFamilyIndex=_family,QueueCount=1,PQueuePriorities=&priority};byte[] memory=Encoding.UTF8.GetBytes(SharedGpuNative.MemoryExtension+"\0"),semaphore=Encoding.UTF8.GetBytes(SharedGpuNative.SemaphoreExtension+"\0"),swapchain=Encoding.UTF8.GetBytes("VK_KHR_swapchain\0"),maintenanceName=Encoding.UTF8.GetBytes(_maintenanceExtension+"\0"),idName=Encoding.UTF8.GetBytes("VK_KHR_present_id\0"),waitName=Encoding.UTF8.GetBytes("VK_KHR_present_wait\0");fixed(byte* m=memory)fixed(byte* s=semaphore)fixed(byte* w=swapchain)fixed(byte* a=maintenanceName)fixed(byte* id=idName)fixed(byte* wait=waitName){byte** names=stackalloc byte*[6]{m,s,w,a,id,wait};var create=new DeviceCreateInfo{SType=StructureType.DeviceCreateInfo,PNext=&maintenance,QueueCreateInfoCount=1,PQueueCreateInfos=&queue,EnabledExtensionCount=_presentWaitAvailable?6u:4u,PpEnabledExtensionNames=names};SharedGpuNative.Check(_vk.CreateDevice(_physical,in create,null,out _device),"PresenterDevice");Created();}_vk.GetDeviceQueue(_device,_family,0,out _queue);
    }
    private void ImportSlots()
    {
        foreach(var descriptor in _connection.Slots)
        {
            var slot=new ConsumerSlot();_slots.Add(slot);var external=new ExternalMemoryImageCreateInfo{SType=StructureType.ExternalMemoryImageCreateInfo,HandleTypes=ExternalMemoryHandleTypeFlags.OpaqueWin32Bit};var create=SharedGpuNative.ImageInfo(_connection.Width,_connection.Height,&external,_connection.StorageOutput,_connection.AttachmentOutput);SharedGpuNative.Check(_vk.CreateImage(_device,in create,null,out slot.Image),"ImportImage");Created();_vk.GetImageMemoryRequirements(_device,slot.Image,out var requirements);_vk.GetPhysicalDeviceMemoryProperties(_physical,out var memoryProperties);if(requirements.Size!=descriptor.AllocationSize||descriptor.MemoryTypeIndex>=memoryProperties.MemoryTypeCount||(requirements.MemoryTypeBits&(1u<<(int)descriptor.MemoryTypeIndex))==0||(memoryProperties.MemoryTypes[(int)descriptor.MemoryTypeIndex].PropertyFlags&MemoryPropertyFlags.DeviceLocalBit)==0)throw new RenderContractException("GPU_SHARED_IMPORT_ALLOCATION");
            var dedicated=new MemoryDedicatedAllocateInfo{SType=StructureType.MemoryDedicatedAllocateInfo,Image=slot.Image};var import=new ImportMemoryWin32HandleInfoKHR{SType=StructureType.ImportMemoryWin32HandleInfoKhr,PNext=&dedicated,HandleType=ExternalMemoryHandleTypeFlags.OpaqueWin32Bit,Handle=(nint)descriptor.MemoryHandle};var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,PNext=&import,AllocationSize=descriptor.AllocationSize,MemoryTypeIndex=descriptor.MemoryTypeIndex};SharedGpuNative.Check(_vk.AllocateMemory(_device,in allocate,null,out slot.Memory),"ImportMemory");Created();slot.Allocation=descriptor.AllocationSize;_allocation+=(long)slot.Allocation;_peakAllocation=Math.Max(_allocation,_peakAllocation);CloseImported(descriptor.MemoryHandle);SharedGpuNative.Check(_vk.BindImageMemory(_device,slot.Image,slot.Memory,0),"ImportBind");
            var semaphore=new SemaphoreCreateInfo{SType=StructureType.SemaphoreCreateInfo};SharedGpuNative.Check(_vk.CreateSemaphore(_device,in semaphore,null,out slot.Ready),"ImportReadyCreate");Created();SharedGpuNative.ImportSemaphore(_vk,_device,slot.Ready,(nint)descriptor.ReadyHandle);CloseImported(descriptor.ReadyHandle);SharedGpuNative.Check(_vk.CreateSemaphore(_device,in semaphore,null,out slot.Released),"ImportReleasedCreate");Created();SharedGpuNative.ImportSemaphore(_vk,_device,slot.Released,(nint)descriptor.ReleasedHandle);CloseImported(descriptor.ReleasedHandle);
        }
    }
    private void CloseImported(long handle){if(_pendingHandles.Contains(handle)){if(!SharedGpuNative.CloseHandle((nint)handle))throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(),"GPU_SHARED_CLOSE_IMPORTED_HANDLE");_pendingHandles.Remove(handle);_closed++;}}
    private void ClosePending(){foreach(long handle in _pendingHandles)if(SharedGpuNative.CloseHandle((nint)handle))_closed++;_pendingHandles.Clear();}
    private void CreateCommands()
    {var pool=new CommandPoolCreateInfo{SType=StructureType.CommandPoolCreateInfo,QueueFamilyIndex=_family,Flags=CommandPoolCreateFlags.ResetCommandBufferBit};SharedGpuNative.Check(_vk.CreateCommandPool(_device,in pool,null,out _pool),"PresenterPool");Created();var command=new CommandBufferAllocateInfo{SType=StructureType.CommandBufferAllocateInfo,CommandPool=_pool,Level=CommandBufferLevel.Primary,CommandBufferCount=1};SharedGpuNative.Check(_vk.AllocateCommandBuffers(_device,in command,out _command),"PresenterCommand");var fence=new FenceCreateInfo{SType=StructureType.FenceCreateInfo};SharedGpuNative.Check(_vk.CreateFence(_device,in fence,null,out _fence),"PresenterFence");Created();var semaphore=new SemaphoreCreateInfo{SType=StructureType.SemaphoreCreateInfo};SharedGpuNative.Check(_vk.CreateSemaphore(_device,in semaphore,null,out _acquired),"PresenterAcquire");Created();CreatePresentContext();}
    private void CreatePresentContext()
    {
        var context=new PresentContext();_presentContexts.Add(context);
        var fence=new FenceCreateInfo{SType=StructureType.FenceCreateInfo};SharedGpuNative.Check(_vk.CreateFence(_device,in fence,null,out var presentFence),"PresenterPresentFence");context.Fence=presentFence;Created();
        var semaphore=new SemaphoreCreateInfo{SType=StructureType.SemaphoreCreateInfo};SharedGpuNative.Check(_vk.CreateSemaphore(_device,in semaphore,null,out var rendered),"PresenterRendered");context.Rendered=rendered;Created();
    }
    /// <summary>Prepare two or three bounded Present contexts. Draw completion and source release remain synchronous.</summary>
    public void PreparePipelinedPresentation(int contextCount=3)
    {
        Own();if(contextCount is <2 or >3)throw new RenderContractException("GPU_SHARED_PRESENT_CONTEXT_COUNT");
        if(_pipelinedContextCount!=0){if(_pipelinedContextCount!=contextCount)throw new RenderContractException("GPU_SHARED_PRESENT_CONTEXT_CONFIGURATION");return;}
        DrainPresentContexts();int original=_presentContexts.Count;
        try{while(_presentContexts.Count<contextCount)CreatePresentContext();_pipelinedContextCount=contextCount;_presentCursor=0;}
        catch{for(int i=original;i<_presentContexts.Count;i++)DestroyPresentContext(_presentContexts[i]);_presentContexts.RemoveRange(original,_presentContexts.Count-original);throw;}
    }
    private SurfaceCapabilitiesKHR SurfaceCapabilities()
    {
        var query = (delegate* unmanaged<PhysicalDevice,SurfaceKHR,SurfaceCapabilitiesKHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        SurfaceCapabilitiesKHR capabilities = default;
        SharedGpuNative.Check(query(_physical, _surface, &capabilities), "SurfaceCapabilities");
        return capabilities;
    }

    internal void ValidatePresentationExtent(uint width, uint height)
    {
        Own();
        ValidateSurfaceExtent(SurfaceCapabilities(), width, height);
    }

    private static void ValidateSurfaceExtent(SurfaceCapabilitiesKHR capabilities, uint width, uint height)
    {
        // A fixed Win32 surface can expose min=max=the current client size. Its
        // swapchain uses that size while the producer image has its own device limits.
        if (capabilities.CurrentExtent.Width != uint.MaxValue)
        {
            width = capabilities.CurrentExtent.Width;
            height = capabilities.CurrentExtent.Height;
        }
        var maximum = capabilities.MaxImageExtent;
        if (width > maximum.Width || height > maximum.Height)
            throw new RenderContractException("GPU_PRESENT_SURFACE_EXTENT", $"requested {width}x{height}; surface maximum {maximum.Width}x{maximum.Height}.");
    }

    private void CreateSwapchain(uint width,uint height,bool validateExtent=false)
    {
        var presentModesFn=(delegate* unmanaged<PhysicalDevice,SurfaceKHR,uint*,PresentModeKHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceSurfacePresentModesKHR");
        uint modeCount=0;SharedGpuNative.Check(presentModesFn(_physical,_surface,&modeCount,null),"SurfacePresentModeCount");
        var modes=new PresentModeKHR[modeCount];fixed(PresentModeKHR* modeValues=modes)SharedGpuNative.Check(presentModesFn(_physical,_surface,&modeCount,modeValues),"SurfacePresentModes");
        PresentModeKHR requested=SelectPresentMode(_swapchainBaseMode,modes,_connection.DeviceUuid,_connection.DriverUuid);
        _compatiblePresentModes=_dynamicPresentModes?QueryCompatiblePresentModes(requested,modes):[];
        var capabilities = SurfaceCapabilities();
        if (validateExtent) ValidateSurfaceExtent(capabilities, width, height);
        if((capabilities.SupportedUsageFlags&ImageUsageFlags.TransferDstBit)==0)throw new NotSupportedException("GPU_SHARED_SWAPCHAIN_TRANSFER");
        uint count=0;var formatsFn=(delegate* unmanaged<PhysicalDevice,SurfaceKHR,uint*,SurfaceFormatKHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceSurfaceFormatsKHR");SharedGpuNative.Check(formatsFn(_physical,_surface,&count,null),"SurfaceFormatCount");var formats=new SurfaceFormatKHR[count];fixed(SurfaceFormatKHR* p=formats)SharedGpuNative.Check(formatsFn(_physical,_surface,&count,p),"SurfaceFormats");SurfaceFormatKHR selected=default;foreach(var format in formats){if(format.Format==Format.R8G8B8A8Unorm||format.Format==Format.B8G8R8A8Unorm){selected=format;break;}}if(formats.Length==1&&formats[0].Format==Format.Undefined)selected=new(Format.R8G8B8A8Unorm,formats[0].ColorSpace);if(selected.Format==default)throw new NotSupportedException("GPU_SHARED_SURFACE_UNORM_FORMAT");_vk.GetPhysicalDeviceFormatProperties(_physical,selected.Format,out var formatProperties);if((formatProperties.OptimalTilingFeatures&FormatFeatureFlags.BlitDstBit)==0)throw new NotSupportedException("GPU_SHARED_SURFACE_BLIT");
        _extent=capabilities.CurrentExtent.Width!=uint.MaxValue?capabilities.CurrentExtent:new(Math.Clamp(width,capabilities.MinImageExtent.Width,capabilities.MaxImageExtent.Width),Math.Clamp(height,capabilities.MinImageExtent.Height,capabilities.MaxImageExtent.Height));if(_extent.Width==0||_extent.Height==0)throw new RenderContractException("GPU_SHARED_MINIMIZED");uint imageCount=Math.Max(3,capabilities.MinImageCount);if(capabilities.MaxImageCount!=0)imageCount=Math.Min(imageCount,capabilities.MaxImageCount);CompositeAlphaFlagsKHR alpha=CompositeAlphaFlagsKHR.OpaqueBitKhr;if((capabilities.SupportedCompositeAlpha&alpha)==0){foreach(var option in new[]{CompositeAlphaFlagsKHR.PreMultipliedBitKhr,CompositeAlphaFlagsKHR.PostMultipliedBitKhr,CompositeAlphaFlagsKHR.InheritBitKhr})if((capabilities.SupportedCompositeAlpha&option)!=0){alpha=option;break;}}
        var create=new SwapchainCreateInfoKHR{SType=StructureType.SwapchainCreateInfoKhr,Surface=_surface,MinImageCount=imageCount,ImageFormat=selected.Format,ImageColorSpace=selected.ColorSpace,ImageExtent=_extent,ImageArrayLayers=1,ImageUsage=ImageUsageFlags.TransferDstBit,ImageSharingMode=SharingMode.Exclusive,PreTransform=capabilities.CurrentTransform,CompositeAlpha=alpha,PresentMode=requested,Clipped=true};
#if ENGINE_ANDROID
        // The WebGL framebuffer is in SurfaceView coordinates. Let the Android
        // compositor rotate it to the panel's physical orientation.
        create.PreTransform = SurfaceTransformFlagsKHR.IdentityBitKhr;
#endif
        var createFn=(delegate* unmanaged<Device,SwapchainCreateInfoKHR*,AllocationCallbacks*,SwapchainKHR*,Result>)SharedGpuNative.DeviceProc(_vk,_device,"vkCreateSwapchainKHR");SwapchainKHR swapchain=default;
        fixed(PresentModeKHR* dynamicModes=_compatiblePresentModes)
        {
            var compatible=new SwapchainPresentModesCreateInfoKHR{SType=StructureType.SwapchainPresentModesCreateInfoKhr,PresentModeCount=(uint)_compatiblePresentModes.Length,PPresentModes=dynamicModes};
            if(_dynamicPresentModes)create.PNext=&compatible;
            SharedGpuNative.Check(createFn(_device,&create,null,&swapchain),"CreateSwapchain");
        }
        _swapchain=swapchain;Created();_surfaceFormat=selected.Format;
        var imagesFn=(delegate* unmanaged<Device,SwapchainKHR,uint*,Image*,Result>)SharedGpuNative.DeviceProc(_vk,_device,"vkGetSwapchainImagesKHR");count=0;SharedGpuNative.Check(imagesFn(_device,_swapchain,&count,null),"SwapchainImagesCount");_swapImages=new Image[count];fixed(Image* p=_swapImages)SharedGpuNative.Check(imagesFn(_device,_swapchain,&count,p),"SwapchainImages");_swapInitialized=new bool[count];
    }
    private PresentModeKHR[] QueryCompatiblePresentModes(PresentModeKHR initial,IReadOnlyCollection<PresentModeKHR> supported)
    {
        var query=(delegate* unmanaged<PhysicalDevice,PhysicalDeviceSurfaceInfo2KHR*,SurfaceCapabilities2KHR*,Result>)SharedGpuNative.InstanceProc(_vk,_instance,"vkGetPhysicalDeviceSurfaceCapabilities2KHR");
        var requested=new SurfacePresentModeKHR{SType=StructureType.SurfacePresentModeKhr,PresentMode=initial};
        var surface=new PhysicalDeviceSurfaceInfo2KHR{SType=StructureType.PhysicalDeviceSurfaceInfo2Khr,PNext=&requested,Surface=_surface};
        var compatible=new SurfacePresentModeCompatibilityKHR{SType=StructureType.SurfacePresentModeCompatibilityKhr};
        var capabilities=new SurfaceCapabilities2KHR{SType=StructureType.SurfaceCapabilities2Khr,PNext=&compatible};
        SharedGpuNative.Check(query(_physical,&surface,&capabilities),"SurfacePresentModeCompatibilityCount");
        if(compatible.PresentModeCount is 0 or >256)throw new RenderContractException("GPU_PRESENT_MODE_COMPATIBILITY_COUNT");
        var values=new PresentModeKHR[compatible.PresentModeCount];
        fixed(PresentModeKHR* p=values){compatible.PPresentModes=p;SharedGpuNative.Check(query(_physical,&surface,&capabilities),"SurfacePresentModeCompatibility");}
        var result=values.Take(checked((int)compatible.PresentModeCount)).Where(value=>supported.Contains(value) && value is PresentModeKHR.FifoKhr or PresentModeKHR.MailboxKhr or PresentModeKHR.ImmediateKhr).Distinct().ToArray();
        if(!result.Contains(initial))throw new RenderContractException("GPU_PRESENT_MODE_COMPATIBILITY_INITIAL");
        return result;
    }
    /// <summary>Change only among modes declared compatible when the swapchain was created.</summary>
    public void SetPresentMode(RenderPresentMode mode)
    {
        Own();if(!_dynamicPresentModes)throw new RenderContractException("GPU_PRESENT_MODE_DYNAMIC_DISABLED");
        SelectPresentMode(mode,_compatiblePresentModes,_connection.DeviceUuid,_connection.DriverUuid);
        _presentMode=mode;
    }
    internal static PresentModeKHR SelectPresentMode(RenderPresentMode mode,IReadOnlyCollection<PresentModeKHR> modes,string device,string driver)
    {
        PresentModeKHR requested=mode switch
        {
            RenderPresentMode.Fifo=>PresentModeKHR.FifoKhr,
            RenderPresentMode.Mailbox=>PresentModeKHR.MailboxKhr,
            RenderPresentMode.Immediate=>PresentModeKHR.ImmediateKhr,
            _=>throw new RenderContractException("GPU_PRESENT_MODE_INVALID",$"requested={(int)mode}")
        };
        if(!modes.Contains(requested))throw new RenderContractException("GPU_PRESENT_MODE_UNSUPPORTED",$"requested={mode}; available={string.Join(',',modes)}; device={device}; driver={driver}");
        return requested;
    }
    public void Resize(uint width,uint height){Own();if(_dxgi is not null)return;/* DXGI stretches the output-sized buffers to the client area. */DrainPresentContexts();SharedGpuNative.Check(_vk.DeviceWaitIdle(_device),"PresenterResizeIdle");DestroySwapchain();CreateSwapchain(width,height);}
    internal SharedGpuRelease Discard(SharedGpuFrame frame)
    {
        Own();
        ValidateFrame(frame);
        var slot = _slots[frame.Slot];
        VkSemaphore ready = slot.Ready, released = slot.Released;
        var stage = PipelineStageFlags.AllCommandsBit;
        var submit = new SubmitInfo
        {
            SType = StructureType.SubmitInfo, WaitSemaphoreCount = 1, PWaitSemaphores = &ready, PWaitDstStageMask = &stage,
            SignalSemaphoreCount = 1, PSignalSemaphores = &released
        };
        Fence fence = _fence;
        SharedGpuNative.Check(_vk.ResetFences(_device, 1, in fence), "DiscardResetFence");
        SharedGpuNative.Check(_vk.QueueSubmit(_queue, 1, in submit, fence), "DiscardSubmit");
        _submitted++;
        CompletePresentCopy(fence);
        _lastSequence = frame.Sequence;
        return new(_connection.Id, frame.Slot, frame.Sequence, Environment.ProcessId);
    }

    private void ValidateFrame(SharedGpuFrame frame) => ValidateFrame(LocalGpuFrame.From(frame));

    private void ValidateFrame(LocalGpuFrame frame)
    {
        if (frame.ConnectionId != _connection.Id || frame.Slot < 0 || frame.Slot >= _slots.Count ||
            frame.Sequence <= _lastSequence || frame.Width != _connection.Width || frame.Height != _connection.Height)
            throw new RenderContractException("GPU_SHARED_PRESENT_FRAME");
    }

    public SharedGpuRelease Present(SharedGpuFrame frame,bool captureDiagnostic=false)
        =>PresentCore(frame,captureDiagnostic,false,1);
    // The local BeginPresent loop can leave IMMEDIATE retirement pending until it reuses
    // the same context. The source copy and its release still complete before returning.
    internal SharedGpuRelease PresentBeforeNextLocalFrame(SharedGpuFrame frame)
        => PresentCore(frame, false, false, 1, deferRetirement: _presentMode == RenderPresentMode.Immediate);
    // The copy must finish before the producer reuses its shared slot. QueuePresent then needs
    // only the swapchain image and the present context, so the next producer draw can already run.
    // The callback receives the release as a value; no public release record is created per frame.
    internal void PresentBeforeNextLocalFrame(SharedGpuFrame frame, Action<LocalGpuRelease> startNext)
        => PresentCore(LocalGpuFrame.From(frame), false, false, 1, null, deferRetirement: true, startNext: startNext);
    // Two producer commands use three shared images. Record into the spare image while the
    // present copy consumes the oldest one. The returned release still proves copy completion.
    internal LocalGpuRelease PresentOverlappingLocalFrame(LocalGpuFrame frame, Action recordNext)
        => PresentCore(frame, false, false, 1, null, deferRetirement: true, recordNext: recordNext);
    internal LocalGpuRelease PresentBeforeNextLocalFrame(LocalGpuFrame frame)
        => PresentCore(frame, false, false, 1, null, deferRetirement: _presentMode == RenderPresentMode.Immediate);
    internal LocalGpuRelease PresentLocal(LocalGpuFrame frame, bool capture)
        => PresentCore(frame, capture, false, 1, null);
    /// <summary>Queue a Present using a bounded context ring. Returned release proves the source copy's draw Fence;
    /// PresentCount advances only when its maintenance1 resource-retirement Fence is observed complete;
    /// this is not proof that physical presentation or scanout has finished.</summary>
    public SharedGpuRelease PresentPipelined(SharedGpuFrame frame,bool captureDiagnostic=false,int contextCount=3)
        =>PresentCore(frame,captureDiagnostic,true,contextCount);
    private SharedGpuRelease PresentCore(SharedGpuFrame frame,bool captureDiagnostic,bool pipelined,int contextCount,
        bool deferRetirement=false, bool requirePresent=false, Action? recordNext=null)
    {
        var info = LocalGpuFrame.From(frame);
        var release = new SharedGpuRelease(_connection.Id, frame.Slot, frame.Sequence, Environment.ProcessId);
        PresentCore(info, captureDiagnostic, pipelined, contextCount, release, deferRetirement, null, requirePresent, recordNext);
        return release;
    }

    private LocalGpuRelease PresentCore(LocalGpuFrame frame, bool captureDiagnostic, bool pipelined, int contextCount,
        SharedGpuRelease? exported, bool deferRetirement = false, Action<LocalGpuRelease>? startNext = null,
        bool requirePresent = false, Action? recordNext = null, bool queued = false)
    {
        Own(); ValidateFrame(frame);
        if(_dxgi is not null)return PresentDxgi(frame,captureDiagnostic,startNext,recordNext);
        _lastFrameTiming=null;long timingStart=FrameTimingClock();
        if(pipelined)PreparePipelinedPresentation(contextCount);
        var release = new LocalGpuRelease(_connection.Id, frame.Slot, frame.Sequence, Environment.ProcessId);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? rejectedNext = null;
        bool presentOutOfDate = false, imageAcquiredForCopy = false;
        var synchronous = (_command, _fence, _acquired);
        try
        {
#if ENGINE_ANDROID
        // The SurfaceView can change while the UI is waiting for the render worker.
        // Retry a transient loss with the still-held window, never an old generation.
        if (_surface.Handle == 0) RecreateAndroidSurface();
#endif
        ProfileStart();_lastPresentationPipelined=pipelined;
        if(pipelined||deferRetirement)PollPresentContexts();else DrainPresentContexts();
        int contextIndex=pipelined?_presentCursor:0;var context=_presentContexts[contextIndex];
        RetirePresentContext(context,contextIndex,true);if(pipelined)_presentCursor=(contextIndex+1)%_pipelinedContextCount;
        if(queued){PrepareQueuedCopy(context);(_command,_fence,_acquired)=(context.Command,context.CopyFence,context.Acquired);}
        long contextReady=FrameTimingClock();ProfileMark("present-context-reuse");var slot=_slots[frame.Slot];uint imageIndex=0;var acquire=(delegate* unmanaged<Device,SwapchainKHR,ulong,VkSemaphore,Fence,uint*,Result>)(_acquireNextImage != 0 ? _acquireNextImage : _acquireNextImage = SharedGpuNative.DeviceProc(_vk,_device,"vkAcquireNextImageKHR"));Result acquired=acquire(_device,_swapchain,10_000_000_000,_acquired,default,&imageIndex);if(acquired==Result.ErrorOutOfDateKhr){Resize(_connection.Width,_connection.Height);acquired=acquire(_device,_swapchain,10_000_000_000,_acquired,default,&imageIndex);}if(acquired!=Result.Success&&acquired!=Result.SuboptimalKhr)SharedGpuNative.Check(acquired,"AcquireImage");
        imageAcquiredForCopy = true;
        long imageAcquired=FrameTimingClock();ProfileMark("acquire-image");SharedGpuNative.Check(_vk.ResetCommandBuffer(_command,0),"PresenterResetCommand");var begin=new CommandBufferBeginInfo{SType=StructureType.CommandBufferBeginInfo,Flags=CommandBufferUsageFlags.OneTimeSubmitBit};SharedGpuNative.Check(_vk.BeginCommandBuffer(_command,in begin),"PresenterBegin");
        SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.General,SlotAcquireFamily,SlotOwnerFamily,0,AccessFlags.TransferReadBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.TransferSrcOptimal,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,0,AccessFlags.TransferReadBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);
        var destination=_swapImages[imageIndex];SharedGpuNative.Barrier(_vk,_command,destination,_swapInitialized[imageIndex]?ImageLayout.PresentSrcKhr:ImageLayout.Undefined,ImageLayout.TransferDstOptimal,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,0,AccessFlags.TransferWriteBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);SharedGpuNative.Blit(_vk,_command,slot.Image,_connection.Width,_connection.Height,destination,_extent.Width,_extent.Height,_fitOutputToSurface);SharedGpuNative.Barrier(_vk,_command,destination,ImageLayout.TransferDstOptimal,ImageLayout.PresentSrcKhr,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,AccessFlags.TransferWriteBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);
        if(captureDiagnostic){EnsureDiagnosticBuffer();RecordDiagnosticCopy(slot.Image);}
        SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.TransferSrcOptimal,ImageLayout.General,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,AccessFlags.TransferReadBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.General,SlotOwnerFamily,SlotAcquireFamily,AccessFlags.TransferReadBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);
        long recorded=FrameTimingClock();ProfileMark("command-record");SharedGpuNative.Check(_vk.EndCommandBuffer(_command),"PresenterEnd");Fence fence=_fence;SharedGpuNative.Check(_vk.ResetFences(_device,1,in fence),"PresenterResetFence");VkSemaphore* waits=stackalloc VkSemaphore[2]{slot.Ready,_acquired};PipelineStageFlags* stages=stackalloc PipelineStageFlags[2]{PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit};VkSemaphore* signals=stackalloc VkSemaphore[2]{context.Rendered,slot.Released};CommandBuffer command=_command;var submit=new SubmitInfo{SType=StructureType.SubmitInfo,WaitSemaphoreCount=2,PWaitSemaphores=waits,PWaitDstStageMask=stages,CommandBufferCount=1,PCommandBuffers=&command,SignalSemaphoreCount=2,PSignalSemaphores=signals};SharedGpuNative.Check(_vk.QueueSubmit(_queue,1,in submit,_fence),"PresenterSubmit");_submitted++;if(queued){context.CopyPending=true;context.CopySubmit=_submitted;context.ConnectionId=frame.ConnectionId;context.Sequence=frame.Sequence;}long submitted=FrameTimingClock();ProfileMark("queue-submit");
        long copyFenceObserved = 0;
        if (recordNext is not null)
        {
            recordNext();
            ResumePresentProfile();
            copyFenceObserved = CompletePresentCopy(fence);
        }
        else if (startNext is not null)
        {
            copyFenceObserved = CompletePresentCopy(fence);
            try { startNext(release); }
            catch (Exception error) { rejectedNext = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error); }
            ResumePresentProfile();
        }
        VkSemaphore rendered=context.Rendered;SwapchainKHR swapchain=_swapchain;Fence presentFence=context.Fence;SharedGpuNative.Check(_vk.ResetFences(_device,1,in presentFence),"PresenterPresentFenceReset");ulong presentId=_presentWaitAvailable?checked(_lastPresentId+1):0;var presentIdInfo=new PresentIdKHR{SType=StructureType.PresentIDKhr,SwapchainCount=1,PPresentIds=&presentId};var presentFenceInfo=new SwapchainPresentFenceInfoKHR{SType=StructureType.SwapchainPresentFenceInfoKhr,PNext=_presentWaitAvailable?&presentIdInfo:null,SwapchainCount=1,PFences=&presentFence};
        PresentModeKHR currentMode=_dynamicPresentModes?SelectPresentMode(_presentMode,_compatiblePresentModes,_connection.DeviceUuid,_connection.DriverUuid):default;
        var presentModeInfo=new SwapchainPresentModeInfoKHR{SType=StructureType.SwapchainPresentModeInfoKhr,PNext=&presentFenceInfo,SwapchainCount=1,PPresentModes=&currentMode};
        var present=new PresentInfoKHR{SType=StructureType.PresentInfoKhr,PNext=_dynamicPresentModes?(void*)&presentModeInfo:&presentFenceInfo,WaitSemaphoreCount=1,PWaitSemaphores=&rendered,SwapchainCount=1,PSwapchains=&swapchain,PImageIndices=&imageIndex};var presentFn=(delegate* unmanaged<Queue,PresentInfoKHR*,Result>)(_queuePresent != 0 ? _queuePresent : _queuePresent = SharedGpuNative.DeviceProc(_vk,_device,"vkQueuePresentKHR"));Result result=presentFn(_queue,&present);if(_presentWaitAvailable&&result is Result.Success or Result.SuboptimalKhr){_lastPresentId=presentId;_lastPresentQueuedTicks=System.Diagnostics.Stopwatch.GetTimestamp();}long presentReturned=FrameTimingClock();ProfileMark("queue-present-call");
        LatchFatalPresentFailure(result); // OOM may leave Rendered signalled and unconsumed; this owner can only be disposed.
        context.Pending=result is not(Result.ErrorOutOfHostMemory or Result.ErrorOutOfDeviceMemory or Result.ErrorDeviceLost);context.Countable=result is Result.Success or Result.SuboptimalKhr;context.ConnectionId=frame.ConnectionId;context.Sequence=frame.Sequence;context.SourceSlot=frame.Slot;context.ImageIndex=imageIndex;context.PresentResult=result;if(context.Countable)_queuedPresents++;
        int pending=0;foreach(var c in _presentContexts)if(c.Pending)pending++;_peakPendingPresents=Math.Max(_peakPendingPresents,pending);
        if (startNext is null && recordNext is null && !queued) copyFenceObserved = CompletePresentCopy(fence);
        // The next call polls and waits only if the sole context is still busy.
        if (!deferRetirement)
        {
            if (!pipelined || captureDiagnostic) DrainPresentContexts(); else PollPresentContexts();
        }
        long retirementChecked=FrameTimingClock();
        ProfileMark(deferRetirement ? "present-fence-deferred" : pipelined && !captureDiagnostic ? "present-fence-poll" : "present-fence-wait");
        if(result!=Result.Success&&result!=Result.SuboptimalKhr&&result!=Result.ErrorOutOfDateKhr)SharedGpuNative.Check(result,"QueuePresent");_swapInitialized[imageIndex]=true;_lastSequence=frame.Sequence;_lastSlot=frame.Slot;if(captureDiagnostic)ReadDiagnostic(frame.Sequence);presentOutOfDate = result == Result.ErrorOutOfDateKhr;
        if ((!requirePresent || !presentOutOfDate) && (presentOutOfDate || result == Result.SuboptimalKhr || acquired == Result.SuboptimalKhr))
            Resize(_connection.Width,_connection.Height);
        ProfileMark("present-result");ProfileFinish(frame);if(_frameTimingEnabled)_lastFrameTiming=new(frame.Sequence,timingStart,contextReady,imageAcquired,recorded,submitted,presentReturned,copyFenceObserved,retirementChecked,FrameTimingClock(),System.Diagnostics.Stopwatch.Frequency);
        if(PresentTrace is not null){TracePresentFrame(frame.Sequence,presentId,acquired,result);TracePollPresents();}
        }
#if ENGINE_ANDROID
        catch (Exception change) when (AndroidSurfaceUnavailable(change))
        {
            // Before acquire succeeds, the producer's Ready still needs a matching
            // wait and Released signal. A rejected QueuePresent already enqueued them
            // and its maintenance fence, so never submit that pair a second time.
            if (!imageAcquiredForCopy)
            {
                Discard(frame.Export());
                if (captureDiagnostic) CaptureQueuedFrame(frame);
            }
            else
            {
                _lastSequence = frame.Sequence; _lastSlot = frame.Slot;
                if (captureDiagnostic && _diagnosticSequence != frame.Sequence) ReadDiagnostic(frame.Sequence);
            }
            RetireAndroidSurface();
        }
#endif
        catch
        {
            // Once acquired, a partial native submission may have consumed or signalled a binary semaphore.
            if (!requirePresent || imageAcquiredForCopy) _fatalPresentFailure = true;
            throw;
        }
        finally { (_command, _fence, _acquired) = synchronous; }
        if (requirePresent && presentOutOfDate)
            throw new RenderContractException("GPU_PRESENT_RESIZE_SURFACE_CHANGED", "The trial frame was rejected by the window surface.");
        // A rejected next draw still presents the already copied frame and leaves the presenter reusable.
        rejectedNext?.Throw();
        return release;
    }

    private long CompletePresentCopy(Fence fence)
    {
        SharedGpuNative.Check(_vk.WaitForFences(_device, 1, in fence, true, 10_000_000_000), "PresenterFenceWait");
        _completed = _submitted;
        long observed = FrameTimingClock();
        ProfileMark("draw-fence-wait");
        return observed;
    }
    private bool RetirePresentContext(PresentContext context,int index,bool wait)
    {
        if(!context.Pending)return true;Fence fence=context.Fence;
        Result result=wait?_vk.WaitForFences(_device,1,in fence,true,10_000_000_000):_vk.GetFenceStatus(_device,fence);
        if(!wait&&result==Result.NotReady)return false;LatchFatalPresentFailure(result);SharedGpuNative.Check(result,wait?"PresenterPresentFenceWait":"PresenterPresentFenceStatus");
        context.Pending=false;_presentFenceCompletions++;if(wait)_presentFenceWaits++;
        if(context.Countable)
        {
            if (++_presents == 1) DistributionResourceAudit.FirstPresent();
            if(context.ConnectionId==_connection.Id&&context.Sequence>_lastCompletedSequence){_lastCompletedSequence=context.Sequence;_lastCompletedSlot=context.SourceSlot;}
        }
        var receipt=new SharedGpuPresentCompletion(context.ConnectionId,context.Sequence,context.SourceSlot,index,context.ImageIndex,fence.Handle,(int)context.PresentResult,wait,System.Diagnostics.Stopwatch.GetTimestamp());
        _presentCompletionRing[(int)(_presentCompletionRecords%_presentCompletionRing.Length)]=receipt;_presentCompletionRecords++;ProfilePresentCompletion(receipt);return true;
    }
    private void PollPresentContexts()
    {
        // Observe in submission order so LastCompletedSequence never gets ahead of an unobserved earlier Present.
        for(;;){int oldest=-1;for(int i=0;i<_presentContexts.Count;i++)if(_presentContexts[i].Pending&&(oldest<0||_presentContexts[i].Sequence<_presentContexts[oldest].Sequence))oldest=i;if(oldest<0||!RetirePresentContext(_presentContexts[oldest],oldest,false))return;}
    }
    private void DrainPresentContexts()
    {for(;;){int oldest=-1;for(int i=0;i<_presentContexts.Count;i++)if(_presentContexts[i].Pending&&(oldest<0||_presentContexts[i].Sequence<_presentContexts[oldest].Sequence))oldest=i;if(oldest<0)return;RetirePresentContext(_presentContexts[oldest],oldest,true);}}
    /// <summary>Refresh Present resource-retirement receipts without blocking, drawing, consuming a ready semaphore, or advancing History.</summary>
    public SharedGpuPresentObservation PollPresentCompletions(){Own();PollPresentContexts();return Observation();}
    /// <summary>Drain all pending Present resource-retirement Fences without requesting an extra rendered frame.</summary>
    public SharedGpuPresentObservation DrainPresents(){Own();DrainPresentContexts();return Observation();}
    // A bounded wait is used only when a ready producer frame would otherwise run ahead of FIFO.
    internal void PaceReadyFrame()
    {
        Own();if(!_presentWaitAvailable||_lastPresentId==0)return;
        var fn=(delegate* unmanaged<Device,SwapchainKHR,ulong,ulong,Result>)SharedGpuNative.DeviceProc(_vk,_device,"vkWaitForPresentKHR");
        TracePollPresents();long traceStart=PresentTrace is null?0:System.Diagnostics.Stopwatch.GetTimestamp();
        Result result=fn(_device,_swapchain,_lastPresentId,PresentWaitTimeoutNs());
        if(PresentTrace is not null)TracePresentWait(traceStart,System.Diagnostics.Stopwatch.GetTimestamp(),_lastPresentId,result);
        HandlePresentWaitResult(result);
    }
    // The deadline counts from when the awaited Present was queued, not from this call: 1.5 refresh periods at 60 Hz.
    // A paced frame is queued just after the previous one is shown and is shown about one period later (measured
    // 16.5 ms median, 17.9 ms p95), so a 16.67 ms wait from the call timed out on the jitter (J7 step 7).
    private const long PresentWaitDeadlineNs=25_000_000;
    internal ulong PresentWaitTimeoutNs()
    {
        long elapsedNs=(long)((System.Diagnostics.Stopwatch.GetTimestamp()-_lastPresentQueuedTicks)*(1e9/System.Diagnostics.Stopwatch.Frequency));
        return (ulong)Math.Clamp(PresentWaitDeadlineNs-elapsedNs,0,PresentWaitDeadlineNs);
    }
    // The probe injects result codes here to exercise swapchain recreation on a real device.
    internal void HandlePresentWaitResult(Result result)
    {
        Own();
        if(result==Result.Timeout){_presentWaitTimeouts++;return;}
        if(result==Result.ErrorOutOfDateKhr)
        {
            // If recreation fails after retiring the old swapchain, it is unsafe to reuse this owner.
            try{Resize(_connection.Width,_connection.Height);}catch{_fatalPresentFailure=true;throw;}
            return;
        }
        if(result==Result.SuboptimalKhr){_presentWaitCompleted++;return;}
        LatchFatalPresentFailure(result);SharedGpuNative.Check(result,"PresentWait");_presentWaitCompleted++;
    }
    /// <summary>Owned copy of the last 512 maintenance1 Present resource-retirement Fence receipts.</summary>
    public SharedGpuPresentCompletion[] LastPresentCompletions()
    {int count=(int)Math.Min(_presentCompletionRecords,_presentCompletionRing.Length);var result=new SharedGpuPresentCompletion[count];long first=_presentCompletionRecords-count;for(int i=0;i<count;i++)result[i]=_presentCompletionRing[(int)((first+i)%_presentCompletionRing.Length)];return result;}
    private void DestroyPresentContext(PresentContext context)
    {DestroyQueuedCopy(context);if(context.Rendered.Handle!=0){_vk.DestroySemaphore(_device,context.Rendered,null);Destroyed();context.Rendered=default;}if(context.Fence.Handle!=0){_vk.DestroyFence(_device,context.Fence,null);Destroyed();context.Fence=default;}}
    private void RecordDiagnosticCopy(Image source)
    {var region=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_connection.Width,_connection.Height,1)};_vk.CmdCopyImageToBuffer(_command,source,ImageLayout.TransferSrcOptimal,_diagnosticBuffer,1,in region);var hostBarrier=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,Buffer=_diagnosticBuffer,Size=Vk.WholeSize,SrcQueueFamilyIndex=SharedGpuNative.IgnoredFamily,DstQueueFamilyIndex=SharedGpuNative.IgnoredFamily,SrcAccessMask=AccessFlags.TransferWriteBit,DstAccessMask=AccessFlags.HostReadBit};_vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,&hostBarrier,0,null);}
    private void EnsureDiagnosticBuffer()
    {
        if(_diagnosticBuffer.Handle!=0)return;ulong bytes=(ulong)_connection.Width*_connection.Height*4;var create=new BufferCreateInfo{SType=StructureType.BufferCreateInfo,Size=bytes,Usage=BufferUsageFlags.TransferDstBit,SharingMode=SharingMode.Exclusive};SharedGpuNative.Check(_vk.CreateBuffer(_device,in create,null,out _diagnosticBuffer),"DiagnosticBuffer");Created();_vk.GetBufferMemoryRequirements(_device,_diagnosticBuffer,out var requirements);_vk.GetPhysicalDeviceMemoryProperties(_physical,out var memory);uint selected=uint.MaxValue;for(uint i=0;i<memory.MemoryTypeCount;i++)if((requirements.MemoryTypeBits&(1u<<(int)i))!=0&&(memory.MemoryTypes[(int)i].PropertyFlags&(MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit))==(MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit)){selected=i;break;}if(selected==uint.MaxValue)throw new NotSupportedException("GPU_SHARED_DIAGNOSTIC_MEMORY");var allocate=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,AllocationSize=requirements.Size,MemoryTypeIndex=selected};SharedGpuNative.Check(_vk.AllocateMemory(_device,in allocate,null,out _diagnosticMemory),"DiagnosticMemory");Created();_diagnosticAllocation=requirements.Size;_allocation+=(long)requirements.Size;_peakAllocation=Math.Max(_allocation,_peakAllocation);SharedGpuNative.Check(_vk.BindBufferMemory(_device,_diagnosticBuffer,_diagnosticMemory,0),"DiagnosticBind");
    }
    private void ReadDiagnostic(long sequence){int count=checked((int)(_connection.Width*_connection.Height*4));void* pointer=null;SharedGpuNative.Check(_vk.MapMemory(_device,_diagnosticMemory,0,(ulong)count,0,ref pointer),"DiagnosticMap");try{_diagnosticRgba=new ReadOnlySpan<byte>(pointer,count).ToArray();}finally{_vk.UnmapMemory(_device,_diagnosticMemory);}_diagnosticSequence=sequence;_diagnosticBytes+=count;_diagnosticCaptures++;}
    public byte[] CaptureDiagnosticRgba(){Own();if(_diagnosticRgba is null||_diagnosticSequence!=_lastSequence)throw new RenderContractException("GPU_SHARED_DIAGNOSTIC_NOT_REQUESTED");return _diagnosticRgba.ToArray();}
    public SharedGpuDiagnosticObservation DiagnosticObservation()=>new(_diagnosticSequence,_connection.Width,_connection.Height,_diagnosticBytes,_diagnosticCaptures);
    public SharedGpuResources Resources()=>new(_created+(_dxgi?.Created??0),_destroyed+(_dxgi?.Released??0),_created+(_dxgi?.Created??0)-_destroyed-(_dxgi?.Released??0),_allocation,_peakAllocation,_submitted,_completed,_presents,_opened,_closed,_deviceDestroyed,_idleResult);
    public SharedGpuPresentObservation Observation()
    {int pending=0;foreach(var c in _presentContexts)if(c.Pending)pending++;return new(_extent.Width,_extent.Height,_presents,_lastSequence,_lastSlot,0,0,_connection.DeviceUuid,_connection.DriverUuid,_presentMode.ToString().ToUpperInvariant()){PresentFenceExtension=_maintenanceExtension,PresentFenceWaits=_presentFenceWaits,PresentFenceCompletions=_presentFenceCompletions,QueuedPresentCount=_queuedPresents,PendingPresentCount=pending,PresentContextCount=_presentContexts.Count,PeakPendingPresentCount=_peakPendingPresents,LastCompletedSequence=_lastCompletedSequence,LastCompletedSlot=_lastCompletedSlot,PresentationMode=_lastPresentationPipelined?"pipelined-present-synchronous-draw":"synchronous",PresentWaitStatus=!_presentWaitRequested?"disabled":_presentWaitAvailable?"available":"unavailable",PresentWaitCompleted=_presentWaitCompleted,PresentWaitTimeouts=_presentWaitTimeouts,SwapchainImageCount=_swapImages.Length};}
    private void DestroySwapchain(){if(_swapchain.Handle!=0){DrainPresentContexts();var destroy=(delegate* unmanaged<Device,SwapchainKHR,AllocationCallbacks*,void>)SharedGpuNative.DeviceProc(_vk,_device,"vkDestroySwapchainKHR");destroy(_device,_swapchain,null);Destroyed();_swapchain=default;TraceMark("swapchain-destroyed",System.Diagnostics.Stopwatch.GetTimestamp(),(long)_lastPresentId);_lastPresentId=0;_presentTraceDoneId=0;_swapImages=[];_swapInitialized=[];}}
    public void Dispose()
    {
        if(_disposed)return;if(Environment.CurrentManagedThreadId!=_ownerThread)throw new RenderContractException("GPU_SHARED_PRESENT_THREAD");_disposed=true;FlushPresentTrace();ClosePending();if(_device.Handle!=0)
        {
            Result idle=_vk.DeviceWaitIdle(_device);_idleResult=(int)idle;if(idle!=Result.Success&&idle!=Result.ErrorDeviceLost)throw new InvalidOperationException("GPU_SHARED_TEARDOWN_UNSAFE: "+idle);if(idle==Result.Success)
            {
                _completed=_submitted;
#if ENGINE_ANDROID
                // Device loss may first surface on the presentation fence after
                // a successful idle wait. No fence remains waitable in that case.
                try { DrainPresentContexts(); }
                catch (AndroidVulkan.DeviceLostException) { idle = Result.ErrorDeviceLost; }
#else
                DrainPresentContexts();
#endif
            }
            if(idle==Result.ErrorDeviceLost)foreach(var context in _presentContexts)context.Pending=false;
            _dxgi?.Dispose();DestroySwapchain();if(_acquired.Handle!=0){_vk.DestroySemaphore(_device,_acquired,null);Destroyed();}foreach(var context in _presentContexts)DestroyPresentContext(context);if(_fence.Handle!=0){_vk.DestroyFence(_device,_fence,null);Destroyed();}if(_pool.Handle!=0){_vk.DestroyCommandPool(_device,_pool,null);Destroyed();}if(_diagnosticBuffer.Handle!=0){_vk.DestroyBuffer(_device,_diagnosticBuffer,null);Destroyed();}if(_diagnosticMemory.Handle!=0){_vk.FreeMemory(_device,_diagnosticMemory,null);Destroyed();_allocation-=(long)_diagnosticAllocation;}
            if(_preparedConnection is{} prepared){DestroyConnectionSlots(prepared.Slots);_preparedConnection=null;}DestroyConnectionSlots(_slots);if(!_borrowedDevice){_vk.DestroyDevice(_device,null);Destroyed();_deviceDestroyed=true;}
        }
        DestroySurface();
#if ENGINE_ANDROID
        AndroidWindow = 0;
#endif
        if(!_borrowedDevice){if(_instance.Handle!=0){_vk.DestroyInstance(_instance,null);Destroyed();}_vk.Dispose();_context!.Dispose();}DisposeGpuProfileOutput();
    }
}
