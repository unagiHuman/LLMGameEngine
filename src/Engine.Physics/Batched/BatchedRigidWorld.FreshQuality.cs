using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

// Last fresh final-pose contact build, including rejected candidate work. Derived
// observations only; public statistics and Snapshot authority are unchanged.
internal readonly record struct BatchedFreshQualityWork(bool Legacy, int CandidatePairs, int ExcludedPairs,
    int BoxBoxPairs, int GenericPairs, int BoxPlanePairs, int GenericPlanePairs, int PreparedBoxes, int ContactCount);

public sealed partial class BatchedRigidWorld
{
    private readonly record struct FreshOrderedContact(RigidContact Contact, int Ordinal);
    private static readonly Comparer<FreshOrderedContact> FreshContactOrder = Comparer<FreshOrderedContact>.Create(static (a, b) =>
    {
        int order = ContactOrder.Compare(a.Contact, b.Contact);
        // The original final contact builder uses stable LINQ ordering. Preserve
        // its original pair/plane insertion order even for complete key ties.
        return order != 0 ? order : a.Ordinal.CompareTo(b.Ordinal);
    });
    private RigidCollision.PreparedBox[] _freshPreparedBoxes = [];
    private bool[] _freshBoxPrepared = [];
    private RigidCollision.BoxWorkspace? _freshBoxWorkspace;
    private FreshOrderedContact[] _freshOrderedContacts = [];
    private RigidContact[] _freshContactOutput = [];
    private RigidContact[]? _freshLegacyContacts;
    private int _freshContactCount;
    private bool _legacyFreshQualityForProbe;
    private int _freshQualityContactLimitForProbe = MaximumContacts;
    internal BatchedFreshQualityWork FreshQualityWorkForProbe { get; private set; }
    internal RigidContact[] FreshQualityContactsForProbe => _freshLegacyContacts is { } legacy
        ? (RigidContact[])legacy.Clone() : _freshContactOutput.AsSpan(0, _freshContactCount).ToArray();

