using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public enum BufferUsage { Static = 35044, Dynamic = 35048 }
    public const BufferUsage StaticDrawUsage = BufferUsage.Static;
    public const BufferUsage DynamicDrawUsage = BufferUsage.Dynamic;

    /// <summary>A range of array elements marked by addUpdateRange.</summary>
    public readonly record struct UpdateRange(int start, int count);

    /// <summary>Mutable float32 vertex data (Three.js BufferAttribute; Float32BufferAttribute derives from it). Set needsUpdate after writing directly to the array.
    /// A float[] or Float32Array given to BufferAttribute or InstancedBufferAttribute is kept, not copied, as in Three.js; Float32BufferAttribute copies it.</summary>
    public class BufferAttribute
    {
        private List<UpdateRange>? ranges;
        /// <summary>The ranges added since clearUpdateRanges. The engine uploads the whole attribute on needsUpdate, so a range never hides a change outside it.</summary>
        public IReadOnlyList<UpdateRange> updateRanges => ranges ?? (IReadOnlyList<UpdateRange>)Array.Empty<UpdateRange>();
        public void addUpdateRange(int start, int count) => (ranges ??= []).Add(new(start, count));
        public void clearUpdateRanges() => ranges?.Clear();

        /// <summary>One item per instance: InstancedBufferAttribute, or an InterleavedBufferAttribute over an InstancedInterleavedBuffer.</summary>
        internal virtual bool PerInstance => false;
        internal ShaderValueType Type => BufferGeometry.AttributeType(itemSize);

        public float[] array { get; }
        public int itemSize { get; }
        /// <summary>Optional name; morph targets use it for morphTargetDictionary.</summary>
        public string name { get; set; } = "";
        public int count => array.Length / itemSize;
        public bool normalized { get; }
        public BufferUsage usage { get; private set; } = StaticDrawUsage;
        public BufferAttribute setUsage(BufferUsage value)
        {
            if (value is not (StaticDrawUsage or DynamicDrawUsage))
                throw new RenderContractException("THREE_ATTRIBUTE_USAGE", "Use StaticDrawUsage or DynamicDrawUsage.");
            usage = value;
            return this;
        }

        internal int Version { get; private set; }
        public bool needsUpdate { set { if (value) Version++; } }

        public BufferAttribute(float[] array, int itemSize, bool normalized = false)
        {
            ArgumentNullException.ThrowIfNull(array);
            CheckItemSize(array.Length, itemSize);
            (this.array, this.itemSize, this.normalized) = (array, itemSize, normalized);
        }

        public BufferAttribute(Float32Array array, int itemSize, bool normalized = false)
            : this((array ?? throw new ArgumentNullException(nameof(array))).Storage, itemSize, normalized) { }

        public BufferAttribute(IReadOnlyList<float> array, int itemSize, bool normalized = false)
        {
            ArgumentNullException.ThrowIfNull(array);
            CheckItemSize(array.Count, itemSize);
            this.array = array.ToArray();
            this.itemSize = itemSize;
            this.normalized = normalized;
        }

        public BufferAttribute(IReadOnlyList<double> array, int itemSize, bool normalized = false)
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

        public BufferAttribute setXYZ(int index, double x, double y, double z)
        {
            if (itemSize < 3) throw new RenderContractException("THREE_ATTRIBUTE_SIZE", "Float32BufferAttribute.setXYZ requires itemSize >= 3.");
            Write(index, 0, x);
            Write(index, 1, y);
            Write(index, 2, z);
            return this;
        }

        /// <summary>One component of one item. InterleavedBufferAttribute keeps them in its InterleavedBuffer.</summary>
        private protected virtual double Read(int index, int component) => array[checked(index * itemSize + component)];
        private protected virtual void Write(int index, int component, double value) => array[checked(index * itemSize + component)] = ToFloat(value);
        private void Require(int size, string method)
        {
            if (itemSize < size) throw new RenderContractException("THREE_ATTRIBUTE_SIZE", $"{method} requires itemSize >= {size}.");
        }

        public double getX(int index) => Read(index, 0);
        public double getW(int index) { Require(4, "getW"); return Read(index, 3); }
        public double getComponent(int index, int component) { Require(component + 1, "getComponent"); return Read(index, component); }
        public BufferAttribute setComponent(int index, int component, double value) { Require(component + 1, "setComponent"); Write(index, component, value); return this; }
        public BufferAttribute setX(int index, double x) { Write(index, 0, x); return this; }
        public BufferAttribute setZ(int index, double z) { Require(3, "setZ"); Write(index, 2, z); return this; }
        public BufferAttribute setW(int index, double w) { Require(4, "setW"); Write(index, 3, w); return this; }
        public BufferAttribute setXY(int index, double x, double y)
        {
            Require(2, "setXY");
            Write(index, 0, x);
            Write(index, 1, y);
            return this;
        }
        public BufferAttribute setXYZW(int index, double x, double y, double z, double w)
        {
            if (itemSize < 4) throw new RenderContractException("THREE_ATTRIBUTE_SIZE", "setXYZW requires itemSize >= 4.");
            Write(index, 0, x);
            Write(index, 1, y);
            Write(index, 2, z);
            Write(index, 3, w);
            return this;
        }

        public BufferAttribute clone()
        {
            BufferAttribute copy = this switch
            {
                InstancedBufferAttribute instance => new InstancedBufferAttribute((float[])array.Clone(), itemSize, normalized, instance.meshPerAttribute),
                Uint16BufferAttribute => new Uint16BufferAttribute(Array.ConvertAll(array, v => checked((int)v)), itemSize, normalized),
                Float32BufferAttribute => new Float32BufferAttribute(array, itemSize, normalized),
                _ => new BufferAttribute((float[])array.Clone(), itemSize, normalized)
            };
            copy.name = name;
            return copy.setUsage(usage);
        }

        public double getY(int index) => Read(index, 1);
        public double getZ(int index) => Read(index, 2);
        public BufferAttribute setY(int index, double y)
        {
            Write(index, 1, y);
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

    /// <summary>A BufferAttribute over float32 storage. Assignable to BufferAttribute, as in Three.js.</summary>
    public class Float32BufferAttribute : BufferAttribute
    {
        public Float32BufferAttribute(float[] array, int itemSize, bool normalized = false) : base((IReadOnlyList<float>)array, itemSize, normalized) { }
        public Float32BufferAttribute(Float32Array array, int itemSize, bool normalized = false)
            : base((IReadOnlyList<float>)(array ?? throw new ArgumentNullException(nameof(array))).Storage, itemSize, normalized) { }
        public Float32BufferAttribute(IReadOnlyList<float> array, int itemSize, bool normalized = false) : base(array, itemSize, normalized) { }
        public Float32BufferAttribute(IReadOnlyList<double> array, int itemSize, bool normalized = false) : base(array, itemSize, normalized) { }

        public new Float32BufferAttribute setUsage(BufferUsage value)
        {
            base.setUsage(value);
            return this;
        }
        public new Float32BufferAttribute setXYZ(int index, double x, double y, double z)
        {
            base.setXYZ(index, x, y, z);
            return this;
        }
        public new Float32BufferAttribute setY(int index, double y)
        {
            base.setY(index, y);
            return this;
        }
    }

    /// <summary>Integer vertex data such as skinIndex, stored exactly as float (values up to 65535).</summary>
    public class Uint16BufferAttribute : BufferAttribute
    {
        public Uint16BufferAttribute(IReadOnlyList<int> array, int itemSize, bool normalized = false) : base(Checked(array), itemSize, normalized) { }
        public Uint16BufferAttribute(ushort[] array, int itemSize, bool normalized = false)
            : base((array ?? throw new ArgumentNullException(nameof(array))).Select(v => (float)v).ToArray(), itemSize, normalized) { }

        private static float[] Checked(IReadOnlyList<int> array)
        {
            ArgumentNullException.ThrowIfNull(array);
            var result = new float[array.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = array[i] is >= 0 and <= ushort.MaxValue ? array[i]
                    : throw new RenderContractException("THREE_ATTRIBUTE_VALUE", $"Uint16BufferAttribute item {i} ({array[i]}) is outside 0..65535.");
            return result;
        }
    }

    /// <summary>Morph target attributes (Three.js geometry.morphAttributes). Each entry is one target with one item per vertex.
    /// Targets hold absolute positions/normals unless geometry.morphTargetsRelative is true.</summary>
    public sealed class MorphAttributes
    {
        private readonly BufferGeometry geometry;
        internal MorphAttributes(BufferGeometry geometry) => this.geometry = geometry;
        public BufferAttribute[]? position { get; set { field = value; geometry.Revision++; } }
        public BufferAttribute[]? normal { get; set { field = value; geometry.Revision++; } }
        internal int Count => position?.Length ?? normal?.Length ?? 0;
    }

    /// <summary>Indexed or nonindexed triangle geometry with built-in and named float vertex attributes.</summary>
    public partial class BufferGeometry
    {
        private readonly Dictionary<string, BufferAttribute> inputs = new(StringComparer.Ordinal);
        public BufferAttributes attributes { get; }

        public BufferGeometry()
        {
            attributes = new(this);
            morphAttributes = new(this);
        }

        public MorphAttributes morphAttributes { get; }
        public bool morphTargetsRelative { get; set { field = value; Revision++; } }

        private readonly ForwardMesh? importedMesh;
        private (int Geometry, int Position, int Normal, int Uv) importedVersions;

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
            setAttribute("position", new Float32BufferAttribute(position, 3));
            setAttribute("normal", new Float32BufferAttribute(normal, 3));
            setAttribute("uv", new Float32BufferAttribute(uv, 2));
            indices = mesh.Indices;
            importedVersions = (Revision, PositionVersion, NormalVersion, UvVersion);
        }

        internal void AttachImportedMorph(ThreeGltfMorph morph)
        {
            int count = importedMesh!.Vertices.Length;
            var positions = new BufferAttribute[morph.Names.Length];
            var normals = new BufferAttribute[positions.Length];
            for (int t = 0; t < positions.Length; t++)
            {
                var p = new Float32BufferAttribute(new float[count * 3], 3) { name = morph.Names[t] };
                var n = new Float32BufferAttribute(new float[count * 3], 3) { name = morph.Names[t] };
                for (int i = 0; i < count; i++)
                {
                    int offset = (t * count + i) * 3;
                    var dp = morph.Deltas[offset];
                    var dn = morph.Deltas[offset + 1];
                    p.setXYZ(i, dp.X, dp.Y, dp.Z);
                    n.setXYZ(i, dn.X, dn.Y, dn.Z);
                }
                positions[t] = p;
                normals[t] = n;
            }
            morphTargetsRelative = true;
            morphAttributes.position = positions;
            morphAttributes.normal = normals;
            ImportedMorph = morph;
            importedVersions = (Revision, PositionVersion, NormalVersion, UvVersion);
        }

        internal ThreeGltfMorph? ImportedMorph { get; private set; }

        /// <summary>GLTFLoader: add the cooked joints and weights of a skinned primitive to its imported geometry.</summary>
        internal void AttachImportedSkin(IReadOnlyList<SkinVertex> vertices)
        {
            if (importedMesh is null || vertices.Count != importedMesh.Vertices.Length)
                throw new RenderContractException("THREE_GLTF_SKIN", "The cooked skin does not match its mesh.");
            var joints = new float[vertices.Count * 4];
            var weights = new float[vertices.Count * 4];
            for (int i = 0; i < vertices.Count; i++)
                for (int k = 0; k < 4; k++)
                    (joints[i * 4 + k], weights[i * 4 + k]) = (vertices[i].Joints[k], vertices[i].Weights[k]);
            inputs["skinIndex"] = new Uint16BufferAttribute(Array.ConvertAll(joints, value => (int)value), 4);
            inputs["skinWeight"] = new Float32BufferAttribute(weights, 4);
            importedVersions = (Revision, PositionVersion, NormalVersion, UvVersion);
        }

        public sealed class BufferAttributes
        {
            private readonly BufferGeometry geometry;
            internal BufferAttributes(BufferGeometry geometry) => this.geometry = geometry;
            public BufferAttribute position { get => geometry.Positions(); set => geometry.setAttribute("position", value); }
            public BufferAttribute? normal { get => geometry.getAttribute("normal"); set => geometry.AssignOptional("normal", value); }
            public BufferAttribute? uv { get => geometry.getAttribute("uv"); set => geometry.AssignOptional("uv", value); }
            public BufferAttribute this[string name]
            {
                get => geometry.inputs[name];
                set => geometry.setAttribute(name, value);
            }
        }
        internal bool HasInstanceAttributes
        {
            get
            {
                foreach (var attribute in inputs.Values)
                    if (attribute.PerInstance) return true;
                return false;
            }
        }
        internal IEnumerable<KeyValuePair<string, BufferAttribute>> InstanceAttributes
            => inputs.Where(pair => pair.Value.PerInstance);
        internal static bool IsBuiltInAttribute(string name) => name is "position" or "normal" or "uv" or "skinIndex" or "skinWeight";
        internal IEnumerable<KeyValuePair<string, BufferAttribute>> VertexAttributes
            => inputs.Where(pair => pair.Key != "color" && !IsBuiltInAttribute(pair.Key) && !pair.Value.PerInstance);
        internal int VertexAttributeCount { get; private set; }
        internal static ShaderValueType AttributeType(int size) => size switch
        {
            1 => ShaderValueType.Float, 2 => ShaderValueType.Float2, 3 => ShaderValueType.Float3, _ => ShaderValueType.Float4
        };
        internal bool Disposed { get; private set; }

        public void dispose()
        {
            if (Disposed) return;
            Disposed = true;
            Interlocked.Increment(ref materialLifetimeRevision);
        }

        internal void CheckAlive()
        {
            if (Disposed)
                throw new RenderContractException("THREE_GEOMETRY_DISPOSED",
                    "A disposed BufferGeometry is still in use. Remove it and assign a new geometry before rendering or raycasting.");
        }

        private (N.Vector3 Min, N.Vector3 Max) rayBounds;
        private int rayBoundsRevision = -1, rayBoundsVersion = -1;
        internal bool HasIndex => indices is not null;

        /// <summary>The part of the index (or of the vertices without one) that is drawn, as in Three.js. Change it through setDrawRange.</summary>
        public DrawRange drawRange { get; private set; } = new(0, double.PositiveInfinity);
        public void setDrawRange(double start, double count)
        {
            if (!double.IsFinite(start) || start < 0 || start != Math.Truncate(start) ||
                !double.IsPositiveInfinity(count) && (!double.IsFinite(count) || count < 0 || count != Math.Truncate(count)))
                throw new RenderContractException("THREE_DRAW_RANGE", $"setDrawRange({start}, {count}) requires nonnegative integers; count may be PositiveInfinity.");
            if (drawRange.start == start && drawRange.count == count) return;
            drawRange = new(start, count);
            Revision++;
        }

        private uint[]? rangedIndices;
        private int rangedRevision = -1, rangedCount = -1;
        /// <summary>The drawn indices: null when every vertex is drawn in order without an index.</summary>
        internal uint[]? RayIndices
        {
            get
            {
                if (drawRange.IsFull) return indices;
                int total = indices?.Length ?? getAttribute("position")?.count ?? 0;
                if (rangedRevision == Revision && rangedCount == total) return rangedIndices;
                int start = (int)Math.Min(drawRange.start, total), count = (int)Math.Min(drawRange.count, total - start);
                rangedIndices = indices is null
                    ? Enumerable.Range(start, count).Select(i => (uint)i).ToArray() : indices[start..(start + count)];
                (rangedRevision, rangedCount) = (Revision, total);
                return rangedIndices;
            }
        }

        internal (N.Vector3 Min, N.Vector3 Max) RayBounds()
        {
            CheckAlive();
            int version = PositionVersion;
            if (rayBoundsRevision == Revision && rayBoundsVersion == version) return rayBounds;
            var positions = Positions();
            var min = new N.Vector3(float.PositiveInfinity);
            var max = new N.Vector3(float.NegativeInfinity);
            for (int i = 0; i < positions.count; i++)
            {
                var position = positions.XYZ(i);
                if (!RenderMath.Finite(position))
                    throw new RenderContractException("THREE_GEOMETRY_POSITION", "Raycaster requires finite positions.");
                min = N.Vector3.Min(min, position);
                max = N.Vector3.Max(max, position);
            }
            rayBounds = positions.count == 0 ? (N.Vector3.Zero, N.Vector3.Zero) : (min, max);
            (rayBoundsRevision, rayBoundsVersion) = (Revision, version);
            return rayBounds;
        }

        private uint[]? indices;
        private IReadOnlyList<int>? indexView;
        public IReadOnlyList<int>? index
        {
            get => indices is null ? null : indexView ??= Array.AsReadOnly(Array.ConvertAll(indices, i => checked((int)i)));
            set => setIndex(value);
        }

        public Sphere? boundingSphere { get; private set; }
        internal IReadOnlyDictionary<string, BufferAttribute> AttributeInputs => inputs;
        internal bool HasImportedMesh => importedMesh is not null;
        public IReadOnlyList<GeometryGroup> groups { get; internal set; } = Array.Empty<GeometryGroup>();

        private void AssignOptional(string name, BufferAttribute? value)
        {
            if (value is not null) setAttribute(name, value);
            else if (inputs.Remove(name)) Revision++;
        }
        internal int Revision { get; set; }
        internal int PositionVersion => getAttribute("position")?.Version ?? 0;
        internal int NormalVersion => getAttribute("normal")?.Version ?? 0;
        internal int UvVersion => getAttribute("uv")?.Version ?? 0;

        public BufferAttribute? getAttribute(string name) => inputs.GetValueOrDefault(name);
        public BufferGeometry deleteAttribute(string name)
        {
            CheckAlive();
            if (inputs.Remove(name, out var attribute))
            {
                if (!attribute.PerInstance && name != "color" && !IsBuiltInAttribute(name))
                    VertexAttributeCount--;
                Revision++;
            }
            return this;
        }

        /// <summary>Independent CPU geometry, including morph and instance attributes. Imported assets retain their Cook ownership.</summary>
        public BufferGeometry clone()
        {
            CheckAlive();
            if (HasImportedMesh)
                throw ThreeContract.Unsupported("clone() on imported geometry", "Share the imported geometry or copy its attributes to a new BufferGeometry.");
            BufferGeometry copy = this is InstancedBufferGeometry instance
                ? new InstancedBufferGeometry { instanceCount = instance.instanceCount } : new BufferGeometry();
            foreach (var (name, attribute) in inputs) copy.setAttribute(name, attribute.clone());
            copy.indices = indices?.ToArray();
            copy.groups = groups.ToArray();
            copy.drawRange = drawRange;
            copy.morphAttributes.position = morphAttributes.position?.Select(a => a.clone()).ToArray();
            copy.morphAttributes.normal = morphAttributes.normal?.Select(a => a.clone()).ToArray();
            copy.morphTargetsRelative = morphTargetsRelative;
            copy.boundingBox = boundingBox?.clone();
            if (boundingSphere is { } sphere) copy.boundingSphere = new(sphere.center.clone(), sphere.radius);
            return copy;
        }

        public BufferGeometry setAttribute(string name, BufferAttribute attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);
            if (attribute.PerInstance)
            {
                if (inputs.TryGetValue(name, out var existing) && !existing.PerInstance && !IsBuiltInAttribute(name))
                    throw new RenderContractException("THREE_ATTRIBUTE_RATE", $"'{name}' is already a vertex attribute.");
                if (this is InstancedBufferGeometry)
                {
                    if (CurrentDataBudget is null && !inputs.ContainsKey(name) && InstanceAttributes.Count() >= ForwardInstance.MaximumInstanceAttributes)
                        throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_CAPACITY",
                            $"InstancedBufferGeometry supports {ForwardInstance.MaximumInstanceAttributes} instance attributes.");
                    try { ForwardAttribute.ValidateName(name); }
                    catch (RenderContractException error)
                    {
                        throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_NAME", error.Message);
                    }
                }
                else ForwardAttribute.ValidateName(name);
                if (name is "position" or "normal" or "uv" or "instanceMatrix" or "instanceColor")
                    throw ThreeContract.Unsupported($"BufferGeometry.setAttribute('{name}') with an InstancedBufferAttribute");
                inputs[name] = attribute;
                Revision++;
                return this;
            }
            if (name == "color")
            {
                if (attribute.itemSize is not (3 or 4) || importedMesh is not null)
                    throw new RenderContractException("THREE_POINT_COLOR", "Use a vec3 or vec4 float attribute for authored Points colors.");
                inputs[name] = attribute;
                Revision++;
                return this;
            }
            int expected = name switch
            {
                "position" or "normal" => 3,
                "uv" => 2,
                "skinIndex" or "skinWeight" => 4,
                _ => 0
            };
            if (expected == 0)
            {
                if (importedMesh is not null)
                    throw new RenderContractException("THREE_ATTRIBUTE_IMPORTED", "Add custom attributes to author-created BufferGeometry.");
                try { ForwardAttribute.ValidateName(name); }
                catch (RenderContractException error) { throw new RenderContractException("THREE_ATTRIBUTE_NAME", error.Message); }
                if (name is "color" or "instanceMatrix" or "instanceColor")
                    throw new RenderContractException("THREE_ATTRIBUTE_NAME", $"'{name}' is reserved by the Three shader interface.");
                if (attribute.itemSize is < 1 or > 4)
                    throw new RenderContractException("THREE_ATTRIBUTE_SIZE", $"BufferGeometry '{name}' requires itemSize 1 through 4.");
                if (inputs.TryGetValue(name, out var existing))
                {
                    if (existing.PerInstance)
                        throw new RenderContractException("THREE_ATTRIBUTE_RATE", $"'{name}' is already an instance attribute.");
                }
                else
                {
                    if (CurrentDataBudget is null && VertexAttributeCount >= ForwardMesh.MaximumVertexAttributes)
                        throw new RenderContractException("THREE_ATTRIBUTE_CAPACITY",
                            $"BufferGeometry supports {ForwardMesh.MaximumVertexAttributes} custom vertex attributes. Cannot add '{name}'.");
                    VertexAttributeCount++;
                }
            }
            else if (attribute.itemSize != expected)
                throw new RenderContractException("THREE_ATTRIBUTE_SIZE", $"BufferGeometry {name} requires itemSize {expected}.");
            inputs[name] = attribute;
            Revision++;
            return this;
        }

        public BufferGeometry setIndex(int[]? index) => setIndex((IReadOnlyList<int>?)index);

        public BufferGeometry setIndex(IReadOnlyList<int>? index)
        {
            indices = index?.Select(i => i >= 0 ? (uint)i : throw BadIndex()).ToArray();
            indexView = null;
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

        private BufferAttribute Positions() => getAttribute("position") ??
            throw new RenderContractException("THREE_GEOMETRY_POSITION", "BufferGeometry requires a position attribute.");

        private uint[] Triangles(int vertexCount)
        {
            if (indices is null && vertexCount % 3 != 0) throw BadIndex();
            var triangles = indices ?? Enumerable.Range(0, vertexCount).Select(i => (uint)i).ToArray();
            if (triangles.Length % 3 != 0 || triangles.Any(i => i >= vertexCount)) throw BadIndex();
            return triangles;
        }

        public void computeBoundingSphere()
        {
            if (getAttribute("position") is not { count: > 0 } positions)
            {
                boundingSphere = new(new(), 0);
                return;
            }
            var lower = positions.XYZ(0);
            var upper = lower;
            for (int i = 1; i < positions.count; i++)
            {
                lower = N.Vector3.Min(lower, positions.XYZ(i));
                upper = N.Vector3.Max(upper, positions.XYZ(i));
            }
            var center = lower * .5f + upper * .5f;
            double radius = 0;
            for (int i = 0; i < positions.count; i++)
            {
                double x = positions.getX(i) - center.X, y = positions.getY(i) - center.Y, z = positions.getZ(i) - center.Z;
                radius = Math.Max(radius, x * x + y * y + z * z);
            }
            if (!double.IsFinite(radius))
                throw new RenderContractException("THREE_GEOMETRY_POSITION", "computeBoundingSphere requires finite positions.");
            boundingSphere = new(new(center.X, center.Y, center.Z), Math.Sqrt(radius));
        }

        public void computeVertexNormals()
        {
            if (getAttribute("position") is not { } positions) return;
            var normals = ComputeNormals(positions, Triangles(positions.count));
            var attribute = getAttribute("normal");
            if (attribute?.count != positions.count)
            {
                attribute = new Float32BufferAttribute(new float[checked(positions.count * 3)], 3);
                setAttribute("normal", attribute);
            }
            for (int i = 0; i < normals.Length; i++)
                attribute.setXYZ(i, normals[i].X, normals[i].Y, normals[i].Z);
            attribute.needsUpdate = true;
        }

        private static bool[] AreaVertices(BufferAttribute positions, uint[] triangles, int count)
        {
            var drawn = new bool[count];
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = (int)triangles[i], b = (int)triangles[i + 1], c = (int)triangles[i + 2];
                if (N.Vector3.Cross(positions.XYZ(b) - positions.XYZ(a), positions.XYZ(c) - positions.XYZ(a)) == N.Vector3.Zero) continue;
                drawn[a] = drawn[b] = drawn[c] = true;
            }
            return drawn;
        }

        private static N.Vector3[] ComputeNormals(BufferAttribute positions, uint[] triangles)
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

#if SHADER_DEVELOPMENT_WORKER
        // A resize callback can mutate public arrays without setting needsUpdate.
        // Check the actual packed values, including signed zero. Leave generated
        // normals, imported meshes and any nonstandard layout to ToForward.
        internal bool MatchesDevelopmentMesh(ForwardMesh mesh)
        {
            if (Disposed || importedMesh is not null || !drawRange.IsFull || mesh.SourceSymbol != "THREE.BufferGeometry" ||
                mesh.FixedTopologyMotion || mesh.GpuSkinning is not null || mesh.GpuMorph is not null ||
                !mesh.TangentData.IsEmpty || !mesh.VertexColorData.IsEmpty ||
                mesh.CustomVertexData.Count != VertexAttributeCount ||
                getAttribute("position") is not { itemSize: 3 } positions ||
                getAttribute("normal") is not { itemSize: 3 } normals) return false;
            int count = mesh.Vertices.Length;
            var uv = getAttribute("uv");
            if (positions.count != count || normals.count != count ||
                uv is not null && (uv.itemSize != 2 || uv.count != count)) return false;
            if (indices is not null)
            {
                if (!indices.AsSpan().SequenceEqual(mesh.Indices)) return false;
            }
            else
            {
                if (mesh.Indices.Length != count) return false;
                for (int i = 0; i < count; i++) if (mesh.Indices[i] != i) return false;
            }
            for (int i = 0; i < count; i++)
            {
                var packed = new ForwardVertex(positions.XYZ(i), normals.XYZ(i), uv?.XY(i) ?? N.Vector2.Zero);
                if (!SameBits(in packed, in mesh.Vertices[i])) return false;
            }
            int slot = 0;
            foreach (var (name, values) in VertexAttributes)
            {
                var stream = mesh.CustomVertexData[slot++];
                if (stream.Name != name || stream.Type != AttributeType(values.itemSize) || values.count != count) return false;
                for (int i = 0; i < count; i++)
                    if (!SameBits(values.Packed(i), in stream.Data[i])) return false;
            }
            return true;

            static bool SameBits<T>(in T a, in T b) where T : unmanaged =>
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in a, 1))
                    .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in b, 1)));
        }
