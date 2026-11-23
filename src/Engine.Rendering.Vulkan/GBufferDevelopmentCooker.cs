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
        Own(); cancellation.ThrowIfCancellationRequested();
        if (declarationOnly)
        {
            vertex ??= MaterialShaderAuthoring.Vertex();
            return new(RenderGBufferPackage.Capture(fragment, vertex, layout), fragment.IrSha256 + layout.ContentSha256, false);
        }
        string sourceHash, key;
        using (MeasureCpu(CookCpuStage.Dependency))
        {
            vertex ??= MaterialShaderAuthoring.Vertex();
            var dependency = ResolveGBufferDependency(fragment, vertex, layout);
            sourceHash = dependency.SourceSha256; key = dependency.DependencyKey;
        }
        if (gBufferCache.TryGetValue(key, out var files))
        {
            var owned = LoadOrReuseCookPackage("gbuffer", key, files, RenderGBufferPackage.LoadFiles,
                p => p.Manifest.FragmentIrSha256 == fragment.IrSha256 && p.Manifest.VertexIrSha256 == vertex.IrSha256 &&
                    p.Manifest.LayoutSha256 == layout.ContentSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == MaterialShaderAuthoring.AbiFor(fragment));
            CacheHits++; return new(owned, key, true);
        }
        if (TryRestoredCookCache("gbuffer", key, gBufferCache, RenderGBufferPackage.LoadFiles,
            p => p.Manifest.FragmentIrSha256 == fragment.IrSha256 && p.Manifest.VertexIrSha256 == vertex.IrSha256 &&
                p.Manifest.LayoutSha256 == layout.ContentSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == MaterialShaderAuthoring.AbiFor(fragment),
            p => p.ExportFiles(), out RenderGBufferPackage? reused))
            return new(reused!, key, true);
        Capacity(); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("gbuffer", key, RenderGBufferPackage.LoadFiles,
            p => p.Manifest.FragmentIrSha256 == fragment.IrSha256 && p.Manifest.VertexIrSha256 == vertex.IrSha256 &&
                p.Manifest.LayoutSha256 == layout.ContentSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == MaterialShaderAuthoring.AbiFor(fragment),
            out RenderGBufferPackage? restored, ProductCacheFileBytes(fragment,vertex)))
        { files = ExportCookProduct(restored!, p => p.ExportFiles()); Store(gBufferCache, key, files); RetainCookPackage("gbuffer", key, restored!, files); return new(restored!, key, true); }
        string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        RenderGBufferPackage package;
        using (MeasureCpu(CookCpuStage.ColdCook))
            package = CookGBufferCore(fragment, vertex, layout, engineRoot, output, cancellation, compiler, CompilerStarted, CompilerCompleted, ReflectionEncoding,Profile);
        files = ExportCookProduct(package, p => p.ExportFiles()); Store(gBufferCache, key, files); PublishProductPersistent("gbuffer", key, files, ProductCacheFileBytes(fragment,vertex)); CookCount++; return new(package, key, false);
    }
    public static RenderGBufferPackage CookGBufferToDirectory(ShaderProgram fragment, RenderGBufferLayout layout,
        string engineRoot, string outputDirectory, ShaderProgram? vertex = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested(); vertex ??= MaterialShaderAuthoring.Vertex();
        MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        return CookGBufferCore(fragment, vertex, layout, engineRoot, outputDirectory, cancellation, VerifyCompiler(engineRoot));
    }
    private static RenderGBufferPackage CookGBufferCore(ShaderProgram fragment, ShaderProgram vertex, RenderGBufferLayout layout,
        string engineRoot, string outputDirectory, CancellationToken cancellation, string verifiedCompiler, Action? compilerStarted = null, Action<double,string,string,string>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson, ShaderCookProfile profile=ShaderCookProfile.Standard)
    {
        cancellation.ThrowIfCancellationRequested(); MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        if(RenderGrassPopulation.IsMaterial(fragment)&&!RenderGrassPopulation.IsIdentityVertex(vertex))throw new RenderContractException("GRASS_POPULATION_VERTEX");
        var (fixedSource, _) = FixedMaterialSources(engineRoot); string source = MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, fixedSource, layout);
        if (Encoding.UTF8.GetByteCount(source) > ShaderProductLimits.For(fragment,vertex)) throw new RenderContractException("GBUFFER_SOURCE_SIZE");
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
                (log, line) => { var origin = maps.FirstOrDefault(m => line >= m.GeneratedLineStart && line <= m.GeneratedLineEnd); return new("GBUFFER_COMPILER", "error", log, origin?.NodeId, origin?.Source, Hint: "Product=" + name + "; generatedLine=" + line); }, reflection, compilerStarted, compilerCompleted, reflectionEncoding,ShaderProductLimits.For(fragment,vertex),profile,
                program: stage == "vertex" ? vertex : fragment);
            products.Add(new(name, entry, stage, HashFile(binary), HashFile(reflection)));
        }
        bool grass=RenderGrassPopulation.IsMaterial(fragment);
        if(grass){Write("grass-compute.slang",RenderGrassPopulationShader.For(fragment));foreach(var (name,entry) in new[]{("grass-place","grassPlaceMain"),("grass-compact","grassCompactMain")}){
            string binary=Path.Combine(output,name+".spv"),reflection=Path.Combine(output,name+".reflection.json");
            Compile(verifiedCompiler,Path.Combine(output,"grass-compute.slang"),binary,entry,"compute",Path.Combine(output,name+".compiler.log"),cancellation,(log,line)=>new("GRASS_COMPILER","error",log),reflection,compilerStarted,compilerCompleted,reflectionEncoding,ShaderProductLimits.For(fragment,vertex),profile);
            products.Add(new(name,entry,"compute",HashFile(binary),HashFile(reflection)));
        }}
        var manifest = new RenderGBufferManifest(grass?2:1, HashFile(verifiedCompiler), MaterialShaderAuthoring.AbiFor(fragment),
            layout.ContentSha256, fragment.IrSha256, vertex.IrSha256, PostShaderPackage.Hash(Encoding.UTF8.GetBytes(RenderGrassPopulationShader.SourceIdentity(source,fragment))), products.ToArray(), "");
        manifest = manifest with { CacheKey = RenderGBufferPackage.ComputeKey(manifest) };
        Write("package.json", JsonSerializer.Serialize(manifest, GBufferPackageJson.Default.RenderGBufferManifest));
        return RenderGBufferPackage.Load(Path.Combine(output, "package.json"));
    }
}
