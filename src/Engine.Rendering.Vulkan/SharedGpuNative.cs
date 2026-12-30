using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Vulkan;
using VkSemaphore=Silk.NET.Vulkan.Semaphore;

namespace Engine.Rendering.Vulkan;

/// <summary>Requested surface presentation mode. An unavailable explicit mode is rejected.</summary>
public enum RenderPresentMode { Fifo, Mailbox, Immediate }

public sealed record SharedGpuSlotDescriptor(int Index,long MemoryHandle,long ReadyHandle,long ReleasedHandle,ulong AllocationSize,uint MemoryTypeIndex);
public sealed record SharedGpuConnection(Guid Id,int ProducerProcessId,int ConsumerProcessId,string DeviceUuid,string DriverUuid,uint Width,uint Height,SharedGpuSlotDescriptor[] Slots)
{
    // Local-only capability. Cross-process connection metadata stays unchanged.
    internal bool StorageOutput { get; init; }
    internal bool AttachmentOutput { get; init; }
    /// <summary>Closes a received connection's nine unimported consumer-owned NT handles after its producer has been stopped.</summary>
    /// <remarks>
    /// The caller must stop the producer first, so it cannot revoke these remote handle values after they are closed and reused.
    /// Call only before invoking SharedGpuPresenter's constructor. That constructor assumes ownership and cleans up on success or failure.
    /// Never call this helper for a connection whose constructor has already been attempted, because closed NT handle values can be reused.
    /// </remarks>
    public static int CloseUnimportedHandles(SharedGpuConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);if(!OperatingSystem.IsWindows())throw new NotSupportedException("GPU_SHARED_WINDOWS_ONLY");if(connection.ConsumerProcessId!=Environment.ProcessId||connection.ProducerProcessId<=0||connection.ProducerProcessId==Environment.ProcessId||connection.Id==Guid.Empty||connection.Slots is not{Length:3})throw new ArgumentException("GPU_SHARED_UNIMPORTED_CONNECTION",nameof(connection));
        var handles=new HashSet<long>();for(int i=0;i<connection.Slots.Length;i++){var slot=connection.Slots[i];if(slot is null||slot.Index!=i)throw new ArgumentException("GPU_SHARED_UNIMPORTED_SLOT",nameof(connection));foreach(long handle in new[]{slot.MemoryHandle,slot.ReadyHandle,slot.ReleasedHandle})if(handle<=0||!handles.Add(handle))throw new ArgumentException("GPU_SHARED_UNIMPORTED_HANDLES",nameof(connection));}
        int closed=0,firstError=0;foreach(long handle in handles){if(SharedGpuNative.CloseHandle((nint)handle))closed++;else if(firstError==0)firstError=Marshal.GetLastWin32Error();}if(firstError!=0)throw new Win32Exception(firstError,"GPU_SHARED_CLOSE_UNIMPORTED: closed "+closed+"/9 handles");return closed;
    }
}
// Local presentation never exports its publication or release. Keep the serial
// in the queue entry itself, independent of the next use of the native slot.
internal readonly record struct LocalGpuFrame(Guid ConnectionId, int Slot, long Sequence, uint Width, uint Height)
{
    internal static LocalGpuFrame From(SharedGpuFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return new(frame.ConnectionId, frame.Slot, frame.Sequence, frame.Width, frame.Height);
    }
    internal SharedGpuFrame Export() => new(ConnectionId, Slot, Sequence, Width, Height);
}

internal readonly record struct LocalGpuRelease(Guid ConnectionId, int Slot, long Sequence, int ConsumerProcessId);

