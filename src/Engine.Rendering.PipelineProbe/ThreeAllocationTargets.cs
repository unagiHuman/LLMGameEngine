using N = System.Numerics;
using T = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void CheckThreeAllocationTargets()
    {
        var v2 = new T.Vector2();
        var v3 = new T.Vector3();
        var v4 = new T.Vector4();
        var q = new T.Quaternion();
        var m = new T.Matrix4();
        var rgb = new T.Color();
        var parent = new T.Group();
        var child = new T.Group();
        parent.add(child);
        var alias = child.position;
        var turn = N.Quaternion.CreateFromAxisAngle(N.Vector3.UnitY, .25f);
        var transform = N.Matrix4x4.CreateFromQuaternion(turn) * N.Matrix4x4.CreateTranslation(4, 5, 6);
        parent.position.set(N.Vector3.UnitY);
        child.position.set(N.Vector3.UnitZ);
        child.quaternion.set(turn);
        Check("three-numerics-alias", ReferenceEquals(alias, child.position) && alias.z == 1 &&
            child.getWorldPosition(v3).toNumerics() == N.Vector3.UnitY + N.Vector3.UnitZ &&
            Math.Abs(child.rotation.y - .25) < 1e-5 && m.set(transform).elements[12] == 4 &&
            m.toNumerics() == transform, "Numerics setters preserve reference identity, Euler updates and matrix layout.");

        var box = new T.Box3(new(-1, -1, -1), new(1, 1, 1));
        var mesh = new T.InstancedMesh(new T.BoxGeometry(), new T.MeshBasicMaterial(), 2);
        T.Object3D[] roots = [new T.Group().add(mesh)];
        var caster = new T.Raycaster(new(.1, .2, 3), new(0, 0, -1));
        var hits = new T.RaycastResults();
        var points = new T.Points(new T.BufferGeometry().setFromPoints(new T.Vector3[] { new(0, 0, 1) }),
            new T.PointsMaterial());
        var line = new T.LineSegments(new T.BufferGeometry().setFromPoints(new T.Vector3[] { new(-1, 0, 2), new(1, 0, 2) }));
        var previous = caster.intersectObjects(roots);
        caster.intersectObjects(roots, true, hits);
        var first = hits[0];
        caster.intersectObject(mesh, false, hits);
        Check("three-raycast-target", previous.Count == 2 && hits.Count == 4 && first.instanceId == 0 &&
            hits[1].instanceId == 1 && hits[2] == first && first.point == previous[0].point.toNumerics() &&
            first.face?.normal == previous[0].face?.normal.toNumerics() && first.uv == previous[0].uv?.toNumerics(),
            "Appending preserves stable traversal order and matches standalone point, face and UV.");

        bool Step()
        {
            hits.clear();
            caster.intersectObjects(roots, true, hits);
            caster.intersectObject(mesh, false, hits);
            caster.intersectObject(points, false, hits);
            caster.intersectObject(line, false, hits);
            caster.ray.at(1, v3);
            child.getWorldPosition(v3);
            child.getWorldQuaternion(q);
            child.getWorldDirection(v3);
            child.getWorldScale(v3);
            box.getCenter(v3);
            box.getSize(v3);
            mesh.getMatrixAt(1, m);
            mesh.getColorAt(1, rgb);
            return hits.Count == 6 && hits[0].@object == line && hits[0].index == 0 &&
                hits[1].@object == points && hits[1].distanceToRay > 0 && hits[2] == first &&
                v2.set(N.Vector2.One).toNumerics() == N.Vector2.One &&
                v3.set(N.Vector3.One).toNumerics() == N.Vector3.One &&
                v4.set(N.Vector4.One).toNumerics() == N.Vector4.One &&
                q.set(turn).toNumerics() == turn && m.set(transform).toNumerics() == transform;
        }
        for (int i = 0; i < 32; i++) Step();
        bool ok = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++) ok &= Step();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check("three-allocation-targets", ok && bytes == 0, $"128 warmed target/bridge iterations: {bytes} bytes.");
    }
}
