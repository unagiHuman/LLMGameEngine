using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Reflection product encoding at the development Cook boundary; all JSON information is retained.</summary>
public enum ShaderCookReflectionEncoding
{
    /// <summary>Keep the compiler's exact JSON bytes and the existing Cook/cache recipe.</summary>
    CompilerJson,
    /// <summary>Write the complete JSON tree without formatting whitespace before hashing new products.</summary>
    CompactJson
}

public sealed partial class ShaderDevelopmentCooker
{
    /// <summary>The selected Reflection encoding. Existing constructors and static Cook entry points use CompilerJson.</summary>
    public ShaderCookReflectionEncoding ReflectionEncoding { get; }
    /// <summary>Standard is the compatibility default; iteration products cannot be released.</summary>
    public ShaderCookProfile Profile { get; }
    /// <summary>Exact dependency/cache recipe. Compact products cannot reuse legacy cache entries.</summary>
    public string CookRecipe => (ReflectionEncoding == ShaderCookReflectionEncoding.CompilerJson
        ? ShaderCookDiskCache.Recipe : ShaderCookDiskCache.Recipe + "-reflection-compact-v1")+(BudgetedCache?"-device-budget-v1-abi-v1-"+CacheBudget.Identity:"")+(Profile switch
        {
            ShaderCookProfile.Iteration => "-iteration-O0-v1",
#if SHADER_DEVELOPMENT_WORKER
            ShaderCookProfile.ProductParityIteration => "-iteration-O2-stages-v2",
#else
            ShaderCookProfile.ProductParityIteration => "-iteration-O2-v1",
#endif
            _ => ""
        });

    private static void CompactCookReflection(string path,int maximumBytes)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length<=0||input.Length>maximumBytes) throw new RenderContractException("AUTHORING_REFLECTION_SIZE");
        byte[] bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new RenderContractException("AUTHORING_REFLECTION_SIZE");
        byte[] compact;
        try
        {
            using var document = JsonDocument.Parse(bytes);
            using var output = new MemoryStream();
            using (var writer = new Utf8JsonWriter(output)) document.RootElement.WriteTo(writer);
            if (output.Length<=0||output.Length>maximumBytes) throw new RenderContractException("AUTHORING_REFLECTION_SIZE");
            compact = output.ToArray();
        }
        catch (JsonException) { throw new RenderContractException("AUTHORING_REFLECTION_JSON"); }
        input.Dispose();
        // Only a newly compiled private product is changed, before its manifest and package hashes exist.
        File.WriteAllBytes(path, compact);
    }
}
