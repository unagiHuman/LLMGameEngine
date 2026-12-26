using Engine.Rendering;
using Silk.NET.Vulkan;
using VkSemaphore=Silk.NET.Vulkan.Semaphore;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private bool _gpuSharingSupported;
    // Snapshot the comparison switch when this renderer is constructed, like the other legacy paths.
    private readonly bool _legacySharedCopy=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHARED_COPY")=="1";
    private SharedGpuConnection? _sharedConnection;
    private nint _sharedConsumerProcess;
    private bool _sharedImported;
    private int _sharedCursor;
    private long _sharedSequence;
    private long _sharedExportOpened,_sharedExportClosed,_sharedProcessOpened,_sharedProcessClosed,_sharedRemoteDuplicated,_sharedRemoteAdopted,_sharedRemoteRevoked;
    private readonly List<SharedProducerSlot> _sharedSlots=[];
    private sealed class SharedProducerSlot
    {internal Image Image;internal ImageView DisplayView;internal NativeImage? Attachment;internal Framebuffer Frame;internal DeviceMemory Memory;internal ulong Allocation;internal VkSemaphore Ready,Released;internal bool Initialized,Outstanding,ReleaseAcknowledged;internal long Sequence;internal SharedGpuSlotDescriptor? Descriptor;}
    // Reservation has no slot mutation. The one returned frame is allocated before any submission,
    // and the value ticket stays on the owner thread through Record -> Submit/Wait -> Commit.
    private readonly record struct SharedGpuPublication(SharedGpuConnection Connection,SharedProducerSlot Slot,int Index,
        bool Initialized,long PreviousSequence,long BeforeSubmitted, LocalGpuFrame Info, SharedGpuFrame? Exported)
    {
        internal SharedGpuFrame Frame => Exported ?? throw new InvalidOperationException("Local frame cannot be exported.");
    }
    private long _sharedCopySubmitted;
    public SharedGpuConnection ConfigureGpuSharing(int consumerProcessId,uint width=1920,uint height=1080)
        => ConfigureGpuSharingCore(consumerProcessId,width,height,false);
    internal SharedGpuConnection ConfigureLocalGpuSharing(DxgiFlipSwapchain? dxgi = null)
        => ConfigureGpuSharingCore(Environment.ProcessId, LocalSharingExtent().Width, LocalSharingExtent().Height, true, dxgi);
    internal (uint Width, uint Height) LocalSharingExtent()
        => (_windowPresentationExtent || UpscaleBeforeDisplay ? (uint)(_pipelineSettings?.OutputWidth ?? (int)_renderWidth) : _renderWidth,
            _windowPresentationExtent || UpscaleBeforeDisplay ? (uint)(_pipelineSettings?.OutputHeight ?? (int)_renderHeight) : _renderHeight);
    internal long DeviceLuid => _deviceLuid;
    private SharedGpuConnection ConfigureGpuSharingCore(int consumerProcessId,uint width,uint height,bool localPresentation,DxgiFlipSwapchain? dxgi=null)
    {
        if (!OperatingSystem.IsWindows())
        {
            // Nothing is exported between processes or devices here: only this device's own plain slots.
            Own();
            if (!localPresentation || _windowPresentPath != WindowPresentPath.RendererDevice)
                throw new RenderContractException("GPU_PRESENT_PATH_UNSUPPORTED", "This platform presents with WindowPresentPath.RendererDevice only.");
            if (_sharedConnection is not null) throw new RenderContractException("GPU_SHARED_ALREADY_CONNECTED");
            _sharedPlainSlots = true;
            var display = SelectDisplay(width, height, true, out bool storageSlots);
            return ConfigurePlainSlots(width, height, storageSlots, display);
        }
        Own();if(!_gpuSharingSupported)throw new NotSupportedException("GPU_SHARED_DEVICE_EXTENSIONS");if(consumerProcessId<=0||consumerProcessId==Environment.ProcessId&&!localPresentation)throw new RenderContractException("GPU_SHARED_CONSUMER_PID");if(_sharedConnection is not null)throw new RenderContractException("GPU_SHARED_ALREADY_CONNECTED");SharedGpuNative.ValidateCapabilities(_vk,_physical,width,height,localPresentation);
        var plan = SelectDisplay(width, height, localPresentation, out bool storage);
        // J7: a same-device window presenter reads plain slots of this device; nothing is exported.
        _sharedPlainSlots = localPresentation && _windowPresentPath == WindowPresentPath.RendererDevice;
        if (_sharedPlainSlots) return ConfigurePlainSlots(width, height, storage, plan);
        if (localPresentation && _windowPresentPath == WindowPresentPath.DxgiFlip)
            return ConfigureDxgiSlots(dxgi ?? throw new RenderContractException("GPU_PRESENT_DXGI_REQUIRED"), width, height);
        _sharedConsumerProcess=SharedGpuNative.OpenProcess(0x40,false,consumerProcessId);if(_sharedConsumerProcess==0)throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(),"GPU_SHARED_OPEN_CONSUMER");_sharedProcessOpened++;
        var uuids=SharedGpuNative.Uuids(_vk,_physical);try
        {
            if (plan is not null) CreatePresentation(plan);
            for(int index=0;index<3;index++)
            {
                var slot=new SharedProducerSlot();_sharedSlots.Add(slot);var external=new ExternalMemoryImageCreateInfo{SType=StructureType.ExternalMemoryImageCreateInfo,HandleTypes=ExternalMemoryHandleTypeFlags.OpaqueWin32Bit};var imageCreate=SharedGpuNative.ImageInfo(width,height,&external,storage,plan is not null);Check(_vk.CreateImage(_device,in imageCreate,null,out slot.Image),"SharedCreateImage");Created();_vk.GetImageMemoryRequirements(_device,slot.Image,out var requirements);uint memoryType=MemoryType(requirements.MemoryTypeBits,MemoryPropertyFlags.DeviceLocalBit);
                var dedicated=new MemoryDedicatedAllocateInfo{SType=StructureType.MemoryDedicatedAllocateInfo,Image=slot.Image};var export=new ExportMemoryAllocateInfo{SType=StructureType.ExportMemoryAllocateInfo,PNext=&dedicated,HandleTypes=ExternalMemoryHandleTypeFlags.OpaqueWin32Bit};var allocation=new MemoryAllocateInfo{SType=StructureType.MemoryAllocateInfo,PNext=&export,AllocationSize=requirements.Size,MemoryTypeIndex=memoryType};Check(AllocateBudgetMemory(_device,in allocation,null,out slot.Memory,kind:RenderMemoryKind.FrameCopies,payload:(ulong)width*height*4),"SharedAllocateMemory");Created();slot.Allocation=requirements.Size;AddAllocation(requirements.Size);Check(_vk.BindImageMemory(_device,slot.Image,slot.Memory,0),"SharedBindImage");
                if (storage || plan is not null) CreateDisplayView(slot, index, storage);
                AttachPresentation(slot, width, height);
                var semaphoreExport=new ExportSemaphoreCreateInfo{SType=StructureType.ExportSemaphoreCreateInfo,HandleTypes=ExternalSemaphoreHandleTypeFlags.OpaqueWin32Bit};var semaphoreCreate=new SemaphoreCreateInfo{SType=StructureType.SemaphoreCreateInfo,PNext=&semaphoreExport};Check(_vk.CreateSemaphore(_device,in semaphoreCreate,null,out slot.Ready),"SharedReady");Created();Check(_vk.CreateSemaphore(_device,in semaphoreCreate,null,out slot.Released),"SharedReleased");Created();
                long memory=0,ready=0,released=0;try{memory=ExportDuplicate(SharedGpuNative.ExportMemory(_vk,_device,slot.Memory));ready=ExportDuplicate(SharedGpuNative.ExportSemaphore(_vk,_device,slot.Ready));released=ExportDuplicate(SharedGpuNative.ExportSemaphore(_vk,_device,slot.Released));}catch{RevokeSharedRemote(memory);RevokeSharedRemote(ready);RevokeSharedRemote(released);throw;}
                slot.Descriptor=new(index,memory,ready,released,requirements.Size,memoryType);
            }
            _sharedSequence=0;_sharedCursor=0;_sharedImported=false;return _sharedConnection=new(Guid.NewGuid(),Environment.ProcessId,consumerProcessId,uuids.Device,uuids.Driver,width,height,_sharedSlots.Select(s=>s.Descriptor!).ToArray()) { StorageOutput = storage, AttachmentOutput = plan is not null };
        }
        catch{DestroyGpuSharing();throw;}
    }
    /// <summary>The direct presentation for this connection, and whether its slots also need storage usage.</summary>
    private ImagePresentation? SelectDisplay(uint width, uint height, bool localPresentation, out bool storage)
    {
        storage = localPresentation && !_legacyOutputSharedCopy && _displayPackPass is not null &&
            _effectSteps[^1].Custom?.Shader?.HasDisplayImage == true;
        if (storage)
        {
            try { ValidateSlots(storage: true); }
            catch (NotSupportedException) { storage = false; }
            catch (RenderContractException ex) when (ex.Message.Contains("GPU_SHARED_IMAGE_EXTENT", StringComparison.Ordinal))
            { storage = false; }
        }
        var plan = localPresentation && _windowPresentPath != WindowPresentPath.DxgiFlip && !_legacySharedCopy
            ? SelectPresentation(width, height) : null;
        if (plan is { Bloom: false, Scale: false, Source: null } &&
            (plan.First == DisplayOp.Aces && plan.Fxaa || plan.First == DisplayOp.Fxaa) &&
            _displayPackPass is null && _deviceLimits.MaxComputeWorkGroupInvocations >= 256)
        {
            try
            {
                ValidateSlots(storage: true, attachment: true);
                storage = true;
                plan.Tiled = true;
                plan.Fxaa = false;
            }
            catch (NotSupportedException) { }
            catch (RenderContractException ex) when (ex.Message.Contains("GPU_SHARED_IMAGE_EXTENT", StringComparison.Ordinal)) { }
        }
        if (plan is { Tiled: false })
        {
            try { ValidateSlots(storage, attachment: true); }
            catch (NotSupportedException) { plan = null; }
            catch (RenderContractException ex) when (ex.Message.Contains("GPU_SHARED_IMAGE_EXTENT", StringComparison.Ordinal))
            { plan = null; }
        }
        return plan;

        void ValidateSlots(bool storage, bool attachment = false)
        {
            if (OperatingSystem.IsWindows()) SharedGpuNative.ValidateCapabilities(_vk, _physical, width, height, true, storage, attachment);
            else SharedGpuNative.ValidatePlainSlot(_vk, _physical, width, height, storage, attachment);
        }
    }
    // Plain output slots of a window presenter. On Apple's shared memory a slot of a Retina window is 27 MB, and FIFO shows the
    // older frame before the next one is submitted: two are enough. Immediate shows it while the next one is submitted, with
    // another possibly in flight, so it needs three; so does a presenter whose mode can change.
    private int _plainSlotCount = 3;
    private void ChoosePlainSlots(RenderPresentMode mode, bool dynamicModes)
        => _plainSlotCount = AppleHost.IsCurrent && mode == RenderPresentMode.Fifo && !dynamicModes ? 2 : 3;
    private SharedGpuConnection ConfigurePlainSlots(uint width, uint height, bool storage, ImagePresentation? plan = null)
    {
        var uuids = SharedGpuNative.Uuids(_vk, _physical);
        try
        {
            if (plan is not null) CreatePresentation(plan);
            for (int index = 0; index < _plainSlotCount; index++)
            {
                var slot = new SharedProducerSlot(); _sharedSlots.Add(slot);
                var imageCreate = SharedGpuNative.ImageInfo(width, height, null, storage, plan is not null);
                Check(_vk.CreateImage(_device, in imageCreate, null, out slot.Image), "SharedCreateImage"); Created();
                _vk.GetImageMemoryRequirements(_device, slot.Image, out var requirements);
                uint memoryType = MemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit);
                var dedicated = new MemoryDedicatedAllocateInfo { SType = StructureType.MemoryDedicatedAllocateInfo, Image = slot.Image };
                var allocation = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, PNext = &dedicated, AllocationSize = requirements.Size, MemoryTypeIndex = memoryType };
                Check(AllocateBudgetMemory(_device, in allocation, null, out slot.Memory, kind: RenderMemoryKind.FrameCopies, payload: (ulong)width * height * 4), "SharedAllocateMemory"); Created();
                slot.Allocation = requirements.Size; AddAllocation(requirements.Size);
                Check(_vk.BindImageMemory(_device, slot.Image, slot.Memory, 0), "SharedBindImage");
                if (storage || plan is not null) CreateDisplayView(slot, index, storage);
                AttachPresentation(slot, width, height);
                var semaphoreCreate = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
                Check(_vk.CreateSemaphore(_device, in semaphoreCreate, null, out slot.Ready), "SharedReady"); Created();
                Check(_vk.CreateSemaphore(_device, in semaphoreCreate, null, out slot.Released), "SharedReleased"); Created();
                slot.Descriptor = new(index, 0, 0, 0, requirements.Size, memoryType);
            }
            _sharedSequence = 0; _sharedCursor = 0; _sharedImported = false;
            return _sharedConnection = new(Guid.NewGuid(), Environment.ProcessId, Environment.ProcessId, uuids.Device, uuids.Driver, width, height,
                _sharedSlots.Select(s => s.Descriptor!).ToArray()) { StorageOutput = storage, AttachmentOutput = plan is not null };
        }
        catch { DestroyGpuSharing(); throw; }
    }
    // J7 F2: the slots are D3D11 shared textures (NT handles) imported into this device. They keep the external queue
    // family transfers of the separate-device path; the plain semaphores stay on this device.
    private SharedGpuConnection ConfigureDxgiSlots(DxgiFlipSwapchain dxgi, uint width, uint height)
    {
        if (dxgi.Width != width || dxgi.Height != height) throw new RenderContractException("GPU_PRESENT_DXGI_EXTENT", $"swapchain {dxgi.Width}x{dxgi.Height}; output {width}x{height}.");
        var uuids = SharedGpuNative.Uuids(_vk, _physical);
        var getProperties = (delegate* unmanaged<Device, ExternalMemoryHandleTypeFlags, nint, MemoryWin32HandlePropertiesKHR*, Result>)SharedGpuNative.DeviceProc(_vk, _device, "vkGetMemoryWin32HandlePropertiesKHR");
        try
        {
            for (int index = 0; index < 3; index++)
            {
                var slot = new SharedProducerSlot(); _sharedSlots.Add(slot);
                var external = new ExternalMemoryImageCreateInfo { SType = StructureType.ExternalMemoryImageCreateInfo, HandleTypes = ExternalMemoryHandleTypeFlags.D3D11TextureBit };
                var imageCreate = SharedGpuNative.ImageInfo(width, height, &external);
                Check(_vk.CreateImage(_device, in imageCreate, null, out slot.Image), "SharedCreateImage"); Created();
                _vk.GetImageMemoryRequirements(_device, slot.Image, out var requirements);
                nint handle = dxgi.CreateSharedHandle(index);
                uint memoryType;
                try
                {
                    var properties = new MemoryWin32HandlePropertiesKHR { SType = StructureType.MemoryWin32HandlePropertiesKhr };
                    Result query = getProperties(_device, ExternalMemoryHandleTypeFlags.D3D11TextureBit, handle, &properties);
                    if (query != Result.Success) throw new RenderContractException("GPU_PRESENT_DXGI_IMPORT", $"vkGetMemoryWin32HandlePropertiesKHR(D3D11_TEXTURE) returned {query}.");
                    memoryType = MemoryType(requirements.MemoryTypeBits & properties.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit);
                    var dedicated = new MemoryDedicatedAllocateInfo { SType = StructureType.MemoryDedicatedAllocateInfo, Image = slot.Image };
                    var import = new ImportMemoryWin32HandleInfoKHR { SType = StructureType.ImportMemoryWin32HandleInfoKhr, PNext = &dedicated, HandleType = ExternalMemoryHandleTypeFlags.D3D11TextureBit, Handle = handle };
                    var allocation = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, PNext = &import, AllocationSize = requirements.Size, MemoryTypeIndex = memoryType };
                    Check(AllocateBudgetMemory(_device, in allocation, null, out slot.Memory, kind: RenderMemoryKind.FrameCopies, payload: (ulong)width * height * 4), "SharedImportD3D11"); Created();
                }
                finally { SharedGpuNative.CloseHandle(handle); }
                slot.Allocation = requirements.Size; AddAllocation(requirements.Size);
                Check(_vk.BindImageMemory(_device, slot.Image, slot.Memory, 0), "SharedBindImage");
                var semaphoreCreate = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
                Check(_vk.CreateSemaphore(_device, in semaphoreCreate, null, out slot.Ready), "SharedReady"); Created();
                Check(_vk.CreateSemaphore(_device, in semaphoreCreate, null, out slot.Released), "SharedReleased"); Created();
                slot.Descriptor = new(index, 0, 0, 0, requirements.Size, memoryType);
            }
            _sharedSequence = 0; _sharedCursor = 0; _sharedImported = false; _sharedDxgiSlots = true;
            return _sharedConnection = new(Guid.NewGuid(), Environment.ProcessId, Environment.ProcessId, uuids.Device, uuids.Driver, width, height,
                _sharedSlots.Select(s => s.Descriptor!).ToArray());
        }
        catch { DestroyGpuSharing(); throw; }
    }
    private long ExportDuplicate(nint localHandle)
    {if(localHandle==0)throw new RenderContractException("GPU_SHARED_ZERO_HANDLE");_sharedExportOpened++;try{long duplicated=(long)SharedGpuNative.DuplicateForConsumer(_sharedConsumerProcess,localHandle);_sharedRemoteDuplicated++;return duplicated;}finally{if(SharedGpuNative.CloseHandle(localHandle))_sharedExportClosed++;}}
    private void RevokeSharedRemote(long handle){if(SharedGpuNative.RevokeRemote(_sharedConsumerProcess,handle))_sharedRemoteRevoked++;}
    public void ConnectionImported(Guid connectionId)
    {Own();if(_sharedConnection?.Id!=connectionId)throw new RenderContractException("GPU_SHARED_CONNECTION");if(!_sharedImported){_sharedRemoteAdopted+=_sharedSlots.Count*3;_sharedImported=true;}}
    public SharedGpuProducerObservation SharedGpuProducerObservation()
    {if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");return new(_sharedConnection?.Id,_sharedSlots.Count,_sharedConnection?.Width??0,_sharedConnection?.Height??0,_sharedSequence,_sharedSlots.Count(s=>s.Outstanding),_sharedImported,_sharedExportOpened,_sharedExportClosed,_sharedProcessOpened,_sharedProcessClosed,_sharedRemoteDuplicated,_sharedRemoteAdopted,_sharedRemoteRevoked);}
    public void AcknowledgeSharedGpuRelease(SharedGpuRelease acknowledgement)
    {
        Own(); AcknowledgeLocalFrameRelease(acknowledgement);
    }
    // Same checks as the public overload, for a release the presenter passes by value.
    internal void AcknowledgeSplitRelease(LocalGpuRelease acknowledgement)
    {
        Own(); AcknowledgeLocalFrameRelease(acknowledgement);
    }
    internal void AcknowledgeLocalFrameRelease(SharedGpuRelease acknowledgement)
        => AcknowledgeLocalFrameRelease(new LocalGpuRelease(acknowledgement.ConnectionId, acknowledgement.Slot,
            acknowledgement.Sequence, acknowledgement.ConsumerProcessId));

    internal void AcknowledgeLocalFrameRelease(LocalGpuRelease acknowledgement)
    {
        CheckOwner();var connection=_sharedConnection??throw new RenderContractException("GPU_SHARED_NOT_CONNECTED");if(acknowledgement.ConnectionId!=connection.Id||acknowledgement.ConsumerProcessId!=connection.ConsumerProcessId||acknowledgement.Slot<0||acknowledgement.Slot>=_sharedSlots.Count)throw new RenderContractException("GPU_SHARED_RELEASE_CONNECTION");var slot=_sharedSlots[acknowledgement.Slot];if(!slot.Outstanding||slot.ReleaseAcknowledged||slot.Sequence!=acknowledgement.Sequence)throw new RenderContractException("GPU_SHARED_RELEASE_SEQUENCE");slot.ReleaseAcknowledged=true;slot.Outstanding=false;
    }
    internal SharedGpuFrame PublishSharedGpuImage(Image source,uint sourceWidth,uint sourceHeight,ImageLayout sourceLayout,long sequence)
    {
        var publication=ReserveSharedGpuPublication(sequence);
        ValidateSharedGpuSource(source,sourceWidth,sourceHeight);
        try
        {
            Begin(gpuInterval: true);RecordSharedGpuPublication(publication,source,sourceWidth,sourceHeight,sourceLayout,standalone:true);
            SubmitSharedGpuPublication(publication);return CommitSharedGpuPublication(publication);
        }
        catch{PoisonSubmittedSharedPublication(publication);throw;}
    }
    private SharedGpuPublication ReserveSharedGpuPublication(long sequence, bool local = false)
    {
        Own();var connection=_sharedConnection??throw new RenderContractException("GPU_SHARED_NOT_CONNECTED");
        if(!_sharedImported)throw new RenderContractException("GPU_SHARED_IMPORT_ACK_REQUIRED");
        if(sequence<=_sharedSequence)throw new RenderContractException("GPU_SHARED_FRAME_SEQUENCE");
        int index=-1;for(int n=0;n<_sharedSlots.Count;n++){int candidate=(_sharedCursor+n)%_sharedSlots.Count;if(!_sharedSlots[candidate].Outstanding){index=candidate;break;}}
        if(index<0)throw new RenderContractException("GPU_SHARED_SLOTS_BUSY");
        var slot=_sharedSlots[index];if(slot.Initialized&&!slot.ReleaseAcknowledged)throw new RenderContractException("GPU_SHARED_RELEASE_ACK_REQUIRED");
        var info = new LocalGpuFrame(connection.Id, index, sequence, connection.Width, connection.Height);
        return new(connection, slot, index, slot.Initialized, slot.Sequence, _submitted, info, local ? null : info.Export());
    }
    private void ValidateSharedGpuPublication(SharedGpuPublication publication)
    {
        Own();if(!ReferenceEquals(_sharedConnection,publication.Connection)||!_sharedImported
            ||publication.Index<0||publication.Index>=_sharedSlots.Count||!ReferenceEquals(_sharedSlots[publication.Index],publication.Slot))
            throw new RenderContractException("GPU_SHARED_CONNECTION");
        var slot=publication.Slot;
        if(slot.Outstanding||slot.Initialized!=publication.Initialized||slot.Sequence!=publication.PreviousSequence
            ||publication.Info.Sequence<=_sharedSequence)throw new RenderContractException("GPU_SHARED_FRAME_SEQUENCE");
        if(slot.Initialized&&!slot.ReleaseAcknowledged)throw new RenderContractException("GPU_SHARED_RELEASE_ACK_REQUIRED");
    }
    private static void ValidateSharedGpuSource(Image source,uint sourceWidth,uint sourceHeight)
    {if(source.Handle==0||sourceWidth==0||sourceHeight==0)throw new RenderContractException("GPU_SHARED_FRAME_SEQUENCE");}
    // The caller owns Begin/End; this can append to the Post command without resetting it.
    private void RecordSharedGpuPublication(SharedGpuPublication publication,Image source,uint sourceWidth,uint sourceHeight,ImageLayout sourceLayout,bool standalone=false,NativeBuffer? packed=null)
    {
        if (standalone) BeginGpuIntervalPasses();
        MarkGpuInterval("presentation-copy-start");
        // A packed copy is already timed as the graph's output-copy-pass.
        int timing = packed is null ? BeginGpuProfileDetail("shared-copy-pass", afterExistingCommands: !standalone) : -1;
        ValidateSharedGpuPublication(publication);
        if (packed is null) ValidateSharedGpuSource(source,sourceWidth,sourceHeight);
        var slot=publication.Slot;var connection=publication.Connection;
        if(slot.Initialized)
        {
            SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.General,SlotAcquireFamily,SlotOwnerFamily,0,AccessFlags.TransferWriteBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.TransferDstOptimal,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,0,AccessFlags.TransferWriteBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);
        }
        else SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,0,AccessFlags.TransferWriteBit,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit);
        if (packed is not null)
            CopyPackedOutput(packed, slot.Image, connection.Width, connection.Height);
        else
        {
            if(sourceLayout!=ImageLayout.TransferSrcOptimal)SharedGpuNative.Barrier(_vk,_command,source,sourceLayout,ImageLayout.TransferSrcOptimal,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,AccessFlags.MemoryWriteBit,AccessFlags.TransferReadBit,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit);
            SharedGpuNative.Blit(_vk,_command,source,sourceWidth,sourceHeight,slot.Image,connection.Width,connection.Height);
            if(sourceLayout!=ImageLayout.TransferSrcOptimal)SharedGpuNative.Barrier(_vk,_command,source,ImageLayout.TransferSrcOptimal,sourceLayout,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,AccessFlags.TransferReadBit,AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,PipelineStageFlags.TransferBit,PipelineStageFlags.AllCommandsBit);
        }
        SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.TransferDstOptimal,ImageLayout.General,SharedGpuNative.IgnoredFamily,SharedGpuNative.IgnoredFamily,AccessFlags.TransferWriteBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);SharedGpuNative.Barrier(_vk,_command,slot.Image,ImageLayout.General,ImageLayout.General,SlotOwnerFamily,SlotAcquireFamily,AccessFlags.TransferWriteBit,0,PipelineStageFlags.TransferBit,PipelineStageFlags.BottomOfPipeBit);
        EndGpuProfileDetail(timing);
        MarkGpuInterval("presentation-copy-end");
    }
    private void SubmitSharedGpuPublication(SharedGpuPublication publication)
    {
        ValidateSharedGpuPublication(publication);var slot=publication.Slot;
        EndGpuFrameTiming();
        var interval = EndGpuIntervalSubmission();
        Check(_vk.EndCommandBuffer(_command),"SharedEnd");Fence fence=_fence;Check(_vk.ResetFences(_device,1,in fence),"SharedResetFence");
        CommandBuffer command=_command;VkSemaphore ready=slot.Ready,released=slot.Released;PipelineStageFlags stage=PipelineStageFlags.AllCommandsBit;
        var submit=new SubmitInfo{SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&command,SignalSemaphoreCount=1,PSignalSemaphores=&ready,
            WaitSemaphoreCount=slot.Initialized?1u:0u,PWaitSemaphores=slot.Initialized?&released:null,PWaitDstStageMask=slot.Initialized?&stage:null};
        ProfileMark("shared-submit-prepare");
        if (_recordingGpuFrame is { } recording) recording.SubmitStarted = FrameTimingClock();
        long latencySubmit = LatencySubmitStart();
        Result sharedResult;
#if SHADER_DEVELOPMENT_WORKER
        using (FirstFrameStage(DevelopmentFirstFrameTiming.Stage.QueueSubmit))
#endif
            sharedResult = _vk.QueueSubmit(_queue, 1, in submit, _fence);
        LatencySubmitEnd(latencySubmit);Check(sharedResult,"SharedSubmit");
        AcceptGpuIntervalSubmission(interval);
        ProfileMark("shared-queue-submit");
        _submitted++;_sharedCopySubmitted=_submitted;CommitLocalShadowDraws();
        if(_recordingGpuFrame is{} pending)
        {
            pending.Serial=_submitted;pending.Submitted=true;pending.SubmittedAt=FrameTimingClock();
            slot.Initialized=true;slot.Outstanding=true;slot.ReleaseAcknowledged=false;slot.Sequence=publication.Info.Sequence;
            _sharedSequence=slot.Sequence;_sharedCursor=(publication.Index+1)%_sharedSlots.Count;
        }
        else
        {
            AcceptSynchronousFrameTiming(publication);
            if(!_splitSharedRecording)Wait();
        }
    }
    private SharedGpuFrame CommitSharedGpuPublication(SharedGpuPublication publication)
    {
        if(_completed!=_sharedCopySubmitted)throw new RenderContractException("GPU_SHARED_PUBLICATION_NOT_COMPLETED");
        return CommitSharedGpuPublication(publication,_sharedCopySubmitted);
    }
    // A split synchronous frame commits by its own submission serial: owner work after it may have completed later submissions.
    private SharedGpuFrame CommitSharedGpuPublication(SharedGpuPublication publication,long serial)
    {
        ValidateSharedGpuPublication(publication);
        if(serial<=publication.BeforeSubmitted||_completed<serial)throw new RenderContractException("GPU_SHARED_PUBLICATION_NOT_COMPLETED");
        var slot=publication.Slot;slot.Initialized=true;slot.Outstanding=true;slot.ReleaseAcknowledged=false;slot.Sequence=publication.Info.Sequence;
        _sharedSequence=slot.Sequence;_sharedCursor=(publication.Index+1)%_sharedSlots.Count;return publication.Frame;
    }
    // Once native Submit was accepted, binary semaphore state cannot be rolled back. No success
    // frame is returned on a later exception; this owner must follow the existing retirement path.
    private void PoisonSubmittedSharedPublication(SharedGpuPublication publication)
    {
        if(_sharedCopySubmitted>publication.BeforeSubmitted&&!_poisoned)Poison("Shared publication failed after QueueSubmit; consumer connection must retire");
    }
    public void DisconnectGpuSharing(){Own();Check(_vk.DeviceWaitIdle(_device),"SharedDisconnectIdle");DestroyGpuSharing();}
    /// <summary>For closing: also after a failure, when every other call is refused. When the device neither finished nor was lost
    /// nothing is freed here, and <see cref="Dispose"/> says so.</summary>
    internal void DisconnectGpuSharingForDisposal()
    {
        if(!_poisoned){DisconnectGpuSharing();return;}
        if(_disposed||_device.Handle==0||_ownerThread!=Environment.CurrentManagedThreadId)return;
        if(_vk.DeviceWaitIdle(_device) is Result.Success or Result.ErrorDeviceLost)DestroyGpuSharing();
    }
    private void DestroyGpuSharing()
    {
        DestroyPresentation();
        foreach(var slot in _sharedSlots)
        {
            if(!_sharedImported&&slot.Descriptor is not null&&!_sharedPlainSlots&&!_sharedDxgiSlots){RevokeSharedRemote(slot.Descriptor.MemoryHandle);RevokeSharedRemote(slot.Descriptor.ReadyHandle);RevokeSharedRemote(slot.Descriptor.ReleasedHandle);}
            if (slot.DisplayView.Handle != 0) { _vk.DestroyImageView(_device, slot.DisplayView, null); Destroyed(); }
            if(slot.Ready.Handle!=0){_vk.DestroySemaphore(_device,slot.Ready,null);Destroyed();}if(slot.Released.Handle!=0){_vk.DestroySemaphore(_device,slot.Released,null);Destroyed();}if(slot.Image.Handle!=0){_vk.DestroyImage(_device,slot.Image,null);Destroyed();}if(slot.Memory.Handle!=0){FreeBudgetMemory(_device,slot.Memory,null);Destroyed();_allocation-=(long)slot.Allocation;}
        }
        _sharedSlots.Clear();_sharedConnection=null;_sharedImported=false;_sharedPlainSlots=false;_sharedDxgiSlots=false;if(_sharedConsumerProcess!=0){if(SharedGpuNative.CloseHandle(_sharedConsumerProcess))_sharedProcessClosed++;_sharedConsumerProcess=0;}
    }
}
