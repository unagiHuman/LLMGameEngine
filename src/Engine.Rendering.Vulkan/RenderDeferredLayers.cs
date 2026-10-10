using System.Collections.ObjectModel;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum RenderSceneSelectionMode { Include, Exclude }

/// <summary>Explicit immutable ObjectId selection. IDs are checked against each accepted frame; absent IDs are errors.</summary>
public sealed class RenderSceneSelection
{
    public RenderSceneSelectionMode Mode { get; }
    public IReadOnlyList<uint> ObjectIds { get; }
    public RenderSceneSelection(RenderSceneSelectionMode mode, IEnumerable<uint> objectIds)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        var ids = objectIds.ToArray();
        if (!Enum.IsDefined(mode) || ids.Length > 4096 || ids.Any(id => id == 0) || ids.Distinct().Count() != ids.Length)
            throw new RenderContractException("DEFERRED_LAYER_SELECTION");
        Array.Sort(ids); Mode = mode; ObjectIds = Array.AsReadOnly(ids);
    }
    public static RenderSceneSelection Include(params uint[] objectIds) => new(RenderSceneSelectionMode.Include, objectIds);
    public static RenderSceneSelection Exclude(params uint[] objectIds) => new(RenderSceneSelectionMode.Exclude, objectIds);
    internal bool[] Select(IReadOnlyList<ForwardInstance> instances, bool[] primaryVisible)
    {
        var actual = instances.Select(i => i.ObjectId).ToHashSet();
        foreach (uint id in ObjectIds) if (!actual.Contains(id)) throw new RenderContractException("DEFERRED_LAYER_OBJECT_ID: " + id);
        var ids = ObjectIds.ToHashSet(); var visible = new bool[instances.Count];
        for (int i = 0; i < visible.Length; i++) visible[i] = primaryVisible[i] && (ids.Contains(instances[i].ObjectId) == (Mode == RenderSceneSelectionMode.Include));
        return visible;
    }
}

public sealed record RenderDeferredLayerAuthoringDefinition(string Id, RenderSceneSelection Selection, RenderGBufferLightingDefinition Lighting);

/// <summary>A selected same-view Surface raster and independently authored HDR lighting over the primary immutable geometry programs.</summary>
public sealed class RenderDeferredLayerDefinition
{
    public const int MaximumLayers = 1;
    public const string Capability = "same-view-deferred-layer-v1";
    public string Id { get; }
    public string ProducerId => "layer-" + PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(Id))[..32];
    public string ColorResourceId => "deferred-layer-" + Id + "-hdr";
    public string DepthResourceId => "deferred-layer-" + Id + "-depth";
    public RenderSceneSelection Selection { get; }
    public RenderGBufferLightingPackage Package { get; }
    public RenderGBufferLightingBinding Binding { get; }
    public RenderDeferredLayerDefinition(string id, RenderSceneSelection selection, RenderGBufferLightingPackage package, RenderGBufferLightingBinding binding)
    {
        RenderCompositionDeclaration.Id(id); ArgumentNullException.ThrowIfNull(selection); ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(binding);
        if (id.Length > 64) throw new RenderContractException("DEFERRED_LAYER_ID");
        if (package.Program.OutputSemantic != ShaderSemantic.LinearColor) throw new RenderContractException("DEFERRED_LAYER_LINEAR_COLOR_REQUIRED");
        GBufferLightingShaderAuthoring.ValidateBinding(package.Program, binding);
        Id = id; Selection = selection; Package = package; Binding = binding;
    }
    internal long LogicalBytes(int width, int height, int depthBytes) => checked(Package.Layout.LogicalBytes(width, height, depthBytes)
        + (long)width * height * 16 + 176 + 320 + (Binding.Lighting is null ? 0 : 1040) + Binding.Cubes.Values.Sum(c => (long)c.LogicalBytes)
        + Binding.Shadows.Values.Sum(s => s.IsCascaded ? s.Cascades.Sum(c => (long)c.Size * c.Size * depthBytes + 208) + 384 : (long)s.Size * s.Size * depthBytes + 80 + 208));
}

public sealed record RenderDeferredLayerOutputs(RenderColor Color, RenderDepth Depth, RenderSceneSelection Selection);
public sealed record RenderDeferredLayerInspection(string Id, string ColorResourceId, string DepthResourceId, RenderSceneSelectionMode SelectionMode,
    uint[] ObjectIds, string SceneId, string ViewId, long CompletedSubmission, GBufferProducerInspection Geometry, GBufferLightingInspection Lighting);
