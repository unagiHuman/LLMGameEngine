using System;
using System.Collections.Generic;
using System.Linq;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.Authoring.Probe;

public static class TerrainChecks
{
    private const long S = Fix64.Scale;
    private const string Prefix = "v14-terrain-numeric-";

    public static void Run(Action<string, bool> check, Action<string, byte[]>? capture = null)
    {
        ArgumentNullException.ThrowIfNull(check);
        var cooked = Cook();
        var source = WarmWorld(cooked);
        byte[] before = source.Save();
        var empty = source.WithTerrainChanges([], [], []);
        check(Prefix + "empty-full-bytes-pending-warm-sleep", before.AsSpan().SequenceEqual(empty.World.Save())
            && empty.TriggerEvents.Length == 0);
        check(Prefix + "setup-nonzero-warm-and-pending", source.ContactCache.Any(p => p.BodyA == 10 || p.BodyB == 10)
            && source.ContactCache.Any(p => (p.BodyA == 11 || p.BodyB == 11) && p.NormalImpulseRaw > 0)
            && source.JointStates.Single().MotorImpulseRaw != 0 && source.JointStates.Single().LinearImpulse != default
            && source.PendingKinematicTargets.Length == 1);

        var plane = new PlaneTopologyAddition(new(60, PhysicsVector3.UnitY, -8 * S), new(60, 2, uint.MaxValue));
        var mesh = new MeshTopologyAddition(new(70, cooked, new(40 * S, -8 * S, 0)), new(70, 4, uint.MaxValue));
        var added = source.WithTerrainChanges([plane], [mesh], []);
        check(Prefix + "add-raw-body-joint-warm-target-mode-held", SameBodyAuthority(source, added.World)
            && source.ContactCache.SequenceEqual(added.World.ContactCache)
            && before.AsSpan().SequenceEqual(source.Save()));
        byte[] cookedBefore = cooked.Save();
        var exported = cooked.Triangles;
        exported[0] = default;
        var restored = RigidDynamicsWorld.Load(added.World.Save());
        check(Prefix + "cooked-immutable-and-candidate-canonical", cookedBefore.AsSpan().SequenceEqual(cooked.Save())
            && cookedBefore.AsSpan().SequenceEqual(added.World.Meshes.Single(m => m.Id == 70).Mesh.Save())
            && added.World.Save().AsSpan().SequenceEqual(restored.Save()));

        var removed = source.WithTerrainChanges([], [], [10, 50]);
        check(Prefix + "remove-only-terrain-cache-filter-pairs", SameBodyAuthority(source, removed.World)
            && !removed.World.Planes.Any(p => p.Id == 10) && !removed.World.Meshes.Any(m => m.Id == 50)
            && removed.World.ContactCache.SequenceEqual(source.ContactCache.Where(p => p.BodyA != 10 && p.BodyB != 10 && p.BodyA != 50 && p.BodyB != 50))
            && removed.World.ContactCache.Any(p => (p.BodyA == 11 || p.BodyB == 11) && p.NormalImpulseRaw > 0)
            && removed.World.CollisionConfiguration!.Filters.SequenceEqual(source.CollisionConfiguration!.Filters.Where(f => f.Id != 10 && f.Id != 50))
            && removed.World.CollisionConfiguration.DisabledPairs.SequenceEqual(source.CollisionConfiguration.DisabledPairs.Where(p => p.ColliderA != 10 && p.ColliderB != 10 && p.ColliderA != 50 && p.ColliderB != 50))
            && before.AsSpan().SequenceEqual(source.Save())
            && removed.World.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(removed.World.Save()).Save()));

        Reject(check, "same-kind-same-batch-reuse", source,
            () => source.WithTerrainChanges([new(new(10, PhysicsVector3.UnitY, 0))], [], [10]), "TERRAIN_TOPOLOGY_ID_REUSE");
        Reject(check, "cross-kind-same-batch-reuse", source,
            () => source.WithTerrainChanges([], [new(new(10, cooked, default))], [10]), "TERRAIN_TOPOLOGY_ID_REUSE");
        Reject(check, "cross-kind-duplicate-addition", source,
            () => source.WithTerrainChanges([plane], [mesh with { Mesh = mesh.Mesh with { Id = 60 }, Filter = null }], []), "TERRAIN_TOPOLOGY_ADD_DUPLICATE");
        Reject(check, "body-removal-refused", source,
            () => source.WithTerrainChanges([], [], [1]), "TERRAIN_TOPOLOGY_BODY_REMOVAL");
        bool threw = false;
        try { _ = source.WithTerrainChanges(ThrowAfter(plane), [mesh], []); }
        catch (InvalidOperationException error) when (error.Message == "terrain-draft-enumerator") { threw = true; }
        check(Prefix + "throwing-enumeration-full-owner-held", threw && before.AsSpan().SequenceEqual(source.Save()));

