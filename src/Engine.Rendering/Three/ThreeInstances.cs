using System.Globalization;
using System.Runtime.InteropServices;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class InstancedBufferAttribute : Float32BufferAttribute
    {
        public int meshPerAttribute { get; }

        public InstancedBufferAttribute(float[] array, int itemSize, bool normalized = false, int meshPerAttribute = 1)
            : base(array, itemSize, normalized)
            => this.meshPerAttribute = CheckLayout(itemSize, normalized, meshPerAttribute);

        public InstancedBufferAttribute(Float32Array array, int itemSize, bool normalized = false, int meshPerAttribute = 1)
            : base(array, itemSize, normalized)
            => this.meshPerAttribute = CheckLayout(itemSize, normalized, meshPerAttribute);

        public InstancedBufferAttribute(IReadOnlyList<double> array, int itemSize, bool normalized = false, int meshPerAttribute = 1)
            : base(array, itemSize, normalized)
            => this.meshPerAttribute = CheckLayout(itemSize, normalized, meshPerAttribute);

        private static int CheckLayout(int itemSize, bool normalized, int meshPerAttribute)
        {
            if (itemSize > 4 || normalized || meshPerAttribute != 1)
                throw ThreeContract.Unsupported("InstancedBufferAttribute layout",
                    "Use one float, vec2, vec3 or vec4 value per instance without normalization.");
            return meshPerAttribute;
        }

        internal ShaderValueType Type => itemSize switch
        {
            1 => ShaderValueType.Float,
            2 => ShaderValueType.Float2,
            3 => ShaderValueType.Float3,
            _ => ShaderValueType.Float4
        };
    }

    public sealed class InstancedMesh : Mesh
    {
        public Float32BufferAttribute instanceMatrix { get; }
        public Float32BufferAttribute? instanceColor { get; private set; }
        internal int Capacity => instanceMatrix.count;
        private int activeCount;
        public int count
        {
            get => activeCount;
            set
            {
                if (value < 0 || value > Capacity)
                    throw new RenderContractException("THREE_INSTANCE_COUNT", $"InstancedMesh.count must be in [0,{Capacity}].");
                activeCount = value;
            }
        }

        public InstancedMesh(BufferGeometry geometry, ShaderMaterial material, int count) : base(geometry, material)
        {
            if (count < 0 || count > int.MaxValue / 16)
                throw new RenderContractException("THREE_INSTANCE_COUNT", "InstancedMesh requires a nonnegative capacity.");
            RenderDeclarationBudget.Check(checked((long)count * 256));
            instanceMatrix = new(new float[count * 16], 16);
            MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan()).Fill(N.Matrix4x4.Identity);
            this.count = count;
        }

        public void setMatrixAt(int index, Matrix4 matrix)
            => MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan())[index] = matrix.value;

        public void getMatrixAt(int index, Matrix4 matrix)
            => matrix.set(MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan())[index]);

        public void setColorAt(int index, Color color)
        {
            if ((uint)index >= (uint)Capacity) throw new ArgumentOutOfRangeException(nameof(index));
            if (instanceColor is null)
            {
                var colors = new float[Capacity * 3];
                Array.Fill(colors, 1f);
                instanceColor = new(colors, 3);
            }
            instanceColor.setXYZ(index, color.r, color.g, color.b);
        }

        internal ReadOnlySpan<N.Matrix4x4> LocalRows
            => MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan());
    }

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<InstancedMesh, ThreeMaterialRecipe> batchRecipes = new();
        private Dictionary<InstancedMesh, Batch> batches = new();

        private sealed record Batch(string Id, uint FirstObject, InstancedMesh Mesh, BufferGeometry Geometry, string GeometryId,
            N.Matrix4x4 ObjectWorld, bool FrustumCulled, int MatrixVersion, int ColorVersion, int GeometryVersion,
            N.Matrix4x4[] LocalRows, N.Matrix4x4[] Worlds, N.Vector3[] Colors, AttributeSnapshot[] Attributes);

        private sealed record AttributeSnapshot(InstancedBufferAttribute Source, int Version, ForwardAttribute Data);

        private void CaptureBatch(InstancedMesh mesh)
        {
            if (mesh.material.transparent)
                throw ThreeContract.Unsupported("InstancedMesh with transparent ShaderMaterial", "Use opaque materials for a retained batch.");
            var material = mesh.material as ShaderMaterial ?? throw UnsupportedProperty("InstancedMesh.material", "Use ShaderMaterial for InstancedMesh, or Mesh for standard materials.");
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), material)
            {
                Instanced = mesh,
                PerViewCamera = usesOffscreenCameras,
                ScreenOutput = CompensateScreen ? Display : null,
                InstanceAttributes = mesh.geometry.InstanceAttributes.ToDictionary(pair => pair.Key, pair => pair.Value.Type, StringComparer.Ordinal),
                Sample = (name, graph) => MaterialSampler(graph, name, material)
            };
            batchRecipes.Add(mesh, recipe);
            recipeOrder.Add(recipe);
        }

        private ThreeMaterialRecipe ResolveRecipe(Mesh mesh)
        {
            mesh.material.CheckAlive();
            if (mesh is InstancedMesh instanced)
            {
                if (batchRecipes.TryGetValue(instanced, out var batch) && batch.Material == mesh.material) return batch;
                throw ThreeContract.Unsupported("InstancedMesh added or assigned a different material after Cook",
                    "Declare each InstancedMesh in the first frame and change its count or rows afterward.");
            }
            if (mesh.material is ShaderMaterial shader && recipes.TryGetValue(shader, out var recipe)) return recipe;
            if (mesh.material is MeshColorMaterial standard && forwardRecipes.TryGetValue(standard, out var forward)) return forward;
            throw new RenderContractException("THREE_MATERIAL_NOT_COOKED", mesh.material is ShaderMaterial
                ? "Create ShaderMaterial inside ThreeScene.Create(). Additional Mesh objects can share a cooked material."
                : "Create the material inside ThreeScene.Create(). Additional Mesh objects can share a cooked material.");
        }

        private static bool BatchChanged(Batch entry)
        {
            var mesh = entry.Mesh;
            return mesh.geometry != entry.Geometry || mesh.count != entry.Worlds.Length || mesh.World != entry.ObjectWorld || mesh.frustumCulled != entry.FrustumCulled ||
                mesh.instanceMatrix.Version != entry.MatrixVersion || (mesh.instanceColor?.Version ?? -1) != entry.ColorVersion ||
                mesh.geometry.Revision != entry.GeometryVersion || entry.Attributes.Any(item => item.Source.Version != item.Version);
        }

        private Batch ApplyBatch(RenderSceneBuilder builder, InstancedMesh mesh, string geometry, ThreeMaterialRecipe recipe, Batch? previous)
        {
            var attributes = mesh.geometry.InstanceAttributes.ToArray();
            if (attributes.Length != recipe.InstanceAttributes.Count ||
                attributes.Any(pair => !recipe.InstanceAttributes.TryGetValue(pair.Key, out var type) || type != pair.Value.Type))
                throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_LAYOUT", $"{recipe.Id} instance attributes changed after Cook.");
            if (previous is not null && previous.GeometryId == geometry && !BatchChanged(previous)) return previous;

            uint first = previous?.FirstObject ?? nextObjectId;
            if (previous is null) nextObjectId = checked(nextObjectId + (uint)Math.Max(1, mesh.Capacity));
            string id = previous?.Id ?? Name("threeBatch", first);
            bool resize = previous is null || mesh.count != previous.Worlds.Length;
            int matrixVersion = mesh.instanceMatrix.Version;
            bool newLocalRows = previous is null || matrixVersion != previous.MatrixVersion;
            var localRows = newLocalRows ? mesh.LocalRows.ToArray() : previous!.LocalRows;
            bool matrices = resize || newLocalRows || mesh.World != previous!.ObjectWorld;
            var worlds = matrices ? BuildWorlds(mesh, localRows) : previous!.Worlds;
            int colorVersion = mesh.instanceColor?.Version ?? -1;
            var colors = resize || previous!.ColorVersion != colorVersion
                ? Enumerable.Range(0, mesh.count).Select(i => mesh.instanceColor?.XYZ(i) ?? N.Vector3.One).ToArray() : previous.Colors;
            var streams = attributes.Select((pair, i) =>
            {
                var (name, attribute) = pair;
                if (attribute.count < mesh.count)
                    throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_COUNT", $"'{name}' has {attribute.count} values for {mesh.count} instances.");
                var prior = previous?.Attributes[i];
                if (!resize && prior?.Data.Name == name && prior.Source == attribute && prior.Version == attribute.Version) return prior;
                var values = new N.Vector4[mesh.count];
                for (int row = 0; row < values.Length; row++) values[row] = attribute.Packed(row);
                return new AttributeSnapshot(attribute, attribute.Version, ForwardAttribute.Restore(name, attribute.Type, values));
            }).ToArray();

            if (resize || previous!.GeometryId != geometry || previous.FrustumCulled != mesh.frustumCulled)
            {
                if (previous is not null) RemoveBatch(builder, previous);
                if (worlds.Length > 0)
                    builder.AddInstances(id, geometry, recipe.Id, worlds, first, colors, streams.Select(s => s.Data).ToArray(),
                        castShadow: false, renderOrder: 0, frustumCulled: mesh.frustumCulled);
            }
            else
            {
                if (matrices) PatchWorlds(builder, id, previous.Worlds, worlds);
                if (colors != previous.Colors || !streams.SequenceEqual(previous.Attributes))
                {
                    for (int row = 0; row < worlds.Length; row++)
                    {
                        if (colors[row] == previous.Colors[row] && SameAttributes(streams, previous.Attributes, row))
                            continue;
                        var values = streams.Select(s => new ForwardInstanceAttribute(s.Data.Name, s.Data.Type, s.Data[row])).ToArray();
                        builder.SetThreeBatchValues(RowId(id, row), colors[row], values);
                    }
                }
            }
            return new(id, first, mesh, mesh.geometry, geometry, mesh.World, mesh.frustumCulled, matrixVersion,
                colorVersion, mesh.geometry.Revision, localRows, worlds, colors, streams);
        }

        private static N.Matrix4x4[] BuildWorlds(InstancedMesh mesh, N.Matrix4x4[] local)
        {
            var result = new N.Matrix4x4[mesh.count];
            for (int i = 0; i < result.Length; i++) result[i] = local[i] * mesh.World;
            return result;
        }

        private static bool SameAttributes(AttributeSnapshot[] first, AttributeSnapshot[] second, int row)
        {
            for (int i = 0; i < first.Length; i++)
                if (first[i].Data.Name != second[i].Data.Name || first[i].Data[row] != second[i].Data[row]) return false;
            return true;
        }

        private static void PatchWorlds(RenderSceneBuilder builder, string id, N.Matrix4x4[] before, N.Matrix4x4[] after)
        {
            int row = 0;
            while (row < after.Length)
            {
                if (before[row] == after[row]) { row++; continue; }
                int first = row++;
                while (row < after.Length && before[row] != after[row]) row++;
                builder.SetInstanceTransforms(id, first, after.AsSpan(first, row - first));
            }
        }

        private static void RemoveBatch(RenderSceneBuilder builder, Batch entry)
        {
            for (int i = 0; i < entry.Worlds.Length; i++) builder.RemoveInstance(RowId(entry.Id, i));
        }

        private static string RowId(string id, int row) => id + "/" + row.ToString("D10", CultureInfo.InvariantCulture);
    }
}
