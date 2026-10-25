namespace Engine.Rendering;

/// <summary>A logical input identity. Reuse the same token in the contract and per-build bindings.</summary>
public abstract class RenderFeatureInput
{
    public string Key { get; }
    public string ValueType { get; }
    public string Description { get; }
    private protected RenderFeatureInput(string key, string valueType, string description)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length is < 1 or > 24 || key.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            throw new RenderContractException("AUTHORING_FEATURE_INPUT_KEY");
        ArgumentNullException.ThrowIfNull(description);
        if (string.IsNullOrWhiteSpace(description) || description.Length > 1024)
            throw new RenderContractException("AUTHORING_FEATURE_INPUT_DESCRIPTION");
        Key = key; ValueType = valueType; Description = description;
    }
}

/// <summary>Accepts existing public render handles or author-owned settings, without inventing a producer.</summary>
public sealed class RenderFeatureInput<T> : RenderFeatureInput where T : notnull
{
    public RenderFeatureInput(string key, string description) : base(key, typeof(T).FullName ?? typeof(T).Name, description) { }
}

/// <summary>Immutable binding map for one composition. This is not a deep copy of caller-owned settings or GPU data.</summary>
public sealed class RenderFeatureBindings
{
    public const int MaximumInputs = 32;
    private readonly (RenderFeatureInput Input, object Value)[] entries;
    public static RenderFeatureBindings Empty { get; } = new([]);
    private RenderFeatureBindings((RenderFeatureInput Input, object Value)[] entries) => this.entries = entries;

    /// <summary>Return a new map. Rebinding the same token replaces its value; equal names on different tokens are rejected.</summary>
    public RenderFeatureBindings With<T>(RenderFeatureInput<T> input, T value) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(value);
        int index = Array.FindIndex(entries, entry => ReferenceEquals(entry.Input, input));
        if (index >= 0)
        {
            var copy = ((RenderFeatureInput Input, object Value)[])entries.Clone();
            copy[index] = (input, value);
            return new(copy);
        }
        if (entries.Any(entry => entry.Input.Key == input.Key)) throw Failure(input, "AUTHORING_FEATURE_INPUT_OWNER",
            "A different token already uses this input name.", "Reuse the feature's published input token.");
        if (entries.Length >= MaximumInputs) throw new RenderContractException("AUTHORING_FEATURE_INPUT_CAPACITY");
        return new([.. entries, (input, value)]);
    }

    /// <summary>Validate token identity only. The render plan still validates resource ownership, color space and target support.</summary>
    public void ValidateRequired(RenderFeatureInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (entries.Any(entry => ReferenceEquals(entry.Input, input))) return;
        var sameName = entries.FirstOrDefault(entry => entry.Input.Key == input.Key).Input;
        throw Failure(input, sameName is null ? "AUTHORING_FEATURE_INPUT_MISSING" : "AUTHORING_FEATURE_INPUT_OWNER",
            sameName is null ? "Required input is not bound." : "Input name matches but the declaration token differs.",
            "Bind this feature's exact typed input token in the current composition.", sameName?.ValueType ?? "unbound");
    }

    /// <summary>Read a caller-owned binding. Invocation-scoped feature access is enforced by the feature context, not this map.</summary>
    public T Get<T>(RenderFeatureInput<T> input) where T : notnull
    {
        ValidateRequired(input);
        return (T)entries.First(entry => ReferenceEquals(entry.Input, input)).Value;
    }

    internal static RenderingAuthoringFailure Failure(RenderFeatureInput input, string code, string message,
        string hint, string? actual = null) => new(RenderingAuthoringDiagnostics.Create(code, message,
            subject: "input:" + input.Key, expected: input.ValueType, actual: actual,
            hint: hint, connectionPath: ["input:" + input.Key]));
}
