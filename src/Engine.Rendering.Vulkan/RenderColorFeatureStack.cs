using Engine.Rendering;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering.Vulkan;

/// <summary>Authoring contract only; input declarations do not certify a render target or GPU.</summary>
public sealed record RenderColorFeatureContract(string Id, int Version, string Description)
{
    private readonly RenderFeatureInput[] requiredInputs = [];
    public RenderFeatureInput[] RequiredInputs
    {
        get => (RenderFeatureInput[])requiredInputs.Clone();
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Length > RenderFeatureBindings.MaximumInputs || value.Any(input => input is null)
                || value.Select(input => input.Key).Distinct(StringComparer.Ordinal).Count() != value.Length)
                throw new RenderContractException("AUTHORING_FEATURE_INPUT_CONTRACT");
            requiredInputs = (RenderFeatureInput[])value.Clone();
        }
    }
}

/// <summary>Standard and custom features use the same public composer, Graph and Resources.</summary>
public interface IRenderColorFeature
{
    RenderColorFeatureContract Contract { get; }
    RenderColor Build(RenderColorFeatureContext context, RenderColor input);
}

/// <summary>Invocation-scoped naming and input access. Existing Graph validates resource ownership and target support.</summary>
public sealed class RenderColorFeatureContext
{
    private readonly RenderAuthoringComposer composer;
    private readonly RenderFeatureBindings bindings;
    private readonly RenderFeatureInput[] requiredInputs;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool active = true;
    public string Slot { get; }
    internal RenderColorFeatureContext(string slot, RenderAuthoringComposer composer,
        RenderFeatureBindings bindings, RenderFeatureInput[] requiredInputs)
    { Slot = slot; this.composer = composer; this.bindings = bindings; this.requiredInputs = requiredInputs; }
    public RenderAuthoringComposer Composer { get { Check(); return composer; } }
    public T Input<T>(RenderFeatureInput<T> input) where T : notnull
    {
        Check(); ArgumentNullException.ThrowIfNull(input);
        if (!requiredInputs.Any(declared => ReferenceEquals(declared, input)))
            throw new RenderingAuthoringFailure(RenderingAuthoringDiagnostics.Create("AUTHORING_FEATURE_INPUT_UNDECLARED",
                "The feature read an input absent from its contract.", subject: "input:" + input.Key,
                expected: input.ValueType, hint: "Add this token to the feature's RequiredInputs.",
                connectionPath: ["input:" + input.Key]));
        return bindings.Get(input);
    }
    public string Id(string localName)
    {
        Check(); RenderColorFeatureStack.Key(localName);
        string id = "s" + Slot.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" + Slot + "_" + localName;
        // Preserve all existing valid IDs. A full SHA-256 digest needs 43 unpadded Base64url characters;
        // the disjoint h_ namespace fits the existing Graph's 48-character limit without truncation.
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

/// <summary>A prebuilt Color shader. Use FromFactory when it must bind inputs from the current composition.</summary>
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

    /// <summary>Evaluate once per enabled candidate build, not per frame. Shader cooking still uses the existing cache.</summary>
    public static IRenderColorFeature FromFactory(RenderColorFeatureContract contract,
        Func<RenderColorFeatureContext, RenderShaderDefinition> create)
    {
        ArgumentNullException.ThrowIfNull(contract); ArgumentNullException.ThrowIfNull(create);
        return new Factory(contract, create);
    }
    private sealed class Factory(RenderColorFeatureContract contract,
        Func<RenderColorFeatureContext, RenderShaderDefinition> create) : IRenderColorFeature
    {
        public RenderColorFeatureContract Contract => contract;
        public RenderColor Build(RenderColorFeatureContext context, RenderColor input)
            => new ShaderColorFeature(contract, create(context)).Build(context, input);
    }
}

public sealed record RenderFeatureInputDescription(string Key, string ValueType, string Description);
public sealed record RenderColorFeatureDescription(string Slot, string Id, int Version, string Description, int Order)
{
    public bool Enabled { get; init; } = true;
    public RenderFeatureInputDescription[] RequiredInputs { get; init; } = [];
}

/// <summary>Inspectable Color recipe. Named replacement, enablement and order are explicit, not inferred from effect names.</summary>
public sealed class RenderColorFeatureStack
{
    public const int MaximumFeatures = 16;
    private sealed record Entry(string Slot, IRenderColorFeature Feature, RenderColorFeatureContract Contract, bool Enabled = true);
    private readonly List<Entry> features = [];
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
        if (index >= 0) features[index] = new(slot, feature, contract, features[index].Enabled);
        else
        {
            if (features.Count >= MaximumFeatures) throw new RenderContractException("AUTHORING_FEATURE_CAPACITY");
            features.Add(new(slot, feature, contract));
        }
        return this;
    }
    public RenderColorFeatureStack Remove(string slot)
    {
        Edit(); features.RemoveAt(Index(slot)); return this;
    }
    public RenderColorFeatureStack SetEnabled(string slot, bool enabled)
    {
        Edit(); int index = Index(slot); features[index] = features[index] with { Enabled = enabled }; return this;
    }
    public RenderColorFeatureStack MoveBefore(string slot, string beforeSlot)
    {
        Edit(); int from = Index(slot); _ = Index(beforeSlot);
        if (slot == beforeSlot) return this;
        var entry = features[from]; features.RemoveAt(from); features.Insert(Index(beforeSlot), entry); return this;
    }
    private int Index(string slot)
    {
        Key(slot); int index = features.FindIndex(entry => entry.Slot == slot);
        return index >= 0 ? index : throw new RenderContractException("AUTHORING_FEATURE_SLOT_UNKNOWN");
    }

