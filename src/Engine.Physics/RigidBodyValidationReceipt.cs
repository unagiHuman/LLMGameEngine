namespace Engine.Physics;

// A private ordinary position phase or restricted large primitive Tick owns
// this successful-validation receipt. No receipt crosses that owner scope,
// worker thread, load, or snapshot boundary; nested scopes restore Current.
internal sealed class RigidBodyValidationReceipt : IDisposable
{
    [ThreadStatic] private static RigidBodyValidationReceipt? _current;
    internal static RigidBodyValidationReceipt? Current => _current;

    private readonly RigidBodyValidationReceipt? _previous;
    private readonly int _capacity;
    private readonly Dictionary<uint, Entry> _bodies = new();
    // This receipt is independent of successful Body validation. It covers
    // only the exact quaternion's successful pure matrix calculation.
    private readonly Dictionary<RigidGeometry, OrientationMatrixEntry> _orientationMatrices
        = new(ReferenceEqualityComparer.Instance);
    private bool _disposed;
    private readonly record struct Entry(ContactBody Body, bool AngularSpeedValidated);
    private readonly record struct OrientationMatrixEntry(PhysicsQuaternion Orientation, PhysicsMatrix3 Matrix);

    private RigidBodyValidationReceipt(int capacity)
    {
        _capacity = capacity;
        _previous = _current;
        _current = this;
    }

    internal static RigidBodyValidationReceipt Begin(int capacity) => new(capacity);

    internal bool TryReuse(ContactBody body, bool validateAngularSpeed)
    {
        if (!_bodies.TryGetValue(body.State.Definition.Id, out var entry) ||
            validateAngularSpeed && !entry.AngularSpeedValidated) return false;
        if (Same(entry.Body, body)) return true;
        // In the raw dynamic path only V and position can change without
        // affecting orientation, inverse inertia or omega. A miss (including
        // either bound) must replay the complete validator in its old order.
        if (body.IsStatic || body.IsKinematic || body.Geometry is not null ||
            !Same(entry.Body, body with { State = body.State with {
                Velocity = entry.Body.State.Velocity, Position = entry.Body.State.Position } })) return false;
        return Within(body.State.Position, 1024L << 32) && Within(body.State.Velocity, 32L << 32);

        static bool Within(PhysicsVector3 value, long max) => value.XRaw >= -max && value.XRaw <= max &&
            value.YRaw >= -max && value.YRaw <= max && value.ZRaw >= -max && value.ZRaw <= max;
    }

    // A completed Body validation also proves its immutable definition and
    // exact pose. Velocity and momentum remain unproved after either changes;
    // shape validation must still check their bounds and requested angular
    // speed, followed by the caller's kinematic/static checks.
    internal bool TryReuseShapePose(ContactBody body)
        => body.Geometry is not null && _bodies.TryGetValue(body.State.Definition.Id, out var entry)
            && entry.Body.State.Definition == body.State.Definition
            && entry.Body.State.Position == body.State.Position
            && entry.Body.State.Orientation == body.State.Orientation
            && ReferenceEquals(entry.Body.Geometry, body.Geometry)
            && entry.Body.IsStatic == body.IsStatic && entry.Body.IsKinematic == body.IsKinematic
            && entry.Body.KinematicYawRateRaw == body.KinematicYawRateRaw
            && entry.Body.KinematicAngularVelocity == body.KinematicAngularVelocity
            && entry.Body.CoupledControllerContext == body.CoupledControllerContext;

    internal bool TryReadOrientationMatrix(RigidGeometry geometry, PhysicsQuaternion orientation,
        out PhysicsMatrix3 matrix, out bool canRemember)
    {
        if (_orientationMatrices.TryGetValue(geometry, out var entry))
        {
            canRemember = true;
            if (entry.Orientation == orientation) { matrix = entry.Matrix; return true; }
        }
        else canRemember = _orientationMatrices.Count < _capacity;
        matrix = default; return false;
    }

    internal void RememberOrientationMatrix(RigidGeometry geometry, PhysicsQuaternion orientation, PhysicsMatrix3 matrix)
    {
        if (_orientationMatrices.Count < _capacity || _orientationMatrices.ContainsKey(geometry))
            _orientationMatrices[geometry] = new(orientation, matrix);
    }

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
        _orientationMatrices.Clear();
        _disposed = true;
    }
}
