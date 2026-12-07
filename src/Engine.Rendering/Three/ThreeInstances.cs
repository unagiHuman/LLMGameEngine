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
        private Float32BufferAttribute? colors;
        /// <summary>The linear RGB rows. The first access creates a white stream.</summary>
        public Float32BufferAttribute instanceColor => colors ??= CreateColors();
        internal bool HasInstanceColor => colors is not null;
        internal int ColorVersion => colors?.Version ?? -1;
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

        public InstancedMesh(BufferGeometry geometry, ShaderMaterial material, int count)
            : this(geometry, (Material)material, count) { }

        public InstancedMesh(BufferGeometry geometry, Material material, int count) : base(geometry, material)
        {
            if (material is not (MeshColorMaterial or ShaderMaterial))
                throw UnsupportedProperty("InstancedMesh.material", "Use a built-in mesh material or ShaderMaterial.");
            if (count < 0 || count > int.MaxValue / 16)
                throw new RenderContractException("THREE_INSTANCE_COUNT", "InstancedMesh requires a nonnegative capacity.");
            RenderDeclarationBudget.Check(checked((long)count * 256));
            instanceMatrix = new(new float[count * 16], 16);
            MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan()).Fill(N.Matrix4x4.Identity);
            this.count = count;
        }

        public void setMatrixAt(int index, Matrix4 matrix)
        {
            CheckIndex(index);
            ArgumentNullException.ThrowIfNull(matrix);
            if (material is MeshColorMaterial && RenderInstanceDiagnostics.TransformReason(matrix.value) is { } reason)
                throw new RenderContractException("INSTANCE_INVALID", $"InstancedMesh matrix at row {index}: {reason}.");
            MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan())[index] = matrix.value;
        }

        public void getMatrixAt(int index, Matrix4 matrix)
        {
            CheckIndex(index);
            ArgumentNullException.ThrowIfNull(matrix);
            matrix.set(LocalRows[index]);
        }

        public void setColorAt(int index, Color color)
        {
            CheckIndex(index);
            ArgumentNullException.ThrowIfNull(color);
            if (material is MeshColorMaterial) ForwardInstance.ValidateTint(nameof(InstancedMesh), color.value);
            instanceColor.setXYZ(index, color.r, color.g, color.b);
        }

        public void getColorAt(int index, Color color)
        {
            CheckIndex(index);
            ArgumentNullException.ThrowIfNull(color);
            var rgb = ColorAt(index);
            color.setRGB(rgb.X, rgb.Y, rgb.Z);
        }

        private void CheckIndex(int index)
        {
            if ((uint)index >= (uint)Capacity) throw new ArgumentOutOfRangeException(nameof(index));
        }

        private Float32BufferAttribute CreateColors()
        {
            var rows = new float[Capacity * 3];
            Array.Fill(rows, 1f);
            return new(rows, 3);
        }

        internal N.Vector3 ColorAt(int index) => colors?.XYZ(index) ?? N.Vector3.One;

        internal ReadOnlySpan<N.Matrix4x4> LocalRows
            => MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan());
    }

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<InstancedMesh, ThreeMaterialRecipe> batchRecipes = new();
        private Dictionary<InstancedMesh, Batch> batches = new();
        private bool hasShaderBatches;

        private sealed record Batch(string Id, uint FirstObject, InstancedMesh Mesh, BufferGeometry Geometry, string GeometryId,
            N.Matrix4x4 ObjectWorld, bool FrustumCulled, bool CastShadow, bool ReceiveShadow, float Order,
            int MatrixVersion, int ColorVersion, int GeometryVersion,
            N.Matrix4x4[] LocalRows, N.Matrix4x4[] Worlds, N.Vector3[] Colors, AttributeSnapshot[] Attributes);

        private sealed record AttributeSnapshot(InstancedBufferAttribute Source, int Version, ForwardAttribute Data);

        private void CaptureBatch(InstancedMesh mesh)
        {
            if (mesh.material is MeshColorMaterial standard)
            {
                batchRecipes.Add(mesh, CaptureForwardMaterial(standard, instanced: true));
                return;
            }
            if (mesh.material.transparent)
                throw ThreeContract.Unsupported("InstancedMesh with transparent ShaderMaterial", "Use opaque materials for a retained batch.");
            var material = mesh.material as ShaderMaterial ?? throw UnsupportedProperty("InstancedMesh.material", "Use a built-in mesh material or ShaderMaterial.");
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), material)
            {
                Instanced = mesh,
                PerViewCamera = usesOffscreenCameras,
                ScreenOutput = CompensateScreen ? Display : null,
                InstanceAttributes = mesh.geometry.InstanceAttributes.ToDictionary(pair => pair.Key, pair => pair.Value.Type, StringComparer.Ordinal),
                Sample = (name, graph) => MaterialSampler(graph, name, material)
            };
            hasShaderBatches = true;
            batchRecipes.Add(mesh, recipe);
            recipeOrder.Add(recipe);
        }

        private ThreeMaterialRecipe ResolveRecipe(Mesh mesh)
        {
            mesh.material.CheckAlive();
            if (mesh is InstancedMesh instanced)
            {
                if (batchRecipes.TryGetValue(instanced, out var batch) && MatchesBatchMaterial(batch, instanced)) return batch;
                throw ThreeContract.Unsupported("InstancedMesh added or assigned a different material after Cook",
                    "Declare each InstancedMesh in the first frame and change its count or rows afterward.");
            }
            if (mesh.material is ShaderMaterial shader && recipes.TryGetValue(shader, out var recipe)) return recipe;
            if (mesh.material is MeshColorMaterial standard &&
                (forwardRecipes.TryGetValue(standard, out var forward) || instancedForwardRecipes.TryGetValue(standard, out forward))) return forward;
            throw new RenderContractException("THREE_MATERIAL_NOT_COOKED", mesh.material is ShaderMaterial
                ? "Create ShaderMaterial inside ThreeScene.Create(). Additional Mesh objects can share a cooked material."
                : "Create the material inside ThreeScene.Create(). Additional Mesh objects can share a cooked material.");
        }

        private static bool MatchesBatchMaterial(ThreeMaterialRecipe recipe, InstancedMesh mesh)
            => ((Material?)recipe.Standard?.Material ?? recipe.Material) == mesh.material;

        private bool BatchCastShadow(InstancedMesh mesh) => mesh.material is MeshColorMaterial && CastShadow(mesh);
        private static bool BatchReceiveShadow(InstancedMesh mesh) => mesh.material is ShaderMaterial || mesh.receiveShadow;
        private static float BatchOrder(InstancedMesh mesh, N.Matrix4x4 view) => mesh.material is MeshColorMaterial ? Order(mesh, view) : 0;

        private static bool BatchChanged(Batch entry, bool castShadow, bool receiveShadow, float order)
        {
            var mesh = entry.Mesh;
            return mesh.geometry != entry.Geometry || mesh.count != entry.Worlds.Length || mesh.World != entry.ObjectWorld || mesh.frustumCulled != entry.FrustumCulled ||
                castShadow != entry.CastShadow || receiveShadow != entry.ReceiveShadow || order != entry.Order ||
                mesh.instanceMatrix.Version != entry.MatrixVersion || mesh.ColorVersion != entry.ColorVersion ||
                mesh.geometry.Revision != entry.GeometryVersion || entry.Attributes.Any(item => item.Source.Version != item.Version);
        }

        private Batch ApplyBatch(RenderSceneBuilder builder, InstancedMesh mesh, string geometry, ThreeMaterialRecipe recipe,
            Batch? previous, N.Matrix4x4 view)
        {
            var attributes = recipe.Standard is null ? mesh.geometry.InstanceAttributes.ToArray() : [];
            if (attributes.Length != recipe.InstanceAttributes.Count ||
                attributes.Any(pair => !recipe.InstanceAttributes.TryGetValue(pair.Key, out var type) || type != pair.Value.Type))
                throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_LAYOUT", $"{recipe.Id} instance attributes changed after Cook.");
            bool castShadow = BatchCastShadow(mesh);
            bool receiveShadow = BatchReceiveShadow(mesh);
            float order = BatchOrder(mesh, view);
            if (previous is not null && previous.GeometryId == geometry && !BatchChanged(previous, castShadow, receiveShadow, order))
                return previous;

            uint first = previous?.FirstObject ?? nextObjectId;
            if (previous is null) nextObjectId = checked(nextObjectId + (uint)Math.Max(1, mesh.Capacity));
            string id = previous?.Id ?? Name("threeBatch", first);
            bool resize = previous is null || mesh.count != previous.Worlds.Length;
            int matrixVersion = mesh.instanceMatrix.Version;
            bool newLocalRows = previous is null || matrixVersion != previous.MatrixVersion;
            var localRows = newLocalRows ? mesh.LocalRows.ToArray() : previous!.LocalRows;
            bool matrices = resize || newLocalRows || mesh.World != previous!.ObjectWorld;
            var worlds = matrices ? BuildWorlds(mesh, localRows) : previous!.Worlds;
            int colorVersion = mesh.ColorVersion;
            var colors = resize || previous!.ColorVersion != colorVersion
                ? Enumerable.Range(0, mesh.count).Select(mesh.ColorAt).ToArray() : previous.Colors;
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
                        castShadow, order, mesh.frustumCulled, receiveShadow);
            }
            else
            {
                if (matrices) PatchWorlds(builder, id, previous.Worlds, worlds);
                if (castShadow != previous.CastShadow || receiveShadow != previous.ReceiveShadow || order != previous.Order)
                    for (int row = 0; row < worlds.Length; row++)
                    {
                        string rowId = RowId(id, row);
                        if (castShadow != previous.CastShadow) builder.SetCastShadow(rowId, castShadow);
                        if (receiveShadow != previous.ReceiveShadow) builder.SetThreeReceiveShadow(rowId, receiveShadow);
                        if (order != previous.Order) builder.SetThreeRenderOrder(rowId, order);
                    }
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
            return new(id, first, mesh, mesh.geometry, geometry, mesh.World, mesh.frustumCulled, castShadow, receiveShadow, order, matrixVersion,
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
