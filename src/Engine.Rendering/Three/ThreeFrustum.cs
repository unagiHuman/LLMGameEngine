using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Six clip planes with normals pointing inwards, for culling in game code (Three.js Frustum).</summary>
    public sealed class Frustum
    {
        // xyz: unit normal, w: constant; a point is inside when dot(normal, point) + constant >= 0.
        private readonly N.Vector4[] planes = new N.Vector4[6];

        /// <summary>Planes of projection * view, a WebGL clip matrix (z in -w..w), as in Three.js.</summary>
        public Frustum setFromProjectionMatrix(Matrix4 m)
        {
            ArgumentNullException.ThrowIfNull(m);
            N.Vector4 c0 = m.Column(0), c1 = m.Column(1), c2 = m.Column(2), c3 = m.Column(3);
            N.Vector4 x = new(c0.X, c1.X, c2.X, c3.X), y = new(c0.Y, c1.Y, c2.Y, c3.Y),
                z = new(c0.Z, c1.Z, c2.Z, c3.Z), w = new(c0.W, c1.W, c2.W, c3.W);
            planes[0] = Unit(w - x);
            planes[1] = Unit(w + x);
            planes[2] = Unit(w + y);
            planes[3] = Unit(w - y);
            planes[4] = Unit(w - z);
            planes[5] = Unit(w + z);
            return this;
        }

        // A zero normal is the far plane of an infinite projection: it excludes nothing.
        private static N.Vector4 Unit(N.Vector4 plane)
        {
            float length = new N.Vector3(plane.X, plane.Y, plane.Z).Length();
            return length > 0 ? plane / length : new(0, 0, 0, float.PositiveInfinity);
        }

        private static float Distance(N.Vector4 plane, N.Vector3 point)
            => N.Vector3.Dot(new(plane.X, plane.Y, plane.Z), point) + plane.W;

        public bool containsPoint(Vector3 point)
        {
            foreach (var plane in planes) if (Distance(plane, point.value) < 0) return false;
            return true;
        }

        public bool intersectsSphere(Sphere sphere)
        {
            foreach (var plane in planes) if (Distance(plane, sphere.center.value) < -sphere.radius) return false;
            return true;
        }

        /// <summary>The object's bounding sphere, from object.matrixWorld as updateMatrixWorld or rendering left it (as in Three.js).</summary>
        public bool intersectsObject(Mesh mesh)
        {
            Sphere? sphere;
            if (mesh is InstancedMesh instances)
            {
                if (instances.boundingSphere is null) instances.computeBoundingSphere();
                sphere = instances.boundingSphere;
            }
            else
            {
                if (mesh.geometry.boundingSphere is null) mesh.geometry.computeBoundingSphere();
                sphere = mesh.geometry.boundingSphere;
            }
            return intersectsSphere(new Sphere(sphere!.center.clone().applyMatrix4(mesh.matrixWorld), sphere.radius * mesh.matrixWorld.getMaxScaleOnAxis()));
        }

        public bool intersectsBox(Box3 box)
        {
            N.Vector3 min = box.min.value, max = box.max.value;
            foreach (var plane in planes)
            {
                var corner = new N.Vector3(plane.X > 0 ? max.X : min.X, plane.Y > 0 ? max.Y : min.Y, plane.Z > 0 ? max.Z : min.Z);
                if (Distance(plane, corner) < 0) return false;
            }
            return true;
        }

        public Frustum copy(Frustum frustum)
        {
            frustum.planes.CopyTo(planes, 0);
            return this;
        }

        public Frustum clone() => new Frustum().copy(this);
    }
}
