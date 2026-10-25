using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGBufferManifest(int SchemaVersion, string CompilerSha256, string BindingAbi,
    string LayoutSha256, string FragmentIrSha256, string VertexIrSha256, string SourceSha256,
    MaterialShaderProduct[] Products, string CacheKey);

/// <summary>Owned lighting-free Raster products. Restore validates IR, layout, source and reflection without a runtime compiler.</summary>
public sealed class RenderGBufferPackage
{
    private readonly RenderGBufferManifest manifest;
    private readonly Dictionary<string, SpirvAsset> assets;
    private readonly Dictionary<string, byte[]> ownedFiles;
    internal (long Bytes,int Largest,int Count) ProductSize=>DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):(ownedFiles.Values.Sum(v=>(long)v.Length),ownedFiles.Values.Max(v=>v.Length),ownedFiles.Count);
    public string PackagePath { get; }
    public RenderGBufferLayout Layout { get; }
    public ShaderProgram Fragment { get; }
    public ShaderProgram Vertex { get; }
    public string Reflection { get; }
    public RenderGBufferManifest Manifest => manifest with { Products = manifest.Products.ToArray() };
    public MaterialSourceMapEntry[] SourceMap => MaterialShaderAuthoring.SourceMap(Fragment, Vertex);
    public Dictionary<string, byte[]> ExportFiles() => DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_PUBLISHABLE"):ownedFiles.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    internal bool DeclarationOnly { get; private init; }
    internal SpirvAsset Asset(string name) => DeclarationOnly?throw new RenderContractException("AUTHORING_DECLARATION_NOT_GPU_PRODUCT"):assets[name];
    internal static RenderGBufferPackage Capture(ShaderProgram fragment,ShaderProgram vertex,RenderGBufferLayout layout)
    {
        MaterialShaderAuthoring.ValidateGBuffer(fragment,vertex,layout);
        return new("<uncooked-declaration>",new(0,"",MaterialShaderAuthoring.AbiFor(fragment),layout.ContentSha256,fragment.IrSha256,vertex.IrSha256,"",[],fragment.IrSha256+layout.ContentSha256),layout,fragment,vertex,new(),new(),"") {DeclarationOnly=true};
    }
    private RenderGBufferPackage(string path, RenderGBufferManifest manifest, RenderGBufferLayout layout,
        ShaderProgram fragment, ShaderProgram vertex, Dictionary<string, SpirvAsset> assets, Dictionary<string, byte[]> files, string reflection)
    { PackagePath = path; this.manifest = manifest; Layout = layout; Fragment = fragment; Vertex = vertex; this.assets = assets; ownedFiles = files; Reflection = reflection; }
    public static RenderGBufferPackage Load(string path)
    {
        try { return LoadCore(path, null); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("GBUFFER_PACKAGE_SCHEMA"); }
    }
    public static RenderGBufferPackage LoadFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        try { return LoadCore("portable-gbuffer/package.json", files); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("GBUFFER_PACKAGE_SCHEMA"); }
    }
    private static RenderGBufferPackage LoadCore(string path, IReadOnlyDictionary<string, byte[]>? files)
    {
        path = Path.GetFullPath(path); string folder = Path.GetDirectoryName(path)!;
        if (Path.GetFileName(path) != "package.json") throw new RenderContractException("GBUFFER_PACKAGE_FILE");
        var owned = new Dictionary<string, byte[]>(StringComparer.Ordinal);int productLimit=1048576;
        byte[] ReadOwned(string name, int maximum = 1048576)
        {
            byte[] value;
            if (files is null)
            { var file = new FileInfo(Path.Combine(folder, name)); if (!file.Exists || file.Length is <= 0 || file.Length > maximum) throw new RenderContractException("GBUFFER_PACKAGE_SIZE"); value = ShaderProductLimits.Read(file.FullName,maximum); }
            else value = files.TryGetValue(name, out var supplied) && supplied is not null && supplied.Length<=maximum ? supplied.ToArray() : throw new RenderContractException("GBUFFER_PACKAGE_FILE");
            if (value.Length is <= 0 || value.Length > maximum) throw new RenderContractException("GBUFFER_PACKAGE_SIZE");
            owned.Add(name, value); return value;
        }
        byte[] manifestBytes = ReadOwned("package.json", 65536);
        using (var document = JsonDocument.Parse(manifestBytes, new() { MaxDepth = 5 }))
        {
            var root = document.RootElement;
            Fields(root, "schemaVersion", "compilerSha256", "bindingAbi", "layoutSha256", "fragmentIrSha256", "vertexIrSha256", "sourceSha256", "products", "cacheKey");
            var products = root.GetProperty("products");
            if (products.ValueKind != JsonValueKind.Array || products.GetArrayLength() is not(2 or 4)) throw new RenderContractException("GBUFFER_PACKAGE_CONTRACT");
            foreach (var p in products.EnumerateArray()) Fields(p, "name", "entry", "stage", "binarySha256", "reflectionSha256");
        }
        var m = JsonSerializer.Deserialize(manifestBytes, GBufferPackageJson.Default.RenderGBufferManifest) ?? throw new RenderContractException("GBUFFER_PACKAGE_SCHEMA");
        if (m.SchemaVersion is not(1 or 2) || m.CompilerSha256 != PostShaderPackage.CompilerBinarySha256 || m.Products.Length != (m.SchemaVersion==2?4:2)) throw new RenderContractException("GBUFFER_PACKAGE_CONTRACT");
        if (new[] { m.LayoutSha256, m.FragmentIrSha256, m.VertexIrSha256, m.SourceSha256, m.CacheKey }.Any(h => !RenderMath.Hash(h)) || m.Products.Any(p => p is null || !RenderMath.Hash(p.BinarySha256) || !RenderMath.Hash(p.ReflectionSha256))) throw new RenderContractException("GBUFFER_PACKAGE_HASH");
        byte[] layoutBytes = ReadOwned("layout.json",65536), fragmentBytes = ReadOwned("fragment.ir.json",ShaderProductLimits.MaximumIrBytes), vertexBytes = ReadOwned("vertex.ir.json",ShaderProductLimits.MaximumIrBytes);
        var layout = RenderGBufferLayout.ParseJson(Encoding.UTF8.GetString(layoutBytes));
        if(PostShaderPackage.Hash(fragmentBytes)!=m.FragmentIrSha256||PostShaderPackage.Hash(vertexBytes)!=m.VertexIrSha256)throw new RenderContractException("GBUFFER_PACKAGE_HASH");
        var fragment = ShaderProgram.ParseJson(Encoding.UTF8.GetString(fragmentBytes)); var vertex = ShaderProgram.ParseJson(Encoding.UTF8.GetString(vertexBytes));
        productLimit=ShaderProductLimits.For(fragment,vertex);ShaderProductLimits.Check(fragmentBytes.Length,fragment);ShaderProductLimits.Check(vertexBytes.Length,vertex);
        byte[] source=ReadOwned("gbuffer.slang"),fixedSource=ReadOwned("fixed-forward.slang");
        MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
        if(RenderGrassPopulation.IsMaterial(fragment)&&!RenderGrassPopulation.IsIdentityVertex(vertex))throw new RenderContractException("GRASS_POPULATION_VERTEX");
        if(RenderGrassPopulation.IsMaterial(fragment)&&!RenderGrassPopulation.IsIdentityVertex(vertex))throw new RenderContractException("GRASS_POPULATION_VERTEX");
        if (layout.ContentSha256 != m.LayoutSha256 || layout.CanonicalJson != Encoding.UTF8.GetString(layoutBytes) || fragment.IrSha256 != m.FragmentIrSha256 || vertex.IrSha256 != m.VertexIrSha256 || PostShaderPackage.Hash(fragmentBytes) != m.FragmentIrSha256 || PostShaderPackage.Hash(vertexBytes) != m.VertexIrSha256 || PostShaderPackage.Hash(Encoding.UTF8.GetBytes(RenderGrassPopulationShader.SourceIdentity(Encoding.UTF8.GetString(source),fragment))) != m.SourceSha256 || PostShaderPackage.Hash(fixedSource) != ForwardReloadPayload.OriginalSourceSha256 || ComputeKey(m) != m.CacheKey) throw new RenderContractException("GBUFFER_PACKAGE_HASH");
        if (m.BindingAbi != MaterialShaderAuthoring.AbiFor(fragment)) throw new RenderContractException("GBUFFER_PACKAGE_CONTRACT");
        if (MaterialShaderAuthoring.WrapGBuffer(fragment, vertex, Encoding.UTF8.GetString(fixedSource), layout) != Encoding.UTF8.GetString(source)) throw new RenderContractException("GBUFFER_PACKAGE_SOURCE");
        var assets = new Dictionary<string, SpirvAsset>(StringComparer.Ordinal); string reflection = "";
        var expected = new[] { ("vertex", "vertexMain", "vertex", 0u), ("gbuffer", MaterialShaderAuthoring.GBufferFragmentEntry, "fragment", 4u) };
        if(m.SchemaVersion==2){if(!RenderGrassPopulation.IsMaterial(fragment)||Encoding.UTF8.GetString(ReadOwned("grass-compute.slang"))!=RenderGrassPopulationShader.For(fragment))throw new RenderContractException("GBUFFER_PACKAGE_SOURCE");expected=[..expected,("grass-place","grassPlaceMain","compute",5u),("grass-compact","grassCompactMain","compute",5u)];}
        else if(RenderGrassPopulation.IsMaterial(fragment))throw new RenderContractException("GBUFFER_PACKAGE_CONTRACT");
        for (int i = 0; i < expected.Length; i++)
        {
            var (name, entry, stage, execution) = expected[i]; var p = m.Products[i];
            if (p.Name != name || p.Entry != entry || p.Stage != stage) throw new RenderContractException("GBUFFER_PACKAGE_CONTRACT");
            byte[] binary = ReadOwned(name + ".spv"), layoutReflection = ReadOwned(name + ".reflection.json");
            if (PostShaderPackage.Hash(binary) != p.BinarySha256 || PostShaderPackage.Hash(layoutReflection) != p.ReflectionSha256) throw new RenderContractException("GBUFFER_PACKAGE_HASH");
            string text = Encoding.UTF8.GetString(layoutReflection);
            if(stage=="compute"){
                using var reflected=JsonDocument.Parse(text);var reflectedEntries=reflected.RootElement.GetProperty("entryPoints");
                if(reflectedEntries.GetArrayLength()!=1||reflectedEntries[0].GetProperty("name").GetString()!=p.Entry||reflectedEntries[0].GetProperty("stage").GetString()!="compute")throw new RenderContractException("GRASS_COMPUTE_REFLECTION");
            }else MaterialShaderAuthoring.ValidateGBufferReflection(text, fragment, layout, stage);
            assets.Add(name, SpirvAsset.Decode(binary, execution, path,productLimit)); if (name == "gbuffer") reflection = text;
        }
        if (files is not null && (files.Count != owned.Count || files.Keys.Any(k => !owned.ContainsKey(k)))) throw new RenderContractException("GBUFFER_PACKAGE_FILE");
        return new(path, m, layout, fragment, vertex, assets, owned, reflection);
    }
    public static string ComputeKey(RenderGBufferManifest manifest) => PostShaderPackage.Hash(Encoding.UTF8.GetBytes(string.Join('\n',
        "gbuffer-package-v1-O2", manifest.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), manifest.CompilerSha256,
        manifest.BindingAbi, manifest.LayoutSha256, manifest.FragmentIrSha256, manifest.VertexIrSha256, manifest.SourceSha256,
        string.Join('\n', manifest.Products.Select(p => p.Name + ":" + p.Entry + ":" + p.Stage + ":" + p.BinarySha256 + ":" + p.ReflectionSha256)))));
    private static void Fields(JsonElement value, params string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new RenderContractException("GBUFFER_PACKAGE_SCHEMA");
        var names = value.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Length != expected.Length || names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Any(n => !expected.Contains(n, StringComparer.Ordinal))) throw new RenderContractException("GBUFFER_PACKAGE_SCHEMA");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RenderGBufferManifest))]
public partial class GBufferPackageJson : JsonSerializerContext;
