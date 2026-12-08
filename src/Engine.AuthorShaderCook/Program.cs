using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

// This executable is an SDK build tool, never a game dependency.
if (args.Length != 5) throw new ArgumentException("usage: game sdk new-output work profile");
string game = Path.GetFullPath(args[0]), sdk = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]), work = Path.GetFullPath(args[3]);
var profile = args[4] switch { "standard" => ShaderCookProfile.Standard, "iteration" => ShaderCookProfile.ProductParityIteration, _ => throw new ArgumentException("AUTHOR_SHADER_PROFILE") };
string root = Path.Combine(sdk, "tools", "surface-cook", "root");
string cache = Path.Combine(game, ".cache", "shader", profile == ShaderCookProfile.Standard ? "author-standard" : "author-iteration");
string? threeScene = ThreeShaderSources.Companion(Path.Combine(game, "AuthorShaders", "MaterialModule.cs.txt"));
string Hash(string path) { using var input = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant(); }
ShaderDevelopmentResult Prepare(string module, ShaderDevelopmentKind kind, ShaderDevelopmentResult? post = null)
{
    string file = Path.Combine(game, "AuthorShaders", module + ".cs.txt");
    using var service = new ShaderDevelopmentReload(file, module, root, Path.Combine(work, module), cache, kind, profile,
        threeScene);
    service.Ready.GetAwaiter().GetResult();
    var result = (post is null ? service.RequestAsync(file) : service.RequestSkeletonMaterialAsync(file, post.RequiresSkeletonScreenData, post.SkeletonDeviceBudget)).GetAwaiter().GetResult();
    if (!result.Prepared)
    {
        foreach (var d in result.Diagnostics) Console.Error.WriteLine($"{module}: {d.Code}: {d.File}:{d.Line}:{d.Column}: {d.Message}{(d.Hint is { } hint ? " Hint: " + hint : "")}");
        throw new InvalidOperationException(module + ": " + result.Code);
    }
    foreach(var d in result.Diagnostics.Where(d=>d.Code is "GLSL_POST_DOUBLE_SRGB" or "MATERIAL_SHADOW_DEPTH_LEGACY" or "SHADER_GLSL_CONTROL_EAGER" or "SHADER_GLSL_DISCARD_DEFERRED" or "THREE_GLTF_IMPORT_NOTICE"))
        Console.WriteLine($"{module}: warning {d.Code}: {d.File}:{d.Line}:{d.Column}: {d.Message}{(d.Hint is { } hint ? " Hint: " + hint : "")}");
    foreach (var (subject, control) in result.GlslControl)
    {
        string enabled = control.PreferRuntimeBranches is { } preference ? (preference ? "true" : "false") : "n/a";
        Console.WriteLine($"{module}: SHADER_GLSL_CONTROL {subject} branches={control.Branches} loops={control.Loops} eager={control.Eager} optIn={control.OptIn} enabled={enabled}");
        foreach (var site in control.EagerSites)
            Console.WriteLine($"{module}: SHADER_GLSL_CONTROL_EAGER {subject} {site.Source?.File}:{site.Source?.Line}:{site.Source?.Column} {site.Reason}");
        foreach (var site in control.LegacyDerivativeSites)
            Console.WriteLine($"{module}: SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE {subject} {site.Source?.File}:{site.Source?.Line}:{site.Source?.Column} {site.Reason}");
    }
    if (Environment.GetEnvironmentVariable("ENGINE_BUILD_TIMING") == "1")
        Console.WriteLine($"GAME_AUTHOR_SHADER_CACHE module={module} compilerStarts={result.Timing.CompilerStarts} diskHits={result.Timing.DiskHits} memoryHits={result.Timing.MemoryHits}");
    return result;
}
try
{
    if (Directory.Exists(output) || File.Exists(output)) throw new IOException("AUTHOR_SHADER_OUTPUT_EXISTS");
    using var materialSource = new FileStream(Path.Combine(game, "AuthorShaders", "MaterialModule.cs.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
    using var postSource = new FileStream(Path.Combine(game, "AuthorShaders", "PostModule.cs.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
    using var sceneSource = threeScene is null ? null : new ThreeShaderSources.SourceSet(threeScene);
    string materialHash = (sceneSource?.HashModule(materialSource, materialSource.Name) ??
        ThreeShaderSources.Hash(materialSource, null)).ToLowerInvariant();
    string postHash = (sceneSource?.HashModule(postSource, postSource.Name) ??
        ThreeShaderSources.Hash(postSource, null)).ToLowerInvariant();
    var post = Prepare("PostModule", ShaderDevelopmentKind.Color);
    var material = Prepare("MaterialModule", ShaderDevelopmentKind.Material, post);
    sceneSource?.ValidateCurrent();
    if (sceneSource is not null && (!StringComparer.OrdinalIgnoreCase.Equals(materialHash, material.SourceBytesSha256) ||
        !StringComparer.OrdinalIgnoreCase.Equals(postHash, post.SourceBytesSha256)))
        throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED: AuthorShaders changed during Cook.");
    if (post.ThreeImageInputs?.Count != material.ThreeImageInputs?.Count ||
        post.ThreeImageInputs?.Any(pair => !material.ThreeImageInputs!.TryGetValue(pair.Key, out var hash) || hash != pair.Value) == true)
        throw new InvalidOperationException("THREE_TEXTURE_SOURCE_CHANGED: retry with stable input images.");
    if (!post.MatchesThreeAddonInputs(material))
        throw new InvalidOperationException("THREE_ASSET_SOURCE_CHANGED: retry with stable glTF and HDR inputs.");
    if (material.Material is null && material.SkeletonMaterials is null || post.Color is null)
        throw new InvalidOperationException("SHADER_DEV_PREPARE_FAILED");
    void Save(string folder, Dictionary<string, byte[]> files)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in files) File.WriteAllBytes(Path.Combine(folder, file.Key), file.Value);
    }
    string? materialLibraryHash = null;
    if (material.SkeletonMaterials is { } programs)
    {
        var plan = post.SkeletonTargets ?? AuthorShaderComposition.BuildPlan(post.Color, null, null);
        var library = AuthorShaderComposition.BuildNamedMaterialLibrary(programs, plan);
        materialLibraryHash = AuthorShaderMaterialProduct.Save(output, library);
    }
    else Save(Path.Combine(output, "material"), material.Material!.ExportFiles());
    Save(Path.Combine(output, "post"), post.Color.ExportFiles());
    if (post.SkeletonDeferredDefault is { } deferredDefault)
        Save(Path.Combine(output, "deferred-default"), deferredDefault.ExportFiles());
    string? targetsHash = post.SkeletonTargets is { } targets ? AuthorShaderTargetProduct.Save(output, targets, post.Color) : null;
    string? threeAssetsHash = post.ThreeAssets?.Save(output);
    string sdkHash = Hash(Path.Combine(sdk, "binary-sdk.json"));
    File.WriteAllText(Path.Combine(work, "AuthorShaderIdentity.g.cs"),
        $"internal static class AuthorShaderIdentity {{ internal static readonly bool Compiled = true; internal const string Material = \"{materialHash}\", Post = \"{postHash}\", Sdk = \"{sdkHash}\"; }}");
    using var stream = File.Create(Path.Combine(output, "author-shaders.json"));
    using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
    json.WriteStartObject(); json.WriteNumber("schemaVersion", materialLibraryHash is null ? 1 : 2); json.WriteString("profile", args[4]);
    json.WriteString("materialSourceSha256", materialHash); json.WriteString("postSourceSha256", postHash);
    if (materialLibraryHash is null) json.WriteString("materialKey", material.Material!.Manifest.CacheKey);
    else json.WriteString("materialLibrarySha256", materialLibraryHash);
    json.WriteString("postKey", post.Color.Manifest.CacheKey);
    json.WriteString("sdkSha256", sdkHash);
    if (targetsHash is not null) json.WriteString("targetPlanSha256", targetsHash);
    if (threeAssetsHash is not null)
    {
        json.WriteString("threeAssetsSha256", threeAssetsHash);
        json.WriteStartArray("threeAddonInputs");
        foreach (string path in post.ThreeAssets!.SourcePaths.Order(StringComparer.Ordinal)) json.WriteStringValue(path);
        json.WriteEndArray();
    }
    if (post.ThreeImageInputs is { Count: > 0 } images)
    {
        json.WriteStartArray("threeImageInputs");
        foreach (var image in images.Keys.Order(StringComparer.Ordinal)) json.WriteStringValue(image);
        json.WriteEndArray();
    }
    if (post.SkeletonDeferredDefault is { } defaultPackage)
        json.WriteString("deferredDefaultKey", defaultPackage.Manifest.CacheKey);
    json.WriteEndObject();
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    if (error is Engine.Rendering.RenderContractException { Hint: { } hint }) Console.Error.WriteLine("Hint: " + hint);
    Environment.ExitCode = 1;
}
