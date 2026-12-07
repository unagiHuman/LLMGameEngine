using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Engine-only receipt for a package which already passed ordinary portable byte,
/// source, IR, reflection and SPIR-V validation. No authoring module or callback is retained.</summary>
internal sealed class ShaderCookValidatedPackageReceipt
{
    private readonly object product;
    internal string Family { get; }
    internal string DependencyKey { get; }
    internal long PayloadBytes { get; }
    private readonly string packagePath;

    private ShaderCookValidatedPackageReceipt(string family, string key, object product, string path, long payload)
    { Family = family; DependencyKey = key; this.product = product; packagePath = path; PayloadBytes = payload; }

    internal static ShaderCookValidatedPackageReceipt? Create<T>(string family, string key, T value,
        IReadOnlyDictionary<string, byte[]> files) where T : class
    {
        // Only these exact sealed engine types may be retained. Cold products have their original
        // filesystem provenance; only LoadFiles' portable instances can replace a later hit.
        string path; long textBytes;
        switch (family, value)
        {
            case ("post", PostShaderPackage p):
                path = p.PackagePath; textBytes = Text(p.Program.CanonicalJson); break;
            case ("material", MaterialShaderPackage p):
                path = p.PackagePath; textBytes = Text(p.Fragment.CanonicalJson) + Text(p.Vertex.CanonicalJson) + Text(p.Reflection); break;
            case ("gbuffer", RenderGBufferPackage p):
                path = p.PackagePath; textBytes = Text(p.Fragment.CanonicalJson) + Text(p.Vertex.CanonicalJson)
                    + Text(p.Reflection) + Text(p.Layout.CanonicalJson); break;
            case ("gbuffer-lighting", RenderGBufferLightingPackage p):
                path = p.PackagePath; textBytes = Text(p.Program.CanonicalJson) + Text(p.Reflection) + Text(p.Layout.CanonicalJson); break;
            default: return null;
        }
        if (path != PortablePath(family)) return null;
        // This is a logical retained-payload bound, not a managed heap estimate. It accounts for
        // the package's owned file copy, decoded SPIR-V words and retained canonical/reflection
        // text. Node/object/dictionary/string overhead is intentionally not claimed as measured.
        long payload = files.Values.Sum(bytes => (long)bytes.Length)
            + files.Where(p => p.Key.EndsWith(".spv", StringComparison.Ordinal)).Sum(p => (long)p.Value.Length) + textBytes;
        return new(family, key, value, path, payload);
    }

    internal bool TryGet<T>(string family, string key, out T? value) where T : class
    {
        value = null;
        if (Family != family || DependencyKey != key || packagePath != PortablePath(family)
            || product is not T typed || typeof(T) != TypeFor(family)) return false;
        value = typed; return true;
    }
    private static long Text(string value) => (long)value.Length * sizeof(char);
    private static string PortablePath(string family) => Path.GetFullPath(family switch
    {
        "post" => "portable-post/package.json", "material" => "portable-material/package.json",
        "gbuffer" => "portable-gbuffer/package.json", "gbuffer-lighting" => "portable-gbuffer-lighting/package.json",
        _ => throw new RenderContractException("AUTHORING_COOK_CACHE_FAMILY")
    });
    private static Type TypeFor(string family) => family switch
    {
        "post" => typeof(PostShaderPackage), "material" => typeof(MaterialShaderPackage),
        "gbuffer" => typeof(RenderGBufferPackage), "gbuffer-lighting" => typeof(RenderGBufferLightingPackage),
        _ => throw new RenderContractException("AUTHORING_COOK_CACHE_FAMILY")
    };
}

public sealed partial class ShaderDevelopmentCooker
{
    // Bound the receipt payload separately using the file cache's entry and byte limits.
    // Exceeding this additional logical bound falls back to ordinary owned byte validation.
    private readonly Dictionary<string, ShaderCookValidatedPackageReceipt> validatedCookPackages = new(StringComparer.Ordinal);
    private long validatedCookPackageBytes;
    private long validatedCookPackageBudgetFallbacks;
    private static string ReceiptKey(string family, string key) => family + ":" + key;

    private void RetainCookPackage<T>(string family, string key, T product,
        IReadOnlyDictionary<string, byte[]> files) where T : class
    {
        var receipt = ShaderCookValidatedPackageReceipt.Create(family, key, product, files);
        if (receipt is null) return;
        string id = ReceiptKey(family, key);
        long previous = validatedCookPackages.TryGetValue(id, out var old) ? old.PayloadBytes : 0;
        if ((!validatedCookPackages.ContainsKey(id) && validatedCookPackages.Count >= CacheBudget.MemoryEntries)
            || validatedCookPackageBytes - previous + receipt.PayloadBytes > CacheBudget.MemoryBytes)
        { validatedCookPackageBudgetFallbacks++; return; }
        validatedCookPackages[id] = receipt;
        validatedCookPackageBytes += receipt.PayloadBytes - previous;
    }

    private T LoadOrReuseCookPackage<T>(string family, string key, IReadOnlyDictionary<string, byte[]> files,
        Func<IReadOnlyDictionary<string, byte[]>, T> load, Func<T, bool> matchesRequest) where T : class
    {
        if (validatedCookPackages.TryGetValue(ReceiptKey(family, key), out var receipt)
            && receipt.TryGet(family, key, out T? reused))
        {
            using var measurement = MeasureCpu(CookCpuStage.MemoryReuse);
            if (!matchesRequest(reused!)) throw new RenderContractException("AUTHORING_COOK_CACHE_DEPENDENCY");
            return reused!;
        }
        var product = LoadCookPackage(files, load);
        if (!matchesRequest(product)) throw new RenderContractException("AUTHORING_COOK_CACHE_DEPENDENCY");
        RetainCookPackage(family, key, product, files); return product;
    }
}
