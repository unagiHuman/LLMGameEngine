using System.Runtime.InteropServices;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record NativeSlangOutput(bool Success, string Wgsl, string Reflection, string Diagnostics,
    int FrontendLoads, int LinkInvocations, int TargetEmissions, int RetainedModules, int GlobalRecycles);

/// <summary>One externally synchronized IGlobalSession with bounded per-closure sessions/modules.</summary>
internal sealed class NativeSlangCompiler : IDisposable
{
    public const string Options = "wgsl;O2;column-major;module-lru8;global-recycle64;bridge-abi3";
    private readonly object gate = new();
    private nint compilerLibrary, bridgeLibrary, service;
    private readonly Destroy destroy;
    private readonly Destroy resultDestroy;
    private readonly Compile compile;
    private readonly Data data;
    private readonly Count count;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Abi();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Header();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Create(nint createGlobal, nint reflectionToJson);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Destroy(nint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Compile(nint service,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPUTF8Str)] string sourceRoot,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sourcePath, [MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string entry, int stage);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Data(nint result, int kind, out int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Count(nint result, int kind);

    public NativeSlangCompiler(string compilerDirectory, string bridgePath)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new WebGpuShaderCookException("WEBGPU_NATIVE_PLATFORM", "The optional native Slang bridge currently requires a Windows x64 build host.");
        T Export<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(bridgeLibrary, name));
        try
        {
            // Load the exact hashed distribution first, avoiding a PATH-selected Slang DLL.
            compilerLibrary = NativeLibrary.Load(Path.Combine(compilerDirectory, "slang-compiler.dll"));
            bridgeLibrary = NativeLibrary.Load(bridgePath);
            if (Export<Abi>("eg_slang_abi")() != 3) throw new WebGpuShaderCookException("WEBGPU_NATIVE_ABI", "Native Slang bridge ABI mismatch. Rebuild the optional bridge.");
            string headerPath = Path.GetFullPath(Path.Combine(compilerDirectory, "../include/slang.h"));
            if (Marshal.PtrToStringUTF8(Export<Header>("eg_slang_header_sha256")()) != WebGpuShaderCooker.Hash(File.ReadAllBytes(headerPath)))
                throw new WebGpuShaderCookException("WEBGPU_NATIVE_HEADER", "The bridge was built against a different Slang header. Rebuild it against this distribution.");
            destroy = Export<Destroy>("eg_slang_destroy"); resultDestroy = Export<Destroy>("eg_slang_result_destroy");
            compile = Export<Compile>("eg_slang_compile"); data = Export<Data>("eg_slang_result_data"); count = Export<Count>("eg_slang_result_count");
            service = Export<Create>("eg_slang_create")(NativeLibrary.GetExport(compilerLibrary, "slang_createGlobalSession2"),
                NativeLibrary.GetExport(compilerLibrary, "spReflection_ToJson"));
            if (service == 0) throw new WebGpuShaderCookException("WEBGPU_NATIVE_SESSION", "Native Slang global session creation failed.");
        }
        catch
        {
            if (bridgeLibrary != 0) NativeLibrary.Free(bridgeLibrary);
            if (compilerLibrary != 0) NativeLibrary.Free(compilerLibrary);
            throw;
        }
    }

    public NativeSlangOutput CompileShader(string moduleKey, string sourceRoot, string sourcePath,
        string source, string entry, ShaderStage stage, CancellationToken token)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(service == 0, this);
            token.ThrowIfCancellationRequested();
            int slangStage = stage switch { ShaderStage.Vertex => 1, ShaderStage.Fragment => 5, ShaderStage.Compute => 6, _ => throw new ArgumentOutOfRangeException(nameof(stage)) };
            // Slang's API has no interruption contract. Cancellation is honored at call boundaries.
            nint result = compile(service, moduleKey, sourceRoot, sourcePath, source, entry, slangStage);
            if (result == 0) throw new WebGpuShaderCookException("WEBGPU_NATIVE_RESULT", "Native Slang could not allocate a compile result.");
            try
            {
                string Read(int kind)
                {
                    nint address = data(result, kind, out int size);
                    if (size is < 0 or > 4194304) throw new WebGpuShaderCookException("WEBGPU_OUTPUT_BOUNDS", "Native compiler output exceeds the owned artifact size bound.");
                    byte[] bytes = new byte[size]; if (size > 0) Marshal.Copy(address, bytes, 0, size);
                    return new UTF8Encoding(false, true).GetString(bytes);
                }
                return new(count(result, 0) == 0, Read(1), Read(2), Read(0), count(result, 1), count(result, 2), count(result, 3), count(result, 4), count(result, 5));
            }
            finally { resultDestroy(result); }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (service == 0) return;
            destroy(service); service = 0;
            NativeLibrary.Free(bridgeLibrary); bridgeLibrary = 0;
            NativeLibrary.Free(compilerLibrary); compilerLibrary = 0;
        }
    }
}
