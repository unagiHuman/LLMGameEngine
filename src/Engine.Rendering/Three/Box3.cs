using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>An axis-aligned box. Object bounds include descendant meshes and their active instances.</summary>
    public sealed partial class Box3(Vector3? min = null, Vector3? max = null)
    {
        public Vector3 min { get; set; } = min ?? new(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        public Vector3 max { get; set; } = max ?? new(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

        public Box3 setFromObject(Object3D obj, bool precise = false) => makeEmpty().expandByObject(obj, precise);

        public Box3 expandByObject(Object3D obj, bool precise = false)
        {
            ArgumentNullException.ThrowIfNull(obj);
            obj.RefreshAncestors(forceWorld: true);
            obj.traverse(node =>
            {
                if (node != obj) node.RefreshWorld(parentChanged: true);
                if (node is not Mesh mesh || mesh.geometry.getAttribute("position") is not { } vertices) return;

                // Position data is CPU-owned, so both modes can use exact vertex bounds.
                if (mesh is InstancedMesh batch)
                {
                    foreach (var row in batch.LocalRows[..batch.count]) ExpandVertices(vertices, row * node.World);
                }
                else ExpandVertices(vertices, node.World);
            });
            return this;
        }

        private void ExpandVertices(BufferAttribute vertices, N.Matrix4x4 world)
        {
            var lower = min.value;
            var upper = max.value;
            for (int i = 0; i < vertices.count; i++)
            {
                var point = N.Vector3.Transform(vertices.XYZ(i), world);
                lower = N.Vector3.Min(lower, point);
                upper = N.Vector3.Max(upper, point);
            }
            min.set(lower);
            max.set(upper);
        }

        public Box3 expandByPoint(Vector3 point)
        {
            var value = point.value;
            min.set(N.Vector3.Min(min.value, value));
            max.set(N.Vector3.Max(max.value, value));
            return this;
        }

        public Box3 expandByVector(Vector3 vector)
        {
            min.sub(vector);
            max.add(vector);
            return this;
        }

        public Box3 expandByScalar(double scalar)
        {
            min.set(min.x - scalar, min.y - scalar, min.z - scalar);
            max.set(max.x + scalar, max.y + scalar, max.z + scalar);
            return this;
        }

        public Box3 makeEmpty()
        {
            min.setScalar(double.PositiveInfinity);
            max.setScalar(double.NegativeInfinity);
            return this;
        }

        public bool isEmpty() => max.x < min.x || max.y < min.y || max.z < min.z;

        public Vector3 getSize(Vector3 target) => isEmpty() ? target.setScalar(0)
            : target.set(max.x - min.x, max.y - min.y, max.z - min.z);

        public Vector3 getCenter(Vector3 target) => isEmpty() ? target.setScalar(0)
            : target.set((min.x + max.x) * .5, (min.y + max.y) * .5, (min.z + max.z) * .5);

        public bool containsPoint(Vector3 point) => point.x >= min.x && point.x <= max.x &&
            point.y >= min.y && point.y <= max.y && point.z >= min.z && point.z <= max.z;

        public bool intersectsBox(Box3 box) => box.max.x >= min.x && box.min.x <= max.x &&
            box.max.y >= min.y && box.min.y <= max.y && box.max.z >= min.z && box.min.z <= max.z;

        public Box3 copy(Box3 box)
        {
            min.copy(box.min);
            max.copy(box.max);
            return this;
        }

        public Box3 clone() => new Box3().copy(this);
    }
}
