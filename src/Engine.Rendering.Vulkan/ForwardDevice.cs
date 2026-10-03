using System.Text;
using Silk.NET.Vulkan;
namespace Engine.Rendering.Vulkan;
public sealed unsafe partial class ForwardRenderer
{
    private void CreateDevice()
    {
        uint loaderVersion = 0;
        Check(_vk.EnumerateInstanceVersion(ref loaderVersion), "EnumerateInstanceVersion");
        uint required = Vk.MakeVersion(1, 1, 0);
        if (loaderVersion < required) throw new NotSupportedException("Vulkan loader API 1.1 is required.");
        byte[] name = Encoding.UTF8.GetBytes("CSharpLlmFirstEngine-P6\0");
        fixed (byte* namePointer = name)
        {
            var application = new ApplicationInfo
            {
                SType = StructureType.ApplicationInfo, PApplicationName = namePointer,
                PEngineName = namePointer, ApplicationVersion = 1, EngineVersion = 1, ApiVersion = required
            };
            var create = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application };
            Check(_vk.CreateInstance(in create, null, out _instance), "CreateInstance");
            Created();
        }
        uint count = 0;
        Check(_vk.EnumeratePhysicalDevices(_instance, ref count, null), "EnumeratePhysicalDevicesCount");
        if (count == 0) throw new NotSupportedException("No Vulkan physical device found.");
        var devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = devices)
            Check(_vk.EnumeratePhysicalDevices(_instance, ref count, pointer), "EnumeratePhysicalDevices");
        PhysicalDeviceProperties selectedProperties = default;
        Format selectedDepth = default;
        uint selectedFamily = 0;
        int selectedRank = -1;
        foreach (PhysicalDevice candidate in devices)
        {
            _vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties properties);
            if (properties.ApiVersion < required || properties.DeviceType == PhysicalDeviceType.Cpu) continue;
            _vk.GetPhysicalDeviceFormatProperties(candidate, Format.R8G8B8A8Unorm, out FormatProperties format);
            var requiredFormat = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.TransferSrcBit;
            if ((format.OptimalTilingFeatures & requiredFormat) != requiredFormat) continue;
            if(_pipelineSettings is not null){_vk.GetPhysicalDeviceFormatProperties(candidate,Format.R32G32B32A32Sfloat,out var hdr);if((hdr.OptimalTilingFeatures&(FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit))!=(FormatFeatureFlags.ColorAttachmentBit|FormatFeatureFlags.SampledImageBit)||properties.Limits.MaxStorageBufferRange<64*1024*1024||properties.Limits.MaxComputeWorkGroupInvocations<64)continue;}
            _vk.GetPhysicalDeviceFormatProperties(candidate,Format.R32Uint,out var idProperties);
            if((idProperties.OptimalTilingFeatures&requiredFormat)!=requiredFormat||properties.Limits.MaxColorAttachments<2)continue;
            if (properties.Limits.MaxPushConstantsSize < 80) continue;
            Format candidateDepth = default;
            foreach (Format depth in new[] { Format.D32Sfloat, Format.D16Unorm })
            {
                _vk.GetPhysicalDeviceFormatProperties(candidate, depth, out FormatProperties depthProperties);
                var depthRequired=FormatFeatureFlags.DepthStencilAttachmentBit|FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferSrcBit;
                if ((depthProperties.OptimalTilingFeatures & depthRequired) == depthRequired)
                { candidateDepth = depth; break; }
            }
            if (candidateDepth == default) continue;
            uint familiesCount = 0;
            _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familiesCount, null);
            var families = new QueueFamilyProperties[familiesCount];
            fixed (QueueFamilyProperties* pointer = families)
                _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, ref familiesCount, pointer);
            for (uint family = 0; family < familiesCount; family++)
            {
                if (families[family].QueueCount == 0 || (families[family].QueueFlags & QueueFlags.GraphicsBit) == 0||_pipelineSettings is not null&&(families[family].QueueFlags&QueueFlags.ComputeBit)==0) continue;
                int rank = properties.DeviceType == PhysicalDeviceType.DiscreteGpu ? 2 : 1;
                if (rank > selectedRank)
                {
                    _physical = candidate; selectedProperties = properties; selectedFamily = family; selectedRank = rank; selectedDepth = candidateDepth;_timestampBits=families[family].TimestampValidBits;_timestampPeriod=properties.Limits.TimestampPeriod;
                }
                break;
            }
        }
        if (selectedRank < 0) throw new NotSupportedException("No hardware Vulkan 1.1 graphics device with RGBA8, depth attachment and 80-byte push constants found.");
        _depthFormat = selectedDepth;
        float priority = 1;
        var queueCreate = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = selectedFamily,
            QueueCount = 1, PQueuePriorities = &priority
        };
        var deviceCreate = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo, QueueCreateInfoCount = 1, PQueueCreateInfos = &queueCreate
        };
        Check(_vk.CreateDevice(_physical, in deviceCreate, null, out _device), "CreateDevice");
        Created();
        _vk.GetDeviceQueue(_device, selectedFamily, 0, out _queue);
        string deviceName;
        byte* deviceNamePointer = selectedProperties.DeviceName;
        int length = 0;
        while (length < 256 && deviceNamePointer[length] != 0) length++;
        deviceName = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(deviceNamePointer, length));
        _subPixelPrecisionBits = selectedProperties.Limits.SubPixelPrecisionBits;
        DeviceInfo = new(deviceName, selectedProperties.DeviceType.ToString(), selectedProperties.VendorID,
            selectedProperties.DeviceID, selectedProperties.DriverVersion, VersionText(selectedProperties.ApiVersion),
            VersionText(loaderVersion), selectedFamily, "1.1.0", [], "not-enabled-unverified",
            _context.LibraryPath, _context.LibrarySha256);
    }

}
