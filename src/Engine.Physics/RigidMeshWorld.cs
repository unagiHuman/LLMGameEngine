using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string MeshWorldContractId = "physics-staticmesh16-finite-allprimitive-ccdbasis32-fullnormal-sub4-pos16-target2048activation0or8192-warm-fullsave-v6";
    public const int MaximumMeshColliders = 16, MaximumMeshSnapshotBytes = 3 * 1024 * 1024;
    public const long MeshPositionTargetRaw = S / 8192;
    public const long MeshCcdPositionTargetRaw = RigidShapeSweep.ContactBandRaw / 2;
    private readonly RigidStaticMeshCollider[] _meshes;
    public RigidStaticMeshCollider[] Meshes => (RigidStaticMeshCollider[])_meshes.Clone();
    public bool MeshCcdProfile => _meshes.Length != 0 && (_continuousBodies.Length != 0 || KinematicProfile);
    private long MeshPositionActivation(RigidContact c)
    {
        long activation = MeshCcdProfile && _meshes.Any(m => m.Id == c.BodyB) ? 0 : RigidContactWorld.SlopRaw;
        if (_jointControllerContactRecovery && _joints.Length != 0)
        {
            // Actor contacts must remain inside the existing CCD band after
            // Joint projection, including the next full-path yaw proof.
            bool actor = _kinematicBodies.Contains(c.BodyA) || _kinematicBodies.Contains(c.BodyB);
            // CorrectContact applies the full depth after activation. Waiting
            // for depth > the CCD path limit makes its first floor correction
            // exceed that limit. Correct Joint-bound pure Sphere supports early
            // within the same sixteen passes and unchanged cumulative budget.
            bool sphereSupport = _indices.TryGetValue(c.BodyA, out int i) && !_bodies[i].IsStatic
                && (_bodies[i].Geometry is { ShapeKind: RigidGeometryKind.Sphere }
                    || _bodies[i].Geometry is null && _bodies[i].State.Definition.Shape == RigidShape.Sphere)
                && _joints.Any(j => j.BodyA == c.BodyA || j.BodyB == c.BodyA)
                && _planes.Any(p => p.Id == c.BodyB && p.Normal == PhysicsVector3.UnitY);
            if (actor || sphereSupport) return Math.Min(activation, 1024);
        }
        if (_stabilizationV19Enabled && _controllerExecutionPolicy == ControllerExecutionPolicy.Dynamic16 && _joints.Length == 0 && _meshes.Length == 0
            && _indices.TryGetValue(c.BodyA,out int ai) && _indices.TryGetValue(c.BodyB,out int bi)
            && !_bodies[ai].IsStatic && !_bodies[bi].IsStatic)
        {
            RigidShape Kind(ContactBody body) => body.Geometry is {} geometry ? (RigidShape)geometry.ShapeKind : body.State.Definition.Shape;
            var aKind=Kind(_bodies[ai]);var bKind=Kind(_bodies[bi]);
            if (aKind == RigidShape.Sphere && bKind == RigidShape.Box || aKind == RigidShape.Box && bKind == RigidShape.Sphere)
                return Math.Min(activation,RigidShapeSweep.DistanceGuardRaw);
        }
        return activation;
    }
    private static byte[] MeshFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(MeshWorldContractId + "|" + RigidStaticMesh.ContractId + "|" + RigidMeshCollision.ContractId + "|" + RigidShapeSweep.MeshContractId + "|" + RigidShapePositionSolver.ContractId + "|" + RigidShapeJointProjection.ContractId + "|" + Convert.ToHexString(ActivityFingerprint) + "|" + Convert.ToHexString(JointCcdFingerprint)));
    private static byte[] LegacyMeshFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes("physics-staticmesh16-finite-allprimitive-discrete-sub4-pos16-target8192-warm-fullsave-v5|" + RigidStaticMesh.ContractId + "|physics-finitetri-sphere-capsuleprism-coplanar2-finitepatch-owner-or-reject-boxsat13-clip4-areacentre-zerofacet-frontwitness-seams-v1|" + RigidShapePositionSolver.ContractId + "|" + RigidShapeJointProjection.ContractId + "|" + Convert.ToHexString(ActivityFingerprint) + "|" + Convert.ToHexString(JointCcdFingerprint)));
    private long MeshCorrectionDepth(RigidContact contact,long depth)
    {
        if(!_meshes.Any(m=>m.Id==contact.BodyB))return depth;
        if(depth>RigidContactWorld.MaximumOverlapRaw)throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
        // Preserve a small support overlap when angular position integration
        // overshoots its linear normal metric. Otherwise v/L can keep falling
        // while each drift is undone by position-only corrections above Skin.
        return Math.Max(0,checked(depth-(MeshCcdProfile ? MeshCcdPositionTargetRaw : MeshPositionTargetRaw)));
    }

    private RigidStaticMeshCollider[] ValidateMeshes(IEnumerable<RigidStaticMeshCollider>? meshes)
    {
        var targets = (meshes ?? []).Take(MaximumMeshColliders + 1).OrderBy(m => m.Id).ToArray();
        if (targets.Length > MaximumMeshColliders) throw new RigidBodyException("MESH_COLLIDER_COUNT");
        uint previous = 0;
        foreach (var target in targets)
        {
            if (target.Id <= previous || _indices.ContainsKey(target.Id) || _planes.Any(p => p.Id == target.Id)) throw new RigidBodyException("MESH_COLLIDER_ID");
            previous = target.Id; RigidMeshCollision.ValidateCollider(target);
        }
        return targets;
    }
    private RigidContact[] ComputeContactsFor(ContactBody[] bodies)
    {
        var baseline = RigidContactWorld.ContactsForAcceptedTopology(bodies, _planes, _indices, _physicalExcluded,
            BodyCapacity, PhysicalPairAllowed, _physicalBodyIndex, ContactCapacity,
            LargeScaleProfileEnabled ? CandidateCapacity : int.MaxValue, PlaneContactRowProvider());
        if (ScaleProfileEnabled && baseline.Length > ContactCapacity) throw new RigidBodyException("WORLD_SCALE_CONTACT_COUNT");
        if (_meshes.Length == 0) return baseline;
        if (baseline.Length > ContactCapacity) throw new RigidBodyException("MESH_CONTACT_COUNT");
        var merged = new List<RigidContact>(baseline);
        var enabled=MeshCcdProfile?JointClosure(bodies,_continuousBodies.Concat(KinematicProfile?KinematicAffected(bodies,baseline):[])):[];
        foreach (var body in bodies) if (!body.IsStatic) foreach (var mesh in _meshes)
        {
            if (!PhysicalPairAllowed(body.State.Definition.Id,mesh.Id)) continue;
            foreach(var c in RigidMeshCollision.AgainstMesh(body, mesh,MeshCcdProfile))
            {
                // A front-only curve translating exactly out along the winding
                // has no later eligible closing normal. In particular, emerging
                // from the back must not cause a false deep position ejection.
                // Boxes and non-CCD bodies retain their finite contact policy.
                if((enabled.Contains(c.BodyA)||KinematicProfile)&&mesh.Mesh.Sidedness==RigidMeshSidedness.FrontOnly
                    &&RigidShapeSweep.CertifiedCurveMeshExit(body,mesh.Mesh.GetTriangle((uint)c.FeatureId))
                    &&RigidContactSolver.NormalVelocity(body,Read(bodies,c.BodyB),c).Raw>=0)continue;
                merged.Add(c);
            }
            if (merged.Count > ContactCapacity) throw new RigidBodyException("MESH_CONTACT_COUNT");
        }
        var result = merged.OrderBy(c => c.BodyA).ThenBy(c => c.BodyB).ThenBy(c => c.ChildA).ThenBy(c => c.ChildB).ThenBy(c => c.FeatureId).ToArray();
        for (int i = 1; i < result.Length; i++)
            if ((result[i].BodyA, result[i].BodyB, result[i].ChildA, result[i].ChildB, result[i].FeatureId) == (result[i-1].BodyA, result[i-1].BodyB, result[i-1].ChildA, result[i-1].ChildB, result[i-1].FeatureId))
                throw new RigidBodyException("MESH_CONTACT_FEATURE");
        return result;
    }
    private byte[] SaveMeshes(bool legacy = false)
    {
        var nested = SaveWithoutMesh();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write(legacy ? "PHYMESH5"u8 : "PHYMESH6"u8); w.Write(legacy ? 5u : 6u); w.Write(legacy ? LegacyMeshFingerprint : MeshFingerprint); w.Write(_meshes.Length); w.Write(nested.Length);
        foreach (var mesh in _meshes)
        {
            byte[] cooked = mesh.Mesh.Save(); w.Write(mesh.Id); Write(w, mesh.Position); w.Write(cooked.Length); w.Write(cooked);
        }
        w.Write(nested); w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumMeshSnapshotBytes) throw new RigidBodyException("MESH_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadMeshes(ReadOnlySpan<byte> bytes, bool legacy = false, RigidCollisionConfiguration? collision = null,KinematicBodyMode[]? kinematics=null)
    {
        if (bytes.Length < 116 || bytes.Length > MaximumMeshSnapshotBytes) throw new RigidBodyException("MESH_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("MESH_SNAPSHOT_HASH");
        var r = new DynamicsReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual(legacy ? "PHYMESH5"u8 : "PHYMESH6"u8) || r.UInt() != (legacy ? 5u : 6u) || !r.Bytes(32).SequenceEqual(legacy ? LegacyMeshFingerprint : MeshFingerprint)) throw new RigidBodyException("MESH_SNAPSHOT_FORMAT");
        int count = r.Count(MaximumMeshColliders), nestedLength = r.Count(MaximumCompoundHullActivitySnapshotBytes);
        if (count == 0 || r.Remaining < checked(count * 32 + nestedLength)) throw new RigidBodyException("MESH_SNAPSHOT_LENGTH");
        var meshes = new RigidStaticMeshCollider[count]; uint previous = 0;
        for (int i = 0; i < count; i++)
        {
            uint id = r.UInt(); if (id <= previous) throw new RigidBodyException("MESH_SNAPSHOT_ORDER"); previous = id;
            var position = r.Vector(); int assetLength = r.Count(128 * 1024);
            meshes[i] = new(id, RigidStaticMesh.Load(r.Bytes(assetLength)), position);
            RigidMeshCollision.ValidateCollider(meshes[i]);
        }
        if (r.Remaining != nestedLength) throw new RigidBodyException("MESH_SNAPSHOT_LENGTH");
        var nestedBytes=r.Bytes(nestedLength);
        if(nestedLength>(IsCompoundHullSnapshot(nestedBytes)?MaximumCompoundHullActivitySnapshotBytes:MaximumActivitySnapshotBytes))throw new RigidBodyException("MESH_SNAPSHOT_LENGTH");
        var world = LoadCore(nestedBytes, meshes, collision,kinematics);
        if (legacy && world._continuousBodies.Length != 0) throw new RigidBodyException("MESH_LEGACY_CCD");
        if (!world.SaveMeshes(legacy).AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("MESH_SNAPSHOT_CANONICAL");
        return world;
    }
}
