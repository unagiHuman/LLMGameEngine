using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    /// <summary>Update an adjacent range of rows added with AddInstances. A rejected row leaves the
    /// entire range unchanged. Object IDs, material, attributes and registration order are preserved.</summary>
    public RenderSceneBuilder SetInstanceTransforms(string id, int firstRow, ReadOnlySpan<Matrix4x4> worlds)
    {
        Id(id);
        if (firstRow < 0 || (long)firstRow + worlds.Length > (long)int.MaxValue + 1)
            throw new RenderContractException("SCENE_BUILDER_REFERENCE",
                $"The row range for '{id}' starts at {firstRow} and has {worlds.Length} rows. Use a nonnegative start and a last row index no greater than {int.MaxValue}.");
        if (worlds.IsEmpty) return this;
        if (!staged)
        {
            var owned = worlds.ToArray();
            return ApplyRetainedEdit(candidate => candidate.SetInstanceTransforms(id, firstRow, owned));
        }
        for (int i = 0; i < worlds.Length; i++)
        {
            string row = id + "/" + (firstRow + i).ToString("D10", CultureInfo.InvariantCulture);
            if (!(batchValueSource ?? this).instances.TryGetValue(row, out var instance) || !instance.Batch)
                throw new RenderContractException("SCENE_BUILDER_REFERENCE",
                    $"'{row}' is missing or was not registered by AddInstances. Use an AddInstances collection ID and a range within its registered rows.");
            SetTransform(row, worlds[i]);
        }
        return this;
    }

    /// <summary>Declare a collection sharing a mesh and material. IDs derive from id and the row index.
    /// Optional RGB and named streams have one value per world matrix. The existing scene capacity and budget apply.</summary>
    public RenderSceneBuilder AddInstances(string id, string meshId, string materialId, ReadOnlySpan<Matrix4x4> worlds, uint firstObjectId,
        ReadOnlySpan<Vector3> colors = default, IReadOnlyList<ForwardAttribute>? attributes = null, bool castShadow = true)
        => AddInstances(id, meshId, materialId, worlds, firstObjectId, colors, attributes, castShadow, 0);

    public RenderSceneBuilder AddInstances(string id, string meshId, string materialId, ReadOnlySpan<Matrix4x4> worlds, uint firstObjectId,
        ReadOnlySpan<Vector3> colors, IReadOnlyList<ForwardAttribute>? attributes, bool castShadow, float renderOrder)
        => AddInstances(id, meshId, materialId, worlds, firstObjectId, colors, attributes, castShadow, renderOrder, true);

    /// <summary>Set frustumCulled to false to keep every instance in camera and shadow submissions.</summary>
    public RenderSceneBuilder AddInstances(string id, string meshId, string materialId, ReadOnlySpan<Matrix4x4> worlds, uint firstObjectId,
        ReadOnlySpan<Vector3> colors, IReadOnlyList<ForwardAttribute>? attributes, bool castShadow, float renderOrder, bool frustumCulled)
        => AddInstances(id, meshId, materialId, worlds, firstObjectId, colors, attributes, castShadow, renderOrder, frustumCulled, true);

    /// <summary>Declare a collection with explicit shadow reception for all rows.</summary>
    public RenderSceneBuilder AddInstances(string id, string meshId, string materialId, ReadOnlySpan<Matrix4x4> worlds, uint firstObjectId,
        ReadOnlySpan<Vector3> colors, IReadOnlyList<ForwardAttribute>? attributes, bool castShadow, float renderOrder,
        bool frustumCulled, bool receiveShadow)
        => AddInstances(id, meshId, materialId, worlds, firstObjectId, colors, attributes, castShadow, renderOrder,
            frustumCulled, receiveShadow, null);

    internal RenderSceneBuilder AddInstances(string id, string meshId, string materialId, ReadOnlySpan<Matrix4x4> worlds,
        uint firstObjectId, ReadOnlySpan<Vector3> colors, IReadOnlyList<ForwardAttribute>? attributes, bool castShadow,
        float renderOrder, bool frustumCulled, bool receiveShadow, TransparentInstanceBatch? transparentBatch, int firstRow = 0)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var measure = DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.Instance);
