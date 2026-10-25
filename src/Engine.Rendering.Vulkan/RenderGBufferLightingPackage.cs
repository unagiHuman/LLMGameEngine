using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGBufferLightingManifest(int SchemaVersion, string CompilerSha256, string BindingAbi,
    string LayoutSha256, string ProgramIrSha256, string SourceSha256, MaterialShaderProduct[] Products, string CacheKey);

/// <summary>Owned same-view Compute lighting product. Runtime restoration validates declarations, packing, regenerated source and Reflection without a compiler.</summary>
public sealed class RenderGBufferLightingPackage
{
    private readonly RenderGBufferLightingManifest manifest;
    private readonly SpirvAsset asset;
    private readonly Dictionary<string, byte[]> ownedFiles;
    internal (long Bytes,int Largest,int Count) ProductSize=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):(ownedFiles.Values.Sum(v=>(long)v.Length),ownedFiles.Values.Max(v=>v.Length),ownedFiles.Count);
    public string PackagePath { get; }
    public RenderGBufferLayout Layout { get; }
    public ShaderProgram Program { get; }
    public string Reflection { get; }
    public RenderGBufferLightingManifest Manifest => manifest with { Products = manifest.Products.ToArray() };
    public ShaderSourceMapEntry[] SourceMap => GBufferLightingShaderAuthoring.Generate(Program).SourceMap;
    public Dictionary<string, byte[]> ExportFiles() => DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):ownedFiles.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    internal bool DeclarationOnly { get; private init; }
    internal SpirvAsset Asset(string name = "lighting") => DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_GPU_PRODUCT"):name == "lighting" ? asset : throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_PRODUCT");
    internal static RenderGBufferLightingPackage Capture(ShaderProgram program,RenderGBufferLayout layout)
    {
        GBufferLightingShaderAuthoring.Validate(program,layout);
        return new("<uncooked-declaration>",new(0,"",GBufferLightingShaderAuthoring.AbiFor(program),layout.ContentSha256,program.IrSha256,"",[],program.IrSha256+layout.ContentSha256),layout,program,null!,new(),"") {DeclarationOnly=true};
    }
    private RenderGBufferLightingPackage(string path, RenderGBufferLightingManifest manifest, RenderGBufferLayout layout, ShaderProgram program, SpirvAsset asset, Dictionary<string, byte[]> files, string reflection)
    { PackagePath = path; this.manifest = manifest; Layout = layout; Program = program; this.asset = asset; ownedFiles = files; Reflection = reflection; }
    public static RenderGBufferLightingPackage Load(string path)
    {
        try { return LoadCore(path, null); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException) { throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SCHEMA"); }
    }
    public static RenderGBufferLightingPackage LoadFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        try { return LoadCore("portable-gbuffer-lighting/package.json", files); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException) { throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SCHEMA"); }
    }
    private static RenderGBufferLightingPackage LoadCore(string path, IReadOnlyDictionary<string, byte[]>? files)
    {
        path = Path.GetFullPath(path); string folder = Path.GetDirectoryName(path)!; if (Path.GetFileName(path) != "package.json") throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_FILE");
        var owned = new Dictionary<string, byte[]>(StringComparer.Ordinal);int productLimit=1048576;
        byte[] Read(string name, int maximum = 1048576)
        {
            byte[] value;
            if (files is null) { var file = new FileInfo(Path.Combine(folder, name)); if (!file.Exists || file.Length is <= 0 || file.Length > maximum) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SIZE"); value = ShaderProductLimits.Read(file.FullName,maximum); }
            else value = files.TryGetValue(name, out var supplied) && supplied is not null && supplied.Length<=maximum ? supplied.ToArray() : throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_FILE");
            if (value.Length is <= 0 || value.Length > maximum) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SIZE"); owned.Add(name, value); return value;
        }
        byte[] manifestBytes = Read("package.json", 65536);
        using (var document = JsonDocument.Parse(manifestBytes, new() { MaxDepth = 5 }))
        {
            var root = document.RootElement; Fields(root, "schemaVersion", "compilerSha256", "bindingAbi", "layoutSha256", "programIrSha256", "sourceSha256", "products", "cacheKey");
            var products = root.GetProperty("products"); if (products.ValueKind != JsonValueKind.Array || products.GetArrayLength() != 1) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_CONTRACT");
            Fields(products[0], "name", "entry", "stage", "binarySha256", "reflectionSha256");
        }
        var m = JsonSerializer.Deserialize(manifestBytes, GBufferLightingPackageJson.Default.RenderGBufferLightingManifest) ?? throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SCHEMA");
        if (m.SchemaVersion != 1 || m.CompilerSha256 != PostShaderPackage.CompilerBinarySha256 || m.BindingAbi is not(GBufferLightingShaderAuthoring.BindingAbi or GBufferLightingShaderAuthoring.CascadeBindingAbi) || m.Products is not { Length: 1 }) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_CONTRACT");
        if (new[] { m.LayoutSha256, m.ProgramIrSha256, m.SourceSha256, m.CacheKey }.Any(h => !RenderMath.Hash(h)) || m.Products.Any(p => p is null || !RenderMath.Hash(p.BinarySha256) || !RenderMath.Hash(p.ReflectionSha256))) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_HASH");
        byte[] layoutBytes = Read("layout.json", 65536), programBytes = Read("program.ir.json",ShaderProductLimits.MaximumIrBytes);
        var layout = RenderGBufferLayout.ParseJson(Encoding.UTF8.GetString(layoutBytes)); if(PostShaderPackage.Hash(programBytes)!=m.ProgramIrSha256)throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_HASH");var program = ShaderProgram.ParseJson(Encoding.UTF8.GetString(programBytes));
        productLimit=ShaderProductLimits.For(program);ShaderProductLimits.Check(programBytes.Length,program);byte[] source=Read("lighting.slang");
        GBufferLightingShaderAuthoring.Validate(program, layout);
        if(m.BindingAbi!=GBufferLightingShaderAuthoring.AbiFor(program))throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_CONTRACT");
        if (layout.ContentSha256 != m.LayoutSha256 || layout.CanonicalJson != Encoding.UTF8.GetString(layoutBytes) || program.IrSha256 != m.ProgramIrSha256 || program.CanonicalJson != Encoding.UTF8.GetString(programBytes) || PostShaderPackage.Hash(programBytes) != m.ProgramIrSha256 || PostShaderPackage.Hash(source) != m.SourceSha256 || ComputeKey(m) != m.CacheKey) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_HASH");
        var generated = GBufferLightingShaderAuthoring.Generate(program); if (GBufferLightingShaderAuthoring.Wrap(program, layout, generated) != Encoding.UTF8.GetString(source)) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SOURCE");
        var product = m.Products[0]; if (product.Name != "lighting" || product.Entry != GBufferLightingShaderAuthoring.EntryPoint || product.Stage != "compute") throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_CONTRACT");
        byte[] binary = Read("lighting.spv"), reflection = Read("lighting.reflection.json"); if (PostShaderPackage.Hash(binary) != product.BinarySha256 || PostShaderPackage.Hash(reflection) != product.ReflectionSha256) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_HASH");
        string reflectionText = Encoding.UTF8.GetString(reflection); GBufferLightingShaderAuthoring.ValidateReflection(reflectionText, program, layout);
        var asset = SpirvAsset.Decode(binary, 5, path,productLimit);
        if (files is not null && (files.Count != owned.Count || files.Keys.Any(k => !owned.ContainsKey(k)))) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_FILE");
        return new(path, m, layout, program, asset, owned, reflectionText);
    }
    public static string ComputeKey(RenderGBufferLightingManifest manifest) => PostShaderPackage.Hash(Encoding.UTF8.GetBytes(string.Join('\n',
        "gbuffer-lighting-package-v1-O2", manifest.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), manifest.CompilerSha256,
        manifest.BindingAbi, manifest.LayoutSha256, manifest.ProgramIrSha256, manifest.SourceSha256,
        string.Join('\n', manifest.Products.Select(p => p.Name + ":" + p.Entry + ":" + p.Stage + ":" + p.BinarySha256 + ":" + p.ReflectionSha256)))));
    private static void Fields(JsonElement value, params string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SCHEMA"); var names = value.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Length != expected.Length || names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Any(n => !expected.Contains(n, StringComparer.Ordinal))) throw new RenderContractException("GBUFFER_LIGHTING_PACKAGE_SCHEMA");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RenderGBufferLightingManifest))]
public partial class GBufferLightingPackageJson : JsonSerializerContext;
