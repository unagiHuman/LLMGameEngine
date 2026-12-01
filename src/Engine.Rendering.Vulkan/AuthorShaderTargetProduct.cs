using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Portable cooked dependencies of the optional skeleton PostModule target declaration.</summary>
public static class AuthorShaderTargetProduct
{
    private const string PlanName = "target-plan.json";
    private const int MaximumPlanFileBytes = 1048576; // The existing ColorPipelineJson and texture-part bounds.
    private const string TexturePrefix = "targets/textures/";
    private const string TextureSuffix = ".ftx";
    private const string CubePrefix = "targets/cubes/";

    public static string Save(string authorDirectory, ColorPipelinePlan plan, PostShaderPackage post)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var packages = new Dictionary<string, PostShaderPackage>(StringComparer.Ordinal);
        string PackageReference(PostShaderPackage shader)
        {
            if (shader.Manifest.CacheKey == post.Manifest.CacheKey) return "post";
            string key = shader.Manifest.CacheKey;
            if (packages.TryAdd(key, shader))
                foreach (var file in shader.ExportFiles()) files.Add($"targets/{key}/{file.Key}", file.Value);
            return key;
        }
        string TextureReference(ColorSampleBinding sample)
        {
            if (sample.CubeAsset is { } cube) return CubeReference(cube);
            if (sample.Asset is not { } asset) throw UnsupportedSample();
            string reference = TexturePrefix + asset.ContentSha256 + TextureSuffix;
            if (!files.ContainsKey(reference)) files.Add(reference, ForwardTexturePayload.Encode(asset));
            return reference;
        }
        string CubeReference(TextureCubeAsset cube)
        {
            string reference = CubePrefix + cube.ContentSha256 + ".cube";
            if (!files.ContainsKey(reference)) files.Add(reference, CubePayload.Encode(cube));
            return reference;
        }
        string DeferredReference(string kind, string key, Func<Dictionary<string, byte[]>> export)
        {
            string folder = $"targets/{kind}/{key}/";
            string reference = folder + "package.json";
            if (!files.ContainsKey(reference))
                foreach (var file in export()) files.Add(folder + file.Key, file.Value);
            return key;
        }
        var planBytes = Encoding.UTF8.GetBytes(ColorPipelineJson.Write(plan, PackageReference, TextureReference,
            deferredWriter: deferred => RenderDeferredPipelineJson.Write(deferred,
                geometry => DeferredReference("geometry", geometry.Manifest.CacheKey, geometry.ExportFiles),
                lighting => DeferredReference("lighting", lighting.Manifest.CacheKey, lighting.ExportFiles), CubeReference),
            dataTextureReferences: DevelopmentPipelinePackage.DataTextureWriter(files, plan)));
        files.Add(PlanName, planBytes);
        foreach (var file in files)
        {
            string path = Path.Combine(authorDirectory, file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var output = new FileStream(path, FileMode.CreateNew);
            output.Write(file.Value);
        }
        return Hash(planBytes);
    }

    public static ColorPipelinePlan Load(string authorDirectory, string expectedSha256, PostShaderPackage post)
    {
        byte[] bytes = ReadBounded(PlanName, "COLOR_PLAN_JSON_SIZE");
        if (Hash(bytes) != expectedSha256) throw new RenderContractException("SKELETON_TARGET_PLAN_HASH");
        PostShaderPackage Resolve(string reference)
        {
            if (reference == "post") return post;
            RequireKey(reference);
            var package = PostShaderPackage.Load(Path.Combine(authorDirectory, "targets", reference, "package.json"));
            if (package.Manifest.CacheKey != reference) throw new RenderContractException("SKELETON_TARGET_PACKAGE_HASH");
            return package;
        }
        var textures = new Dictionary<string, ColorSampleBinding>(StringComparer.Ordinal);
        ColorSampleBinding ResolveTexture(string reference)
        {
            if (textures.TryGetValue(reference, out var texture)) return texture;
            if (reference.Length != TexturePrefix.Length + 64 + TextureSuffix.Length ||
                !reference.StartsWith(TexturePrefix, StringComparison.Ordinal) || !reference.EndsWith(TextureSuffix, StringComparison.Ordinal))
                throw new RenderContractException("SKELETON_TARGET_TEXTURE_REFERENCE");
            string hash = reference.Substring(TexturePrefix.Length, 64);
            if (hash.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                throw new RenderContractException("SKELETON_TARGET_TEXTURE_REFERENCE");
            var asset = ForwardTexturePayload.Decode(ReadBounded(reference, "COLOR_SAMPLE_TEXTURE_SIZE", ForwardReloadPayload.MaximumPayloadBytes));
            if (asset.ContentSha256 != hash) throw new RenderContractException("COLOR_SAMPLE_TEXTURE_HASH");
            texture = ColorSampleBinding.Texture(asset);
            textures.Add(reference, texture);
            return texture;
        }
        var cubes = new Dictionary<string, TextureCubeAsset>(StringComparer.Ordinal);
        TextureCubeAsset ResolveCube(string reference)
        {
            if (cubes.TryGetValue(reference, out var cube)) return cube;
            const string suffix = ".cube";
            if (reference.Length != CubePrefix.Length + 64 + suffix.Length ||
                !reference.StartsWith(CubePrefix, StringComparison.Ordinal) || !reference.EndsWith(suffix, StringComparison.Ordinal))
                throw new RenderContractException("SKELETON_TARGET_CUBE_REFERENCE");
            string key = reference.Substring(CubePrefix.Length, 64);
            RequireKey(key);
            cube = CubePayload.Decode(ReadBounded(reference, "SKELETON_TARGET_CUBE_SIZE", CubePayload.MaximumBytes));
            if (cube.ContentSha256 != key) throw new RenderContractException("SKELETON_TARGET_CUBE_HASH");
            cubes.Add(reference, cube);
            return cube;
        }
        string DeferredPath(string kind, string reference)
        {
            RequireKey(reference);
            return Path.Combine(authorDirectory, "targets", kind, reference, "package.json");
        }
        return ColorPipelineJson.Read(bytes, authorDirectory, Resolve, ResolveTexture,
            deferredResolver: declaration => RenderDeferredPipelineJson.Read(declaration, authorDirectory,
                reference => RenderGBufferPackage.Load(DeferredPath("geometry", reference)),
                reference => RenderGBufferLightingPackage.Load(DeferredPath("lighting", reference)), ResolveCube),
            cubeResolver: reference => ColorSampleBinding.Cube(ResolveCube(reference)),
            dataTextureResolver: path => ReadBounded(path, "DATA_TEXTURE_PAYLOAD"));

        byte[] ReadBounded(string path, string code, int maximum = MaximumPlanFileBytes)
        {
            using var input = new FileStream(Path.Combine(authorDirectory, path), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length <= 0 || input.Length > maximum) throw new RenderContractException(code);
            var result = new byte[checked((int)input.Length)];
            input.ReadExactly(result);
            return result;
        }
    }

    private static void RequireKey(string reference)
    {
        if (reference.Length != 64 || reference.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
            throw new RenderContractException("SKELETON_TARGET_PACKAGE_REFERENCE");
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static RenderContractException UnsupportedSample() => new("SKELETON_TARGET_SAMPLE_UNSUPPORTED",
        "Supply an owned texture or a resource produced by the skeleton composition.");
}
