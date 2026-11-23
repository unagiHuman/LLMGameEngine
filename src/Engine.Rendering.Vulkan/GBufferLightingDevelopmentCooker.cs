using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGBufferLightingCookProduct(RenderGBufferLightingPackage Package, string DependencyKey, bool CacheHit);

public sealed partial class ShaderDevelopmentCooker
{
    private readonly Dictionary<string, Dictionary<string, byte[]>> gBufferLightingCache = new(StringComparer.Ordinal);
    public RenderGBufferLightingCookProduct CookGBufferLighting(RenderGBufferLightingDefinition definition, CancellationToken cancellation = default)
        => CookGBufferLighting(definition.Program, definition.Layout, cancellation);
    public RenderGBufferLightingCookProduct CookGBufferLighting(ShaderProgram program, RenderGBufferLayout layout, CancellationToken cancellation = default)
    {
        Own(); cancellation.ThrowIfCancellationRequested();
        if (declarationOnly)
            return new(RenderGBufferLightingPackage.Capture(program, layout), program.IrSha256 + layout.ContentSha256, false);
        string sourceHash, key;
        using (MeasureCpu(CookCpuStage.Dependency))
        {
            var dependency = ResolveLightingDependency(program, layout);
            sourceHash = dependency.SourceSha256; key = dependency.DependencyKey;
        }
        if (gBufferLightingCache.TryGetValue(key, out var files))
        {
            var owned = LoadOrReuseCookPackage("gbuffer-lighting", key, files, RenderGBufferLightingPackage.LoadFiles,
                p => p.Manifest.ProgramIrSha256 == program.IrSha256 && p.Manifest.LayoutSha256 == layout.ContentSha256 &&
                    p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == GBufferLightingShaderAuthoring.AbiFor(program));
            CacheHits++; return new(owned, key, true);
        }
        if (TryRestoredCookCache("gbuffer-lighting", key, gBufferLightingCache, RenderGBufferLightingPackage.LoadFiles,
            p => p.Manifest.ProgramIrSha256 == program.IrSha256 && p.Manifest.LayoutSha256 == layout.ContentSha256 &&
                p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == GBufferLightingShaderAuthoring.AbiFor(program),
            p => p.ExportFiles(), out RenderGBufferLightingPackage? reused))
            return new(reused!, key, true);
        Capacity(); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("gbuffer-lighting", key, RenderGBufferLightingPackage.LoadFiles,
            p => p.Manifest.ProgramIrSha256 == program.IrSha256 && p.Manifest.LayoutSha256 == layout.ContentSha256 &&
                p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == GBufferLightingShaderAuthoring.AbiFor(program),
            out RenderGBufferLightingPackage? restored, ProductCacheFileBytes(program)))
        { files = ExportCookProduct(restored!, p => p.ExportFiles()); Store(gBufferLightingCache, key, files); RetainCookPackage("gbuffer-lighting", key, restored!, files); return new(restored!, key, true); }
        string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        RenderGBufferLightingPackage package;
        using (MeasureCpu(CookCpuStage.ColdCook))
            package = CookGBufferLightingCore(program, layout, output, cancellation, compiler, CompilerStarted, CompilerCompleted, ReflectionEncoding,Profile);
        files = ExportCookProduct(package, p => p.ExportFiles()); Store(gBufferLightingCache, key, files); PublishProductPersistent("gbuffer-lighting", key, files, ProductCacheFileBytes(program)); CookCount++; return new(package, key, false);
    }
    public static RenderGBufferLightingPackage CookGBufferLightingToDirectory(ShaderProgram program, RenderGBufferLayout layout, string engineRoot, string outputDirectory, CancellationToken cancellation = default)
    { cancellation.ThrowIfCancellationRequested(); return CookGBufferLightingCore(program, layout, outputDirectory, cancellation, VerifyCompiler(engineRoot)); }
    private static RenderGBufferLightingPackage CookGBufferLightingCore(ShaderProgram program, RenderGBufferLayout layout, string outputDirectory, CancellationToken cancellation, string compiler, Action? compilerStarted = null, Action<double,string,string,string>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson, ShaderCookProfile profile=ShaderCookProfile.Standard)
    {
        cancellation.ThrowIfCancellationRequested(); var generated = GBufferLightingShaderAuthoring.Generate(program); Require(generated);
        string source = GBufferLightingShaderAuthoring.Wrap(program, layout, generated), output = Path.GetFullPath(outputDirectory); Destination(output, "lighting.spv");
        ShaderProductLimits.Check(Encoding.UTF8.GetByteCount(source),program);
        void Write(string name, string text) => File.WriteAllText(Path.Combine(output, name), text, new UTF8Encoding(false));
        Write("program.ir.json", program.CanonicalJson); Write("layout.json", layout.CanonicalJson); Write("lighting.slang", source);
        string binary = Path.Combine(output, "lighting.spv"), reflection = Path.Combine(output, "lighting.reflection.json");
        Compile(compiler, Path.Combine(output, "lighting.slang"), binary, GBufferLightingShaderAuthoring.EntryPoint, "compute", Path.Combine(output, "compiler.log"), cancellation,
            (log, line) => generated.CompilerDiagnostic(log, line), reflection, compilerStarted, compilerCompleted, reflectionEncoding,ShaderProductLimits.For(program),profile, program: program);
        var products = new[] { new MaterialShaderProduct("lighting", GBufferLightingShaderAuthoring.EntryPoint, "compute", HashFile(binary), HashFile(reflection)) };
        var manifest = new RenderGBufferLightingManifest(1, HashFile(compiler), GBufferLightingShaderAuthoring.AbiFor(program), layout.ContentSha256, program.IrSha256, PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source)), products, "");
        manifest = manifest with { CacheKey = RenderGBufferLightingPackage.ComputeKey(manifest) }; Write("package.json", JsonSerializer.Serialize(manifest, GBufferLightingPackageJson.Default.RenderGBufferLightingManifest));
        return RenderGBufferLightingPackage.Load(Path.Combine(output, "package.json"));
    }
}
