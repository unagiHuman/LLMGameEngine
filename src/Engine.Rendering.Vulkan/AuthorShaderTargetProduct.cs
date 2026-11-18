using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Portable cooked dependencies of the optional skeleton PostModule target declaration.</summary>
public static class AuthorShaderTargetProduct
{
    private const string PlanName = "target-plan.json";
    private const int MaximumPlanFileBytes = 1048576; // The existing ColorPipelineJson and texture-part bounds.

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
        var planBytes = Encoding.UTF8.GetBytes(ColorPipelineJson.Write(plan, PackageReference, _ => throw UnsupportedSample(),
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
            if (reference.Length != 64 || reference.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                throw new RenderContractException("SKELETON_TARGET_PACKAGE_REFERENCE");
            var package = PostShaderPackage.Load(Path.Combine(authorDirectory, "targets", reference, "package.json"));
            if (package.Manifest.CacheKey != reference) throw new RenderContractException("SKELETON_TARGET_PACKAGE_HASH");
            return package;
        }
        return ColorPipelineJson.Read(bytes, authorDirectory, Resolve, _ => throw UnsupportedSample(),
            cubeResolver: _ => throw UnsupportedSample(), dataTextureResolver: path => ReadBounded(path, "DATA_TEXTURE_PAYLOAD"));

        byte[] ReadBounded(string path, string code)
        {
            using var input = new FileStream(Path.Combine(authorDirectory, path), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length is <= 0 or > MaximumPlanFileBytes) throw new RenderContractException(code);
            var result = new byte[checked((int)input.Length)];
            input.ReadExactly(result);
            return result;
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static RenderContractException UnsupportedSample() => new("SKELETON_TARGET_SAMPLE_UNSUPPORTED",
        "The skeleton target product supports the declared numerical buffers and histories. Use an owned composition for external texture assets.");
}
