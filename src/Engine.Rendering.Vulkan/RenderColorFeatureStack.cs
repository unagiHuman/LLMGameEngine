using Engine.Rendering;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.Vulkan;

/// <summary>Logical identity of an author-owned rendering feature; it does not certify any target or GPU.</summary>
public sealed record RenderColorFeatureContract(string Id, int Version, string Description);

/// <summary>Standard and custom features use the same public composer, including its Graph and Resources escape hatches.</summary>
public interface IRenderColorFeature
{
    RenderColorFeatureContract Contract { get; }
    RenderColor Build(RenderColorFeatureContext context, RenderColor input);
}

/// <summary>Invocation-scoped naming context. Resource ownership and target validation remain the existing graph's responsibility.</summary>
public sealed class RenderColorFeatureContext
{
    private readonly RenderAuthoringComposer composer;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool active = true;
    public string Slot { get; }
    internal RenderColorFeatureContext(string slot, RenderAuthoringComposer composer) { Slot = slot; this.composer = composer; }
    public RenderAuthoringComposer Composer { get { Check(); return composer; } }
    public string Id(string localName)
    {
        Check(); RenderColorFeatureStack.Key(localName);
        string id = "s" + Slot.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" + Slot + "_" + localName;
        // Preserve all existing valid IDs. Encode the full digest only for names that exceed
        // the Graph's 48-character limit; h_ cannot alias the legacy s<length>_ namespace.
        if (id.Length <= 48) return id;
        return "h_" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(id)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
    private void Check()
    {
        if (!active) throw new RenderContractException("AUTHORING_FEATURE_CONTEXT_EXPIRED");
        if (Environment.CurrentManagedThreadId != thread) throw new RenderContractException("AUTHORING_FEATURE_THREAD");
    }
    internal void Close() => active = false;
}

/// <summary>A standard Color-shader feature. Custom features are not restricted to this shader or to one pass.</summary>
public sealed class ShaderColorFeature : IRenderColorFeature
{
    public RenderColorFeatureContract Contract { get; }
    public RenderShaderDefinition Shader { get; }
    public ShaderColorFeature(RenderColorFeatureContract contract, RenderShaderDefinition shader)
    {
        ArgumentNullException.ThrowIfNull(contract); ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Color) throw new RenderContractException("AUTHORING_SHADER_KIND");
        Contract = contract; Shader = shader;
    }
    public RenderColor Build(RenderColorFeatureContext context, RenderColor input)
        => context.Composer.Color(context.Id("color"), input, Shader);
}

public sealed record RenderColorFeatureDescription(string Slot, string Id, int Version, string Description, int Order);

/// <summary>An ordered, inspectable recipe. Use replaces in place; a failed construction is still an unaccepted authoring candidate.</summary>
public sealed class RenderColorFeatureStack
{
    public const int MaximumFeatures = 16;
    private readonly List<(string Slot, IRenderColorFeature Feature, RenderColorFeatureContract Contract)> features = [];
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool building;

    public RenderColorFeatureStack Use(string slot, IRenderColorFeature feature)
    {
        Edit(); Key(slot); ArgumentNullException.ThrowIfNull(feature);
        var contract = feature.Contract ?? throw new RenderContractException("AUTHORING_FEATURE_CONTRACT");
        Key(contract.Id);
        if (contract.Version < 1 || string.IsNullOrWhiteSpace(contract.Description) || contract.Description.Length > 1024)
            throw new RenderContractException("AUTHORING_FEATURE_CONTRACT");
        int index = features.FindIndex(entry => entry.Slot == slot);
        if (index >= 0) features[index] = (slot, feature, contract);
        else
        {
            if (features.Count >= MaximumFeatures) throw new RenderContractException("AUTHORING_FEATURE_CAPACITY");
            features.Add((slot, feature, contract));
        }
        return this;
    }

    public RenderColorFeatureStack Remove(string slot)
    {
        Edit(); Key(slot);
        int index = features.FindIndex(entry => entry.Slot == slot);
        if (index < 0) throw new RenderContractException("AUTHORING_FEATURE_SLOT_UNKNOWN");
        features.RemoveAt(index);
        return this;
    }

    public RenderColorFeatureDescription[] Describe()
    {
        Own();
        return features.Select((entry, index) => new RenderColorFeatureDescription(entry.Slot, entry.Contract.Id,
            entry.Contract.Version, entry.Contract.Description, index)).ToArray();
    }

    public RenderColorFeatureDescription[] Find(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Describe().Where(entry => entry.Slot.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public RenderColor Build(RenderAuthoringComposer composer, RenderColor input)
    {
        Edit(); ArgumentNullException.ThrowIfNull(composer);
        var snapshot = features.ToArray();
        building = true;
        try
        {
            var output = input;
            foreach (var entry in snapshot)
            {
                var context = new RenderColorFeatureContext(entry.Slot, composer);
                try { output = entry.Feature.Build(context, output); }
                finally { context.Close(); }
            }
            return output;
        }
        finally { building = false; }
    }

    private void Own()
    {
        if (Environment.CurrentManagedThreadId != thread) throw new RenderContractException("AUTHORING_FEATURE_THREAD");
    }
    private void Edit()
    {
        Own();
        if (building) throw new RenderContractException("AUTHORING_FEATURE_REENTRANT");
    }
    internal static void Key(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length is < 1 or > 24 || value.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            throw new RenderContractException("AUTHORING_FEATURE_KEY");
    }
}
