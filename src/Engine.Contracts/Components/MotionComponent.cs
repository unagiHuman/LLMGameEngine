namespace Engine.Contracts;

// W9 restricted C# definition. IDs and metadata preserve the W5 contract verbatim.
[ComponentContract("30000000-0000-4000-8000-000000000001", "one-axis-sphere", 1, 1)]
public readonly partial record struct MotionComponent
{
    [FieldContract("40000000-0000-4000-8000-000000000001", "position", "fix64-decimal-string", "m", "0", "-9223372036854775808", "9223372036854775807", 128, 1, 1, true)]
    public long PositionRaw { get; init; }

    [FieldContract("40000000-0000-4000-8000-000000000002", "velocity", "fix64-decimal-string", "m/s", "0", "-9223372036854775808", "9223372036854775807", 128, 1, 1, true)]
    public long VelocityRaw { get; init; }

    [FieldContract("40000000-0000-4000-8000-000000000003", "radius", "fix64-decimal-string", "m", "0.5", "1", "9223372036854775807", 128, 1, 1, true)]
    public long RadiusRaw { get; init; }

    [FieldContract("40000000-0000-4000-8000-000000000004", "reference", "entity-id-or-null", "none", "null", null, null, 36, 1, 1, false)]
    public EntityId? Reference { get; init; }

    [FieldContract("40000000-0000-4000-8000-000000000005", "name", "display-name-string", "none", "Entity", null, null, 128, 1, 1, true)]
    public string Name { get; init; }
}
