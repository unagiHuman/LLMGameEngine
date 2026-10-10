using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string DiscreteJointPosition64ContractId = "physics-discrete-ballhinge-position64-existing-schur32-sequentialfallback-postpose-limitwarm-refresh-fixed-residuals-v1";
    public const string ConvergedJointPosition64ContractId = "physics-discrete-ballhinge-position64-sequential-pgs-complete-iteration-joint-first-current-contact-certificate-postpose-limitwarm-refresh-v2";
    public const string CoupledJointPosition64ContractId = "physics-discrete-ballhinge-acyclic-row64-position64-coupled-minimumdegree-symbolicfill-canonicalrowtie-rawldl-pivot64raw-linearresidual1024plus-l1rhs4096over-scale-globalcontact64-cold-nonnegative-pgs64-directedrawcertificate-slophalf-oneapply-commonposecap-scalequarter-inward1raw-postjointmetric-or-linearresidual-fulliterationpose-rollback-pgs-precertpose-skip-jointcertfirstmetric-reuse-postcomplete-current-contact-certificate-postpose-limitwarm-refresh-v3";
    public const int MaximumDiscreteJointPositionSnapshotBytes = MaximumScaleSnapshotBytes + 80;
    public const int MaximumLargeDiscreteJointPositionSnapshotBytes = MaximumLargeScaleSnapshotBytes + 80;
    private bool _discreteJointPosition64Enabled;
    private bool _convergedJointPosition64Enabled;
    private bool _coupledJointPosition64Enabled;
    public bool DiscreteJointPosition64Enabled => _discreteJointPosition64Enabled;
    public bool ConvergedJointPosition64Enabled => _convergedJointPosition64Enabled;
    public bool CoupledJointPosition64Enabled => _coupledJointPosition64Enabled;
    /// <summary>Position iterations across all four phases of the last successful converged-mode Tick; zero for other modes. Excluded from snapshots.</summary>
    public int LastConvergedPositionIterationCount { get; private set; }
    private static readonly byte[] DiscreteJointPositionFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(DiscreteJointPosition64ContractId));
    private static readonly byte[] ConvergedJointPositionFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(ConvergedJointPosition64ContractId));
    private static readonly byte[] CoupledJointPositionFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(CoupledJointPosition64ContractId));
    /// <summary>
    /// Explicit opt-in to 64 position iterations for discrete primitive Ball/Hinge chains.
    /// Velocity iterations, 32-row projection capacity and every residual/body bound stay unchanged.
    /// The old default retains 16 iterations and its exact snapshot bytes. Enable only at Tick0.
    /// </summary>
    public RigidDynamicsWorld WithDiscreteJointPosition64()
    {
        if (Tick != 0) throw new RigidBodyException("JOINT_POSITION64_INITIAL_TICK");
        var candidate = new RigidDynamicsWorld(this) { _discreteJointPosition64Enabled = true, _convergedJointPosition64Enabled = false, _coupledJointPosition64Enabled = false };
        candidate.ValidateDiscreteJointPosition64();
        _ = candidate.Save(); return candidate;
    }
    /// <summary>
    /// Explicit opt-in to sequential ascending-identity Ball/Hinge position solving with at most 64 iterations.
    /// A complete joint/contact iteration may finish the phase only when current exact
    /// joint and contact residuals satisfy the existing bounds. Enable only at Tick0.
    /// This mode has its own snapshot contract and can change the old mode's raw results.
    /// </summary>
    public RigidDynamicsWorld WithConvergedJointPosition64()
    {
        if (Tick != 0) throw new RigidBodyException("JOINT_POSITION64_INITIAL_TICK");
        var candidate = new RigidDynamicsWorld(this) { _discreteJointPosition64Enabled = true, _convergedJointPosition64Enabled = true, _coupledJointPosition64Enabled = false };
        candidate.ValidateDiscreteJointPosition64();
        _ = candidate.Save(); return candidate;
    }
    /// <summary>
    /// Explicit opt-in to coupled Joint/contact position solving for acyclic Ball/Hinge components
    /// with at most 64 possible Joint rows. Unmapped bodies may remain in the same World.
    /// The converged mode's complete current-geometry residual certificate and 64-iteration cap
    /// remain required. Enable only at Tick0; this mode has its own snapshot contract.
    /// </summary>
    public RigidDynamicsWorld WithCoupledJointPosition64()
    {
        if (Tick != 0) throw new RigidBodyException("JOINT_POSITION64_INITIAL_TICK");
        var candidate = new RigidDynamicsWorld(this) { _discreteJointPosition64Enabled = true, _convergedJointPosition64Enabled = true, _coupledJointPosition64Enabled = true };
        candidate.ValidateDiscreteJointPosition64();
        _ = candidate.Save(); return candidate;
    }
    private void ValidateDiscreteJointPosition64()
    {
        if (!_discreteJointPosition64Enabled) return;
        if (_joints.Length == 0 || _joints.Any(j => j.Kind is not JointKind.BallSocket and not JointKind.Hinge)
            || _continuousBodies.Length != 0 || ContactManifoldCcdProfile || KinematicProfile || _sleepSettings is not null
            || _stabilizationV19Enabled || _jointTypesProfileEnabled || _meshes.Length != 0
            || _bodies.Any(b => b.Geometry?.ShapeKind is not RigidGeometryKind.Sphere and not RigidGeometryKind.Box and not RigidGeometryKind.Capsule))
            throw new RigidBodyException("JOINT_POSITION64_PROFILE_UNSUPPORTED");
        if (_coupledJointPosition64Enabled) ValidateCoupledJointPosition64();
    }
    private void ValidateCoupledJointPosition64()
    {
        var parents = new Dictionary<uint, uint>();
        uint Root(uint id)
        {
            if (!parents.TryGetValue(id, out uint parent)) { parents.Add(id, id); return id; }
            while (parent != id) { id = parent; parent = parents[id]; }
            return id;
        }
        foreach (var joint in _joints)
        {
            uint a = Root(joint.BodyA), b = Root(joint.BodyB);
            if (a == b) throw new RigidBodyException("JOINT_POSITION64_COUPLED_TREE_REQUIRED");
            parents[b] = a;
        }
        int rows = 0;
        foreach (var joint in _joints) rows += joint.Kind == JointKind.BallSocket ? 3 : 5 + (joint.LimitEnabled ? 1 : 0);
        if (rows > 64) throw new RigidBodyException("JOINT_POSITION64_COUPLED_ROW_CAPACITY");
    }
    private void PreserveDiscreteJointPosition64(RigidDynamicsWorld candidate)
    {
        candidate._discreteJointPosition64Enabled = _discreteJointPosition64Enabled;
        candidate._convergedJointPosition64Enabled = _convergedJointPosition64Enabled;
        candidate._coupledJointPosition64Enabled = _coupledJointPosition64Enabled;
        candidate.ValidateDiscreteJointPosition64();
    }
    private byte[] SaveDiscreteJointPosition64()
    {
        ValidateDiscreteJointPosition64();
        var inner = new RigidDynamicsWorld(this) { _discreteJointPosition64Enabled = false, _convergedJointPosition64Enabled = false, _coupledJointPosition64Enabled = false };
        var nested = inner.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(_coupledJointPosition64Enabled ? "PHYJP643"u8 : _convergedJointPosition64Enabled ? "PHYJP642"u8 : "PHYJP641"u8);
        writer.Write(1u); writer.Write(_coupledJointPosition64Enabled ? CoupledJointPositionFingerprint : _convergedJointPosition64Enabled ? ConvergedJointPositionFingerprint : DiscreteJointPositionFingerprint); writer.Write(nested.Length);
        writer.Write(nested); writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > (LargeScaleProfileEnabled ? MaximumLargeDiscreteJointPositionSnapshotBytes : MaximumDiscreteJointPositionSnapshotBytes))
            throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadDiscreteJointPosition64(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 80 || bytes.Length > MaximumLargeDiscreteJointPositionSnapshotBytes) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        if (bytes.Length > MaximumDiscreteJointPositionSnapshotBytes && !bytes.Slice(48, 8).SequenceEqual("PHYSCL37"u8))
            throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        var magic = reader.Bytes(8);
        bool coupled = magic.SequenceEqual("PHYJP643"u8);
        bool converged = coupled || magic.SequenceEqual("PHYJP642"u8);
        if (!converged && !magic.SequenceEqual("PHYJP641"u8) || reader.UInt() != 1
            || !reader.Bytes(32).SequenceEqual(coupled ? CoupledJointPositionFingerprint : converged ? ConvergedJointPositionFingerprint : DiscreteJointPositionFingerprint))
            throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_FORMAT");
        int length = reader.Count(MaximumLargeScaleSnapshotBytes);
        if (reader.Remaining != length) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        var nested = reader.Bytes(length);
        bool large = nested.Length >= 8 && nested[..8].SequenceEqual("PHYSCL37"u8);
        if (!large && bytes.Length > MaximumDiscreteJointPositionSnapshotBytes) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_SIZE");
        if (IsJointPosition64Snapshot(nested)) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_NESTED");
        var world = Load(nested); world._discreteJointPosition64Enabled = true; world._convergedJointPosition64Enabled = converged; world._coupledJointPosition64Enabled = coupled;
        world.ValidateDiscreteJointPosition64();
        if (!world.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("JOINT_POSITION64_SNAPSHOT_CANONICAL");
        return world;
    }
    private static bool IsJointPosition64Snapshot(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 8 && (bytes[..8].SequenceEqual("PHYJP641"u8) || bytes[..8].SequenceEqual("PHYJP642"u8) || bytes[..8].SequenceEqual("PHYJP643"u8));

    private bool CertifyConvergedJointPosition(ContactBody[] candidate)
    {
        if (!CertifyConvergedJointConstraints(candidate)) return false;
        // Query the complete current geometry after correction, including pairs
        // which were absent from the preceding iteration's contact rows.
        bool certified = true;
        foreach (var contact in ContactsFor(candidate))
            if (contact.PenetrationRaw > RigidContactWorld.MaximumResidualRaw) certified = false;
        return certified;
    }
    private bool CertifyConvergedJointConstraints(ContactBody[] candidate)
    {
        foreach (var definition in _joints)
        {
            var diagnostic = RigidJointSolver.Evaluate(definition, Read(candidate, definition.BodyA), Read(candidate, definition.BodyB));
            long limitViolation = RigidJointSolver.LimitViolationRaw(definition, diagnostic.AngleRaw);
            if (diagnostic.AnchorErrorRaw > S / 1024 || diagnostic.AxisErrorRaw > S / 1024 || limitViolation > S / 512)
            {
                // An uncertified Joint sweep cannot finish this phase. Its
                // remaining certificate work is unnecessary before continuing.
                return false;
            }
        }
        return true;
    }
}