    public RenderColorFeatureDescription[] Describe()
    {
        Own();
        return features.Select((entry, index) => new RenderColorFeatureDescription(entry.Slot, entry.Contract.Id,
            entry.Contract.Version, entry.Contract.Description, index)
        {
            Enabled = entry.Enabled,
            RequiredInputs = entry.Contract.RequiredInputs.Select(input => new RenderFeatureInputDescription(
                input.Key, input.ValueType, input.Description)).ToArray()
        }).ToArray();
    }
    public RenderColorFeatureDescription[] Find(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Describe().Where(entry => entry.Slot.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
            || entry.RequiredInputs.Any(input => input.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                || input.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
                || input.ValueType.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
    }
    /// <summary>Reflection-free metadata, not an executable recipe, checkpoint or device capability report.</summary>
    public string DescribeJson()
    {
        var descriptions = Describe();
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1);
            writer.WriteString("scope", "color-feature-authoring-contracts"); writer.WriteStartArray("features");
            foreach (var item in descriptions)
            {
                writer.WriteStartObject(); writer.WriteString("slot", item.Slot); writer.WriteString("id", item.Id);
                writer.WriteNumber("version", item.Version); writer.WriteString("description", item.Description);
                writer.WriteNumber("order", item.Order); writer.WriteBoolean("enabled", item.Enabled);
                writer.WriteStartArray("requiredInputs");
                foreach (var input in item.RequiredInputs)
                {
                    writer.WriteStartObject(); writer.WriteString("key", input.Key); writer.WriteString("valueType", input.ValueType);
                    writer.WriteString("description", input.Description); writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public RenderColor Build(RenderAuthoringComposer composer, RenderColor input)
        => Build(composer, input, RenderFeatureBindings.Empty);

    public RenderColor Build(RenderAuthoringComposer composer, RenderColor input, RenderFeatureBindings bindings)
    {
        Edit(); ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(bindings);
        if (input is null) throw new RenderContractException("AUTHORING_FEATURE_INPUT_NULL");
        if (!ReferenceEquals(input.Owner, composer.Resources))
            throw new RenderContractException("AUTHORING_FEATURE_INPUT_OWNER");
        var snapshot = features.Where(entry => entry.Enabled).ToArray();
        building = true;
        try
        {
            // Validate every enabled contract before any feature callback can cook or add passes.
            foreach (var entry in snapshot)
                try { foreach (var required in entry.Contract.RequiredInputs) bindings.ValidateRequired(required); }
                catch (Exception error) when (Recoverable(error)) { throw AtFeature(entry, error); }
            var output = input;
            foreach (var entry in snapshot)
            {
                var context = new RenderColorFeatureContext(entry.Slot, composer, bindings, entry.Contract.RequiredInputs);
                try
                {
                    var produced = entry.Feature.Build(context, output);
                    if (produced is null) throw new RenderContractException("AUTHORING_FEATURE_OUTPUT_NULL");
                    if (!ReferenceEquals(produced.Owner, composer.Resources))
                        throw new RenderContractException("AUTHORING_FEATURE_OUTPUT_OWNER");
                    output = produced;
                }
                catch (Exception error) when (Recoverable(error)) { throw AtFeature(entry, error); }
                finally { context.Close(); }
            }
            return output;
        }
        finally { building = false; }
    }
    private static RenderingAuthoringFailure AtFeature(Entry entry, Exception error)
    {
        var original = RenderingAuthoringDiagnostics.FromException(error);
        // Never use Composer.Subject here: it can still describe a previously successful feature.
        var diagnostic = original with
        {
            Subject = "feature:" + entry.Slot,
            ConnectionPath = new[] { "feature:" + entry.Slot, "implementation:" + entry.Contract.Id }
                .Concat(original.ConnectionPath).Take(RenderingAuthoringDiagnostics.MaximumPathEntries).ToArray()
        };
        return new(diagnostic, error);
    }
    // Cancellation and fatal exceptions are deliberately not relabeled as feature failures.
    private static bool Recoverable(Exception error) => error is ShaderBuildException or RenderContractException
        or IOException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException;
    private void Own()
    {
        if (Environment.CurrentManagedThreadId != thread) throw new RenderContractException("AUTHORING_FEATURE_THREAD");
    }
    private void Edit()
    {
        Own(); if (building) throw new RenderContractException("AUTHORING_FEATURE_REENTRANT");
    }
    internal static void Key(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length is < 1 or > 24 || value.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            throw new RenderContractException("AUTHORING_FEATURE_KEY");
    }
}
