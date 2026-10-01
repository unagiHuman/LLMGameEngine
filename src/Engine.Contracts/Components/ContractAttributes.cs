namespace Engine.Contracts;

/// <summary>Literal-only component metadata consumed by the W9 textual generator.</summary>
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false)]
public sealed class ComponentContractAttribute(string id, string name, int version, int migrationVersion) : Attribute
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public int Version { get; } = version;
    public int MigrationVersion { get; } = migrationVersion;
}

/// <summary>Stable field metadata; source definitions are parsed, never loaded or executed.</summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class FieldContractAttribute(string id, string name, string valueType, string unit,
    string defaultValue, string? minimumRaw, string? maximumRaw, int maximumLength,
    int version, int migrationVersion, bool required) : Attribute
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string ValueType { get; } = valueType;
    public string Unit { get; } = unit;
    public string DefaultValue { get; } = defaultValue;
    public string? MinimumRaw { get; } = minimumRaw;
    public string? MaximumRaw { get; } = maximumRaw;
    public int MaximumLength { get; } = maximumLength;
    public int Version { get; } = version;
    public int MigrationVersion { get; } = migrationVersion;
    public bool Required { get; } = required;
}
