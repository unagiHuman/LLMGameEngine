namespace Engine.Core.Jobs;

/// <summary>A dependency belonging to one <see cref="JobGraph"/>. Handles are transient.</summary>
public readonly struct JobHandle : IEquatable<JobHandle>
{
    private readonly object? _owner;
    public int JobIndex { get; }

    internal JobHandle(object owner, int jobIndex)
    {
        _owner = owner;
        JobIndex = jobIndex;
    }

    internal bool BelongsTo(object owner) => ReferenceEquals(_owner, owner);

    public bool Equals(JobHandle other) => ReferenceEquals(_owner, other._owner) && JobIndex == other.JobIndex;
    public override bool Equals(object? obj) => obj is JobHandle other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(_owner, JobIndex);
    public static bool operator ==(JobHandle left, JobHandle right) => left.Equals(right);
    public static bool operator !=(JobHandle left, JobHandle right) => !left.Equals(right);
}
