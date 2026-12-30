using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Silk.NET.Shaderc;

namespace Engine.Rendering.WebGL2;

// GLSL ES 3.00 (as three.js builds it at run time) -> SPIR-V for Vulkan, inside the product, via shaderc.
unsafe sealed class ShaderCompiler : IDisposable {
    // Null with a required shader package: systems without shaderc (iOS) only read what a Mac translated.
    // With an optional one they are made on another thread (warming), and waited for at the first shader that is not in it.
    Shaderc sc; Task warming;
    Compiler* compiler;
    CompileOptions* options;
    readonly SpirvPackage package; readonly bool packageOptional;
    public readonly string PackageNote; public int PackageHits, PackageMisses; public int PackageCount => package?.Count ?? 0;
    readonly Dictionary<string, uint[]> cache = new(); readonly Dictionary<uint[], string> names = new(); // by reference
    public SpirvPackage Package => package;
    /// <summary>Shaders translated here get their package name too: this run writes a package and the list of its pipelines.</summary>
    public bool NamesAll;
    uint[] Keep(string key, uint[] words) { string name = NamesAll ? SpirvPackage.Key(key) : null; lock (cache) { if (name != null) names[words] = name; return cache[key] = words; } }
    /// <summary>It translates GLSL; false: it only reads a package that must have them all.</summary>
    public bool Translates => package == null || packageOptional;
    /// <summary>What a shader from <see cref="Compile"/> is called in the package, null when it did not come from there.</summary>
    public string PackageName(uint[] words) => Locked(() => names.GetValueOrDefault(words));
    T Locked<T>(Func<T> read) { lock (cache) return read(); }
    readonly HashSet<string> translating = new(); // by one thread; another that wants the same shader waits for it
    public int Compiled, CacheHits, ZeroInitialized, NoContraction; public double TotalMs;
    public readonly List<string> Rewrites = new();
    readonly SpirvDiskCache disk;
    readonly bool unfused;
    public SpirvDiskCache Disk => disk;

    public ShaderCompiler(string cacheDirectory, long cacheMaxBytes, bool unfusedArithmetic, string packagePath = null, bool packageOptional = false) {
        unfused = unfusedArithmetic; this.packageOptional = packageOptional;
        if (packagePath != null) {
            // An optional package that cannot be used (damaged, another engine version) costs time, not the game.
            try { package = new SpirvPackage(packagePath, unfused); }
            catch (Exception e) when (packageOptional && e is InvalidOperationException or IOException or UnauthorizedAccessException) { PackageNote = e.Message; }
            if (package != null && !packageOptional) return;
        }
#if ENGINE_ANDROID
        if (package == null || packageOptional) throw new InvalidOperationException("WEBGL2_SHADER_PACKAGE_REQUIRED: Android requires the complete shader package from Windows");
#endif
        if (OperatingSystem.IsIOS()) throw new InvalidOperationException("WEBGL2_SHADER_PACKAGE_REQUIRED: iOS has no GLSL translator; set WebGl2BackendOptions.ShaderPackage to a package made on a Mac");
        if (cacheDirectory != null) disk = new SpirvDiskCache(cacheDirectory, cacheMaxBytes, unfused ? SpirvDiskCache.RulesVersion : SpirvDiskCache.RulesVersion + ", but arithmetic may be fused");
        if (package == null) StartTranslator();
        else warming = Task.Run(() => {
            StartTranslator();
            // The first translation prepares the compiler's own tables (tens of milliseconds): not in the middle of the game.
            foreach (var (kind, text) in new[] { (ShaderKind.VertexShader, "gl_Position = vec4(0.0);"), (ShaderKind.FragmentShader, "") }) {
                var bytes = Encoding.UTF8.GetBytes("#version 310 es\nvoid main() { " + text + " }\n");
                fixed (byte* p = bytes) sc.ResultRelease(sc.CompileIntoSpv(compiler, p, (nuint)bytes.Length, kind, "warm", "main", options));
            }
        });
    }

    void WaitForTranslator() => warming?.GetAwaiter().GetResult();

