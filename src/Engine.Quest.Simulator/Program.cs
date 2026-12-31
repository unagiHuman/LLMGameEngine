using Silk.NET.OpenXR;
using System.Runtime.InteropServices;
using T = Silk.NET.OpenXR.StructureType;

unsafe partial class Simulator
{
    static string mode = ""; static string game = ""; static int limit;
    static XR x = null!;
    static Instance inst;
    static ulong system; static string[] requested = [];
    static void Check(Result r, string op)
    {
        if ((int)r < 0) throw new Exception($"{op}: {r} ({(int)r})");
    }
    static string Str(byte* p) => Marshal.PtrToStringUTF8((nint)p)!;
    static nint Fn(string name)
    {
        Silk.NET.Core.PfnVoidFunction p; Check(x.GetInstanceProcAddr(inst, name, &p), name);
        return *(nint*)&p;
    }
    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 4 || !int.TryParse(args[2], out limit) || limit is < 1 or > 7200) throw new ArgumentException("shaders html frames(1..7200) mode");
            mode = args[3];
            if (mode is not ("live" or "exercise" or "fail-eye" or "fail-gpu")) throw new ArgumentException("unknown mode");
            game = args[1];
            Console.WriteLine($"mode={mode}");
            using var api = XR.GetApi(); x = api;
            uint count;
            Check(x.EnumerateInstanceExtensionProperties((byte*)null, 0, &count, null), "enumerate");
            var extensions = stackalloc ExtensionProperties[(int)count];
            for (int i = 0; i < count; i++) extensions[i] = new() { Type = T.ExtensionProperties };
            Check(x.EnumerateInstanceExtensionProperties((byte*)null, count, &count, extensions), "enumerate");
            var names = new List<string>();
            for (int i = 0; i < count; i++) names.Add(Str(extensions[i].ExtensionName));
            Console.WriteLine($"extensions {count}: " + string.Join(' ', names.Where(s => s.Contains("vulkan") || s.Contains("D3D") || s.Contains("touch"))));
            var ci = new InstanceCreateInfo { Type = T.InstanceCreateInfo };
            "QuestSimulator\0"u8.CopyTo(new Span<byte>(ci.ApplicationInfo.ApplicationName, 128));
            ci.ApplicationInfo.ApiVersion = 1UL << 48;
            fixed (byte* ext = "XR_KHR_vulkan_enable\0"u8)
            {
                byte* name = ext;
                if (names.Contains("XR_KHR_vulkan_enable")) { ci.EnabledExtensionCount = 1; ci.EnabledExtensionNames = &name; }
                Check(x.CreateInstance(&ci, ref inst), "xrCreateInstance");
            }
            try
            {
                var prop = new InstanceProperties { Type = T.InstanceProperties };
                Check(x.GetInstanceProperties(inst, &prop), "properties");
                Console.WriteLine($"runtime {Str(prop.RuntimeName)} {Version(prop.RuntimeVersion)}");
                var get = new SystemGetInfo { Type = T.SystemGetInfo, FormFactor = FormFactor.HeadMountedDisplay };
                Check(x.GetSystem(inst, &get, ref system), "xrGetSystem(HMD)");
                var sp = new SystemProperties { Type = T.SystemProperties };
                Check(x.GetSystemProperties(inst, system, &sp), "system");
                Console.WriteLine($"system {system} {Str(sp.SystemName)}");
                if (ci.EnabledExtensionCount == 0) throw new Exception("no XR_KHR_vulkan_enable");
                var req = new GraphicsRequirementsVulkanKHR { Type = T.GraphicsRequirementsVulkanKhr };
                Check(((delegate* unmanaged<Instance, ulong, GraphicsRequirementsVulkanKHR*, Result>)Fn("xrGetVulkanGraphicsRequirementsKHR"))(inst, system, &req), "requirements");
                Console.WriteLine($"Vulkan {Version(req.MinApiVersionSupported)}..{Version(req.MaxApiVersionSupported)}");
                foreach (var kind in new[] { "Instance", "Device" })
                {
                    var f = (delegate* unmanaged<Instance, ulong, uint, uint*, byte*, Result>)Fn("xrGetVulkan" + kind + "ExtensionsKHR");
                    byte[] b = new byte[8192];
                    fixed (byte* p = b) { Check(f(inst, system, 8192, &count, p), kind); Console.WriteLine(kind + ": " + Str(p)); if (kind == "Device") requested = Str(p).Split(' ', StringSplitOptions.RemoveEmptyEntries); }
                }
                Frame(args[0]);
            }
            finally { Check(x.DestroyInstance(inst), "destroy instance"); }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    static string Version(ulong v) => $"{v >> 48}.{(v >> 32) & 65535}.{(uint)v}";
    static partial void Frame(string shaders);
}
