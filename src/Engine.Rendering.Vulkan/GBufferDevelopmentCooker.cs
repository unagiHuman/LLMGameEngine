using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGBufferCookProduct(RenderGBufferPackage Package, string DependencyKey, bool CacheHit);

public sealed partial class ShaderDevelopmentCooker
{
    private readonly Dictionary<string, Dictionary<string, byte[]>> gBufferCache = new(StringComparer.Ordinal);
    public RenderGBufferCookProduct CookGBuffer(ShaderProgram fragment, RenderGBufferLayout layout,
        ShaderProgram? vertex = null, CancellationToken cancellation = default)
    {
        Own(); cancellation.ThrowIfCancellationRequested(); vertex ??= MaterialShaderAuthoring.Vertex();
        MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        if(declarationOnly)return new(RenderGBufferPackage.Capture(fragment,vertex,layout),fragment.IrSha256+layout.ContentSha256,false);
        var (fixedSource, _) = FixedMaterialSources(engineRoot);
        string source = MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, fixedSource, layout);
        string sourceHash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
        string key = Key(fragment.IrSha256, sourceHash,
            MaterialShaderAuthoring.AbiFor(fragment), vertex.IrSha256 + "\ngbuffer-v1\n" + layout.ContentSha256);
        if (gBufferCache.TryGetValue(key, out var files))
        { var owned = RenderGBufferPackage.LoadFiles(files); CacheHits++; return new(owned, key, true); }
        Capacity(); string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("gbuffer", key, RenderGBufferPackage.LoadFiles,
            p => p.Manifest.FragmentIrSha256 == fragment.IrSha256 && p.Manifest.VertexIrSha256 == vertex.IrSha256 &&
                p.Manifest.LayoutSha256 == layout.ContentSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == MaterialShaderAuthoring.AbiFor(fragment),
            out RenderGBufferPackage? restored))
        { Store(gBufferCache, key, restored!.ExportFiles()); return new(restored, key, true); }
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        var package = CookGBufferCore(fragment, vertex, layout, engineRoot, output, cancellation, compiler, CompilerStarted, CompilerCompleted, ReflectionEncoding);
        files = package.ExportFiles(); Store(gBufferCache, key, files); PublishPersistent("gbuffer", key, files); CookCount++; return new(package, key, false);
    }
    public static RenderGBufferPackage CookGBufferToDirectory(ShaderProgram fragment, RenderGBufferLayout layout,
        string engineRoot, string outputDirectory, ShaderProgram? vertex = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested(); vertex ??= MaterialShaderAuthoring.Vertex();
        MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        return CookGBufferCore(fragment, vertex, layout, engineRoot, outputDirectory, cancellation, VerifyCompiler(engineRoot));
    }
    private static RenderGBufferPackage CookGBufferCore(ShaderProgram fragment, ShaderProgram vertex, RenderGBufferLayout layout,
        string engineRoot, string outputDirectory, CancellationToken cancellation, string verifiedCompiler, Action? compilerStarted = null, Action<double>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson)
    {
        cancellation.ThrowIfCancellationRequested(); MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        var (fixedSource, _) = FixedMaterialSources(engineRoot); string source = MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, fixedSource, layout);
        if (Encoding.UTF8.GetByteCount(source) > 1048576) throw new RenderContractException("GBUFFER_SOURCE_SIZE");
        string output = Path.GetFullPath(outputDirectory); Destination(output, "vertex.spv");
        void Write(string name, string text) => File.WriteAllText(Path.Combine(output, name), text, new UTF8Encoding(false));
        Write("fragment.ir.json", fragment.CanonicalJson); Write("vertex.ir.json", vertex.CanonicalJson); Write("layout.json", layout.CanonicalJson);
        Write("fixed-forward.slang", fixedSource); Write("gbuffer.slang", source);
        var maps = MaterialShaderAuthoring.SourceMap(fragment, vertex);
        var products = new List<MaterialShaderProduct>();
        foreach (var (name, entry, stage) in new[] { ("vertex", "vertexMain", "vertex"), ("gbuffer", MaterialShaderAuthoring.GBufferFragmentEntry, "fragment") })
        {
            string binary = Path.Combine(output, name + ".spv"), reflection = Path.Combine(output, name + ".reflection.json");
            Compile(verifiedCompiler, Path.Combine(output, "gbuffer.slang"), binary, entry, stage, Path.Combine(output, name + ".compiler.log"), cancellation,
                (log, line) => { var origin = maps.FirstOrDefault(m => line >= m.GeneratedLineStart && line <= m.GeneratedLineEnd); return new("GBUFFER_COMPILER", "error", log, origin?.NodeId, origin?.Source, Hint: "Product=" + name + "; generatedLine=" + line); }, reflection, compilerStarted, compilerCompleted, reflectionEncoding);
            products.Add(new(name, entry, stage, HashFile(binary), HashFile(reflection)));
        }
        var manifest = new RenderGBufferManifest(1, HashFile(verifiedCompiler), MaterialShaderAuthoring.AbiFor(fragment),
            layout.ContentSha256, fragment.IrSha256, vertex.IrSha256, PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source)), products.ToArray(), "");
        manifest = manifest with { CacheKey = RenderGBufferPackage.ComputeKey(manifest) };
        Write("package.json", JsonSerializer.Serialize(manifest, GBufferPackageJson.Default.RenderGBufferManifest));
        return RenderGBufferPackage.Load(Path.Combine(output, "package.json"));
    }
}
