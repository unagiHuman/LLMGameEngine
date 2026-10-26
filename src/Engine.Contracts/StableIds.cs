namespace Engine.Contracts;

/// <summary>Authoring identity independent of its display name and any Runtime handle.</summary>
public readonly record struct EntityId : IComparable<EntityId>
{
    private readonly Guid value;
    private EntityId(Guid value) => this.value = value;
    public bool IsValid => value != Guid.Empty;
    public static EntityId Parse(string text) => TryParse(text, out var id) ? id :
        throw new FormatException("EntityId requires a nonempty lowercase UUID in D format.");
    public static bool TryParse(string? text, out EntityId id)
    {
        var valid = StableUuid.TryParse(text, out var value);
        id = valid ? new EntityId(value) : default;
        return valid;
    }
    public override string ToString() => value.ToString("D");
    public int CompareTo(EntityId other) => StableUuid.CompareOrdinal(value, other.value);
}

/// <summary>Stable component type identity, independent of the type name or internal layout.</summary>
public readonly record struct ComponentId : IComparable<ComponentId>
{
    private readonly Guid value;
    private ComponentId(Guid value) => this.value = value;
    public bool IsValid => value != Guid.Empty;
    public static ComponentId Parse(string text) => TryParse(text, out var id) ? id :
        throw new FormatException("ComponentId requires a nonempty lowercase UUID in D format.");
    public static bool TryParse(string? text, out ComponentId id)
    {
        var valid = StableUuid.TryParse(text, out var value);
        id = valid ? new ComponentId(value) : default;
        return valid;
    }
    public override string ToString() => value.ToString("D");
    public int CompareTo(ComponentId other) => StableUuid.CompareOrdinal(value, other.value);
}

/// <summary>Stable field identity retained across an explicit field rename or schema migration.</summary>
public readonly record struct FieldId : IComparable<FieldId>
{
    private readonly Guid value;
    private FieldId(Guid value) => this.value = value;
    public bool IsValid => value != Guid.Empty;
    public static FieldId Parse(string text) => TryParse(text, out var id) ? id :
        throw new FormatException("FieldId requires a nonempty lowercase UUID in D format.");
    public static bool TryParse(string? text, out FieldId id)
    {
        var valid = StableUuid.TryParse(text, out var value);
        id = valid ? new FieldId(value) : default;
        return valid;
    }
    public override string ToString() => value.ToString("D");
    public int CompareTo(FieldId other) => StableUuid.CompareOrdinal(value, other.value);
}

internal static class StableUuid
{
    // Guid compares the unsigned a/b/c fields, then d..k bytes. Those are the
    // fixed-width hexadecimal groups of canonical lowercase D format in the
    // same order, including Guid.Empty. Compare by sign without formatting.
    internal static int CompareOrdinal(Guid a, Guid b) => a.CompareTo(b);

    public static bool TryParse(string? text, out Guid value) =>
        Guid.TryParseExact(text, "D", out value) && value != Guid.Empty &&
        string.Equals(value.ToString("D"), text, StringComparison.Ordinal);
}