public sealed record SharedGpuFrame(Guid ConnectionId,int Slot,long Sequence,uint Width,uint Height);
public sealed record SharedGpuRelease(Guid ConnectionId,int Slot,long Sequence,int ConsumerProcessId);
public sealed record SharedGpuResources(long Created,long Destroyed,long Live,long AllocationBytes,long PeakAllocationBytes,long Submitted,long Completed,long PresentCount,long NtHandlesOpened,long NtHandlesClosed,bool DeviceDestroyed,int IdleResult);
/// <summary>PresentCount counts successful/suboptimal QueuePresentKHR calls with observed maintenance1 resource-retirement Fences.
/// These receipts permit resource/semaphore reuse and do not prove physical presentation or scanout completion.</summary>
public sealed record SharedGpuPresentObservation(uint Width,uint Height,long PresentCount,long LastSequence,int LastSlot,long ImageReadbackBytes,long CpuImageTransferBytes,string DeviceUuid,string DriverUuid,string PresentMode)
{
    public string PresentFenceExtension{get;init;}="";public long PresentFenceWaits{get;init;}
    public long PresentFenceCompletions{get;init;}public long QueuedPresentCount{get;init;}public int PendingPresentCount{get;init;}
    public int PresentContextCount{get;init;}=1;public int PeakPendingPresentCount{get;init;}
    public long LastCompletedSequence{get;init;}public int LastCompletedSlot{get;init;}=-1;
    public string PresentationMode{get;init;}="synchronous";
    /// <summary>Whether the device supports and enables KHR present-id/present-wait for FIFO pacing.</summary>
    public string PresentWaitStatus{get;init;}="unavailable";
    public long PresentWaitCompleted{get;init;}public long PresentWaitTimeouts{get;init;}
    public int SwapchainImageCount{get;init;}
}
/// <summary>A maintenance1 resource-retirement Fence was observed complete. ObservedAtTicks is a host observation,
/// not the time of physical presentation or scanout completion.</summary>
public readonly record struct SharedGpuPresentCompletion(Guid ConnectionId,long Sequence,int SourceSlot,int ContextIndex,uint SwapchainImageIndex,ulong PresentFence,int QueuePresentResult,bool Waited,long ObservedAtTicks);
public sealed record SharedGpuProducerObservation(Guid? ConnectionId,int SlotCount,uint Width,uint Height,long LastSequence,int OutstandingSlots,bool HandlesAdopted,long ExportHandlesOpened,long ExportHandlesClosed,long ProcessHandlesOpened,long ProcessHandlesClosed,long RemoteHandlesDuplicated,long RemoteHandlesAdopted,long RemoteHandlesRevoked);
public sealed record SharedGpuDiagnosticObservation(long LastSequence,uint Width,uint Height,long ReadbackBytes,long Captures);

