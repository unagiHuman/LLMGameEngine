using System.Collections.ObjectModel;

namespace Engine.Contracts;

/// <summary>Deterministic authoring diagnostic. Path is an RFC 6901 JSON pointer; root is empty.</summary>
public sealed record AuthoringDiagnostic(string Code, string Path, string Message);

/// <summary>Readonly one-axis numeric IR; raw integers never pass through floating point.</summary>
public sealed record AuthoringEntityIr(EntityId Id, string Name, long PositionRaw, long VelocityRaw,
    long RadiusRaw, EntityId? Reference);

/// <summary>Maps authoring identity to canonical compilation order, not a Runtime index/generation handle.</summary>
public readonly record struct CompileMapEntry(EntityId AuthoringId, int Ordinal);

/// <summary>W5 scene v1 IR. Copies input collections and exposes readonly canonical entity order.</summary>
public sealed class SceneIr
{
    public SceneIr(int schemaVersion, long revision, string sceneId, string numericContract,
        IEnumerable<AuthoringEntityIr> entities)
    {
        SchemaVersion = schemaVersion;
        Revision = revision;
        SceneId = sceneId;
        NumericContract = numericContract;
        var ordered = entities.OrderBy(entity => entity.Id).ToArray();
        Entities = Array.AsReadOnly(ordered);
        CompileMap = Array.AsReadOnly(ordered.Select((entity, index) =>
            new CompileMapEntry(entity.Id, index)).ToArray());
    }

    public int SchemaVersion { get; }
    public long Revision { get; }
    public string SceneId { get; }
    public string NumericContract { get; }
    public ReadOnlyCollection<AuthoringEntityIr> Entities { get; }
    public ReadOnlyCollection<CompileMapEntry> CompileMap { get; }
}

public sealed record FieldDescriptor(FieldId Id, string Name, string ValueType, string Unit,
    string DefaultValue, string? MinimumRaw, string? MaximumRaw, int MaximumLength,
    int Version, int MigrationVersion, bool Required);

public sealed class ComponentDescriptor
{
    public ComponentDescriptor(ComponentId id, string name, int version, int migrationVersion,
        IEnumerable<FieldDescriptor> fields)
    {
        Id = id;
        Name = name;
        Version = version;
        MigrationVersion = migrationVersion;
        Fields = Array.AsReadOnly(fields.ToArray());
    }
    public ComponentId Id { get; }
    public string Name { get; }
    public int Version { get; }
    public int MigrationVersion { get; }
    public ReadOnlyCollection<FieldDescriptor> Fields { get; }
}

/// <summary>Scene v1 limits and aliases. Motion metadata is generated from its W9 C# definition.</summary>
public static class SceneSchema
{
    public const int Version = 1;
    public const int MigrationVersion = 1;
    public const int MaximumInputBytes = 65536;
    public const int MaximumEntities = 256;
    public const int MaximumNameLength = 128;
    public const string NumericContract = "fix64-q32.32-rne-checked-v1-prototype";
    public static ComponentId MotionComponentId => Motion.Id;
    public static FieldId PositionFieldId => Motion.Fields[0].Id;
    public static FieldId VelocityFieldId => Motion.Fields[1].Id;
    public static FieldId RadiusFieldId => Motion.Fields[2].Id;
    public static FieldId ReferenceFieldId => Motion.Fields[3].Id;
    public static FieldId NameFieldId => Motion.Fields[4].Id;
    public static ComponentDescriptor Motion => MotionComponentContract.Descriptor;
}
