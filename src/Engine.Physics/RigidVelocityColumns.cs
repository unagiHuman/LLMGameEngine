using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// One private velocity phase. Only referenced bodies are packed; metadata and
// immutable pose stay separate from the six mutable numeric columns. No receipt
// crosses a pose change, worker owner, Step, Fork or public snapshot.
internal sealed class RigidVelocityColumns
{
    private readonly Dictionary<uint, int> _slots = [];
    private ContactBody[] _pose = [];
    private int[] _candidate = [];
    private long[] _vx = [], _vy = [], _vz = [], _lx = [], _ly = [], _lz = [];
    private long[] _px = [], _py = [], _pz = [], _mass = [];
    private PhysicsMatrix3[] _rotation = [], _transpose = [], _inverse = [];
    private bool[] _ready = [], _hasOmega = [], _hasResponse = [];
    private bool[] _boxPoseValidationEligible = [];
    private int[] _boxPoseValidationThread = [], _boxPoseValidationReuses = [];
    private bool _reuseBoxPoseValidation;
    private PhysicsVector3[] _lastMomentum = [], _omega = [], _lastVector = [], _response = [];
    internal int Count { get; private set; }
    internal int ActiveCount { get; private set; }
    internal int PoseValidationReuses
    {
        get
        {
            if (!_reuseBoxPoseValidation) return 0;
            int total = 0;
            for (int i = 0; i < Count; i++) total += _boxPoseValidationReuses[i];
            return total;
        }
    }
    internal bool TrySlot(uint id, out int slot) => _slots.TryGetValue(id, out slot);

