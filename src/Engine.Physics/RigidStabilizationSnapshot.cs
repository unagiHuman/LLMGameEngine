using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string StabilizationV19ContractId = "physics-stabilization-explicitoptin-allnormal64-zero-prune-fullinequalities-normal32-friction32-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-originalquat4-degree6-bernstein32-midpointtol65536-sphereboxposition1024-quietplane1024-staticUnitY-supportwake-recoverednonPlane-oldwake-path1048576-sub16-tightnormSminus16-maxcomponent4SEoverRplus4-min8-oldfallback-v19-v6";
    public const string StabilizationV19SolverContractId = "physics-stabilization-directed-normal32-active64-zero-prune-fullinequalities-batchfriction32-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-worknonpositive-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-exact2d-physical2d-wholestartfeasible-pos16-targetzero-activation1024-path1048576-staticUnitY-supportwake-recoverednonPlane-oldwake-v19";
    public const string StabilizationV19ProofContractId = "physics-stabilization-originalquat4-normalizedeuler-fullinterval-degree6-bernstein-decasteljau32-normhalf-conditionalnormSminus16-qerrorMax8ceil4SEoverRplus4-legacy8e16fallback-matrix8e4e2-strictseparation-initialband-midpointtol65536-exactprefix32-planePrefix32-band4096guard1024-quietplanecommontranslation1024-corridor64-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-legacyfloorproof-v19-v6";
    public const int MaximumStabilizationSnapshotBytes = MaximumKinematicSnapshotBytes + 160;

    private bool _stabilizationV19Enabled;
    public bool StabilizationV19Enabled => _stabilizationV19Enabled;
    private static byte[] StabilizationV19Fingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(
        StabilizationV19ContractId + "|" + ContactManifoldCcdContractId + "|"
        + StabilizationV19SolverContractId + "|" + StabilizationV19ProofContractId));

    /// <summary>Own a canonical clone with explicitly enabled v19 stabilization.</summary>
    public RigidDynamicsWorld WithStabilizationV19()
    {
        var candidate = Load(Save());
        candidate._stabilizationV19Enabled = true;
        candidate.ValidateStabilizationV19Profile();
        return Load(candidate.Save());
    }

    private void ValidateStabilizationV19Profile()
    {
        if (!_stabilizationV19Enabled) return;
        if (!ContactManifoldCcdProfile) throw new RigidBodyException("STABILIZATION_V19_MANIFOLD");
        if (_meshes.Length != 0) throw new RigidBodyException("STABILIZATION_V19_MESH");
        if (_materialBindings.Any(b => b.Material.RestitutionRaw != 0)) throw new RigidBodyException("MATERIAL_STABILIZATION_RESTITUTION");
        if (_settings.RestitutionRaw != 0) throw new RigidBodyException("STABILIZATION_V19_RESTITUTION");
        foreach (var body in _bodies)
        {
            if (body.IsStatic && !body.IsKinematic) continue;
            var kind = body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape;
            if (kind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
                throw new RigidBodyException("STABILIZATION_V19_BODY_SHAPE");
        }
    }

    private byte[] SaveStabilizationV19()
    {
        ValidateStabilizationV19Profile();
        // Serialize the complete old manifold envelope directly. Its legacy
        // nested writer never dispatches back through this v19 Save branch.
        var nested = SaveContactManifoldCcd();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYSTB19"u8); writer.Write(19u); writer.Write(StabilizationV19Fingerprint);
        writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumStabilizationSnapshotBytes)
            throw new RigidBodyException("STABILIZATION_V19_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    private static RigidDynamicsWorld LoadStabilizationV19(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 160 || bytes.Length > MaximumStabilizationSnapshotBytes)
            throw new RigidBodyException("STABILIZATION_V19_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))
            throw new RigidBodyException("STABILIZATION_V19_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYSTB19"u8) || reader.UInt() != 19
            || !reader.Bytes(32).SequenceEqual(StabilizationV19Fingerprint))
            throw new RigidBodyException("STABILIZATION_V19_SNAPSHOT_FORMAT");
        var nested = reader.Bytes(reader.Count(MaximumKinematicSnapshotBytes + 80));
        if (reader.Remaining != 0 || nested.Length < 8 || !nested[..8].SequenceEqual("PHYPAT13"u8))
            throw new RigidBodyException("STABILIZATION_V19_SNAPSHOT_NESTED");
        // This exact lower-layer entry point plus its PHYSTB19 rejection keeps
        // the nesting depth fixed: v19 -> manifold -> the old legacy codec.
        var world = LoadContactManifoldCcd(nested);
        world._stabilizationV19Enabled = true;
        world.ValidateStabilizationV19Profile();
        if (!world.Save().AsSpan().SequenceEqual(bytes))
            throw new RigidBodyException("STABILIZATION_V19_SNAPSHOT_CANONICAL");
        return world;
    }
}