#endif

        internal RetainedForwardMesh ToForward(string id, RenderBudgetPolicy budget, string? owner = null)
        {
            CheckAlive();
            if (importedMesh is { } imported)
            {
                if (importedVersions != (Revision, PositionVersion, NormalVersion, UvVersion))
                    throw ThreeContract.Unsupported("Editing GLTFLoader geometry", "Edit the source model and Cook it again to preserve tangents and vertex colors.");
                if (!drawRange.IsFull) throw ThreeContract.Unsupported("setDrawRange on GLTFLoader geometry", "Copy its attributes and index to a new BufferGeometry.");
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
            if (VertexAttributeCount != 0)
                budget.ValidateInput(checked(count * (32L + VertexAttributeCount * 16L) + (indices?.Length ?? count) * 4L));
            var triangles = Triangles(count);
            var generated = normals is null ? ComputeNormals(positions, triangles) : null;
            var vertices = new ForwardVertex[count];
            bool[]? drawn = null;
            for (int i = 0; i < count; i++)
            {
                var normal = normals?.XYZ(i) ?? generated![i];
                if (!(normal.LengthSquared() >= 1e-8f) && RenderMath.Finite(normal))
                {
                    // Three.js keeps a zero normal. A vertex used only by zero-area triangles draws no pixel,
                    // so any unit normal gives the same image; the Forward contract requires one.
                    drawn ??= AreaVertices(positions, triangles, count);
                    if (!drawn[i]) normal = N.Vector3.UnitZ;
                }
                if (!RenderMath.Finite(normal) || !(normal.LengthSquared() >= 1e-8f))
                    throw new RenderContractException("MESH_NONFINITE",
                        $"{owner ?? "BufferGeometry"} vertex {i}: normal ({normal.X}, {normal.Y}, {normal.Z}) is zero or not finite on a triangle with area. " +
                        "Give every drawn vertex a non-zero normal: fix the normal attribute, or remove duplicate positions before computeVertexNormals().");
                vertices[i] = new(positions.XYZ(i), normal, uv?.XY(i) ?? N.Vector2.Zero);
            }
            if (!drawRange.IsFull)
            {
                triangles = RayIndices!;
                // WebGL drops an incomplete last triangle. One zero-area triangle keeps an empty range registered and draws no pixel.
                triangles = triangles.Length < 3 ? [0, 0, 0] : triangles[..(triangles.Length / 3 * 3)];
            }
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(triangles.AsSpan()));
            var mesh = new ForwardMesh(id, vertices, triangles, "", "THREE.BufferGeometry");
            if (VertexAttributeCount != 0)
            {
                mesh = mesh with { VertexAttributes = VertexAttributes.Select(pair => PackAttribute(pair.Key, pair.Value, count)).ToArray() };
                mesh.AppendVertexStreamsToHash(hash);
            }
            return new(mesh with { AssetSha256 = Convert.ToHexStringLower(hash.GetHashAndReset()) });
        }

        private static ForwardAttribute PackAttribute(string name, BufferAttribute attribute, int count)
        {
            if (attribute.count != count)
                throw new RenderContractException("THREE_ATTRIBUTE_COUNT",
                    $"BufferGeometry '{name}' has {attribute.count} items for {count} positions.");
            // Float attributes are passed through unchanged, including normalized Float32Array values.
            var values = new N.Vector4[count];
            for (int i = 0; i < count; i++)
            {
                var packed = attribute.Packed(i);
                if (!RenderMath.Finite(packed))
                    throw new RenderContractException("THREE_ATTRIBUTE_VALUE", $"BufferGeometry '{name}' item {i} must be finite.");
                values[i] = packed;
            }
            return ForwardAttribute.Restore(name, AttributeType(attribute.itemSize), values);
        }

        internal void BuildFaces(params (N.Vector3 Normal, N.Vector3 U, N.Vector3 V, float Depth, float Width, float Height, int X, int Y)[] faces)
        {
            long vertexCount = 0, indexCount = 0;
            foreach (var face in faces)
            {
                vertexCount += (face.X + 1L) * (face.Y + 1L);
                indexCount += (long)face.X * face.Y * 6;
            }
            RenderDeclarationBudget.Check(checked(vertexCount * 32 + indexCount * 4), InputLimit);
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
            setAttribute("position", new Float32BufferAttribute(positions, 3));
            setAttribute("normal", new Float32BufferAttribute(normals, 3));
            setAttribute("uv", new Float32BufferAttribute(uvs, 2));
            setIndex(topology);
        }
    }

    /// <summary>Start and count of the drawn index or vertex range.</summary>
    public sealed record DrawRange(double start, double count)
    {
        internal bool IsFull => start == 0 && double.IsPositiveInfinity(count);
    }

    public sealed record GeometryGroup(int start, int count, int materialIndex);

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
