using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Rendering;

/// <summary>A conservative world-space box enclosing one retained instance set.</summary>
public readonly record struct RetainedInstanceBounds(Vector3 Minimum, Vector3 Maximum);

/// <summary>Use a registered named material and, optionally, a registered proxy mesh in shadow maps.</summary>
public sealed record RetainedShadowCaster(string MaterialId, string? MeshId = null);

/// <summary>An immutable group of instances sharing geometry, material and shadow flags.
/// Keep this object and redeclare it while its rows stay fixed. Construct a new set to change them.</summary>
public sealed class RetainedInstanceSet
{
    private readonly ForwardInstance[] rows;
    private readonly Matrix4x4[] normals;
    private readonly ConditionalWeakTable<ForwardMesh, GeometryReceipt> geometry = new();

    public RetainedInstanceSet(string id, string meshId, string materialId, ReadOnlySpan<Matrix4x4> worlds,
        uint firstObjectId, ReadOnlySpan<Vector3> colors = default, IReadOnlyList<ForwardAttribute>? attributes = null,
        bool castShadow = true, RetainedInstanceBounds? bounds = null, float renderOrder = 0)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var measure = DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.RetainedSnapshot);
#endif
        if (new[] { id, meshId, materialId }.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > 4085))
            throw new RenderContractException("SCENE_BUILDER_ID");
        if (worlds.IsEmpty || firstObjectId == 0 || (ulong)firstObjectId + (ulong)worlds.Length - 1 > uint.MaxValue)
            throw new RenderContractException("SCENE_BUILDER_OBJECT_ID", $"Retained set '{id}' requires a nonempty range of nonzero uint object IDs.");
        if (!colors.IsEmpty && colors.Length != worlds.Length)
            throw new RenderContractException("INSTANCE_COLOR_COUNT", $"Retained set '{id}' requires one tint per world matrix.");
        var streams = attributes?.ToArray() ?? [];
        if (streams.Length > ForwardInstance.MaximumInstanceAttributes)
            throw new RenderContractException("INSTANCE_ATTRIBUTE_CAPACITY", $"Retained set '{id}' has more than four attribute streams.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stream in streams)
        {
            if (stream is null || !names.Add(stream.Name))
                throw new RenderContractException("INSTANCE_ATTRIBUTE_VALUE", $"Retained set '{id}' has a null or duplicate attribute stream.");
            if (stream.Count != worlds.Length)
                throw new RenderContractException("INSTANCE_ATTRIBUTE_COUNT", $"Retained set '{id}' requires one '{stream.Name}' value per world matrix.");
        }
        if (!float.IsFinite(renderOrder)) throw new RenderContractException("INSTANCE_RENDER_ORDER");
        if (bounds is { } box && (!RenderMath.Finite(box.Minimum) || !RenderMath.Finite(box.Maximum)
            || Vector3.Min(box.Minimum, box.Maximum) != box.Minimum))
            throw new RenderContractException("RETAINED_INSTANCE_BOUNDS", $"Retained set '{id}' requires finite, ordered world-space bounds.");

        Id = id; MeshId = meshId; MaterialId = materialId; FirstObjectId = firstObjectId; Bounds = bounds;
        rows = new ForwardInstance[worlds.Length];
        normals = new Matrix4x4[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            string rowId = id + "/" + i.ToString("D10", CultureInfo.InvariantCulture);
            if (RenderInstanceDiagnostics.TransformReason(worlds[i], out var inverse) is { } reason)
                throw new RenderContractException("INSTANCE_INVALID", $"instance={rowId}; objectId={firstObjectId + (uint)i}; reason={reason}");
            var values = new ForwardInstanceAttribute[streams.Length];
            for (int j = 0; j < values.Length; j++)
                values[j] = new(streams[j].Name, streams[j].Type, streams[j][i]);
            var row = new ForwardInstance(firstObjectId + (uint)i, 0, 0, worlds[i], castShadow, rowId)
            {
                InstanceColor = colors.IsEmpty ? null : colors[i],
                InstanceAttributes = values,
                BatchInstance = true,
                RenderOrder = renderOrder
            };
            row.ValidateInstanceValues();
            rows[i] = row;
            normals[i] = Matrix4x4.Transpose(inverse);
        }
        LogicalBytes = checked((long)Count * (256 + streams.Length * 16 + 2 * (id.Length + 11)));
    }

    public string Id { get; }
    public string MeshId { get; }
    public string MaterialId { get; }
    public uint FirstObjectId { get; }
    public int Count => rows.Length;
    public RetainedInstanceBounds? Bounds { get; }
    /// <summary>Shared visibility mask. A view or shadow's explicit object-ID entry takes precedence.
    /// The default for unlisted objects is bit 1. Zero hides the set from layer-filtered passes.</summary>
    public uint? Layers { get; init; }
    /// <summary>Optional depth caster for this set on Windows Vulkan Forward. Color uses MeshId and MaterialId.</summary>
    public RetainedShadowCaster? ShadowCaster { get; init; }
    internal ulong EndObjectId => (ulong)FirstObjectId + (ulong)Count;
    internal long LogicalBytes { get; }
    internal bool CastShadow => rows[0].CastShadow;

    internal sealed class GeometryReceipt(RetainedInstanceSet set, ForwardClipBounds? bounds)
    {
        private StrongBox<float>? displacementScale;
        internal ForwardClipBounds? Bounds { get; } = bounds;
        internal int Count => set.Count;
        internal int IndexOf(uint objectId) => checked((int)(objectId - set.FirstObjectId));
        internal Matrix4x4 Normal(uint objectId) => set.normals[objectId - set.FirstObjectId];

        internal ForwardClipBounds? ExpandedBounds(float displacement)
        {
            if (Bounds is not { } box || displacement == 0) return Bounds;
            var cached = Volatile.Read(ref displacementScale);
            if (cached is null)
            {
                float scale = 0;
                foreach (var row in set.rows)
                {
                    var m = row.World;
                    float x = MathF.Abs(m.M11) + MathF.Abs(m.M21) + MathF.Abs(m.M31);
                    float y = MathF.Abs(m.M12) + MathF.Abs(m.M22) + MathF.Abs(m.M32);
                    float z = MathF.Abs(m.M13) + MathF.Abs(m.M23) + MathF.Abs(m.M33);
                    scale = MathF.Max(scale, MathF.Max(x, MathF.Max(y, z)));
                }
                // An infinity is unprovable in TryProject, so extreme transforms retain all rows.
                cached = new(scale * 1.00001f);
                cached = Interlocked.CompareExchange(ref displacementScale, cached, null) ?? cached;
            }
            return box.Expanded(displacement * cached.Value);
        }
    }

    internal GeometryReceipt CheckGeometry(ForwardMesh mesh, bool reuseMeshBounds = false) =>
        reuseMeshBounds ? geometry.GetValue(mesh, owned => CreateGeometryReceipt(owned, true))
            : geometry.GetValue(mesh, owned => CreateGeometryReceipt(owned, false));

    private GeometryReceipt CreateGeometryReceipt(ForwardMesh mesh, bool reuseMeshBounds)
    {
        // Deformed geometry requires its ordinary per-instance visibility route.
        if (mesh.UsesGpuDeformation)
        {
            if (Bounds is not null) throw UnprovenBounds();
            return new(this, null);
        }
        var local = reuseMeshBounds ? ConservativeMeshProof.CaptureOwnedClipBounds(mesh) : ForwardClipBounds.Capture(mesh.Vertices);
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        foreach (var row in rows)
        {
            var world = row.World;
            if (world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1 ||
                !local.TryProject(world, out var projected))
            {
                if (Bounds is not null) throw UnprovenBounds();
                return new(this, null);
            }
            var lower = projected.Center - projected.Radius;
            var upper = projected.Center + projected.Radius;
            minimum = Vector3.Min(minimum, new(lower.X, lower.Y, lower.Z));
            maximum = Vector3.Max(maximum, new(upper.X, upper.Y, upper.Z));
        }
        if (Bounds is { } requested)
        {
            if (Vector3.Min(minimum, requested.Minimum) != requested.Minimum ||
                Vector3.Max(maximum, requested.Maximum) != requested.Maximum) throw UnprovenBounds();
            minimum = requested.Minimum;
            maximum = requested.Maximum;
        }
        var center = minimum * .5f + maximum * .5f;
        var radius = Vector3.Max(maximum - center, center - minimum)
            + Vector3.Max(Vector3.Abs(minimum), Vector3.Abs(maximum)) * 1e-6f;
        return new(this, new ForwardClipBounds(new(center, 1), new(radius, 0)));
    }

    private RenderContractException UnprovenBounds() => new("RETAINED_INSTANCE_BOUNDS",
        $"Retained set '{Id}' cannot prove that every '{MeshId}' position is inside the supplied world bounds. Enlarge the box or omit it to use computed bounds where supported.");

    internal ForwardInstance[] Bind(int meshIndex, int materialIndex, string motionIdentity, GeometryReceipt receipt,
        BoundRetainedShadowCaster? shadowCaster)
    {
        var bound = new ForwardInstance[Count];
        var draw = Layers is not null || shadowCaster is not null ? new RetainedDrawOptions(Layers, shadowCaster) : null;
        for (int i = 0; i < bound.Length; i++)
            bound[i] = rows[i] with
            {
                MeshIndex = meshIndex,
                MaterialIndex = materialIndex,
                MotionIdentity = motionIdentity,
                RetainedDraw = draw,
                RetainedGeometry = receipt
            };
        return bound;
    }
}
