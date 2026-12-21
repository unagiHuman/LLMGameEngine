using N = System.Numerics;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>Camera frustum, split planes and the light cameras' orthographic volumes.</summary>
public sealed class CSMHelper : THREE.Group
{
    public CSM csm { get; }
    public bool displayFrustum { get; set; } = true;
    public bool displayPlanes { get; set; } = true;
    public bool displayShadowBounds { get; set; } = true;
    public THREE.LineSegments frustumLines { get; } = Lines(12, 0xffffff);
    public THREE.LineSegments[] cascadeLines { get; }
    public THREE.Mesh[] cascadePlanes { get; }
    public THREE.LineSegments[] shadowLines { get; }

    public CSMHelper(CSM csm)
    {
        this.csm = csm ?? throw new ArgumentNullException(nameof(csm));
        cascadeLines = new THREE.LineSegments[csm.cascades];
        cascadePlanes = new THREE.Mesh[csm.cascades];
        shadowLines = new THREE.LineSegments[csm.cascades];
        add(frustumLines);
        for (int i = 0; i < csm.cascades; ++i)
        {
            cascadeLines[i] = Lines(4, 0xffffff);
            shadowLines[i] = Lines(12, 0xffff00);
            cascadePlanes[i] = new(new THREE.PlaneGeometry(), new THREE.MeshBasicMaterial(new()
            {
                opacity = .1, transparent = true, depthWrite = false, side = THREE.DoubleSide
            })) { receiveShadow = true };
            add(cascadeLines[i], cascadePlanes[i], shadowLines[i]);
        }
        update();
    }

    private static THREE.LineSegments Lines(int count, int color)
    {
        var geometry = new THREE.BufferGeometry();
        geometry.setAttribute("position", new THREE.Float32BufferAttribute(new float[count * 6], 3));
        // Unlit helpers ignore the shadow value. Keep the common lighting binding
        // when line vertex streams and shadowed meshes share the same scene.
        return new(geometry, new THREE.LineBasicMaterial(new() { color = color })) { receiveShadow = true };
    }

    public void updateVisibility()
    {
        frustumLines.visible = displayFrustum;
        for (int i = 0; i < csm.cascades; ++i)
        {
            cascadeLines[i].visible = displayFrustum;
            cascadePlanes[i].visible = displayFrustum && displayPlanes;
            shadowLines[i].visible = displayShadowBounds;
        }
    }

    public void update()
    {
        position.copy(csm.camera.position);
        quaternion.copy(csm.camera.quaternion);
        scale.copy(csm.camera.scale);
        var corners = csm.Corners.AsSpan();
        Edges(frustumLines, corners[..4], corners[^4..]);
        RefreshAncestors();
        if (!N.Matrix4x4.Invert(World, out var view)) return;
        Span<N.Vector3> box = stackalloc N.Vector3[8];
        for (int i = 0; i < csm.cascades; ++i)
        {
            var ring = corners.Slice((i + 1) * 4, 4);
            Edges(cascadeLines[i], ring, default);
            cascadePlanes[i].position.set((ring[0] + ring[2]) * .5f);
            cascadePlanes[i].scale.set(ring[0].X - ring[2].X, ring[0].Y - ring[2].Y, 1);
            var sun = csm.lights[i];
            var lens = sun.shadow.camera;
            sun.RefreshAncestors();
            sun.target.RefreshAncestors();
            var eye = sun.World.Translation;
            var direction = sun.target.World.Translation - eye;
            if (direction == default) direction = csm.lightDirection.toNumerics();
            var up = N.Vector3.Cross(direction, N.Vector3.UnitY).LengthSquared() < 1e-8f ? N.Vector3.UnitZ : N.Vector3.UnitY;
            N.Matrix4x4.Invert(N.Matrix4x4.CreateLookTo(eye, direction, up), out var fromLight);
            var local = fromLight * view;
            for (int j = 0; j < 8; ++j)
            {
                var point = new N.Vector3((float)(j % 4 < 2 ? lens.right : lens.left),
                    (float)(j % 4 is 0 or 3 ? lens.top : lens.bottom), -(float)(j < 4 ? lens.near : lens.far));
                box[j] = N.Vector3.Transform(point, local);
            }
            Edges(shadowLines[i], box[..4], box[4..]);
        }
        updateVisibility();
    }

    private static void Edges(THREE.LineSegments lines, ReadOnlySpan<N.Vector3> near, ReadOnlySpan<N.Vector3> far)
    {
        var position = lines.geometry.attributes.position;
        var vertices = System.Runtime.InteropServices.MemoryMarshal.Cast<float, N.Vector3>(position.array.AsSpan());
        Span<N.Vector3> points = stackalloc N.Vector3[vertices.Length];
        for (int i = 0; i < 4; ++i)
        {
            int next = (i + 1) % 4;
            points[2 * i] = near[i];
            points[2 * i + 1] = near[next];
            if (far.IsEmpty) continue;
            points[8 + 2 * i] = far[i];
            points[9 + 2 * i] = far[next];
            points[16 + 2 * i] = near[i];
            points[17 + 2 * i] = far[i];
        }
        if (points.SequenceEqual(vertices)) return;
        points.CopyTo(vertices);
        position.needsUpdate = true;
    }

    public void dispose()
    {
        frustumLines.geometry.dispose();
        frustumLines.material.dispose();
        for (int i = 0; i < csm.cascades; ++i)
        {
            cascadeLines[i].geometry.dispose();
            cascadeLines[i].material.dispose();
            cascadePlanes[i].geometry.dispose();
            cascadePlanes[i].material.dispose();
            shadowLines[i].geometry.dispose();
            shadowLines[i].material.dispose();
        }
    }
}
