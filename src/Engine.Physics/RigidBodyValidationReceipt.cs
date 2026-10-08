namespace Engine.Physics;

// A private ordinary position phase owns this successful-validation receipt.
// No receipt crosses the phase, worker thread, load, or snapshot boundary.
internal sealed class RigidBodyValidationReceipt : IDisposable
{
    [ThreadStatic] private static RigidBodyValidationReceipt? _current;
    internal static RigidBodyValidationReceipt? Current => _current;

    private readonly RigidBodyValidationReceipt? _previous;
    private readonly int _capacity;
    private readonly Dictionary<uint, Entry> _bodies = new();
    private bool _disposed;
    private readonly record struct Entry(ContactBody Body, bool AngularSpeedValidated);

    private RigidBodyValidationReceipt(int capacity)
    {
        _capacity = capacity;
        _previous = _current;
        _current = this;
    }

    internal static RigidBodyValidationReceipt Begin(int capacity) => new(capacity);

    internal bool TryReuse(ContactBody body, bool validateAngularSpeed)
        => _bodies.TryGetValue(body.State.Definition.Id, out var entry)
            && Same(entry.Body, body) && (!validateAngularSpeed || entry.AngularSpeedValidated);

    internal void Remember(ContactBody body, bool validateAngularSpeed)
    {
        uint id = body.State.Definition.Id;
        if (_bodies.TryGetValue(id, out var previous))
        {
            bool strict = validateAngularSpeed || Same(previous.Body, body) && previous.AngularSpeedValidated;
            _bodies[id] = new(body, strict);
        }
        else if (_bodies.Count < _capacity) _bodies.Add(id, new(body, validateAngularSpeed));
    }

    private static bool Same(ContactBody a, ContactBody b)
        => a.State == b.State && ReferenceEquals(a.Geometry, b.Geometry) && a.IsStatic == b.IsStatic
            && a.IsKinematic == b.IsKinematic && a.KinematicYawRateRaw == b.KinematicYawRateRaw
            && a.KinematicAngularVelocity == b.KinematicAngularVelocity
            && a.CoupledControllerContext == b.CoupledControllerContext;

    public void Dispose()
    {
        if (_disposed) return;
        _current = _previous;
        _bodies.Clear();
        _disposed = true;
    }
}
