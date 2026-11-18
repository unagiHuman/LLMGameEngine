using System.Globalization;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    private const string DataTexturePrefix = "color/data/";
    private const string DataTextureSuffix = ".rgba32f";

    internal static string DataTexturePart(string hash, int index)
        => DataTexturePrefix + hash + "." + index.ToString(CultureInfo.InvariantCulture) + DataTextureSuffix;

    private static bool DataTexturePartAllowed(string name)
    {
        if (!name.StartsWith(DataTexturePrefix, StringComparison.Ordinal) ||
            !name.EndsWith(DataTextureSuffix, StringComparison.Ordinal)) return false;
        var value = name.AsSpan(DataTexturePrefix.Length, name.Length - DataTexturePrefix.Length - DataTextureSuffix.Length);
        if (value.Length < 66 || value[64] != '.') return false;
        foreach (char c in value[..64])
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        return int.TryParse(value[65..], NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    internal static Func<RenderDataTextureDefinition, string[]>? DataTextureWriter(SortedDictionary<string, byte[]> files, ColorPipelinePlan plan)
    {
        if (!plan.UsesDataTextures) return null;
        int perFile = checked((int)Math.Min(1048576, ArchiveFor(plan)?.FileBytes ?? 1048576));
        var paths = new Dictionary<string, string[]>(StringComparer.Ordinal);
        return texture =>
        {
            if (paths.TryGetValue(texture.ContentSha256, out var existing)) return existing;
            var bytes = MemoryMarshal.AsBytes(texture.Initial.AsSpan());
            var parts = new string[(bytes.Length - 1) / perFile + 1];
            for (int i = 0; i < parts.Length; i++)
            {
                int offset = i * perFile;
                parts[i] = DataTexturePart(texture.ContentSha256, i);
                files.Add(parts[i], bytes.Slice(offset, Math.Min(perFile, bytes.Length - offset)).ToArray());
            }
            return paths[texture.ContentSha256] = parts;
        };
    }
}