        // Result capacity, not merely the input enumeration limit: one existing
        // collider plus 15 additions succeeds, plus 16 additions rejects.
        var capacity = new RigidDynamicsWorld([Body(1, new(0, 20 * S, 0))],
            [new(10, PhysicsVector3.UnitY, 0)], meshes: [new(50, cooked, new(40 * S, -8 * S, 0))],
            contactManifoldCcd: true);
        var planes = Enumerable.Range(0, 16).Select(i => new PlaneTopologyAddition(new((uint)(1000 + i), PhysicsVector3.UnitY, -(i + 1L) * S))).ToArray();
        var meshes = Enumerable.Range(0, 16).Select(i => new MeshTopologyAddition(new((uint)(2000 + i), cooked, new(2L * i * S, -8 * S, 0)))).ToArray();
        var maxPlanes = capacity.WithTerrainChanges(planes.Take(15), [], []).World;
        check(Prefix + "plane16-result-accepted-canonical", maxPlanes.Planes.Length == 16
            && maxPlanes.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(maxPlanes.Save()).Save()));
        Reject(check, "plane17-result-refused", capacity,
            () => capacity.WithTerrainChanges(planes, [], []), "TERRAIN_TOPOLOGY_PLANE_COUNT");
        var maxMeshes = capacity.WithTerrainChanges([], meshes.Take(15), []).World;
        check(Prefix + "mesh16-result-accepted-canonical", maxMeshes.Meshes.Length == 16
            && maxMeshes.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(maxMeshes.Save()).Save()));
        Reject(check, "mesh17-result-refused", capacity,
            () => capacity.WithTerrainChanges([], meshes, []), "TERRAIN_TOPOLOGY_MESH_COUNT");
        Reject(check, "unknown-removal-refused", source,
            () => source.WithTerrainChanges([], [], [999]), "TERRAIN_TOPOLOGY_REMOVE_UNKNOWN");
        capture?.Invoke(Prefix + "source", before);
        capture?.Invoke(Prefix + "empty", empty.World.Save());
        capture?.Invoke(Prefix + "added", added.World.Save());
        capture?.Invoke(Prefix + "removed", removed.World.Save());
        capture?.Invoke(Prefix + "plane16", maxPlanes.Save());
        capture?.Invoke(Prefix + "mesh16", maxMeshes.Save());
    }

    private static RigidStaticMesh Cook() => RigidStaticMesh.Cook([
        new(1, new(-S, 0, -S), new(-S, 0, S), new(S, 0, -S)),
        new(2, new(S, 0, -S), new(-S, 0, S), new(S, 0, S))]);

    private static ContactBody Body(uint id, PhysicsVector3 position, bool isStatic = false, bool box = false)
        => RigidShapeMassProperties.CreateBody(id, 2 * S,
            box ? RigidGeometry.Box(new(S / 2, S / 2, S / 2)) : RigidGeometry.Sphere(S / 2),
            position, isStatic: isStatic);

    private static RigidDynamicsWorld WarmWorld(RigidStaticMesh cooked)
    {
        var motor = new JointDefinition(7, JointKind.Hinge, 20, 21, default, default,
            PhysicsVector3.UnitZ, PhysicsVector3.UnitZ, PhysicsVector3.UnitX, PhysicsVector3.UnitX,
            -S / 8, S / 8, 2 * S, S / 8, true, true);
        var source = new RigidDynamicsWorld([
            Body(1, new(0, S / 2, 0)), Body(2, new(-31 * S / 2, 3 * S, 0)),
            Body(20, new(20 * S, 3 * S, 0), true, true), Body(21, new(20 * S, 3 * S, 0), box: true),
            Body(100, new(40 * S, 3 * S, 0), true, true)],
            [new(10, PhysicsVector3.UnitY, 0), new(11, PhysicsVector3.UnitX, -16 * S)],
            new(new(-S, -8 * S, 0), 0, S / 2, true), [motor], sleep: new(QuietTicks: 64),
            meshes: [new(50, cooked, new(60 * S, -8 * S, 0))],
            collision: new([new(10, 1, uint.MaxValue), new(50, 1, uint.MaxValue)],
                [new(10, 20), new(20, 50), new(1, 100)]), kinematicBodies: [100], contactManifoldCcd: true);
        for (int i = 0; i < 8; i++) source.Step();
        var kin = source.Bodies.Single(b => b.State.Definition.Id == 100);
        source.SetKinematicTargets([new(100, kin.State.Position + new PhysicsVector3(S / 16, 0, 0), kin.State.Orientation)]);
        return source;
    }

    private static bool SameBodyAuthority(RigidDynamicsWorld a, RigidDynamicsWorld b)
        => a.Tick == b.Tick && a.Bodies.SequenceEqual(b.Bodies) && a.Joints.SequenceEqual(b.Joints)
            && a.JointStates.SequenceEqual(b.JointStates) && a.Settings == b.Settings
            && a.SleepConfiguration == b.SleepConfiguration
            && a.ContinuousBodies.SequenceEqual(b.ContinuousBodies)
            && a.KinematicBodies.SequenceEqual(b.KinematicBodies)
            && a.PendingKinematicTargets.SequenceEqual(b.PendingKinematicTargets)
            && a.ContactManifoldCcdProfile == b.ContactManifoldCcdProfile;

    private static IEnumerable<PlaneTopologyAddition> ThrowAfter(PlaneTopologyAddition valid)
    {
        yield return valid;
        throw new InvalidOperationException("terrain-draft-enumerator");
    }

    private static void Reject(Action<string, bool> check, string name, RigidDynamicsWorld source, Action action, string expected)
    {
        byte[] before = source.Save();
        string? code = null;
        try { action(); }
        catch (RigidBodyException error) { code = error.Code; }
        check(Prefix + name, code == expected && before.AsSpan().SequenceEqual(source.Save()));
    }
}
