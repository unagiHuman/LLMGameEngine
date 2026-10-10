namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    /// <summary>Plane rows computed during the last successful Tick. Not saved.</summary>
    public long LastPlaneContactRowBuildCount { get; private set; }
    /// <summary>Exact Plane rows reused during the last successful Tick, including empty rows. Not saved.</summary>
    public long LastPlaneContactRowReuseCount { get; private set; }

    private PlaneContactRows? _planeContactRows;
    private long _planeContactRowBuildCount, _planeContactRowReuseCount;

    private Func<ContactBody, RigidPlane, RigidContact[]>? PlaneContactRowProvider()
    {
        // Eligibility is the same restricted preparation profile as the Tick
        // receipt. This cache proves geometry alone, never current validation.
        if (_planes.Length == 0 || !LargePrimitivePreparationProfile())
        {
            _planeContactRows = null;
            return null;
        }
        if (_planeContactRows is not { } rows || !rows.MatchesTopology(_indices, _planes))
            _planeContactRows = new PlaneContactRows(_indices, _planes);
        return PreparedPlaneContactRow;
    }

    // ContactsFor runs on the coordinator; solver workers consume its completed
    // contact array. No worker receives this owner-bound provider or its cache.
    private RigidContact[] PreparedPlaneContactRow(ContactBody body, RigidPlane plane)
    {
        var rows = _planeContactRows!;
        if (rows.TryRead(body, plane, out var contacts))
        {
            // Full canonical Body validation and current pair filtering have
            // already run in their original order. Retain these row guards too.
            RigidCollision.ValidatePlane(plane);
            if (body.State.Definition.Id == plane.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
            IncrementPreparationCounter(ref _planeContactRowReuseCount);
            return contacts;
        }
        contacts = body.Geometry is null
            ? RigidCollision.AgainstPlane(body.State, plane)
            : RigidShapeCollision.AgainstPlane(body, plane);
        // A throwing Narrow call never supplies a row, including partial data.
        rows.Remember(body, plane, contacts);
        IncrementPreparationCounter(ref _planeContactRowBuildCount);
        return contacts;
    }

    // The table has at most one immutable row per accepted Body/Plane ID pair.
    // Fork wrappers share the read-only table and entries, then detach before
    // their first successful row replacement. Returned assembled contacts copy
    // these value-type rows; the cached arrays are never published or modified.
    private sealed class PlaneContactRows
    {
        private readonly Dictionary<uint, int> _indices;
        private readonly RigidPlane[] _planes;
        private readonly int _maximumRows;
        private Dictionary<(uint Body, uint Plane), Row> _rows = new();
        private bool _shared;

        internal PlaneContactRows(Dictionary<uint, int> indices, RigidPlane[] planes)
        {
            _indices = indices; _planes = planes;
            _maximumRows = checked(indices.Count * planes.Length);
        }

        private PlaneContactRows(PlaneContactRows source)
        {
            _indices = source._indices; _planes = source._planes;
            _maximumRows = source._maximumRows; _rows = source._rows;
            source._shared = _shared = true;
        }

        internal PlaneContactRows Fork() => new(this);
        internal bool MatchesTopology(Dictionary<uint, int> indices, RigidPlane[] planes)
            => ReferenceEquals(_indices, indices) && ReferenceEquals(_planes, planes);

        internal bool TryRead(ContactBody body, RigidPlane plane, out RigidContact[] contacts)
        {
            if (_rows.TryGetValue((body.State.Definition.Id, plane.Id), out var row) && row.Matches(body, plane))
            {
                contacts = row.Contacts;
                return true;
            }
            contacts = null!;
            return false;
        }

        internal void Remember(ContactBody body, RigidPlane plane, RigidContact[] contacts)
        {
            var key = (body.State.Definition.Id, plane.Id);
            // Accepted-topology callers can only reach existing owned IDs. A
            // nonmatching/future caller keeps its Narrow result without caching.
            bool ownedPlane = false;
            foreach (var owned in _planes) if (owned.Id == plane.Id) { ownedPlane = true; break; }
            if (!_indices.ContainsKey(key.Item1) || !ownedPlane
                || !_rows.ContainsKey(key) && _rows.Count >= _maximumRows) return;
            if (_shared)
            {
                _rows = new Dictionary<(uint Body, uint Plane), Row>(_rows);
                _shared = false;
            }
            _rows[key] = new Row(body, plane, contacts);
        }

        private sealed class Row(ContactBody body, RigidPlane plane, RigidContact[] contacts)
        {
            internal readonly RigidContact[] Contacts = contacts;
            // Full raw state includes Definition, pose, velocity and momentum.
            // Geometry reference equality permits only stricter cache misses.
            internal bool Matches(ContactBody current, RigidPlane currentPlane)
                => plane == currentPlane && body.State == current.State
                    && body.IsStatic == current.IsStatic && ReferenceEquals(body.Geometry, current.Geometry)
                    && body.IsKinematic == current.IsKinematic
                    && body.KinematicYawRateRaw == current.KinematicYawRateRaw
                    && body.KinematicAngularVelocity == current.KinematicAngularVelocity
                    && body.CoupledControllerContext == current.CoupledControllerContext;
        }
    }
}
