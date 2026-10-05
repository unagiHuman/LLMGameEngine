using System.Text;
using Engine.Contracts;

namespace Engine.Simulation;

public sealed class EcsException(string code) : Exception(code) { public string Code { get; } = code; }
public enum EcsValueKind : uint { Int64 = 1, Boolean = 2, EntityReference = 3, String = 4 }

/// <summary>Host-owned primitive data; no plugin object, Type or codec is retained.</summary>
public readonly record struct EcsValue(EcsValueKind Kind, long Raw = 0, string? Text = null, EntityId? Reference = null)
{
    public static EcsValue FromInt64(long value) => new(EcsValueKind.Int64, value);
    public static EcsValue FromBoolean(bool value) => new(EcsValueKind.Boolean, value ? 1 : 0);
    public static EcsValue FromEntity(EntityId? value) => new(EcsValueKind.EntityReference, Reference: value);
    public static EcsValue FromString(string value) => new(EcsValueKind.String, Text: value);
}
public readonly record struct EcsFieldValue(FieldId FieldId, EcsValue Value);
public sealed record EcsFieldSchema(FieldId Id, string Name, EcsValueKind Kind, EcsValue Default,
    long MinimumRaw = long.MinValue, long MaximumRaw = long.MaxValue, int MaximumLength = 256, string Unit = "none");

public sealed class EcsComponentSchema : IEquatable<EcsComponentSchema>
{
    private readonly EcsFieldSchema[] _fields;
    public ComponentId Id { get; }
    public string Name { get; }
    public int Version { get; }
    public EcsFieldSchema[] Fields => (EcsFieldSchema[])_fields.Clone();
    internal ReadOnlySpan<EcsFieldSchema> FieldSpan => _fields;
    public EcsComponentSchema(ComponentId id, string name, int version, IEnumerable<EcsFieldSchema> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        Id = id; Name = name; Version = version;
        _fields = fields.Take(EcsWorld.MaximumFields + 1).OrderBy(f => f?.Id).ToArray()!;
        if (!id.IsValid || version < 1 || _fields.Length is < 1 or > EcsWorld.MaximumFields) throw new EcsException("ECS_SCHEMA");
        EcsValidation.Name(name);
        FieldId previous = default;
        foreach (var field in _fields)
        {
            if (field is null || !field.Id.IsValid || field.Id == previous || field.MinimumRaw > field.MaximumRaw
                || field.MaximumLength is < 0 or > EcsWorld.MaximumStringLength) throw new EcsException("ECS_FIELD_SCHEMA");
            previous = field.Id; EcsValidation.Name(field.Name); EcsValidation.Name(field.Unit);
            EcsValidation.Value(field, field.Default);
        }
    }
    public EcsComponent DefaultComponent() => new(Id, _fields.Select(f => new EcsFieldValue(f.Id, f.Default)));
    public bool Equals(EcsComponentSchema? other) => other is not null && Id == other.Id && Name == other.Name && Version == other.Version && _fields.SequenceEqual(other._fields);
    public override bool Equals(object? obj) => obj is EcsComponentSchema schema && Equals(schema);
    public override int GetHashCode() => Id.GetHashCode();
}

public sealed class EcsComponent : IEquatable<EcsComponent>
{
    private readonly EcsFieldValue[] _fields;
    public ComponentId ComponentId { get; }
    public EcsFieldValue[] Fields => (EcsFieldValue[])_fields.Clone();
    internal ReadOnlySpan<EcsFieldValue> FieldSpan => _fields;
    public EcsComponent(ComponentId componentId, IEnumerable<EcsFieldValue> fields)
    {
        ArgumentNullException.ThrowIfNull(fields); ComponentId = componentId;
        _fields = fields.Take(EcsWorld.MaximumFields + 1).OrderBy(f => f.FieldId).ToArray();
        if (!componentId.IsValid || _fields.Length is < 1 or > EcsWorld.MaximumFields) throw new EcsException("ECS_COMPONENT");
        FieldId previous = default;
        foreach (var field in _fields)
        { if (!field.FieldId.IsValid || field.FieldId == previous) throw new EcsException("ECS_FIELD_DUPLICATE"); previous = field.FieldId; }
    }
    public EcsValue Get(FieldId fieldId)
    {
        foreach (var field in _fields) if (field.FieldId == fieldId) return field.Value;
        throw new EcsException("ECS_FIELD_UNKNOWN");
    }
    public bool Equals(EcsComponent? other) => other is not null && ComponentId == other.ComponentId && _fields.AsSpan().SequenceEqual(other._fields);
    public override bool Equals(object? obj) => obj is EcsComponent component && Equals(component);
    public override int GetHashCode() => ComponentId.GetHashCode();
}