#endif
        Id(id);
        ValidateRenderOrder(id, renderOrder);
        Id(meshId);
        Id(materialId);
        if (firstRow < 0 || worlds.IsEmpty || firstObjectId == 0 || (ulong)firstObjectId + (ulong)firstRow + (ulong)worlds.Length - 1 > uint.MaxValue)
            throw new RenderContractException("SCENE_BUILDER_OBJECT_ID", $"Instance collection '{id}' requires a nonempty range of nonzero uint object IDs.");
        if (!colors.IsEmpty && colors.Length != worlds.Length)
            throw new RenderContractException("INSTANCE_COLOR_COUNT", $"Instance collection '{id}': {colors.Length} colors for {worlds.Length} matrices.");
        var streams = attributes?.ToArray() ?? [];
        if (deviceBudget is null && streams.Length > ForwardInstance.MaximumInstanceAttributes)
            throw new RenderContractException("INSTANCE_ATTRIBUTE_CAPACITY", $"Instance collection '{id}' has {streams.Length} streams; maximum is four.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stream in streams)
        {
            if (stream is null || !names.Add(stream.Name))
                throw new RenderContractException("INSTANCE_ATTRIBUTE_VALUE", $"Instance collection '{id}': null or duplicate attribute '{stream?.Name}'.");
            if (stream.Count != worlds.Length)
                throw new RenderContractException("INSTANCE_ATTRIBUTE_COUNT", $"Instance collection '{id}' attribute '{stream.Name}': {stream.Count} values for {worlds.Length} matrices.");
        }
        if (deviceBudget is null && worlds.Length > 4096) Capacity(4096, 4096);
        deviceBudget?.ValidateInput(checked((long)worlds.Length * (256 + streams.Length * 16)));
        foreach (var tint in colors) ForwardInstance.ValidateTint(id, tint);

        if (!staged && !declaring)
        {
            var ownedWorlds = worlds.ToArray();
            var ownedColors = colors.ToArray();
            var result = TryEdit(Revision, draft => draft.AddInstances(id, meshId, materialId, ownedWorlds, firstObjectId, ownedColors,
                streams, castShadow, renderOrder, frustumCulled, receiveShadow, transparentBatch, firstRow));
            if (!result.Applied)
            {
                var error = result.Diagnostics[0];
                throw new RenderContractException(error.Code, error.Message);
            }
            return this;
        }

        Span<char> rowIndex = stackalloc char[10];
        for (int i = 0; i < worlds.Length; i++)
        {
            (firstRow + i).TryFormat(rowIndex, out _, "D10", CultureInfo.InvariantCulture);
            string row = string.Concat(id.AsSpan(), "/", rowIndex);
            var values = streams.Length == 0 ? null : new ForwardInstanceAttribute[streams.Length];
            for (int j = 0; j < streams.Length; j++)
                values![j] = new(streams[j].Name, streams[j].Type, streams[j][i]);
            Vector3? tint = colors.IsEmpty ? null : colors[i];
            uint objectId = firstObjectId + (uint)(firstRow + i);
            if (declaring) DeclareInstance(row, meshId, materialId, worlds[i], objectId, castShadow, tint, values,
                true, renderOrder, receiveShadow, !frustumCulled, transparentBatch);
            else AddInstanceCore(row, meshId, materialId, worlds[i], objectId, castShadow, tint, values,
                true, renderOrder, receiveShadow, !frustumCulled, transparentBatch);
        }
        return this;
    }

    internal void SetTransparentInstanceBatch(string id, TransparentInstanceBatch batch)
    {
        BeginEdit(RenderSceneElementKind.Instance, id, valueEdit: true);
        var entry = FindValueRow(id);
        ValueRows[id] = entry with { TransparentBatch = batch };
        Changed(RenderSceneChangeImpact.Values);
    }

    private static void ValidateRenderOrder(string id, float renderOrder)
    {
        if (!float.IsFinite(renderOrder))
            throw new RenderContractException("INSTANCE_RENDER_ORDER", $"Instance '{id}' requires a finite RenderOrder.");
    }

    private static bool SameInstanceValues(InstanceEntry before, Vector3? tint, IReadOnlyList<ForwardInstanceAttribute>? values, bool batch)
    {
        if (before.Batch != batch || before.Color.HasValue != tint.HasValue ||
            tint is { } color && !Bits(before.Color!.Value, color)) return false;
        var old = before.Attributes;
        if (old is null || values is null) return old is null && values is null;
        if (old.Count != values.Count) return false;
        for (int i = 0; i < old.Count; i++)
            if (old[i].Name != values[i].Name || old[i].Type != values[i].Type || !Bits(old[i].Value, values[i].Value)) return false;
        return true;
    }
}