    void StartTranslator() {
        sc = Shaderc.GetApi();
        compiler = sc.CompilerInitialize();
        options = sc.CompileOptionsInitialize();
        sc.CompileOptionsSetSourceLanguage(options, SourceLanguage.Glsl);
        sc.CompileOptionsSetTargetEnv(options, TargetEnv.Vulkan, (uint)EnvVersion.Vulkan13);
        sc.CompileOptionsSetVulkanRulesRelaxed(options, true);
        sc.CompileOptionsSetAutoBindUniforms(options, true);
        sc.CompileOptionsSetAutoMapLocations(options, true);
        sc.CompileOptionsSetOptimizationLevel(options, OptimizationLevel.Zero);
    }

    // Returns SPIR-V words or throws with the compiler log. Any thread.
    public uint[] Compile(string source, bool vertex, out double ms, out string rewrite, bool compute = false) {
        rewrite = null;
        string src = source;
        // Vulkan GLSL needs ES 310+; three.js emits "#version 300 es".
        if (!compute && src.Contains("__VERSION__")) src = src.Replace("__VERSION__", src.StartsWith("#version 300 es") ? "300" : "100"); // the compiler's own is 310
        if (src.StartsWith("#version 300 es")) {
            // glslang (Vulkan target) declares a built-in named "average" that collides with three.js common.glsl; rename three's.
            // Vulkan GLSL also makes "sampler" a type keyword; WebGL's GLSL does not, and three.js names a parameter so
            // (transmission's textureBicubic( sampler2D sampler, ... ), J9b-2): rename it too.
            // "#line 2" (the next line is the source's line 2) keeps the compiler's line numbers those of the page's source (three.js prints the lines around an error).
            src = "#version 310 es\n#define average j2_average\n#define sampler j2_sampler\n#line 2" + src["#version 300 es".Length..];
            rewrite = "#version 300 es -> 310 es; #define average j2_average; #define sampler j2_sampler";
        } else if (Essl100Body(src) is { } body) {
            // GLSL ES 1.00 (no #version, or "#version 100"): WebGL2 takes it as WebGL1 does (three's RawShaderMaterial without
            // glslVersion, e.g. OutputPass). Lower it to ES 3.10 the way three's own GLSL3 prefix does: attribute/varying
            // to in/out, texture2D/textureCube to texture, gl_FragColor to one output at location 0 (gl_FragData is refused).
            src = "#version 310 es\n#define average j2_average\n#define sampler j2_sampler\n" + (vertex
                ? "#define attribute in\n#define varying out\n"
                : "#define varying in\nlayout(location = 0) out highp vec4 j2_FragColor;\n#define gl_FragColor j2_FragColor\n")
                + "#define texture2D texture\n#define textureCube texture\n#define texture2DProj textureProj\n#define texture2DLodEXT textureLod\n"
                + "#define textureCubeLodEXT textureLod\n#define texture2DGradEXT textureGrad\n#define textureCubeGradEXT textureGrad\n#line 1\n" + body;
            rewrite = "GLSL ES 1.00 -> 310 es (attribute/varying/texture2D/gl_FragColor)";
            if (!vertex && body.Contains("gl_FragData"))
                throw new ShaderError("fragment: GLSL ES 1.00 gl_FragData is not lowered (use gl_FragColor, or #version 300 es with an out variable)");
        }
        var t = Stopwatch.GetTimestamp();
        string key = (compute ? "c:" : vertex ? "v:" : "f:") + src;
        lock (cache) {
            while (!cache.ContainsKey(key) && translating.Contains(key)) Monitor.Wait(cache);
            if (cache.TryGetValue(key, out var hit)) { CacheHits++; ms = 0; return hit; }
            translating.Add(key);
        }
        try { return Translate(src, key, vertex, compute, t, out ms); }
        finally { lock (cache) { translating.Remove(key); Monitor.PulseAll(cache); } }
    }
    uint[] Translate(string src, string key, bool vertex, bool compute, long t, out double ms) {
        ms = 0;
        if (package != null) {
            if (package.Find(key, out string name) is { } packed) { lock (cache) { PackageHits++; names[packed] = name; cache[key] = packed; } ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds; return packed; }
            if (!packageOptional) throw SpirvPackage.Missing(key, vertex, package.Path);
            Interlocked.Increment(ref PackageMisses);
        }
        if (Stored(key) is { } stored) { Keep(key, stored); ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds; return stored; }
        WaitForTranslator();
        var bytes = Encoding.UTF8.GetBytes(src);
        CompilationResult* r;
        fixed (byte* p = bytes) r = sc.CompileIntoSpv(compiler, p, (nuint)bytes.Length, compute ? ShaderKind.ComputeShader : vertex ? ShaderKind.VertexShader : ShaderKind.FragmentShader, compute ? "three.comp" : vertex ? "three.vert" : "three.frag", "main", options);
        try {
            var status = sc.ResultGetCompilationStatus(r);
            if (status != CompilationStatus.Success) {
                var msg = Marshal_PtrToString(sc.ResultGetErrorMessage(r));
                throw new ShaderError((compute ? "compute" : vertex ? "vertex" : "fragment") + ": " + status + "\n" + msg);
            }
            nuint len = sc.ResultGetLength(r);
            var words = new uint[(int)len / 4];
            fixed (uint* d = words) Buffer.MemoryCopy(sc.ResultGetBytes(r), d, (long)len, (long)len);
            // WebGL's zero-initialized locals and, where asked for, unfused float arithmetic (SpirvWebGlRules)
            words = SpirvWebGlRules.Apply(words, unfused, out var rules);
            ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            lock (cache) { ZeroInitialized += rules.ZeroInitialized; NoContraction += rules.NoContraction; TotalMs += ms; Compiled++; }
            Keep(key, words);
            if (disk != null) lock (disk) disk.Write(key, words);
            return words;
        } finally { sc.ResultRelease(r); }
    }
    uint[] Stored(string key) { if (disk == null) return null; lock (disk) return disk.TryRead(key); }
    /// <summary>The GLSL ES 3.00 text as the compiler sees it: without #if, #define and the like.</summary>
    public string Preprocess(string source, bool vertex) {
        if (package != null && !packageOptional) throw new ShaderError("a shader package has no preprocessor");
        WaitForTranslator();
        var bytes = Encoding.UTF8.GetBytes("#version 310 es\n#define average j2_average\n#define sampler j2_sampler\n" + source["#version 300 es".Length..].Replace("__VERSION__", "300"));
        CompilationResult* r;
        fixed (byte* p = bytes) r = sc.CompileIntoPreprocessedText(compiler, p, (nuint)bytes.Length, vertex ? ShaderKind.VertexShader : ShaderKind.FragmentShader, "three", "main", options);
        try {
            if (sc.ResultGetCompilationStatus(r) != CompilationStatus.Success) throw new ShaderError("preprocessor: " + Marshal_PtrToString(sc.ResultGetErrorMessage(r)));
            return Encoding.UTF8.GetString(sc.ResultGetBytes(r), (int)sc.ResultGetLength(r));
        } finally { sc.ResultRelease(r); }
    }
    // The shader's text without its "#version 100" line, or null when it declares another version. Only comments and blank
    // space may come before #version (GLSL ES 1.00 section 3.4); none at all means 1.00.
    static string Essl100Body(string src) {
        int i = 0;
        while (i < src.Length) {
            if (char.IsWhiteSpace(src[i])) { i++; continue; }
            if (src.AsSpan(i).StartsWith("//")) { int e = src.IndexOf('\n', i); if (e < 0) return src; i = e + 1; continue; }
            if (src.AsSpan(i).StartsWith("/*")) { int e = src.IndexOf("*/", i + 2, StringComparison.Ordinal); if (e < 0) return src; i = e + 2; continue; }
            break;
        }
        if (i >= src.Length || !src.AsSpan(i).StartsWith("#version")) return src;
        int end = src.IndexOf('\n', i); string line = end < 0 ? src[i..] : src[i..end];
        if (line.Split((char[])[' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries) is ["#version", "100"])
            return src[..i] + (end < 0 ? "" : src[end..]);
        return null;
    }
    static string Marshal_PtrToString(byte* p) { if (p == null) return ""; int n = 0; while (p[n] != 0) n++; return Encoding.UTF8.GetString(p, n); }
    /// <summary>Adds every shader used so far to a package file. Returns the number of shaders in it.</summary>
    public int WritePackage(string path) => Locked(() => SpirvPackage.Write(path, unfused, cache));
    public void Dispose() { try { WaitForTranslator(); } catch (Exception) { return; } if (sc == null) return; sc.CompileOptionsRelease(options); sc.CompilerRelease(compiler); sc.Dispose(); }
}
sealed class ShaderError(string m) : Exception(m);

/// <summary>SPIR-V of translated GLSL on disk. The file name is the SHA-256 of the translated GLSL (and stage); the header
/// carries the shaderc build (SHA-256 of shaderc_shared.dll) and the translation rule version. A damaged file or one from
/// another version is not used: the GLSL is compiled again, the file replaced, and one note is added. Oldest files go
/// first when the folder passes its byte limit.</summary>
public sealed class SpirvDiskCache {
    public const long DefaultMaxBytes = 64L << 20;
    /// <summary>Changes whenever ShaderCompiler's GLSL rewriting or compile options change.</summary>
    public const string RulesVersion = "webgl2-glsl-4: 300es->310es, essl100->310es, average->j2_average, vulkan1.3, O0, relaxed, auto-bind, auto-map, zero-init locals and fragment outputs, NoContraction";
    static readonly byte[] Magic = "WGL2SPV1"u8.ToArray();
    readonly string dir; readonly long maxBytes; readonly byte[] versionHash;
    public int Hits, Misses, Rejected, Evicted;
    public double ReadMs, WriteMs;
    public readonly List<string> Notes = new();
    public string Directory => dir;
    public long MaxBytes => maxBytes;

    public SpirvDiskCache(string directory, long maxBytes = DefaultMaxBytes) : this(directory, maxBytes, RulesVersion) { }
    internal SpirvDiskCache(string directory, long maxBytes, string rulesVersion) {
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        dir = Path.GetFullPath(directory); this.maxBytes = maxBytes;
        System.IO.Directory.CreateDirectory(dir);
        string shaderc = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsMacOS() ? "libshaderc_shared.dylib" : "shaderc_shared.dll");
        byte[] lib = File.Exists(shaderc) ? SHA256.HashData(File.ReadAllBytes(shaderc)) : new byte[32];
        versionHash = SHA256.HashData([.. lib, .. Encoding.UTF8.GetBytes(rulesVersion)]);
    }
    string FileFor(string key) => Path.Combine(dir, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".spv");

    // Layout: magic(8) version(32) words(4) payload(4*n) sha256(payload)(32)
    public uint[] TryRead(string key) {
        var t = Stopwatch.GetTimestamp();
        string file = FileFor(key);
        try {
            if (!File.Exists(file)) { Misses++; return null; }
            var b = File.ReadAllBytes(file);
            string reason = null;
            if (b.Length < 76 || !b.AsSpan(0, 8).SequenceEqual(Magic)) reason = "not a cache file";
            else if (!b.AsSpan(8, 32).SequenceEqual(versionHash)) reason = "another shaderc build or rule version";
            else {
                int n = BitConverter.ToInt32(b, 40);
                if (n <= 0 || b.Length != 44 + 4 * n + 32) reason = "size";
                else if (!SHA256.HashData(b.AsSpan(44, 4 * n)).AsSpan().SequenceEqual(b.AsSpan(44 + 4 * n, 32))) reason = "checksum";
                else if (BitConverter.ToUInt32(b, 44) != 0x07230203) reason = "not SPIR-V";
                else {
                    var words = new uint[n];
                    Buffer.BlockCopy(b, 44, words, 0, 4 * n);
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow); // recently used
                    Hits++;
                    return words;
                }
            }
            Rejected++;
            Notes.Add($"WEBGL2_SPIRV_CACHE_REJECTED {Path.GetFileName(file)}: {reason}; compiled again");
            return null;
        } finally { ReadMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
    }

    public void Write(string key, uint[] words) {
        var t = Stopwatch.GetTimestamp();
        string file = FileFor(key), temp = file + "." + Environment.ProcessId + ".tmp";
        var b = new byte[44 + 4 * words.Length + 32];
        Magic.CopyTo(b, 0); versionHash.CopyTo(b, 8); BitConverter.TryWriteBytes(b.AsSpan(40), words.Length);
        Buffer.BlockCopy(words, 0, b, 44, 4 * words.Length);
        SHA256.HashData(b.AsSpan(44, 4 * words.Length)).CopyTo(b, 44 + 4 * words.Length);
        File.WriteAllBytes(temp, b);
        File.Move(temp, file, overwrite: true);
        var files = new DirectoryInfo(dir).GetFiles("*.spv").OrderBy(f => f.LastWriteTimeUtc).ToList();
        long total = files.Sum(f => f.Length);
        foreach (var f in files) {
            if (total <= maxBytes) break;
            if (f.FullName == file) continue;
            total -= f.Length; f.Delete(); Evicted++;
        }
        WriteMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    }
}
