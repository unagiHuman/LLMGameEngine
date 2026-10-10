using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One exclusive category in the complete logical DPV5 file set, before compression.</summary>
public sealed record DevelopmentPipelineCapacityCategory(string Kind, int FileCount, long PayloadBytes);

/// <summary>Equal logical products are candidates only: every file name still owns its complete bytes.</summary>
public sealed record DevelopmentPipelineCapacityDuplicate(string Sha256, int BytesPerFile, long RedundantBytes, string[] Names);

/// <summary>Read-only capacity diagnostic. Expanded bytes include every logical file, including exact duplicates.
/// Duplicate bytes are not subtracted from any budget and do not introduce storage or owner aliases.</summary>
public sealed record DevelopmentDeferredPipelineCapacity(int FileCount, int MaximumFileCount, long FilePayloadBytes,
    long FramingBytes, long LogicalExpandedBytes, int MaximumExpandedBytes, long ExcessBytes,
    int LargestFileBytes, int MaximumFileBytes, long ExactDuplicateBytes, int DuplicateCandidateCount,
    DevelopmentPipelineCapacityCategory[] Categories, DevelopmentPipelineCapacityDuplicate[] DuplicateCandidates);

public sealed partial class DevelopmentPipelinePackage
{
    /// <summary>Exception.Data key for a capacity report. The RenderContractException.Code stays unchanged.</summary>
    public const string DeferredCapacityDiagnosticKey = "DevelopmentPipelineCapacity";
    public const int MaximumDeferredCapacityDuplicateCandidates = 20;

    /// <summary>Inspect a loaded complete Deferred closure using only its owned products, with no filesystem access.
    /// This reports the current declarations and all logical bytes; it does not publish or save a candidate.</summary>
    public DevelopmentDeferredPipelineCapacity InspectDeferredCapacity()
    {
        var plan = ColorPipeline ?? throw new RenderContractException("DEV_PIPELINE_DEFERRED_REQUIRED");
        if (plan.Deferred is null) throw new RenderContractException("DEV_PIPELINE_DEFERRED_REQUIRED");
        byte[] Fixed(string name) => (name switch
        {
            GeometryValidationName => geometryValidation, TransientValidationName => transientValidation,
            ImagePackingName => imagePacking, "effects.comp.spv" => effects,
            "ui.vert.spv" => uiVertex, "ui.frag.spv" => uiFragment,
            _ => throw new RenderContractException("DEV_PIPELINE_FILENAME")
        })?.Encode() ?? (name == TransientValidationName ? [] : throw new RenderContractException("AUTHORING_SAVE_OWNERSHIP"));
        var empty = new ForwardShaderPaths("", "", "", "", "", "");
        var (configuration, files) = CollectDeferredFiles(material, Settings, empty, "", plan, MaterialPrograms, Fixed);
        return InspectDeferredCapacity(configuration, files);
    }

    /// <summary>Inspect the exact Deferred Save closure without Cook, compression, GPU execution, or publication.
    /// Package products are exported as copies and fixed products are read from the declared paths.
    /// This allocates diagnostics; it is not an ordinary per-frame operation or proof of a successful Save.</summary>
    public static DevelopmentDeferredPipelineCapacity InspectDeferredCapacity(MaterialShaderPackage material,
        RenderPipelineSettings settings, ForwardShaderPaths basePaths, string effectsPath, ColorPipelinePlan plan,
        MaterialProgramLibrary? library = null)
    {
        ArgumentNullException.ThrowIfNull(material); ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(basePaths); ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(effectsPath);
        var (configuration, files) = CollectDeferredFiles(material, settings, basePaths, effectsPath, plan, library);
        return InspectDeferredCapacity(configuration, files);
    }

    private static RenderContractException DeferredCapacityError(byte[] configuration, IReadOnlyDictionary<string, byte[]> files)
    {
        var error = new RenderContractException("DEV_PIPELINE_EXPANDED_SIZE");
        error.Data[DeferredCapacityDiagnosticKey] = InspectDeferredCapacity(configuration, files);
        return error;
    }

    private static DevelopmentDeferredPipelineCapacity InspectDeferredCapacity(byte[] configuration,
        IReadOnlyDictionary<string, byte[]> files)
    {
        long payload = files.Sum(file => (long)file.Value.Length);
        long framing = 8L + configuration.Length + files.Sum(file => 6L + Encoding.UTF8.GetByteCount(file.Key));
        var categories = files.GroupBy(file => DeferredCapacityKind(file.Key), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new DevelopmentPipelineCapacityCategory(group.Key, group.Count(), group.Sum(file => (long)file.Value.Length))).ToArray();

        // A hash only finds candidates. Compare complete bytes before reporting an exact duplicate group.
        var buckets = new Dictionary<string, List<List<KeyValuePair<string, byte[]>>>>(StringComparer.Ordinal);
        foreach (var file in files.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            string hash = Convert.ToHexStringLower(SHA256.HashData(file.Value));
            if (!buckets.TryGetValue(hash, out var groups)) buckets.Add(hash, groups = []);
            var exact = groups.FirstOrDefault(group => group[0].Value.AsSpan().SequenceEqual(file.Value));
            if (exact is null) groups.Add([file]); else exact.Add(file);
        }
        var duplicates = buckets.SelectMany(bucket => bucket.Value.Where(group => group.Count > 1)
            .Select(group => new DevelopmentPipelineCapacityDuplicate(bucket.Key, group[0].Value.Length,
                (long)group[0].Value.Length * (group.Count - 1), group.Select(file => file.Key).ToArray())))
            .OrderByDescending(group => group.RedundantBytes).ThenBy(group => group.Names[0], StringComparer.Ordinal).ToArray();
        long expanded = payload + framing;
        return new(files.Count, 768, payload, framing, expanded, MaximumExpandedBytes,
            Math.Max(0, expanded - MaximumExpandedBytes), files.Count == 0 ? 0 : files.Max(file => file.Value.Length),
            1048576, duplicates.Sum(group => group.RedundantBytes), duplicates.Length, categories,
            duplicates.Take(MaximumDeferredCapacityDuplicateCandidates).ToArray());
    }

    private static string DeferredCapacityKind(string name)
    {
        if (FixedNames.Contains(name, StringComparer.Ordinal) || name is ImagePackingName or TransientValidationName or GeometryValidationName) return "fixed";
        if (name.EndsWith(".ir.json", StringComparison.Ordinal)) return "ir";
        if (name.EndsWith(".spv", StringComparison.Ordinal)) return "spirv";
        if (name.EndsWith(".ftx2", StringComparison.Ordinal)) return "texture";
        if (name.EndsWith(".cube", StringComparison.Ordinal)) return "cube";
        if (name.EndsWith(".slang", StringComparison.Ordinal)) return "slang";
        if (name.EndsWith(".reflection.json", StringComparison.Ordinal)) return "reflection";
        return "metadata";
    }
}