    internal void SetLegacyFreshQualityForProbe(bool legacy)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _legacyFreshQualityForProbe = legacy;
    }
    internal void SetFreshQualityContactLimitForProbe(int limit)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        if (limit < 0 || limit > MaximumContacts) throw new ArgumentOutOfRangeException(nameof(limit));
        _freshQualityContactLimitForProbe = limit;
    }

    private ReadOnlySpan<RigidContact> BuildFreshQualityContacts(BatchedBodyStore store)
    {
        store.RefreshAdapter(); _freshContactCount = 0; _freshLegacyContacts = null;
        FreshQualityWorkForProbe = default;
        // Preserve an enclosing legacy World's ambient collision-job scope.
        // Batched itself never installs it; that uncommon caller keeps its own
        // generic pair dispatch and failure ordering rather than being bypassed.
        if (_legacyFreshQualityForProbe || RigidContactBatchScope.Current is not null)
        {
            FreshQualityWorkForProbe = new(true, -1, -1, -1, -1, -1, -1, -1, -1);
            _freshLegacyContacts = RigidContactWorld.ContactsForAcceptedTopology(store.Adapter, _planes, _indices, _excluded,
                MaximumBodies, index: _candidateSpatialIndex, contactCapacity: _freshQualityContactLimitForProbe,
                candidateCapacity: MaximumPairs);
            _freshContactCount = _freshLegacyContacts.Length;
            // Per-kernel work is deliberately not invented for the old builder.
            FreshQualityWorkForProbe = new(true, _candidateSpatialIndex.Statistics.PairCount, -1, -1, -1, -1, -1, -1, _freshContactCount);
            return _freshLegacyContacts;
        }

        // Batched owns fixed, canonical topology. Retain the original complete
        // current Body checks and canonicalization before the independent final
        // broadphase, including after a failure, Load or accepted diagnostic read.
        var bodies = store.Adapter;
        var canonical = bodies;
        for (int i = 0; i < bodies.Length; i++)
        {
            var body = bodies[i]; var orientation = body.State.Orientation.Canonicalize();
            body = body with { State = body.State with { Orientation = orientation } };
            RigidContactSolver.Validate(body);
            if (orientation != bodies[i].State.Orientation)
            {
                if (ReferenceEquals(canonical, bodies)) canonical = (ContactBody[])bodies.Clone();
                canonical[i] = body;
            }
        }
        // No Solver pair list, old pose, warm contact, or swept envelope supplies
        // this independent proof. Keep the existing fresh tight-bounds BVH and
        // exactly its canonical pair order and bounded candidate diagnostic.
        _candidateSpatialIndex.Sync(canonical);
        var pairs = _candidateSpatialIndex.PairsBounded(null, false, MaximumPairs);
        bool boundedShapes = canonical.Any(static body => body.Geometry is not null);
        if (_freshPreparedBoxes.Length != canonical.Length)
        {
            _freshPreparedBoxes = new RigidCollision.PreparedBox[canonical.Length];
            _freshBoxPrepared = new bool[canonical.Length];
        }
        else Array.Clear(_freshBoxPrepared);
        int excludedPairs = 0, boxPairs = 0, genericPairs = 0, boxPlanes = 0, genericPlanes = 0, prepared = 0;
        try
        {
            foreach (var pair in pairs)
            {
                if (_excluded.Contains((pair.BodyA, pair.BodyB))) { excludedPairs++; continue; }
                int ai = _indices[pair.BodyA], bi = _indices[pair.BodyB];
                var a = canonical[ai]; var b = canonical[bi];
                if (a.State.Definition.Shape == RigidShape.Box && b.State.Definition.Shape == RigidShape.Box)
                {
                    PrepareFreshBox(ai, a, ref prepared); PrepareFreshBox(bi, b, ref prepared);
                    var workspace = _freshBoxWorkspace!; boxPairs++;
                    int count = RigidCollision.BetweenPreparedBoxes(_freshPreparedBoxes[ai], _freshPreparedBoxes[bi], workspace, workspace.Output);
                    AppendFreshContacts(workspace.Output[..count], boundedShapes);
                }
                else
                {
                    genericPairs++;
                    AppendFreshContacts(a.Geometry is null && b.Geometry is null ? RigidCollision.Between(a.State, b.State)
                        : RigidShapeCollision.BetweenOverlappingRoots(a, b), boundedShapes);
                }
            }
            for (int i = 0; i < canonical.Length; i++) if (!canonical[i].IsStatic)
                foreach (var plane in _planes)
                {
                    var body = canonical[i];
                    if (_excluded.Contains((Math.Min(body.State.Definition.Id, plane.Id), Math.Max(body.State.Definition.Id, plane.Id)))) continue;
                    if (body.State.Definition.Shape == RigidShape.Box)
                    {
                        PrepareFreshBox(i, body, ref prepared); var workspace = _freshBoxWorkspace!; boxPlanes++;
                        int count = RigidCollision.AgainstPlanePreparedBox(_freshPreparedBoxes[i], plane, workspace, workspace.Output);
                        AppendFreshContacts(workspace.Output[..count], boundedShapes);
                    }
                    else
                    {
                        genericPlanes++;
                        AppendFreshContacts(body.Geometry is null ? RigidCollision.AgainstPlane(body.State, plane)
                            : RigidShapeCollision.AgainstPlane(body, plane), boundedShapes);
                    }
                }
            Array.Sort(_freshOrderedContacts, 0, _freshContactCount, FreshContactOrder);
            if (_freshContactOutput.Length < _freshContactCount)
                Array.Resize(ref _freshContactOutput, _freshOrderedContacts.Length);
            for (int i = 0; i < _freshContactCount; i++) _freshContactOutput[i] = _freshOrderedContacts[i].Contact;
            return _freshContactOutput.AsSpan(0, _freshContactCount);
        }
        finally
        {
            FreshQualityWorkForProbe = new(false, pairs.Length, excludedPairs, boxPairs, genericPairs,
                boxPlanes, genericPlanes, prepared, _freshContactCount);
        }
    }

    private void PrepareFreshBox(int slot, ContactBody body, ref int prepared)
    {
        if (_freshBoxPrepared[slot]) return;
        // Fixed topology validation proves Geometry Box == Definition Box,
        // dimensions/pose unchanged and Child0. Mass/velocity/momentum are not
        // read by the accepted SAT/clip kernel, so the single-root legacy leaf
        // and this already validated root produce identical full contact fields.
        _freshPreparedBoxes[slot] = RigidCollision.PrepareBoxUnchecked(body.State);
        _freshBoxPrepared[slot] = true; _freshBoxWorkspace ??= new(); prepared++;
    }

    private void AppendFreshContacts(ReadOnlySpan<RigidContact> contacts, bool boundedShapes)
    {
        int required = checked(_freshContactCount + contacts.Length);
        // Keep the old guard at the same canonical pair/plane ordinal, before
        // proceeding to the next kernel. Its original shape/scale error codes
        // are different from the Solver buffer's BATCHED_CONTACT_COUNT.
        if ((boundedShapes || _freshQualityContactLimitForProbe != RigidDynamicsWorld.MaximumCache)
            && required > _freshQualityContactLimitForProbe)
            throw new RigidBodyException(boundedShapes ? "SHAPE_CONTACT_COUNT" : "WORLD_SCALE_CONTACT_COUNT");
        if (_freshOrderedContacts.Length < required)
            Array.Resize(ref _freshOrderedContacts, Math.Max(required, Math.Min(MaximumContacts, Math.Max(16, _freshOrderedContacts.Length * 2))));
        for (int i = 0; i < contacts.Length; i++)
            _freshOrderedContacts[_freshContactCount + i] = new(contacts[i], _freshContactCount + i);
        _freshContactCount = required;
    }
}