internal static unsafe class SharedGpuNative
{
    internal const uint ExternalFamily=0xfffffffe,IgnoredFamily=0xffffffff;
    internal const ImageUsageFlags SharedUsage=ImageUsageFlags.TransferSrcBit|ImageUsageFlags.TransferDstBit;
    internal const string MemoryExtension="VK_KHR_external_memory_win32",SemaphoreExtension="VK_KHR_external_semaphore_win32";
    [DllImport("kernel32.dll",SetLastError=true)]internal static extern nint OpenProcess(uint access,bool inherit,int processId);
    [DllImport("kernel32.dll")]internal static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)]internal static extern bool DuplicateHandle(nint sourceProcess,nint sourceHandle,nint targetProcess,out nint targetHandle,uint access,bool inherit,uint options);
    [DllImport("kernel32.dll",SetLastError=true)]internal static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]internal static extern nint GetModuleHandleW(string? name);
    internal static void Check(Result result,string operation)
    {
        if(result==Result.Success)return;
#if ENGINE_ANDROID
        if(result==Result.ErrorDeviceLost)throw new AndroidVulkan.DeviceLostException("GPU_SHARED_"+operation);
        if(result is Result.ErrorSurfaceLostKhr or Result.ErrorOutOfDateKhr)
            throw new AndroidVulkan.SurfaceUnavailableException("GPU_SHARED_"+operation,result);
#endif
        throw new InvalidOperationException("GPU_SHARED_"+operation+": "+result);
    }
    internal static nint DeviceProc(Vk vk,Device device,string name){nint p=(nint)vk.GetDeviceProcAddr(device,name);if(p==0)throw new NotSupportedException("GPU_SHARED_ENTRYPOINT: "+name);return p;}
    internal static nint InstanceProc(Vk vk,Instance instance,string name){nint p=(nint)vk.GetInstanceProcAddr(instance,name);if(p==0)throw new NotSupportedException("GPU_SHARED_ENTRYPOINT: "+name);return p;}
    internal static HashSet<string> DeviceExtensions(Vk vk,PhysicalDevice physical)
    {
        uint count=0;Check(vk.EnumerateDeviceExtensionProperties(physical,(byte*)null,ref count,null),"ExtensionsCount");var entries=new ExtensionProperties[count];fixed(ExtensionProperties* p=entries)Check(vk.EnumerateDeviceExtensionProperties(physical,(byte*)null,ref count,p),"Extensions");var names=new HashSet<string>(StringComparer.Ordinal);foreach(var entry in entries){var copy=entry;byte* p=copy.ExtensionName;int n=0;while(n<256&&p[n]!=0)n++;names.Add(Encoding.UTF8.GetString(new ReadOnlySpan<byte>(p,n)));}return names;
    }
    internal static HashSet<string> InstanceExtensions(Vk vk)
    {
        uint count=0;Check(vk.EnumerateInstanceExtensionProperties((byte*)null,ref count,null),"InstanceExtensionsCount");var entries=new ExtensionProperties[count];fixed(ExtensionProperties* p=entries)Check(vk.EnumerateInstanceExtensionProperties((byte*)null,ref count,p),"InstanceExtensions");var names=new HashSet<string>(StringComparer.Ordinal);foreach(var entry in entries){var copy=entry;byte* p=copy.ExtensionName;int n=0;while(n<256&&p[n]!=0)n++;names.Add(Encoding.UTF8.GetString(new ReadOnlySpan<byte>(p,n)));}return names;
    }
    internal static (string Device,string Driver) Uuids(Vk vk,PhysicalDevice physical)
    {var ids=new PhysicalDeviceIDProperties{SType=StructureType.PhysicalDeviceIDProperties};var properties=new PhysicalDeviceProperties2{SType=StructureType.PhysicalDeviceProperties2,PNext=&ids};vk.GetPhysicalDeviceProperties2(physical,&properties);return(Convert.ToHexStringLower(new ReadOnlySpan<byte>(ids.DeviceUuid,16)),Convert.ToHexStringLower(new ReadOnlySpan<byte>(ids.DriverUuid,16)));}
    internal static void ValidateCapabilities(Vk vk,PhysicalDevice physical,uint width,uint height,bool localPresentation=false,bool storage=false,bool attachment=false)
    {
        if (width < 16 || height < 16 || !localPresentation && (width > 3840 || height > 2160))
            throw new ArgumentOutOfRangeException(nameof(width), "GPU_SHARED_EXTENT");
        var external=new PhysicalDeviceExternalImageFormatInfo{SType=StructureType.PhysicalDeviceExternalImageFormatInfo,HandleType=ExternalMemoryHandleTypeFlags.OpaqueWin32Bit};var query=new PhysicalDeviceImageFormatInfo2{SType=StructureType.PhysicalDeviceImageFormatInfo2,PNext=&external,Format=Format.R8G8B8A8Unorm,Type=ImageType.Type2D,Tiling=ImageTiling.Optimal,Flags=attachment?ImageCreateFlags.CreateMutableFormatBit:0,Usage=SharedUsage|(storage?ImageUsageFlags.StorageBit:0)|(attachment?ImageUsageFlags.ColorAttachmentBit:0)};var externalProperties=new ExternalImageFormatProperties{SType=StructureType.ExternalImageFormatProperties};var properties=new ImageFormatProperties2{SType=StructureType.ImageFormatProperties2,PNext=&externalProperties};Result result=vk.GetPhysicalDeviceImageFormatProperties2(physical,&query,&properties);var features=externalProperties.ExternalMemoryProperties.ExternalMemoryFeatures;
        if(result!=Result.Success||(features&(ExternalMemoryFeatureFlags.ExportableBit|ExternalMemoryFeatureFlags.ImportableBit))!=(ExternalMemoryFeatureFlags.ExportableBit|ExternalMemoryFeatureFlags.ImportableBit))throw new NotSupportedException("GPU_SHARED_IMAGE_CAPABILITY");
        var maximum = properties.ImageFormatProperties.MaxExtent;
        if (width > maximum.Width || height > maximum.Height)
        {
            if (!localPresentation) throw new NotSupportedException("GPU_SHARED_IMAGE_CAPABILITY");
            throw new RenderContractException("GPU_SHARED_IMAGE_EXTENT", $"requested {width}x{height}; device maximum {maximum.Width}x{maximum.Height}.");
        }
        var semaphoreInfo=new PhysicalDeviceExternalSemaphoreInfo{SType=StructureType.PhysicalDeviceExternalSemaphoreInfo,HandleType=ExternalSemaphoreHandleTypeFlags.OpaqueWin32Bit};var semaphoreProperties=new ExternalSemaphoreProperties{SType=StructureType.ExternalSemaphoreProperties};vk.GetPhysicalDeviceExternalSemaphoreProperties(physical,&semaphoreInfo,&semaphoreProperties);if((semaphoreProperties.ExternalSemaphoreFeatures&(ExternalSemaphoreFeatureFlags.ExportableBit|ExternalSemaphoreFeatureFlags.ImportableBit))!=(ExternalSemaphoreFeatureFlags.ExportableBit|ExternalSemaphoreFeatureFlags.ImportableBit))throw new NotSupportedException("GPU_SHARED_SEMAPHORE_CAPABILITY");
        vk.GetPhysicalDeviceFormatProperties(physical,Format.R8G8B8A8Unorm,out var format);if((format.OptimalTilingFeatures&(FormatFeatureFlags.BlitSrcBit|FormatFeatureFlags.BlitDstBit|FormatFeatureFlags.SampledImageFilterLinearBit))!=(FormatFeatureFlags.BlitSrcBit|FormatFeatureFlags.BlitDstBit|FormatFeatureFlags.SampledImageFilterLinearBit))throw new NotSupportedException("GPU_SHARED_BLIT_CAPABILITY");
    }
    /// <summary>The same check for slots that never leave this device: no external memory or semaphore is involved.</summary>
    internal static void ValidatePlainSlot(Vk vk, PhysicalDevice physical, uint width, uint height, bool storage, bool attachment)
    {
        var info = ImageInfo(width, height, null, storage, attachment);
        if (vk.GetPhysicalDeviceImageFormatProperties(physical, info.Format, info.ImageType, info.Tiling, info.Usage, info.Flags, out var properties) != Result.Success)
            throw new NotSupportedException("GPU_SHARED_IMAGE_CAPABILITY");
        if (width > properties.MaxExtent.Width || height > properties.MaxExtent.Height)
            throw new RenderContractException("GPU_SHARED_IMAGE_EXTENT", $"requested {width}x{height}; device maximum {properties.MaxExtent.Width}x{properties.MaxExtent.Height}.");
    }
    internal static ImageCreateInfo ImageInfo(uint width,uint height,ExternalMemoryImageCreateInfo* external,bool storage=false,bool attachment=false)=>new(){SType=StructureType.ImageCreateInfo,PNext=external,ImageType=ImageType.Type2D,Format=Format.R8G8B8A8Unorm,Extent=new(width,height,1),MipLevels=1,ArrayLayers=1,Samples=SampleCountFlags.Count1Bit,Tiling=ImageTiling.Optimal,Flags=attachment?ImageCreateFlags.CreateMutableFormatBit:0,Usage=SharedUsage|(storage?ImageUsageFlags.StorageBit:0)|(attachment?ImageUsageFlags.ColorAttachmentBit:0),SharingMode=SharingMode.Exclusive,InitialLayout=ImageLayout.Undefined};
    internal static nint ExportMemory(Vk vk,Device device,DeviceMemory memory)
    {var info=new MemoryGetWin32HandleInfoKHR{SType=StructureType.MemoryGetWin32HandleInfoKhr,Memory=memory,HandleType=ExternalMemoryHandleTypeFlags.OpaqueWin32Bit};nint handle=0;var fn=(delegate* unmanaged<Device,MemoryGetWin32HandleInfoKHR*,nint*,Result>)DeviceProc(vk,device,"vkGetMemoryWin32HandleKHR");Check(fn(device,&info,&handle),"ExportMemory");return handle;}
    internal static nint ExportSemaphore(Vk vk,Device device,VkSemaphore semaphore)
    {var info=new SemaphoreGetWin32HandleInfoKHR{SType=StructureType.SemaphoreGetWin32HandleInfoKhr,Semaphore=semaphore,HandleType=ExternalSemaphoreHandleTypeFlags.OpaqueWin32Bit};nint handle=0;var fn=(delegate* unmanaged<Device,SemaphoreGetWin32HandleInfoKHR*,nint*,Result>)DeviceProc(vk,device,"vkGetSemaphoreWin32HandleKHR");Check(fn(device,&info,&handle),"ExportSemaphore");return handle;}
    internal static void ImportSemaphore(Vk vk,Device device,VkSemaphore semaphore,nint handle)
    {var info=new ImportSemaphoreWin32HandleInfoKHR{SType=StructureType.ImportSemaphoreWin32HandleInfoKhr,Semaphore=semaphore,HandleType=ExternalSemaphoreHandleTypeFlags.OpaqueWin32Bit,Handle=handle};var fn=(delegate* unmanaged<Device,ImportSemaphoreWin32HandleInfoKHR*,Result>)DeviceProc(vk,device,"vkImportSemaphoreWin32HandleKHR");Check(fn(device,&info),"ImportSemaphore");}
    internal static void Barrier(Vk vk,CommandBuffer command,Image image,ImageLayout oldLayout,ImageLayout newLayout,uint sourceFamily,uint destinationFamily,AccessFlags sourceAccess,AccessFlags destinationAccess,PipelineStageFlags sourceStage,PipelineStageFlags destinationStage)
    {var barrier=new ImageMemoryBarrier{SType=StructureType.ImageMemoryBarrier,Image=image,OldLayout=oldLayout,NewLayout=newLayout,SrcQueueFamilyIndex=sourceFamily,DstQueueFamilyIndex=destinationFamily,SrcAccessMask=sourceAccess,DstAccessMask=destinationAccess,SubresourceRange=new(ImageAspectFlags.ColorBit,0,1,0,1)};vk.CmdPipelineBarrier(command,sourceStage,destinationStage,0,0,null,0,null,1,&barrier);}
    internal static void Blit(Vk vk, CommandBuffer command, Image source, uint sourceWidth, uint sourceHeight,
        Image destination, uint width, uint height, bool fit = false)
    {
        uint x = 0, y = 0, drawWidth = width, drawHeight = height;
        if (fit && (ulong)width * sourceHeight != (ulong)height * sourceWidth)
        {
            drawWidth = (uint)Math.Max(1UL, Math.Min(width, (ulong)height * sourceWidth / sourceHeight));
            drawHeight = (uint)Math.Max(1UL, Math.Min(height, (ulong)width * sourceHeight / sourceWidth));
            x = (width - drawWidth) / 2;
            y = (height - drawHeight) / 2;
            var black = new ClearColorValue(0f, 0f, 0f, 1f);
            var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
            vk.CmdClearColorImage(command, destination, ImageLayout.TransferDstOptimal, &black, 1, &range);
            Barrier(vk, command, destination, ImageLayout.TransferDstOptimal, ImageLayout.TransferDstOptimal,
                IgnoredFamily, IgnoredFamily, AccessFlags.TransferWriteBit, AccessFlags.TransferWriteBit,
                PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit);
        }
        var region = new ImageBlit { SrcSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), DstSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1) };
        region.SrcOffsets[0] = new(0, 0, 0);
        region.SrcOffsets[1] = new((int)sourceWidth, (int)sourceHeight, 1);
        region.DstOffsets[0] = new((int)x, (int)y, 0);
        region.DstOffsets[1] = new((int)(x + drawWidth), (int)(y + drawHeight), 1);
        vk.CmdBlitImage(command, source, ImageLayout.TransferSrcOptimal, destination, ImageLayout.TransferDstOptimal, 1, &region, Filter.Linear);
    }
    internal static nint DuplicateForConsumer(nint consumer,nint source)
    {if(!DuplicateHandle(GetCurrentProcess(),source,consumer,out nint duplicate,0,false,2))throw new Win32Exception(Marshal.GetLastWin32Error(),"GPU_SHARED_DUPLICATE_HANDLE");return duplicate;}
    internal static bool RevokeRemote(nint consumer,long handle)
    {if(consumer==0||handle==0)return false;if(DuplicateHandle(consumer,(nint)handle,GetCurrentProcess(),out nint local,0,false,3)&&local!=0)return CloseHandle(local);return false;}
}
