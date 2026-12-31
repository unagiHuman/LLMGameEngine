#if ENGINE_ANDROID
using System.Runtime.InteropServices;
using Silk.NET.Core.Contexts;
using Silk.NET.OpenXR;
using T = Silk.NET.OpenXR.StructureType;

namespace Engine.XR.OpenXR;

public sealed unsafe partial class OpenXRHost
{
    private sealed class AndroidLoader : INativeContext
    {
        private nint library = NativeLibrary.Load("libopenxr_loader.so");
        public nint GetProcAddress(string proc, int? slot = null) => NativeLibrary.GetExport(library, proc);
        public bool TryGetProcAddress(string proc, out nint address, int? slot = null) =>
            NativeLibrary.TryGetExport(library, proc, out address);
        public void Dispose()
        {
            nint handle = Interlocked.Exchange(ref library, 0);
            if (handle != 0) NativeLibrary.Free(handle);
        }
    }

    static nint vm, activity;
    static int lifecycle;
    public static void SetActivityState(int value) => Volatile.Write(ref lifecycle, value);
    static bool Paused => Volatile.Read(ref lifecycle) != 1;
    static bool Destroyed => Volatile.Read(ref lifecycle) == 2;

    // The caller owns the global reference until Run returns, including xrDestroyInstance.
    public static void RunAndroid(IXRApplication game, string shaders, nint javaVm, nint globalActivity)
    {
        if (javaVm == 0 || globalActivity == 0) throw new ArgumentException("Missing Java VM or Activity");
        vm = javaVm;
        activity = globalActivity;
        try { Run(game, shaders, 1); }
        finally { vm = activity = 0; }
    }

    static void InitializeLoader()
    {
        var info = new LoaderInitInfoAndroidKHR { Type = T.LoaderInitInfoAndroidKhr,
            ApplicationVM = (void*)vm, ApplicationContext = (void*)activity };
        var initialize = (delegate* unmanaged<LoaderInitInfoAndroidKHR*, Result>)Fn("xrInitializeLoaderKHR");
        Check(initialize(&info), "initialize Android OpenXR loader");
    }
}
#endif
