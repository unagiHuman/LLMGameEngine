using Silk.NET.OpenXR;
using System.Runtime.InteropServices;
using T = Silk.NET.OpenXR.StructureType;

namespace Engine.XR.OpenXR;

public sealed unsafe partial class OpenXRHost
{
    static string mode = ""; static int limit;
    static Silk.NET.OpenXR.XR x = null!;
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
    static string[] instanceExtensions = [];
    static int busy;
    public static void Run(IXRApplication application, string shaders, int frames, string scenario = "live")
    {
        ArgumentNullException.ThrowIfNull(application);
        if (frames is < 1 or > 7200 || scenario is not ("live" or "exercise" or "restart" or "fail-eye" or "fail-gpu"))
            throw new ArgumentException("Invalid OpenXR run settings");
        if (Interlocked.Exchange(ref busy, 1) != 0) throw new InvalidOperationException("OpenXR already active");
        try
        {
            mode = scenario; limit = frames; requested = [];
            Console.WriteLine($"Native OpenXR, mode={mode}");
#if ENGINE_ANDROID
            limit = int.MaxValue;
            using var api = new Silk.NET.OpenXR.XR(new AndroidLoader());
            x = api;
            InitializeLoader();
#else
            using var api = Silk.NET.OpenXR.XR.GetApi(); x = api;
#endif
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
            if (!names.Contains("XR_KHR_vulkan_enable")) throw new NotSupportedException("no XR_KHR_vulkan_enable");
            ConfigureQuality(names, application);
            string[] enabled = meta ? ["XR_KHR_vulkan_enable", ..FoveationExtensions] : ["XR_KHR_vulkan_enable"];
#if ENGINE_ANDROID
            if (!names.Contains("XR_KHR_android_create_instance")) throw new NotSupportedException("XR_KHR_android_create_instance");
            enabled = [..enabled, "XR_KHR_android_create_instance"];
            var android = new InstanceCreateInfoAndroidKHR { Type = T.InstanceCreateInfoAndroidKhr,
                ApplicationVM = (void*)vm, ApplicationActivity = (void*)activity };
            ci.Next = &android;
#endif
            byte** utf8 = stackalloc byte*[enabled.Length];
            int allocated = 0;
            try
            {
                for (; allocated < enabled.Length; allocated++)
                    utf8[allocated] = (byte*)Marshal.StringToCoTaskMemUTF8(enabled[allocated]);
                ci.EnabledExtensionCount = (uint)enabled.Length;
                ci.EnabledExtensionNames = utf8;
                Check(x.CreateInstance(&ci, ref inst), "xrCreateInstance");
            }
            finally { for (int i = 0; i < allocated; ++i) Marshal.FreeCoTaskMem((nint)utf8[i]); }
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
                var req = new GraphicsRequirementsVulkanKHR { Type = T.GraphicsRequirementsVulkanKhr };
                Check(((delegate* unmanaged<Instance, ulong, GraphicsRequirementsVulkanKHR*, Result>)Fn("xrGetVulkanGraphicsRequirementsKHR"))(inst, system, &req), "requirements");
                Console.WriteLine($"Vulkan {Version(req.MinApiVersionSupported)}..{Version(req.MaxApiVersionSupported)}");
                foreach (var kind in new[] { "Instance", "Device" })
                {
                    var f = (delegate* unmanaged<Instance, ulong, uint, uint*, byte*, Result>)Fn("xrGetVulkan" + kind + "ExtensionsKHR");
                    byte[] b = new byte[8192];
                    fixed (byte* p = b) { Check(f(inst, system, 8192, &count, p), kind); Console.WriteLine(kind + ": " + Str(p)); var required = Str(p).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (kind == "Device") requested = required;
                        else instanceExtensions = required; }
                }
                Frame(shaders, application);
            }
            finally { Check(x.DestroyInstance(inst), "destroy instance"); }
        }
        finally { x = null!; inst = default; system = 0; Volatile.Write(ref busy, 0); }
    }
    static string Version(ulong v) => $"{v >> 48}.{(v >> 32) & 65535}.{(uint)v}";
    static partial void Frame(string shaders, IXRApplication application);
}
