using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Mutable float storage. Set needsUpdate after writing directly to the array.</summary>
    public class Float32BufferAttribute
    {
        public float[] array { get; }
        public int itemSize { get; }
        public int count => array.Length / itemSize;
        public bool normalized { get; }
        internal int Version { get; private set; }
        public bool needsUpdate { set { if (value) Version++; } }

        public Float32BufferAttribute(float[] array, int itemSize, bool normalized = false)
            : this((IReadOnlyList<float>)array, itemSize, normalized) { }

        public Float32BufferAttribute(Float32Array array, int itemSize, bool normalized = false)
            : this((array ?? throw new ArgumentNullException(nameof(array))).Storage, itemSize, normalized) { }

        public Float32BufferAttribute(IReadOnlyList<float> array, int itemSize, bool normalized = false)
        {
            ArgumentNullException.ThrowIfNull(array);
            CheckItemSize(array.Count, itemSize);
            this.array = array.ToArray();
            this.itemSize = itemSize;
            this.normalized = normalized;
        }

        public Float32BufferAttribute(IReadOnlyList<double> array, int itemSize, bool normalized = false)
        {
            ArgumentNullException.ThrowIfNull(array);
            CheckItemSize(array.Count, itemSize);
            this.array = new float[array.Count];
            for (int i = 0; i < this.array.Length; i++) this.array[i] = ToFloat(array[i]);
            this.itemSize = itemSize;
            this.normalized = normalized;
        }

        private static void CheckItemSize(int count, int itemSize)
        {
            if (itemSize <= 0 || count % itemSize != 0)
                throw new RenderContractException("THREE_ATTRIBUTE_SIZE", "Float32BufferAttribute requires complete items.");
        }

        public Float32BufferAttribute setXYZ(int index, double x, double y, double z)
        {
            if (itemSize < 3) throw new RenderContractException("THREE_ATTRIBUTE_SIZE", "Float32BufferAttribute.setXYZ requires itemSize >= 3.");
            index = checked(index * itemSize);
            (array[index], array[index + 1], array[index + 2]) = (ToFloat(x), ToFloat(y), ToFloat(z));
            return this;
        }

        public double getX(int index) => array[checked(index * itemSize)];
        public double getY(int index) => array[checked(index * itemSize + 1)];
        public double getZ(int index) => array[checked(index * itemSize + 2)];
        public Float32BufferAttribute setY(int index, double y)
        {
            array[checked(index * itemSize + 1)] = ToFloat(y);
            return this;
        }

        internal N.Vector3 XYZ(int i) => new(array[i * itemSize], array[i * itemSize + 1], array[i * itemSize + 2]);
        internal N.Vector2 XY(int i) => new(array[i * itemSize], array[i * itemSize + 1]);
        internal N.Vector4 Packed(int i)
        {
            int offset = i * itemSize;
            return new(array[offset], itemSize > 1 ? array[offset + 1] : 0,
                itemSize > 2 ? array[offset + 2] : 0, itemSize > 3 ? array[offset + 3] : 0);
        }
    }

    /// <summary>Indexed or nonindexed triangle geometry with position, normal and uv attributes.</summary>
    public class BufferGeometry
    {
        private readonly Dictionary<string, Float32BufferAttribute> inputs = new(StringComparer.Ordinal);
        public BufferAttributes attributes { get; }

        public BufferGeometry() => attributes = new(this);

        private readonly ForwardMesh? importedMesh;
        private readonly (int Geometry, int Position, int Normal, int Uv) importedVersions;

        internal BufferGeometry(ForwardMesh mesh) : this()
        {
            importedMesh = mesh;
            var position = new float[checked(mesh.Vertices.Length * 3)];
            var normal = new float[position.Length];
            var uv = new float[checked(mesh.Vertices.Length * 2)];
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var vertex = mesh.Vertices[i];
                (position[i * 3], position[i * 3 + 1], position[i * 3 + 2]) = (vertex.Position.X, vertex.Position.Y, vertex.Position.Z);
                (normal[i * 3], normal[i * 3 + 1], normal[i * 3 + 2]) = (vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z);
                (uv[i * 2], uv[i * 2 + 1]) = (vertex.Uv.X, vertex.Uv.Y);
            }
            setAttribute("position", new(position, 3));
            setAttribute("normal", new(normal, 3));
            setAttribute("uv", new(uv, 2));
            indices = mesh.Indices;
            importedVersions = (Revision, PositionVersion, NormalVersion, UvVersion);
        }

        public sealed class BufferAttributes
        {
            private readonly BufferGeometry geometry;
            internal BufferAttributes(BufferGeometry geometry) => this.geometry = geometry;
            public Float32BufferAttribute position => geometry.Positions();
            public Float32BufferAttribute? normal => geometry.getAttribute("normal");
            public Float32BufferAttribute? uv => geometry.getAttribute("uv");
            public Float32BufferAttribute this[string name] => geometry.inputs[name];
        }
        internal IEnumerable<KeyValuePair<string, InstancedBufferAttribute>> InstanceAttributes
            => inputs.Where(pair => pair.Value is InstancedBufferAttribute)
                .Select(pair => KeyValuePair.Create(pair.Key, (InstancedBufferAttribute)pair.Value));
        private uint[]? indices;
        internal int Revision { get; private set; }
        internal int PositionVersion => getAttribute("position")?.Version ?? 0;
        internal int NormalVersion => getAttribute("normal")?.Version ?? 0;
        internal int UvVersion => getAttribute("uv")?.Version ?? 0;

        public Float32BufferAttribute? getAttribute(string name) => inputs.GetValueOrDefault(name);
        public BufferGeometry setAttribute(string name, Float32BufferAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);
            if (attribute is InstancedBufferAttribute)
            {
                ForwardAttribute.ValidateName(name);
                if (name is "position" or "normal" or "uv" or "instanceMatrix" or "instanceColor")
                    throw ThreeContract.Unsupported($"BufferGeometry.setAttribute('{name}') with an InstancedBufferAttribute");
                inputs[name] = attribute;
                Revision++;
                return this;
            }
            int expected = name switch
            {
                "position" or "normal" => 3,
                "uv" => 2,
                _ => throw ThreeContract.Unsupported($"BufferGeometry.setAttribute('{name}')", "Use position, normal or uv in P0.")
            };
            if (attribute.itemSize != expected)
                throw new RenderContractException("THREE_ATTRIBUTE_SIZE", $"BufferGeometry {name} requires itemSize {expected}.");
            inputs[name] = attribute;
            Revision++;
            return this;
        }

        public BufferGeometry setIndex(int[]? index) => setIndex((IReadOnlyList<int>?)index);

        public BufferGeometry setIndex(IReadOnlyList<int>? index)
        {
            indices = index?.Select(i => i >= 0 ? (uint)i : throw BadIndex()).ToArray();
            Revision++;
            return this;
        }

        public BufferGeometry rotateX(double radians)
        {
            var rotation = N.Matrix4x4.CreateRotationX(ToFloat(radians));
            foreach (string name in new[] { "position", "normal" })
            {
                if (getAttribute(name) is not { } attribute) continue;
                for (int i = 0; i < attribute.count; i++)
                {
                    var v = N.Vector3.TransformNormal(attribute.XYZ(i), rotation);
                    attribute.setXYZ(i, v.X, v.Y, v.Z);
                }
                attribute.needsUpdate = true;
            }
            return this;
        }

        private static RenderContractException BadIndex()
            => new("THREE_GEOMETRY_INDEX", "BufferGeometry requires complete triangles with indices in the position attribute.");

        private Float32BufferAttribute Positions() => getAttribute("position") ??
            throw new RenderContractException("THREE_GEOMETRY_POSITION", "BufferGeometry requires a position attribute.");

        private uint[] Triangles(int vertexCount)
        {
            if (indices is null && vertexCount % 3 != 0) throw BadIndex();
            var triangles = indices ?? Enumerable.Range(0, vertexCount).Select(i => (uint)i).ToArray();
            if (triangles.Length % 3 != 0 || triangles.Any(i => i >= vertexCount)) throw BadIndex();
            return triangles;
        }

        public void computeVertexNormals()
        {
            if (getAttribute("position") is not { } positions) return;
            var normals = ComputeNormals(positions, Triangles(positions.count));
            var attribute = getAttribute("normal");
            if (attribute?.count != positions.count)
            {
                attribute = new(new float[checked(positions.count * 3)], 3);
                setAttribute("normal", attribute);
            }
            for (int i = 0; i < normals.Length; i++)
                attribute.setXYZ(i, normals[i].X, normals[i].Y, normals[i].Z);
            attribute.needsUpdate = true;
        }

        private static N.Vector3[] ComputeNormals(Float32BufferAttribute positions, uint[] triangles)
        {
            var normals = new N.Vector3[positions.count];
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = (int)triangles[i], b = (int)triangles[i + 1], c = (int)triangles[i + 2];
                var n = N.Vector3.Cross(positions.XYZ(b) - positions.XYZ(a), positions.XYZ(c) - positions.XYZ(a));
                normals[a] += n;
                normals[b] += n;
                normals[c] += n;
            }
            for (int i = 0; i < normals.Length; i++)
                if (normals[i] != N.Vector3.Zero) normals[i] = N.Vector3.Normalize(normals[i]);
            return normals;
        }

        internal RetainedForwardMesh ToForward(string id, RenderBudgetPolicy budget)
        {
            if (importedMesh is { } imported)
            {
                if (importedVersions != (Revision, PositionVersion, NormalVersion, UvVersion))
                    throw ThreeContract.Unsupported("Editing GLTFLoader geometry", "Edit the source model and Cook it again to preserve tangents and vertex colors.");
                RenderSceneBudget.Mesh(imported.Vertices.Length, imported.Indices.Length, budget, id);
                return new(imported with { Id = id });
            }
            var positions = Positions();
            var normals = getAttribute("normal");
            var uv = getAttribute("uv");
            if (normals is not null && normals.count != positions.count || uv is not null && uv.count != positions.count)
                throw new RenderContractException("THREE_GEOMETRY_ATTRIBUTES",
                    "BufferGeometry requires one normal per position. Call computeVertexNormals() or setAttribute('normal', …). If present, uv must also match.");
            int count = positions.count;
            RenderSceneBudget.Mesh(count, indices?.Length ?? count, budget, id);
            var triangles = Triangles(count);
            var generated = normals is null ? ComputeNormals(positions, triangles) : null;
            var vertices = new ForwardVertex[count];
            for (int i = 0; i < count; i++)
                vertices[i] = new(positions.XYZ(i), normals?.XYZ(i) ?? generated![i], uv?.XY(i) ?? N.Vector2.Zero);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(triangles.AsSpan()));
            return new(new ForwardMesh(id, vertices, triangles, Convert.ToHexStringLower(hash.GetHashAndReset()), "THREE.BufferGeometry"));
        }

        internal void BuildFaces(params (N.Vector3 Normal, N.Vector3 U, N.Vector3 V, float Depth, float Width, float Height, int X, int Y)[] faces)
        {
            long vertexCount = 0, indexCount = 0;
            foreach (var face in faces)
            {
                vertexCount += (face.X + 1L) * (face.Y + 1L);
                indexCount += (long)face.X * face.Y * 6;
            }
            RenderDeclarationBudget.Check(checked(vertexCount * 32 + indexCount * 4));
            var positions = new float[checked((int)vertexCount * 3)];
            var normals = new float[positions.Length];
            var uvs = new float[checked((int)vertexCount * 2)];
            var topology = new int[checked((int)indexCount)];
            int first = 0, nextIndex = 0;
            foreach (var face in faces)
            {
                int stride = face.X + 1;
                for (int row = 0; row <= face.Y; row++)
                for (int col = 0; col <= face.X; col++)
                {
                    int vertex = first + row * stride + col;
                    float u = (float)col / face.X, v = 1f - (float)row / face.Y;
                    var p = face.Normal * (face.Depth / 2) +
                        face.U * ((u - .5f) * face.Width) + face.V * ((v - .5f) * face.Height);
                    (positions[3 * vertex], positions[3 * vertex + 1], positions[3 * vertex + 2]) = (p.X, p.Y, p.Z);
                    (normals[3 * vertex], normals[3 * vertex + 1], normals[3 * vertex + 2]) = (face.Normal.X, face.Normal.Y, face.Normal.Z);
                    (uvs[2 * vertex], uvs[2 * vertex + 1]) = (u, v);
                    if (col == face.X || row == face.Y) continue;
                    int below = vertex + stride;
                    topology[nextIndex++] = vertex;
                    topology[nextIndex++] = below;
                    topology[nextIndex++] = vertex + 1;
                    topology[nextIndex++] = below;
                    topology[nextIndex++] = below + 1;
                    topology[nextIndex++] = vertex + 1;
                }
                first += stride * (face.Y + 1);
            }
            setAttribute("position", new(positions, 3));
            setAttribute("normal", new(normals, 3));
            setAttribute("uv", new(uvs, 2));
            setIndex(topology);
        }
    }

    public sealed class PlaneGeometry : BufferGeometry
    {
        public PlaneGeometry(double width = 1, double height = 1, double widthSegments = 1, double heightSegments = 1)
            => BuildFaces((N.Vector3.UnitZ, N.Vector3.UnitX, N.Vector3.UnitY, 0, ToFloat(width), ToFloat(height),
                Math.Max(1, FloorToInt(widthSegments)), Math.Max(1, FloorToInt(heightSegments))));
    }

    public sealed class BoxGeometry : BufferGeometry
    {
        public BoxGeometry(double width = 1, double height = 1, double depth = 1,
            double widthSegments = 1, double heightSegments = 1, double depthSegments = 1)
        {
            var x = N.Vector3.UnitX;
            var y = N.Vector3.UnitY;
            var z = N.Vector3.UnitZ;
            int nx = Math.Max(1, FloorToInt(widthSegments)), ny = Math.Max(1, FloorToInt(heightSegments)), nz = Math.Max(1, FloorToInt(depthSegments));
            var (w, h, d) = (ToFloat(width), ToFloat(height), ToFloat(depth));
            BuildFaces((x, -z, y, w, d, h, nz, ny), (-x, z, y, w, d, h, nz, ny),
                (y, x, -z, h, w, d, nx, nz), (-y, x, z, h, w, d, nx, nz),
                (z, x, y, d, w, h, nx, ny), (-z, -x, y, d, w, h, nx, ny));
        }
    }
}