public sealed class EcsEntityDefinition
{
    private readonly EcsComponent[] _components;
    public EntityId Id { get; }
    public string Name { get; }
    public EcsComponent[] Components => (EcsComponent[])_components.Clone();
    internal ReadOnlySpan<EcsComponent> ComponentSpan => _components;
    public EcsEntityDefinition(EntityId id, string name, IEnumerable<EcsComponent>? components = null)
    {
        Id = id; Name = name;
        _components = (components ?? []).Take(EcsWorld.MaximumSchemas + 1).OrderBy(c => c?.ComponentId).ToArray()!;
        if (!id.IsValid || _components.Length > EcsWorld.MaximumSchemas) throw new EcsException("ECS_ENTITY");
        EcsValidation.Name(name);
        ComponentId previous = default;
        foreach (var component in _components)
        { if (component is null || component.ComponentId == previous) throw new EcsException("ECS_COMPONENT_DUPLICATE"); previous = component.ComponentId; }
    }
}

/// <summary>World-local slot/generation. Resolve UUID again after crossing an owner boundary.</summary>
public readonly record struct EcsEntityHandle(int Index, uint Generation);
public sealed record EcsEntityState(EntityId Id, string Name, EcsEntityHandle Handle, EcsComponent[] Components);
public sealed record EcsStepResult(long Tick, EcsEntityState[] Entities);
public enum EcsCommandKind : uint { Create = 1, Destroy = 2, Add = 3, Remove = 4, Set = 5 }
public sealed record EcsCommand(EcsCommandKind Kind, EcsEntityHandle Handle = default,
    EcsEntityDefinition? Entity = null, EcsComponent? Component = null, ComponentId ComponentId = default);

public sealed class EcsSystemDefinition
{
    private readonly ComponentId[] _reads, _writes;
    public string Name { get; }
    public ComponentId[] Reads => (ComponentId[])_reads.Clone();
    public ComponentId[] Writes => (ComponentId[])_writes.Clone();
    public bool UsesRandom { get; }
    public bool AllowsStructure { get; }
    public EcsSystemDefinition(string name, IEnumerable<ComponentId>? reads = null, IEnumerable<ComponentId>? writes = null,
        bool usesRandom = false, bool allowsStructure = false)
    {
        EcsValidation.Name(name); Name = name; UsesRandom = usesRandom; AllowsStructure = allowsStructure;
        _reads = (reads ?? []).Take(EcsWorld.MaximumSchemas + 1).Order().ToArray();
        _writes = (writes ?? []).Take(EcsWorld.MaximumSchemas + 1).Order().ToArray();
        if (_reads.Length > EcsWorld.MaximumSchemas || _writes.Length > EcsWorld.MaximumSchemas
            || _reads.Any(x => !x.IsValid) || _writes.Any(x => !x.IsValid)
            || _reads.Distinct().Count() != _reads.Length || _writes.Distinct().Count() != _writes.Length)
            throw new EcsException("ECS_SYSTEM_ACCESS");
    }
    internal bool CanRead(ComponentId id) => Array.BinarySearch(_reads, id) >= 0 || CanWrite(id);
    internal bool CanWrite(ComponentId id) => Array.BinarySearch(_writes, id) >= 0;
}
/// <summary>Invocation-only gameplay delegate. It is never stored or serialized by EcsWorld.</summary>
public sealed record EcsSystemInvocation(string Name, Action<EcsSystemContext> Execute);

internal static class EcsValidation
{
    internal static readonly UTF8Encoding Utf8 = new(false, true);
    internal static void Name(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 128 || value.Any(char.IsControl)) throw new EcsException("ECS_NAME");
        try { if (Utf8.GetByteCount(value) > 512) throw new EcsException("ECS_NAME"); }
        catch (EncoderFallbackException) { throw new EcsException("ECS_UNICODE"); }
    }
    internal static void Value(EcsFieldSchema field, EcsValue value)
    {
        if (value.Kind != field.Kind) throw new EcsException("ECS_VALUE_KIND");
        switch (value.Kind)
        {
            case EcsValueKind.Int64:
                if (value.Text is not null || value.Reference is not null || value.Raw < field.MinimumRaw || value.Raw > field.MaximumRaw) throw new EcsException("ECS_VALUE_RANGE");
                break;
            case EcsValueKind.Boolean:
                if (value.Raw is not (0 or 1) || value.Text is not null || value.Reference is not null) throw new EcsException("ECS_VALUE_BOOLEAN");
                break;
            case EcsValueKind.EntityReference:
                if (value.Raw != 0 || value.Text is not null || value.Reference is { IsValid: false }) throw new EcsException("ECS_VALUE_REFERENCE");
                break;
            case EcsValueKind.String:
                if (value.Raw != 0 || value.Reference is not null || value.Text is null || value.Text.Length > field.MaximumLength) throw new EcsException("ECS_VALUE_STRING");
                try { if (Utf8.GetByteCount(value.Text) > 1024) throw new EcsException("ECS_VALUE_STRING"); }
                catch (EncoderFallbackException) { throw new EcsException("ECS_UNICODE"); }
                break;
            default: throw new EcsException("ECS_VALUE_KIND");
        }
    }
}