    internal void Begin(int capacity, bool reuseBoxPoseValidation = false)
    {
        Array.Clear(_pose, 0, Count); Array.Clear(_ready, 0, Count);
        Array.Clear(_hasOmega, 0, Count); Array.Clear(_hasResponse, 0, Count);
        Array.Clear(_boxPoseValidationThread); Array.Clear(_boxPoseValidationReuses);
        _reuseBoxPoseValidation = reuseBoxPoseValidation;
        _slots.Clear(); Count = ActiveCount = 0;
        // Reserve the referenced upper bound once. Tiny independent islands
        // must not each allocate 32 slots in every numeric column.
        if (_pose.Length < capacity) Grow(capacity);
        if (reuseBoxPoseValidation) GrowPoseValidation(_pose.Length);
        _slots.EnsureCapacity(capacity);
    }
    internal int Add(ContactBody body, int candidateIndex)
    {
        if (_slots.TryGetValue(body.State.Definition.Id, out int held)) return held;
        int i = Count; if (i == _pose.Length) Grow(Math.Max(1, checked(i * 2)));
        Count++; _slots.Add(body.State.Definition.Id, i); _pose[i] = body; _candidate[i] = candidateIndex;
        _px[i] = body.State.Position.XRaw; _py[i] = body.State.Position.YRaw; _pz[i] = body.State.Position.ZRaw;
        _mass[i] = body.State.Definition.MassRaw;
        if (_reuseBoxPoseValidation)
            _boxPoseValidationEligible[i] = body.Geometry is { ShapeKind: RigidGeometryKind.Box }
                && !body.IsStatic && !body.IsKinematic && body.KinematicYawRateRaw == 0
                && body.KinematicAngularVelocity == default && !body.CoupledControllerContext;
        Write(i, body.State.Velocity, body.State.AngularMomentum);
        if (!body.IsStatic) ActiveCount++;
        return i;
    }
    private void Grow(int size)
    {
        Array.Resize(ref _pose, size); Array.Resize(ref _candidate, size);
        Array.Resize(ref _vx, size); Array.Resize(ref _vy, size); Array.Resize(ref _vz, size);
        Array.Resize(ref _lx, size); Array.Resize(ref _ly, size); Array.Resize(ref _lz, size);
        Array.Resize(ref _px, size); Array.Resize(ref _py, size); Array.Resize(ref _pz, size); Array.Resize(ref _mass, size);
        Array.Resize(ref _rotation, size); Array.Resize(ref _transpose, size); Array.Resize(ref _inverse, size);
        Array.Resize(ref _ready, size); Array.Resize(ref _hasOmega, size); Array.Resize(ref _hasResponse, size);
        if (_reuseBoxPoseValidation) GrowPoseValidation(size);
        Array.Resize(ref _lastMomentum, size); Array.Resize(ref _omega, size); Array.Resize(ref _lastVector, size); Array.Resize(ref _response, size);
    }
    private void GrowPoseValidation(int size)
    {
        if (_boxPoseValidationEligible.Length >= size) return;
        Array.Resize(ref _boxPoseValidationEligible, size); Array.Resize(ref _boxPoseValidationThread, size);
        Array.Resize(ref _boxPoseValidationReuses, size);
    }
    internal bool Writable(int i) => !_pose[i].IsStatic;
    internal PhysicsVector3 Position(int i) => new(_px[i], _py[i], _pz[i]);
    internal PhysicsVector3 Velocity(int i) => new(_vx[i], _vy[i], _vz[i]);
    internal PhysicsVector3 Momentum(int i) => new(_lx[i], _ly[i], _lz[i]);
    internal ContactBody Body(int i, PhysicsVector3 velocity, PhysicsVector3 momentum)
        => _pose[i] with { State = _pose[i].State with { Velocity = velocity, AngularMomentum = momentum } };
    internal ContactBody Body(int i) => Body(i, Velocity(i), Momentum(i));
    internal void Write(int i, PhysicsVector3 velocity, PhysicsVector3 momentum)
    { _vx[i] = velocity.XRaw; _vy[i] = velocity.YRaw; _vz[i] = velocity.ZRaw; _lx[i] = momentum.XRaw; _ly[i] = momentum.YRaw; _lz[i] = momentum.ZRaw; }
    internal void Flush(ContactBody[] candidate)
    {
        for (int i = 0; i < Count; i++) if (Writable(i)) candidate[_candidate[i]] = Body(i);
    }
    private void Prepare(int i)
    {
        if (_ready[i]) return;
        var b = _pose[i]; PhysicsMatrix3 rotation, inverse;
        if (b.Geometry is { } geometry)
        { rotation = geometry.MatrixForOrientation(b.State.Orientation); inverse = RigidShapeMassProperties.BodyInverseInertia(b); }
        else
        {
            // Raw bodies evaluate inertia before orientation, unlike Geometry.
            var diagonal = FreeRigidBodyWorld.BodyInverseInertia(b.State.Definition);
            inverse = PhysicsMatrix3.Diagonal(diagonal.XRaw, diagonal.YRaw, diagonal.ZRaw);
            rotation = b.State.Definition.Shape == RigidShape.Sphere ? default : b.State.Orientation.ToMatrix3();
        }
        _rotation[i] = rotation; _inverse[i] = inverse; _transpose[i] = rotation.Transpose(); _ready[i] = true;
    }
    internal PhysicsVector3 InverseResponse(int i, PhysicsVector3 vector)
    {
        if (!Writable(i)) return default;
        if (_hasResponse[i] && _lastVector[i] == vector) return _response[i];
        Prepare(i);
        var result = _pose[i].Geometry is null && _pose[i].State.Definition.Shape == RigidShape.Sphere
            ? vector * Fix64.FromRaw(_inverse[i].M11Raw)
            : _rotation[i].Transform(_inverse[i].Transform(_transpose[i].Transform(vector)));
        _lastVector[i] = vector; _response[i] = result; _hasResponse[i] = true; return result;
    }
    internal PhysicsVector3 Omega(int i, PhysicsVector3 momentum)
    {
        if (!Writable(i)) return default;
        if (_hasOmega[i] && _lastMomentum[i] == momentum) return _omega[i];
        var result = InverseResponse(i, momentum);
        _lastMomentum[i] = momentum; _omega[i] = result; _hasOmega[i] = true; return result;
    }
    internal Fix64 InverseMass(int i) => Writable(i) ? Fix64.One / Fix64.FromRaw(_mass[i]) : Fix64.Zero;
    internal void Apply(int i, ref PhysicsVector3 velocity, ref PhysicsVector3 momentum, PhysicsVector3 impulse, PhysicsVector3 point, bool deferAngularSpeed)
    {
        if (!Writable(i)) return;
        if (impulse == default && _mass[i] > 0) _ = point - Position(i);
        else
        { velocity += impulse / Fix64.FromRaw(_mass[i]); momentum += PhysicsVector3.Cross(point - Position(i), impulse); }
        if (_reuseBoxPoseValidation && _boxPoseValidationEligible[i] && deferAngularSpeed)
        {
            int thread = Environment.CurrentManagedThreadId;
            if (_boxPoseValidationThread[i] == thread)
            {
                // Pose/definition/Geometry/flags are immutable in this phase.
                // Only a complete successful validation on this same worker
                // permits skipping them. Keep V -> L bounds on every impulse;
                // an angular-speed request always uses the full old validator.
                DynamicsMath.Bound(velocity, 32 * Fix64.Scale);
                DynamicsMath.Bound(momentum, 4096 * Fix64.Scale);
                _boxPoseValidationReuses[i]++;
                return;
            }
            RigidContactSolver.Validate(Body(i, velocity, momentum), false);
            _boxPoseValidationThread[i] = thread;
            return;
        }
        RigidContactSolver.Validate(Body(i, velocity, momentum), !deferAngularSpeed);
    }
}
