using System.Globalization;
using System.Runtime.InteropServices;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class InstancedBufferAttribute : BufferAttribute
    {
        public int meshPerAttribute { get; }
        internal override bool PerInstance => true;

        public InstancedBufferAttribute(float[] array, int itemSize, bool normalized = false, int meshPerAttribute = 1)
            : base(array, itemSize, normalized)
            => this.meshPerAttribute = CheckLayout(itemSize, normalized, meshPerAttribute);

        public InstancedBufferAttribute(Float32Array array, int itemSize, bool normalized = false, int meshPerAttribute = 1)
            : base(array, itemSize, normalized)
            => this.meshPerAttribute = CheckLayout(itemSize, normalized, meshPerAttribute);

        public InstancedBufferAttribute(IReadOnlyList<double> array, int itemSize, bool normalized = false, int meshPerAttribute = 1)
            : base(array, itemSize, normalized)
            => this.meshPerAttribute = CheckLayout(itemSize, normalized, meshPerAttribute);

        public new InstancedBufferAttribute setUsage(BufferUsage value)
        {
            base.setUsage(value);
            return this;
        }

        private static int CheckLayout(int itemSize, bool normalized, int meshPerAttribute)
        {
            if (itemSize > 4 || normalized || meshPerAttribute != 1)
                throw ThreeContract.Unsupported("InstancedBufferAttribute layout",
                    "Use one float, vec2, vec3 or vec4 value per instance without normalization.");
            return meshPerAttribute;
        }
    }

    /// <summary>Triangle topology shared by rows of custom shader attributes.</summary>
    public sealed class InstancedBufferGeometry : BufferGeometry
    {
        public double instanceCount
        {
            get;
            set
            {
                if (!double.IsPositiveInfinity(value) &&
                    (!double.IsFinite(value) || value < 0 || value > int.MaxValue || value != Math.Truncate(value)))
                    throw new RenderContractException("THREE_INSTANCE_COUNT",
                        "InstancedBufferGeometry.instanceCount requires a nonnegative integer or PositiveInfinity.");
                field = value;
            }
        } = double.PositiveInfinity;

        /// <summary>See BufferGeometry.clone; the copy keeps instanceCount and its type, as in Three.js.</summary>
        public new InstancedBufferGeometry clone() => (InstancedBufferGeometry)base.clone();

        private int capacityRevision = -1;
        private int capacity;
        internal int Capacity
        {
            get
            {
                if (capacityRevision != Revision)
                {
                    capacity = InstanceAttributes.Select(attribute => attribute.Value.count).DefaultIfEmpty(0).Min();
                    capacityRevision = Revision;
                }
                return capacity;
            }
        }
        internal int ActiveCount => (int)Math.Min(instanceCount, Capacity);
    }

    public sealed partial class InstancedMesh : Mesh
    {
        public BufferAttribute instanceMatrix { get; }
        private BufferAttribute? colors;
        /// <summary>The linear RGB rows. The first access creates a white stream.</summary>
        public BufferAttribute instanceColor => colors ??= CreateColors();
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
            long bytes = (long)count * 256;
            if (bytes > InputLimit)
                throw new RenderContractException("DEVICE_BUDGET_INPUT",
                    $"InstancedMesh({count}) needs {bytes} bytes, input limit {InputLimit}, GPU available at Cook {CurrentDataBudget?.NativeBytes} bytes.");
            instanceMatrix = new Float32BufferAttribute(new float[count * 16], 16);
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

        private BufferAttribute CreateColors()
        {
            var rows = new float[Capacity * 3];
            Array.Fill(rows, 1f);
            return new Float32BufferAttribute(rows, 3);
        }

        internal N.Vector3 ColorAt(int index) => colors?.XYZ(index) ?? N.Vector3.One;

        internal ReadOnlySpan<N.Matrix4x4> LocalRows
            => MemoryMarshal.Cast<float, N.Matrix4x4>(instanceMatrix.array.AsSpan());
    }

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<Mesh, ThreeMaterialRecipe> batchRecipes = new();
        private Dictionary<Mesh, Batch> batches = new();
        private bool hasShaderBatches;
        private bool hasGroupedTransparency;

        // Only a scene with a shadow-casting light needs the alternate descriptors.
        private bool OmitShadowlessBinding => (hasGroupedTransparency || hasNamedVertexAttributes) &&
            acceptedForward.Lighting?.LocalShadows.Count is not > 0;

        private sealed record Batch(string Id, uint FirstObject, int ReservedObjects, Mesh Mesh, BufferGeometry Geometry, string GeometryId,
            N.Matrix4x4 ObjectWorld, bool FrustumCulled, bool CastShadow, bool ReceiveShadow, float Order,
            int MatrixVersion, int ColorVersion, int GeometryVersion, int GeometryPositionVersion,
            N.Matrix4x4[] LocalRows, N.Matrix4x4[] Worlds, N.Vector3[] Colors, AttributeSnapshot[] Attributes,
            TransparentInstanceBatch? TransparentDraw)
        {
            /// <summary>Drawn rows. An InstancedMesh whose count changed keeps all capacity rows registered and
            /// collapses the rows past count, so later count changes patch transforms instead of the row set.</summary>
            internal int Drawn { get; init; } = Worlds.Length;
            internal bool CheckStableCount { get; init; }
            // Only allocate identities for rows actually edited, for this registration.
            internal Dictionary<int, RenderSceneBuilder.BatchKey>? EditKeys { get; set; }
            internal RenderSceneBuilder.BatchKey EditKey(int row)
            {
                EditKeys ??= [];
                if (!EditKeys.TryGetValue(row, out var key)) EditKeys.Add(row, key = new(RowId(Id, row)));
                return key;
            }
        }

        private sealed record AttributeSnapshot(BufferAttribute Source, int Version, ForwardAttribute Data);

        private static bool IsBatch(Mesh mesh) => mesh is InstancedMesh || mesh is not (Points or Sprite) && mesh.geometry is InstancedBufferGeometry;

        private void CaptureBatch(Mesh mesh)
        {
            CheckBatch(mesh);
            hasGroupedTransparency |= UsesGroupedTransparency(mesh);
            if (mesh is InstancedMesh && mesh.material is MeshColorMaterial standard)
            {
                batchRecipes.Add(mesh, CaptureForwardMaterial(standard, instanced: true, aoUv1: ThreeForwardMaterial.UseSecondaryUv(standard, mesh.geometry)));
                return;
            }
            var material = mesh.material as ShaderMaterial ?? throw UnsupportedProperty("InstancedMesh.material", "Use a built-in mesh material or ShaderMaterial.");
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), material)
            {
                Instanced = mesh as InstancedMesh,
                PerViewCamera = usesOffscreenCameras, OffCenterCamera = offCenterCameras,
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
            mesh.geometry.CheckAlive();
            mesh.material.CheckAlive();
            if (mesh is Points && pointRecipes.TryGetValue(mesh.material, out var points)) return points;
            if (mesh is Sprite && mesh.material is SpriteMaterial sprite && billboardRecipes.TryGetValue(sprite, out var label)) return label;
            if (mesh is Points or Sprite || mesh.material is BillboardMaterial)
                throw new RenderContractException("THREE_BILLBOARD_MATERIAL",
                    "Create PointsMaterial and SpriteMaterial inside ThreeScene.Create and declare point ShaderMaterial variants in the first frame.");
            if (IsBatch(mesh) || batchRecipes.ContainsKey(mesh))
            {
                if (batchRecipes.TryGetValue(mesh, out var batch) && MatchesBatchMaterial(batch, mesh)) return batch;
                if (mesh is InstancedMesh)
                    throw ThreeContract.Unsupported("InstancedMesh added or assigned a different material after Cook",
                        "Declare each InstancedMesh in the first frame and change its count or rows afterward.");
                throw new RenderContractException("THREE_INSTANCE_NOT_COOKED",
                    "Declare each InstancedBufferGeometry mesh in the first frame and keep its material and geometry kind.");
            }
            if (mesh.material is ShaderMaterial shader && recipes.TryGetValue(shader, out var recipe)) return recipe;
            if (mesh.material is MeshColorMaterial standard)
            {
                bool uv1 = ThreeForwardMaterial.UseSecondaryUv(standard, mesh.geometry);
                var ordinary = uv1 ? forwardUv1Recipes : forwardRecipes;
                var instanced = uv1 ? instancedUv1Recipes : instancedForwardRecipes;
                if (ordinary.TryGetValue(standard, out var forward) || instanced.TryGetValue(standard, out forward)) return forward;
                if (uv1) throw new RenderContractException("THREE_AO_UV1_NOT_COOKED", "Use this aoMap material on a mesh with uv1 in the first frame.");
            }
            throw new RenderContractException("THREE_MATERIAL_NOT_COOKED", mesh.material is ShaderMaterial
                ? "Create ShaderMaterial inside ThreeScene.Create(). Additional Mesh objects can share a cooked material."
                : "Create the material inside ThreeScene.Create(). Additional Mesh objects can share a cooked material.");
        }

        private static void CheckBatch(Mesh mesh)
        {
            if (mesh.geometry is InstancedBufferGeometry)
            {
                if (mesh is InstancedMesh || mesh.material is not ShaderMaterial)
                    throw new RenderContractException("THREE_INSTANCE_GEOMETRY_MATERIAL",
                        "Use InstancedBufferGeometry on Mesh with ShaderMaterial.");
                if (!mesh.geometry.HasInstanceAttributes)
                    throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_LAYOUT",
                        "InstancedBufferGeometry requires at least one InstancedBufferAttribute, or an InterleavedBufferAttribute over an InstancedInterleavedBuffer.");
            }
            if (UsesGroupedTransparency(mesh) && mesh.castShadow)
                throw new RenderContractException("THREE_INSTANCE_TRANSPARENT_SHADOW",
                    "Transparent instance batches require castShadow = false. Use a separate opaque mesh to cast a shadow.");
        }

        private static bool UsesGroupedTransparency(Mesh mesh) => UsesGroupedTransparency(mesh.material);

        private static bool UsesGroupedTransparency(Material material) => material.UsesTranslucentProgram &&
            material is not MeshStandardMaterial { Imported: not null };

        private void CheckTransparentBatchQueue()
        {
            if (batchRecipes.Count != 0 &&
                nodes.Any(entry => entry.Object is Mesh mesh && IsBatch(mesh) && UsesGroupedTransparency(mesh)) &&
                nodes.Any(entry => entry.Object is Mesh { material: MeshStandardMaterial { Imported: { } source } } &&
                    RenderSceneTransparency.IsSorted(source.Blend)))
                throw new RenderContractException("THREE_INSTANCE_TRANSPARENT_QUEUE",
                    "Transparent instance batches require a scene-authored material for other transparent meshes in the scene. Imported glTF BLEND uses a separate straight-alpha queue.");
        }

        private static bool MatchesBatchMaterial(ThreeMaterialRecipe recipe, Mesh mesh)
            => IsBatch(mesh) && ((Material?)recipe.Standard?.Material ?? recipe.Material) == mesh.material &&
                (recipe.Standard is not { } standard || standard.UsesSecondaryUv == ThreeForwardMaterial.UseSecondaryUv(standard.Material, mesh.geometry));

        private bool BatchCastShadow(Mesh mesh) => mesh.material is MeshColorMaterial && CastShadow(mesh);
        private bool BatchReceiveShadow(Mesh mesh) => mesh.material is ShaderMaterial || mesh.receiveShadow || OmitShadowlessBinding;
        private float BatchOrder(Mesh mesh, N.Matrix4x4 view)
            => renderOrders is not null || mesh.material is MeshStandardMaterial { Imported: not null } ? Order(mesh, view) : 0;

        private static bool BatchChanged(Batch entry, bool castShadow, bool receiveShadow, float order)
            => BatchStructureChanged(entry, castShadow, receiveShadow, order) ||
                ((entry.Mesh as InstancedMesh)?.ColorVersion ?? -1) != entry.ColorVersion ||
                entry.Attributes.Any(item => item.Source.Version != item.Version);

        private static bool BatchStructureChanged(Batch entry, bool castShadow, bool receiveShadow, float order)
        {
            var mesh = entry.Mesh;
            var instanced = mesh as InstancedMesh;
            return entry.CheckStableCount || mesh.geometry != entry.Geometry || BatchCount(mesh) != entry.Drawn || mesh.World != entry.ObjectWorld || mesh.frustumCulled != entry.FrustumCulled ||
                castShadow != entry.CastShadow || receiveShadow != entry.ReceiveShadow || order != entry.Order ||
                (instanced?.instanceMatrix.Version ?? -1) != entry.MatrixVersion ||
                mesh.geometry.Revision != entry.GeometryVersion ||
                (entry.TransparentDraw is not null && mesh.geometry.PositionVersion != entry.GeometryPositionVersion);
        }

        private static int BatchCount(Mesh mesh) => mesh is InstancedMesh instanced
            ? instanced.count : mesh.geometry is InstancedBufferGeometry geometry ? geometry.ActiveCount : 0;

        // A different active count can grow, collapse or retire rows. A cast change
        // needs the full shadow validation, and culling changes re-register the batch.
        private bool CanPatchBatch(Batch entry, bool swap) =>
            !entry.CheckStableCount && !selectingInitialView && entry.Geometry == entry.Mesh.geometry &&
            BatchCount(entry.Mesh) == entry.Drawn && entry.FrustumCulled == entry.Mesh.frustumCulled &&
            entry.CastShadow == (!swap && BatchCastShadow(entry.Mesh));

        private Batch ApplyBatch(RenderSceneBuilder builder, Mesh mesh, string geometry, ThreeMaterialRecipe recipe,
            Batch? previous, N.Matrix4x4 view, Material? swap = null)
        {
            var instanced = mesh as InstancedMesh;
            CheckBatch(mesh);
            // A per-render material (swap) draws the same rows with another program; it casts no shadow, like a swapped Mesh.
            if (swap is not null && UsesGroupedTransparency(swap) && (UsesGroupedTransparency(mesh) || mesh.castShadow))
                throw new RenderContractException("THREE_MATERIAL_SWAP_IN_FRAME",
                    $"{ObjectLabel(mesh)}: a transparent per-render material on instances requires an opaque own material without castShadow.");
            var attributes = recipe.Standard is null ? mesh.geometry.InstanceAttributes.ToArray() : [];
            if (attributes.Length != recipe.InstanceAttributes.Count ||
                attributes.Any(pair => !recipe.InstanceAttributes.TryGetValue(pair.Key, out var type) || type != pair.Value.Type))
                throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_LAYOUT", $"{recipe.Id} instance attributes changed after Cook.");
            bool castShadow = swap is null && BatchCastShadow(mesh);
            bool receiveShadow = swap is null ? BatchReceiveShadow(mesh) : SwapBatchReceiveShadow(mesh, swap);
            float order = BatchOrder(mesh, view);
            if (previous is not null && previous.GeometryId == geometry && !BatchChanged(previous, castShadow, receiveShadow, order))
                return previous;

            int count = BatchCount(mesh);
            // Keep the transition frame (including one-shot captures) intact. If the
            // count settles after a replacement or initial cube, retire spare rows once: even
            // collapsed rows run the vertex shader in every view. A changing count
            // keeps the ordinary capacity and transform patches. Forward needs at
            // least one registered row, so do not trim the last batch to zero.
            // Before the first display the Cook view has never been submitted. Register
            // only the requested view's rows, without expanding to capacity for one frame.
            bool trim = (selectingInitialView || previous is { CheckStableCount: true } && previous.Drawn == count) &&
                (count > 0 || nodes.Any(static node => node.Object is Mesh m && (!IsBatch(m) || BatchCount(m) > 0)));
            bool collapse = !trim && instanced is not null && previous is not null &&
                (previous.Worlds.Length != previous.Drawn || count != previous.Drawn);
            int rows = collapse ? instanced!.Capacity : count;
            if (instanced is null) budget.ValidateInput(checked((long)count * (256 + attributes.Length * 32L)));
            int reserved = previous?.ReservedObjects ?? 0;
            bool newId = previous is null || count > reserved;
            uint first = newId ? nextObjectId : previous!.FirstObject;
            if (newId)
            {
                reserved = Math.Max(1, instanced?.Capacity ?? ((InstancedBufferGeometry)mesh.geometry).Capacity);
                nextObjectId = checked(nextObjectId + (uint)reserved);
            }
            string id = newId ? Name("threeBatch", first) : previous!.Id;
            bool resize = previous is null || rows != previous.Worlds.Length;
            int matrixVersion = instanced?.instanceMatrix.Version ?? -1;
            bool newLocalRows = previous is null || matrixVersion != previous.MatrixVersion;
            var localRows = newLocalRows ? (instanced is null ? [] : instanced.LocalRows.ToArray()) : previous!.LocalRows;
            bool matrices = resize || newLocalRows || mesh.World != previous!.ObjectWorld || count != previous.Drawn;
            var worlds = matrices ? BuildWorlds(mesh, count, localRows, rows) : previous!.Worlds;
            var transparentDraw = previous?.TransparentDraw;
            if (swap is null ? UsesGroupedTransparency(mesh) : UsesGroupedTransparency(swap))
            {
                bool boundsChanged = previous is null || mesh.geometry != previous.Geometry ||
                    mesh.geometry.Revision != previous.GeometryVersion || mesh.geometry.PositionVersion != previous.GeometryPositionVersion;
                if (matrices || boundsChanged)
                    transparentDraw = new(first, BatchSortPosition(mesh, localRows.AsSpan(0, instanced is null ? 0 : count), boundsChanged));
            }
            int colorVersion = instanced?.ColorVersion ?? -1;
            var colors = resize || previous!.ColorVersion != colorVersion
                ? Enumerable.Range(0, rows).Select(row => instanced?.ColorAt(row) ?? N.Vector3.One).ToArray()
                : previous.Colors;
            var streams = attributes.Select((pair, i) =>
            {
                var (name, attribute) = pair;
                if (attribute.count < count)
                    throw new RenderContractException("THREE_INSTANCE_ATTRIBUTE_COUNT", $"'{name}' has {attribute.count} values for {count} instances.");
                var prior = previous is not null && i < previous.Attributes.Length ? previous.Attributes[i] : null;
                if (!resize && prior?.Data.Name == name && prior.Source == attribute && prior.Version == attribute.Version) return prior;
                var values = new N.Vector4[rows];
                for (int row = 0; row < Math.Min(rows, attribute.count); row++) values[row] = attribute.Packed(row);
                return new AttributeSnapshot(attribute, attribute.Version, ForwardAttribute.Restore(name, attribute.Type, values));
            }).ToArray();

            if (newId || previous!.GeometryId != geometry || previous.FrustumCulled != mesh.frustumCulled)
            {
                if (previous is not null) RemoveBatch(builder, previous);
                if (worlds.Length > 0)
                    builder.AddInstances(id, geometry, recipe.Id, worlds, first, colors, streams.Select(s => s.Data).ToArray(),
                        castShadow, order, mesh.frustumCulled, receiveShadow, transparentDraw);
            }
            else
            {
                // A count change within the reserved rows keeps the drawn prefix: only the rows past the
                // smaller count are removed or added, so the other rows keep their registration.
                int before = previous.Worlds.Length, kept = Math.Min(before, worlds.Length);
                for (int row = kept; row < before; row++) builder.RemoveInstance(RowId(id, row));
                if (matrices) PatchWorlds(builder, id, previous.Worlds.AsSpan(0, kept), worlds.AsSpan(0, kept));
                if (castShadow != previous.CastShadow || receiveShadow != previous.ReceiveShadow || order != previous.Order ||
                    transparentDraw != previous.TransparentDraw)
                    for (int row = 0; row < kept; row++)
                    {
                        string rowId = RowId(id, row);
                        if (castShadow != previous.CastShadow) builder.SetCastShadow(rowId, castShadow);
                        if (receiveShadow != previous.ReceiveShadow) builder.SetThreeReceiveShadow(rowId, receiveShadow);
                        if (order != previous.Order) builder.SetThreeRenderOrder(rowId, order);
                        if (transparentDraw != previous.TransparentDraw) builder.SetTransparentInstanceBatch(rowId, transparentDraw!);
                    }
                if (colors != previous.Colors || !streams.SequenceEqual(previous.Attributes))
                {
                    for (int row = 0; row < kept; row++)
                    {
                        if (colors[row] == previous.Colors[row] && SameAttributes(streams, previous.Attributes, row))
                            continue;
                        var values = new ForwardInstanceAttribute[streams.Length];
                        for (int i = 0; i < streams.Length; i++)
                        {
                            var data = streams[i].Data;
                            values[i] = new(data.Name, data.Type, data[row]);
                        }
                        builder.SetOwnedThreeBatchValues(previous.EditKey(row), colors[row], values);
                    }
                }
                if (worlds.Length > before)
                {
                    int added = worlds.Length - before;
                    var tail = streams.Select(s => ForwardAttribute.Restore(s.Data.Name, s.Data.Type,
                        Enumerable.Range(before, added).Select(row => row < s.Source.count ? s.Source.Packed(row) : default).ToArray())).ToArray();
                    builder.AddInstances(id, geometry, recipe.Id, worlds.AsSpan(before), first, colors.AsSpan(before), tail,
                        castShadow, order, mesh.frustumCulled, receiveShadow, transparentDraw, firstRow: before);
                }
            }
            return new(id, first, reserved, mesh, mesh.geometry, geometry, mesh.World, mesh.frustumCulled, castShadow, receiveShadow, order, matrixVersion,
                colorVersion, mesh.geometry.Revision, mesh.geometry.PositionVersion, localRows, worlds, colors, streams, transparentDraw)
                {
                    Drawn = count,
                    CheckStableCount = rows > count && (firstUpdateOfReplacement || afterInitialCube && requestedCube is null),
                    EditKeys = newId ? null : previous?.EditKeys
                };
        }

        private static N.Vector3 BatchSortPosition(Mesh mesh, ReadOnlySpan<N.Matrix4x4> localRows, bool boundsChanged)
        {
            if (boundsChanged || mesh.geometry.boundingSphere is null) mesh.geometry.computeBoundingSphere();
            var bounds = mesh.geometry.boundingSphere!;
            var center = bounds.center.value;

            // Bound the active instance matrices in object space. GLSL attributes do
            // not alter this sort key, and no camera can change the order of the rows.
            N.Vector3 combined = default;
            float radius = -1;
            foreach (var local in localRows)
            {
                var next = N.Vector3.Transform(center, local);
                var scale = MathF.Max(N.Vector3.TransformNormal(N.Vector3.UnitX, local).Length(),
                    MathF.Max(N.Vector3.TransformNormal(N.Vector3.UnitY, local).Length(),
                        N.Vector3.TransformNormal(N.Vector3.UnitZ, local).Length()));
                float size = (float)bounds.radius * scale;
                var delta = next - combined;
                float distance = delta.Length();
                if (radius < 0 || size >= distance + radius)
                {
                    (combined, radius) = (next, size);
                }
                else if (radius < distance + size)
                {
                    float union = (distance + radius + size) * .5f;
                    combined += delta * ((union - radius) / distance);
                    radius = union;
                }
            }
            var world = N.Vector3.Transform(localRows.IsEmpty ? center : combined, mesh.World);
            if (!RenderMath.Finite(world))
                throw new RenderContractException("THREE_INSTANCE_SORT_BOUNDS", "Transparent instance bounds must have a finite world center.");
            return world;
        }
        private static N.Matrix4x4[] BuildWorlds(Mesh mesh, int count, N.Matrix4x4[] local, int rows)
        {
            var result = new N.Matrix4x4[rows];
            if (mesh is InstancedMesh)
                for (int i = 0; i < count; i++) result[i] = local[i] * mesh.World;
            else Array.Fill(result, mesh.World, 0, count);
            // Rows past count stay registered with a zero-area transform at the mesh origin: the rasterizer
            // covers no sample with them, and the transform stays invertible for the retained-scene checks.
            if (rows > count) Array.Fill(result, CollapsedRow * mesh.World, count, rows - count);
            return result;
        }

        private static readonly N.Matrix4x4 CollapsedRow = N.Matrix4x4.CreateScale(1e-6f);

        private static bool SameAttributes(AttributeSnapshot[] first, AttributeSnapshot[] second, int row)
        {
            for (int i = 0; i < first.Length; i++)
                if (first[i].Data.Name != second[i].Data.Name || first[i].Data[row] != second[i].Data[row]) return false;
            return true;
        }

        private static void PatchWorlds(RenderSceneBuilder builder, string id, ReadOnlySpan<N.Matrix4x4> before, ReadOnlySpan<N.Matrix4x4> after)
        {
            int row = 0;
            while (row < after.Length)
            {
                if (before[row] == after[row]) { row++; continue; }
                int first = row++;
                while (row < after.Length && before[row] != after[row]) row++;
                builder.SetInstanceTransforms(id, first, after.Slice(first, row - first));
            }
        }

        private static void RemoveBatch(RenderSceneBuilder builder, Batch entry)
        {
            for (int i = 0; i < entry.Worlds.Length; i++) builder.RemoveInstance(RowId(entry.Id, i));
        }

        private static string RowId(string id, int row) => string.Create(CultureInfo.InvariantCulture, $"{id}/{row:D10}");
    }
}
