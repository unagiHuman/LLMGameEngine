using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record LimitsDevice(uint Index,uint VendorId,uint DeviceId,PhysicalDeviceType Type,string Name,string Uuid);

    private static ForwardShaderPaths EngineLimitsPaths(string shaders) => new(
        Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),
        Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),
        Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));

    private static unsafe LimitsDevice[] EngineLimitsDevices(string output)
    {
        using var context=new SystemVulkanContext();
        using var vk=new Vk(context);
        var application=new ApplicationInfo{SType=StructureType.ApplicationInfo,ApiVersion=Vk.MakeVersion(1,1,0)};
        var create=new InstanceCreateInfo{SType=StructureType.InstanceCreateInfo,PApplicationInfo=&application};
        void Require(Result result){if(result!=Result.Success)throw new InvalidOperationException("GPU列挙失敗: "+result);}
        Require(vk.CreateInstance(in create,null,out var instance));
        try
        {
            uint count=0;Require(vk.EnumeratePhysicalDevices(instance,ref count,null));
            var handles=new PhysicalDevice[count];
            fixed(PhysicalDevice* pointer=handles)Require(vk.EnumeratePhysicalDevices(instance,ref count,pointer));
            var devices=new List<LimitsDevice>();
            for(uint index=0;index<count;index++)
            {
                var identity=new PhysicalDeviceIDProperties{SType=StructureType.PhysicalDeviceIDProperties};
                var properties=new PhysicalDeviceProperties2{SType=StructureType.PhysicalDeviceProperties2,PNext=&identity};
                vk.GetPhysicalDeviceProperties2(handles[index],&properties);
                var p=properties.Properties;
                devices.Add(new(index,p.VendorID,p.DeviceID,p.DeviceType,Marshal.PtrToStringUTF8((nint)p.DeviceName)!,
                    Convert.ToHexString(new ReadOnlySpan<byte>(identity.DeviceUuid,16))));
            }
            // 変換層を除いてからUUIDをまとめる。同じGPUのaliasは1回だけ実行する。
            var native=devices.Where(d=>!VulkanDeviceSelection.IsTranslationLayer(d.Name)
                &&((d.VendorId==0x8086&&d.Type==PhysicalDeviceType.IntegratedGpu)
                    ||(d.VendorId==0x10de&&d.Type==PhysicalDeviceType.DiscreteGpu)))
                .GroupBy(d=>d.Uuid,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
            var selected=new List<LimitsDevice>();
            foreach(uint vendor in new[]{0x8086u,0x10deu})
            {
                var matches=native.Where(d=>d.VendorId==vendor).ToArray();
                if(matches.Length!=1)throw new InvalidOperationException($"実GPUの選択が一意でない: vendor=0x{vendor:x4}, 件数={matches.Length}");
                selected.Add(matches[0]);
            }
            var inventory=new JsonArray();
            foreach(var d in devices)inventory.Add((JsonNode)new JsonObject{
                ["index"]=d.Index,["vendorId"]=d.VendorId,["deviceId"]=d.DeviceId,["deviceType"]=d.Type.ToString(),
                ["name"]=d.Name,["deviceUUID"]=d.Uuid,["translationLayer"]=VulkanDeviceSelection.IsTranslationLayer(d.Name),
                ["selected"]=selected.Any(s=>s.Index==d.Index)});
            File.WriteAllText(Path.Combine(output,"device-selection.json"),inventory.ToJsonString());
            Check("limits-device-selection",selected.Count==2&&selected.All(d=>d.Uuid!=new string('0',32)),
                "実ドライバーのIntel integrated／NVIDIA discreteをvendor・種別・名前で選択し、UUIDで重複排除。対応表はdevice-selection.json。");
            Check("limits-device-ranking",VulkanDeviceSelection.Rank(PhysicalDeviceType.IntegratedGpu,"Intel(R) UHD Graphics")
                >VulkanDeviceSelection.Rank(PhysicalDeviceType.DiscreteGpu,"Microsoft Direct3D12 (NVIDIA)")
                &&VulkanDeviceSelection.Rank(PhysicalDeviceType.DiscreteGpu,"NVIDIA")>VulkanDeviceSelection.Rank(PhysicalDeviceType.IntegratedGpu,"Intel")
                &&VulkanDeviceSelection.IsTranslationLayer("Dozen"),
                "実integratedを変換層discreteより優先し、実同士はdiscrete優先。Dozenも判定。");
            return selected.ToArray();
        }
        finally{vk.DestroyInstance(instance,null);}
    }

    private static void EngineLimitsDefaultDevice(string shaders,LimitsDevice expected,PipelineReport report,string output)
    {
        using var renderer=new ForwardRenderer(EngineLimitsPaths(shaders),new(16,16,16,16),
            new(Path.Combine(shaders,"effects.comp.spv")));
        try
        {
            var actual=renderer.DeviceInfo;
            File.WriteAllText(Path.Combine(output,"default-device-capabilities.json"),RenderTargetCompositionJson.WriteCapabilities(renderer.Capabilities));
            Check("limits-default-native-discrete",actual.VendorId==expected.VendorId&&actual.DeviceId==expected.DeviceId
                &&actual.Name==expected.Name&&actual.DeviceType==expected.Type.ToString()&&!VulkanDeviceSelection.IsTranslationLayer(actual.Name),
                "index省略時に実NVIDIA discreteを選択。明示Intelは別の実行で確認。");
            _=renderer.CapturePipeline(Input(report.BuildHash));
            Check("limits-default-gpu-exec",renderer.Resources().AllocationBytes>0,"既定deviceで実GPU描画。");
        }
        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
    }
}
