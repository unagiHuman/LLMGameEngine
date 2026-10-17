using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;

namespace Engine.Simulation.Authoring;

public sealed class LogicAuthoringException(string code, string subject) : Exception($"{code}: {subject}")
{
    public string Code { get; } = code;
    public string Subject { get; } = subject;
}

internal static class LogicIdentity
{
    internal static void Key(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length is < 1 or > 80 || value.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_')))
            throw new LogicAuthoringException("LOGIC_KEY", value);
    }

    // Keys are persistent identities, not display names. Changing a key is a schema change.
    internal static string Uuid(string domain, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("engine.logic.v1\0" + domain + "\0" + key));
        return new Guid(hash.AsSpan(0, 16)).ToString("D");
    }

    internal static string ValueText(EcsValue value) => value.Kind switch
    {
        EcsValueKind.Int64 => value.Raw.ToString(CultureInfo.InvariantCulture),
        EcsValueKind.Boolean => value.Raw == 1 ? "true" : "false",
        EcsValueKind.String => value.Text!,
        EcsValueKind.EntityReference => value.Reference?.ToString() ?? "null",
        _ => throw new EcsException("ECS_VALUE_KIND")
    };
}

/// <summary>A logical state declaration. Its fields are frozen on first use; values live only in EcsWorld.</summary>
public sealed class LogicState
{
    private readonly List<EcsFieldSchema> fields = [];
    private EcsComponentSchema? schema;
    public string Key { get; }
    public int Version { get; }
    internal ComponentId Id { get; }

    public LogicState(string key, int version = 1)
    {
        LogicIdentity.Key(key);
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
        Key = key;
        Version = version;
        Id = ComponentId.Parse(LogicIdentity.Uuid("state", key));
    }

    public LogicField<long> Int64(string key, long initial = 0, long minimum = long.MinValue,
        long maximum = long.MaxValue, string unit = "none") => Add<long>(key, EcsValueKind.Int64,
        EcsValue.FromInt64(initial), EcsValue.FromInt64, static value => value.Raw, minimum, maximum, unit: unit);

    public LogicField<bool> Boolean(string key, bool initial = false) => Add<bool>(key, EcsValueKind.Boolean,
        EcsValue.FromBoolean(initial), EcsValue.FromBoolean, static value => value.Raw == 1);

    public LogicField<string> Text(string key, string initial = "", int maximumLength = 256) => Add<string>(key,
        EcsValueKind.String, EcsValue.FromString(initial), EcsValue.FromString, static value => value.Text!, maximumLength: maximumLength);

    public LogicField<EntityId?> Reference(string key) => Add<EntityId?>(key, EcsValueKind.EntityReference,
        EcsValue.FromEntity(null), EcsValue.FromEntity, static value => value.Reference);

    private LogicField<T> Add<T>(string key, EcsValueKind kind, EcsValue initial, Func<T, EcsValue> encode,
        Func<EcsValue, T> decode, long minimum = long.MinValue, long maximum = long.MaxValue,
        int maximumLength = 256, string unit = "none")
    {
        LogicIdentity.Key(key);
        if (schema is not null) throw new LogicAuthoringException("LOGIC_STATE_FROZEN", Key);
        if (fields.Count >= EcsWorld.MaximumFields) throw new LogicAuthoringException("LOGIC_FIELD_CAPACITY", Key);
        if (fields.Any(field => field.Name == key)) throw new LogicAuthoringException("LOGIC_FIELD_DUPLICATE", Key + "." + key);
        var field = new EcsFieldSchema(FieldId.Parse(LogicIdentity.Uuid("field", Key + "/" + key)),
            key, kind, initial, minimum, maximum, maximumLength, unit);
        // Validate the candidate before mutating the declaration.
        _ = new EcsComponentSchema(Id, Key, Version, fields.Append(field));
        fields.Add(field);
        return new LogicField<T>(this, field, encode, decode);
    }

    internal EcsComponentSchema Schema => schema ??= new EcsComponentSchema(Id, Key, Version, fields);

    /// <summary>Create an immutable initial value, with unspecified fields filled from their declared defaults.</summary>
    public LogicStateValue Create(params LogicAssignment[] assignments)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        var values = Schema.DefaultComponent().Fields;
        var seen = new HashSet<FieldId>();
        foreach (var assignment in assignments)
        {
            if (assignment is null || !ReferenceEquals(assignment.State, this))
                throw new LogicAuthoringException("LOGIC_FIELD_OWNER", Key);
            if (!seen.Add(assignment.Field.Id)) throw new LogicAuthoringException("LOGIC_FIELD_DUPLICATE", assignment.Field.Name);
            EcsValidation.Value(assignment.Field, assignment.Value);
            int index = Array.FindIndex(values, value => value.FieldId == assignment.Field.Id);
            if (index < 0) throw new LogicAuthoringException("LOGIC_FIELD_OWNER", Key);
            values[index] = new(assignment.Field.Id, assignment.Value);
        }
        return new LogicStateValue(this, new EcsComponent(Id, values));
    }

    internal LogicStateDescription Describe() => new(Key, Version, Schema.Fields.Select(field =>
        new LogicFieldDescription(field.Name, field.Kind.ToString(), LogicIdentity.ValueText(field.Default), field.Unit,
            field.MinimumRaw.ToString(CultureInfo.InvariantCulture), field.MaximumRaw.ToString(CultureInfo.InvariantCulture),
            field.MaximumLength)).ToArray());
}

public sealed class LogicField<T>
{
    private readonly Func<T, EcsValue> encode;
    private readonly Func<EcsValue, T> decode;
    internal EcsFieldSchema Schema { get; }
    public LogicState State { get; }
    public string Key => Schema.Name;
    internal LogicField(LogicState state, EcsFieldSchema schema, Func<T, EcsValue> encode, Func<EcsValue, T> decode)
    { State = state; Schema = schema; this.encode = encode; this.decode = decode; }
    public LogicAssignment Value(T value)
    {
        EcsValue encoded = encode(value);
        EcsValidation.Value(Schema, encoded);
        return new LogicAssignment(State, Schema, encoded);
    }
    internal T Read(EcsComponent component) => decode(component.Get(Schema.Id));
    internal EcsComponent Write(EcsComponent component, T value)
    {
        var assignment = Value(value);
        var fields = component.Fields;
        int index = Array.FindIndex(fields, field => field.FieldId == Schema.Id);
        if (index < 0) throw new LogicAuthoringException("LOGIC_FIELD_OWNER", State.Key + "." + Key);
        fields[index] = new(Schema.Id, assignment.Value);
        return new EcsComponent(component.ComponentId, fields);
    }
}

public sealed class LogicAssignment
{
    internal LogicState State { get; }
    internal EcsFieldSchema Field { get; }
    internal EcsValue Value { get; }
    internal LogicAssignment(LogicState state, EcsFieldSchema field, EcsValue value)
    { State = state; Field = field; Value = value; }
}

public sealed class LogicStateValue
{
    internal LogicState State { get; }
    internal EcsComponent Component { get; }
    internal LogicStateValue(LogicState state, EcsComponent component) { State = state; Component = component; }
}

public sealed record LogicFieldDescription(string Key, string Kind, string Initial, string Unit,
    string Minimum, string Maximum, int MaximumLength);
public sealed record LogicStateDescription(string Key, int Version, LogicFieldDescription[] Fields);
