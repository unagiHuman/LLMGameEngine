using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class Ray
    {
        public Vector3 origin { get; } = new();
        public Vector3 direction { get; } = new(0, 0, -1);

        public Ray(Vector3? origin = null, Vector3? direction = null)
        {
            if (origin is not null) this.origin.copy(origin);
            if (direction is not null) this.direction.copy(direction);
        }

        public Ray set(Vector3 origin, Vector3 direction)
        {
            this.origin.copy(origin);
            this.direction.copy(direction);
            return this;
        }

        public Vector3 at(double distance, Vector3 target)
            => target.set(origin.value + direction.value * ToFloat(distance));
    }

    public sealed record RaycastFace(int a, int b, int c, Vector3 normal, int materialIndex = 0);

    public sealed record RaycastIntersection(double distance, Vector3 point, RaycastFace? face, int? faceIndex,
        Object3D @object, Vector2? uv, int? instanceId)
    {
        public int? index { get; init; }
        public double? distanceToRay { get; init; }
    }

    /// <summary>Value snapshots for caller-owned raycast results, in the same spaces as RaycastIntersection.</summary>
    public readonly record struct RaycastHitFace(int a, int b, int c, N.Vector3 normal, int materialIndex = 0);
    public readonly record struct RaycastHit(double distance, N.Vector3 point, RaycastHitFace? face, int? faceIndex,
        Object3D @object, N.Vector2? uv, int? instanceId, int? index = null, double? distanceToRay = null)
    {
        internal RaycastIntersection Snapshot() => new(distance, new Vector3().set(point),
            face is { } f ? new(f.a, f.b, f.c, new Vector3().set(f.normal), f.materialIndex) : null,
            faceIndex, @object, uv is { } tex ? new Vector2().set(tex) : null, instanceId)
            { index = index, distanceToRay = distanceToRay };
    }

    /// <summary>Pass as the third argument. Hits accumulate until clear(). Storage grows at high water marks.</summary>
    public sealed class RaycastResults
    {
        internal readonly Stack<Object3D> Pending = new();
        private readonly List<(RaycastHit Hit, int Order)> entries = [];
        public int Count => entries.Count;
        public RaycastHit this[int index] => entries[index].Hit;
        public void clear() => entries.Clear();
        internal void Add(RaycastHit hit) => entries.Add((hit, entries.Count));

        internal RaycastResults Sorted()
        {
            // Keep traversal order at equal distances, including hits from earlier calls.
            entries.Sort(static (a, b) =>
            {
                int byDistance = a.Hit.distance.CompareTo(b.Hit.distance);
                return byDistance != 0 ? byDistance : a.Order.CompareTo(b.Order);
            });
            return this;
        }

        internal RaycastIntersection[] Snapshot()
        {
            var result = new RaycastIntersection[Count];
            for (int i = 0; i < Count; i++) result[i] = this[i].Snapshot();
            return result;
        }
    }

    public sealed class RaycasterParameters
    {
        public RaycasterPointParameters Points { get; } = new();
        /// <summary>World distance from the ray within which a Line segment counts as hit.</summary>
        public RaycasterPointParameters Line { get; } = new();
    }

    public sealed class RaycasterPointParameters
    {
        public double threshold { get; set; } = 1;
    }

    /// <summary>CPU intersection against retained author geometry. Pointer coordinates use WebGL NDC.</summary>
    public sealed partial class Raycaster(Vector3? origin = null, Vector3? direction = null, double near = 0,
        double far = double.PositiveInfinity)
    {
        public Ray ray { get; } = new(origin, direction);
        public double near { get; set; } = near;
        public double far { get; set; } = far;
        public RaycasterParameters @params { get; } = new();
        /// <summary>The camera that sprites face during the test. setFromCamera sets it.</summary>
        public Object3D? camera { get; set; }

        public void set(Vector3 origin, Vector3 direction) => ray.set(origin, direction);

        public void setFromCamera(Vector2 pointer, Object3D camera)
        {
            ArgumentNullException.ThrowIfNull(pointer);
            camera.RefreshAncestors();
            this.camera = camera;
            var projection = camera switch
            {
                PerspectiveCamera perspective => perspective.projectionMatrix.value,
                OrthographicCamera orthographic => orthographic.projectionMatrix.value,
                _ => throw new RenderContractException("THREE_RAYCAST_CAMERA", "Use PerspectiveCamera or OrthographicCamera.")
            };
            if (!N.Matrix4x4.Invert(projection, out var inverse))
                throw new RenderContractException("THREE_RAYCAST_CAMERA", "The camera projection is singular.");
            var project = N.Vector4.Transform(new N.Vector4(pointer.value, 0, 1), inverse);
            var location = new N.Vector3(project.X, project.Y, project.Z) / project.W;
            if (camera is PerspectiveCamera)
            {
                ray.origin.set(camera.World.Translation);
                ray.direction.set(N.Vector3.Normalize(N.Vector3.TransformNormal(location, camera.World)));
            }
            else
            {
                location.Z = 0;
                ray.origin.set(N.Vector3.Transform(location, camera.World));
                ray.direction.set(N.Vector3.Normalize(N.Vector3.TransformNormal(-N.Vector3.UnitZ, camera.World)));
            }
        }

        public IReadOnlyList<RaycastIntersection> intersectObject(Object3D target, bool recursive = true)
            => intersectObject(target, recursive, new RaycastResults()).Snapshot();

        public IReadOnlyList<RaycastIntersection> intersectObjects(IEnumerable<Object3D> targets, bool recursive = true)
        {
            ArgumentNullException.ThrowIfNull(targets);
            var hits = new RaycastResults();
            var direction = ValidateRay();
            foreach (var root in targets) IntersectRoot(root, recursive, direction, hits);
            return hits.Sorted().Snapshot();
        }

        public RaycastResults intersectObject(Object3D target, bool recursive, RaycastResults optionalTarget)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(optionalTarget);
            IntersectRoot(target, recursive, ValidateRay(), optionalTarget);
            return optionalTarget.Sorted();
        }

        public RaycastResults intersectObjects(IReadOnlyList<Object3D> targets, bool recursive, RaycastResults optionalTarget)
        {
            ArgumentNullException.ThrowIfNull(targets);
            ArgumentNullException.ThrowIfNull(optionalTarget);
            var direction = ValidateRay();
            for (int i = 0; i < targets.Count; i++) IntersectRoot(targets[i], recursive, direction, optionalTarget);
            return optionalTarget.Sorted();
        }

        private N.Vector3 ValidateRay()
        {
            var start = ray.origin.value;
            var direction = N.Vector3.Normalize(ray.direction.value);
            if (!RenderMath.Finite(start) || !RenderMath.Finite(direction) || !double.IsFinite(near) || near < 0 || !(far >= near))
                throw new RenderContractException("THREE_RAYCAST_RANGE", "Raycaster requires a finite origin, a nonzero direction and 0 ≤ near ≤ far.");
            return direction;
        }

        private void IntersectRoot(Object3D root, bool recursive, N.Vector3 direction, RaycastResults hits)
        {
            var start = ray.origin.value;
            var nodes = hits.Pending;
            try
            {
                root.RefreshAncestors();
                nodes.Push(root);
                while (nodes.TryPop(out var node))
                {
                    if (node is Points points) IntersectPoints(points, start, direction, hits);
                    else if (node is Line line) IntersectLine(line, start, direction, near, far, ToFloat(@params.Line.threshold), hits);
                    else if (node is Sprite sprite) IntersectSprite(sprite, start, direction, hits);
                    else if (node is Mesh mesh)
                    {
                        if (mesh is InstancedMesh instances)
                        {
                            var rows = instances.LocalRows;
                            for (int i = 0; i < instances.count; i++)
                                IntersectMesh(mesh, rows[i] * mesh.World, i, start, direction, hits);
                        }
                        else if (mesh.geometry is InstancedBufferGeometry)
                            throw new RenderContractException("THREE_RAYCAST_INSTANCE_GEOMETRY",
                                "Raycaster reads InstancedMesh matrices. Shader-driven InstancedBufferGeometry requires CPU picking geometry.");
                        else IntersectMesh(mesh, mesh.World, null, start, direction, hits);
                    }
                    if (!recursive) continue;
                    for (int i = node.children.Count - 1; i >= 0; i--)
                    {
                        var child = node.children[i];
                        child.RefreshWorld(parentChanged: true);
                        nodes.Push(child);
                    }
                }
            }
            finally { nodes.Clear(); }
        }

        private void IntersectMesh(Mesh mesh, N.Matrix4x4 world, int? instanceId, N.Vector3 origin,
            N.Vector3 direction, RaycastResults hits)
        {
            var geometry = mesh.geometry;
            var bounds = geometry.RayBounds();
            if (!N.Matrix4x4.Invert(world, out var inverse)) return;
            var start = N.Vector3.Transform(origin, inverse);
            var axis = N.Vector3.TransformNormal(direction, inverse);
            if (!HitBox(start, axis, bounds.Min, bounds.Max, near, far)) return;
            var positions = geometry.attributes.position;
            var indices = geometry.RayIndices;
            int count = indices?.Length ?? positions.count;
            var uv = geometry.attributes.uv;
            if (count % 3 != 0 || uv is not null && uv.count != positions.count)
                throw new RenderContractException("THREE_RAYCAST_GEOMETRY", "Raycaster requires complete triangles and one UV per position.");
            for (int i = 0; i < count; i += 3)
            {
                int a = indices is null ? i : (int)indices[i];
                int b = indices is null ? i + 1 : (int)indices[i + 1];
                int c = indices is null ? i + 2 : (int)indices[i + 2];
                if ((uint)a >= positions.count || (uint)b >= positions.count || (uint)c >= positions.count)
                    throw new RenderContractException("THREE_RAYCAST_GEOMETRY", "A triangle references a position outside the geometry.");
                var p = positions.XYZ(a);
                var e1 = positions.XYZ(b) - p;
                var e2 = positions.XYZ(c) - p;
                var across = N.Vector3.Cross(axis, e2);
                var determinant = N.Vector3.Dot(e1, across);
                var side = mesh.material.side;
                if (determinant == 0 || side == FrontSide && determinant < 0 || side == BackSide && determinant > 0) continue;
                var offset = start - p;
                float u = N.Vector3.Dot(offset, across) / determinant;
                if (u < 0 || u > 1) continue;
                var cross = N.Vector3.Cross(offset, e1);
                float v = N.Vector3.Dot(axis, cross) / determinant;
                if (v < 0 || u + v > 1) continue;
                // The local direction retains its transformed length, so t is in world units.
                float distance = N.Vector3.Dot(e2, cross) / determinant;
                if (!float.IsFinite(distance) || distance < near || distance > far) continue;
                N.Vector2? tex = uv is null ? null : uv.XY(a) * (1 - u - v) + uv.XY(b) * u + uv.XY(c) * v;
                var normal = N.Vector3.Normalize(N.Vector3.Cross(e1, e2));
                hits.Add(new(distance, origin + direction * distance,
                    new(a, b, c, normal), (i + (int)geometry.drawRange.start) / 3, mesh, tex, instanceId));
            }
        }

        /// <summary>A sprite is the camera-facing quad that the renderer draws: centered by Sprite.center, sized by the
        /// world scale (times view depth without sizeAttenuation) and turned by SpriteMaterial.rotation.</summary>
        private void IntersectSprite(Sprite sprite, N.Vector3 origin, N.Vector3 direction, RaycastResults hits)
        {
            if (camera is null)
                throw new RenderContractException("THREE_RAYCAST_CAMERA",
                    $"Raycaster.camera is required to hit Sprite '{sprite.name}'. Call setFromCamera or set raycaster.camera.");
            camera.RefreshAncestors();
            var view = camera.World;
            var right = N.Vector3.Normalize(new N.Vector3(view.M11, view.M12, view.M13));
            var up = N.Vector3.Normalize(new N.Vector3(view.M21, view.M22, view.M23));
            var forward = -N.Vector3.Normalize(new N.Vector3(view.M31, view.M32, view.M33));
            var world = sprite.World;
            var position = world.Translation;
            var size = new N.Vector2(new N.Vector3(world.M11, world.M12, world.M13).Length(), new N.Vector3(world.M21, world.M22, world.M23).Length());
            var material = sprite.material as SpriteMaterial;
            if (material is { sizeAttenuation: false } && camera is PerspectiveCamera)
                size *= N.Vector3.Dot(position - view.Translation, forward);
            double angle = material?.rotation ?? 0;
            float sin = (float)Math.Sin(angle), cos = (float)Math.Cos(angle);
            var center = sprite.center.value;
            N.Vector3 Corner(N.Vector2 uv)
            {
                var offset = (uv - center) * size;
                return position + right * (cos * offset.X - sin * offset.Y) + up * (sin * offset.X + cos * offset.Y);
            }
            N.Vector2[] uvs = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
            foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 3) })
            {
                var p = Corner(uvs[a]);
                var e1 = Corner(uvs[b]) - p;
                var e2 = Corner(uvs[c]) - p;
                var across = N.Vector3.Cross(direction, e2);
                float determinant = N.Vector3.Dot(e1, across);
                if (determinant == 0) continue;
                var offset = origin - p;
                float u = N.Vector3.Dot(offset, across) / determinant;
                if (u < 0 || u > 1) continue;
                var cross = N.Vector3.Cross(offset, e1);
                float v = N.Vector3.Dot(direction, cross) / determinant;
                if (v < 0 || u + v > 1) continue;
                float distance = N.Vector3.Dot(e2, cross) / determinant;
                if (!float.IsFinite(distance) || distance < near || distance > far) continue;
                hits.Add(new(distance, origin + direction * distance, null, null, sprite,
                    uvs[a] * (1 - u - v) + uvs[b] * u + uvs[c] * v, null));
                return;
            }
        }

        private void IntersectPoints(Points points, N.Vector3 origin, N.Vector3 direction, RaycastResults hits)
        {
            var geometry = points.geometry;
            var bounds = geometry.RayBounds();
            float threshold = ToFloat(@params.Points.threshold);
            if (!float.IsFinite(threshold) || threshold < 0)
                throw new RenderContractException("THREE_RAYCAST_THRESHOLD", "Raycaster.params.Points.threshold must be finite and nonnegative.");
            var world = points.World;
            if (!N.Matrix4x4.Invert(world, out var inverse)) return;
            var start = N.Vector3.Transform(origin, inverse);
            var axis = N.Vector3.TransformNormal(direction, inverse);
            // Transform the world-space tolerance conservatively for the local broad phase.
            var expand = threshold * new N.Vector3(new N.Vector3(inverse.M11, inverse.M21, inverse.M31).Length(),
                new N.Vector3(inverse.M12, inverse.M22, inverse.M32).Length(), new N.Vector3(inverse.M13, inverse.M23, inverse.M33).Length());
            if (!HitBox(start, axis, bounds.Min - expand, bounds.Max + expand, near, far)) return;
            var positions = geometry.attributes.position;
            var indices = geometry.RayIndices;
            int count = indices?.Length ?? positions.count;
            for (int i = 0; i < count; i++)
            {
                int index = indices is null ? i : (int)indices[i];
                if ((uint)index >= positions.count)
                    throw new RenderContractException("THREE_RAYCAST_GEOMETRY", "A point index references a position outside the geometry.");
                var position = N.Vector3.Transform(positions.XYZ(index), world);
                float distance = Math.Max(0, N.Vector3.Dot(position - origin, direction));
                if (distance < near || distance > far) continue;
                var point = origin + direction * distance;
                float gap = N.Vector3.DistanceSquared(position, point);
                if (gap > threshold * threshold) continue;
                hits.Add(new(distance, point, null, null, points, null, null, index, Math.Sqrt(gap)));
            }
        }

        private static bool HitBox(N.Vector3 start, N.Vector3 direction, N.Vector3 min, N.Vector3 max, double lower, double upper)
        {
            for (int i = 0; i < 3; i++)
            {
                float axis = direction[i], origin = start[i];
                if (axis == 0)
                {
                    if (origin < min[i] || origin > max[i]) return false;
                    continue;
                }
                double a = ((double)min[i] - origin) / axis;
                double b = ((double)max[i] - origin) / axis;
                lower = Math.Max(lower, Math.Min(a, b));
                upper = Math.Min(upper, Math.Max(a, b));
                if (lower > upper) return false;
            }
            return true;
        }
    }
}
