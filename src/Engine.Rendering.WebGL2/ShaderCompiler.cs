using System.Diagnostics;
using System.Text;
using Silk.NET.Shaderc;

namespace Engine.Rendering.WebGL2;

// GLSL ES 3.00 (as three.js builds it at run time) -> SPIR-V for Vulkan, inside the product, via shaderc.
unsafe sealed class ShaderCompiler : IDisposable {
    readonly Shaderc sc = Shaderc.GetApi();
    readonly Compiler* compiler;
    readonly CompileOptions* options;
    readonly Dictionary<string, uint[]> cache = new();
    public int Compiled, CacheHits; public double TotalMs;
    public readonly List<string> Rewrites = new();

    public ShaderCompiler() {
        compiler = sc.CompilerInitialize();
        options = sc.CompileOptionsInitialize();
        sc.CompileOptionsSetSourceLanguage(options, SourceLanguage.Glsl);
        sc.CompileOptionsSetTargetEnv(options, TargetEnv.Vulkan, (uint)EnvVersion.Vulkan13);
        sc.CompileOptionsSetVulkanRulesRelaxed(options, true);
        sc.CompileOptionsSetAutoBindUniforms(options, true);
        sc.CompileOptionsSetAutoMapLocations(options, true);
        sc.CompileOptionsSetOptimizationLevel(options, OptimizationLevel.Zero);
    }

    // Returns SPIR-V words or throws with the compiler log.
    public uint[] Compile(string source, bool vertex, out double ms, out string rewrite) {
        rewrite = null;
        string src = source;
        // Vulkan GLSL needs ES 310+; three.js emits "#version 300 es".
        if (src.StartsWith("#version 300 es")) {
            // glslang (Vulkan target) declares a built-in named "average" that collides with three.js common.glsl; rename three's.
            src = "#version 310 es\n#define average j2_average" + src["#version 300 es".Length..];
            rewrite = "#version 300 es -> 310 es; #define average j2_average";
        }
        var t = Stopwatch.GetTimestamp();
        string key = (vertex ? "v:" : "f:") + src;
        if (cache.TryGetValue(key, out var hit)) { CacheHits++; ms = 0; return hit; }
        var bytes = Encoding.UTF8.GetBytes(src);
        CompilationResult* r;
        fixed (byte* p = bytes) r = sc.CompileIntoSpv(compiler, p, (nuint)bytes.Length, vertex ? ShaderKind.VertexShader : ShaderKind.FragmentShader, vertex ? "three.vert" : "three.frag", "main", options);
        try {
            var status = sc.ResultGetCompilationStatus(r);
            if (status != CompilationStatus.Success) {
                var msg = Marshal_PtrToString(sc.ResultGetErrorMessage(r));
                throw new ShaderError((vertex ? "vertex" : "fragment") + ": " + status + "\n" + msg);
            }
            nuint len = sc.ResultGetLength(r);
            var words = new uint[(int)len / 4];
            fixed (uint* d = words) Buffer.MemoryCopy(sc.ResultGetBytes(r), d, (long)len, (long)len);
            ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            TotalMs += ms; Compiled++;
            cache[key] = words;
            return words;
        } finally { sc.ResultRelease(r); }
    }
    static string Marshal_PtrToString(byte* p) { if (p == null) return ""; int n = 0; while (p[n] != 0) n++; return Encoding.UTF8.GetString(p, n); }
    public void Dispose() { sc.CompileOptionsRelease(options); sc.CompilerRelease(compiler); sc.Dispose(); }
}
sealed class ShaderError(string m) : Exception(m);
