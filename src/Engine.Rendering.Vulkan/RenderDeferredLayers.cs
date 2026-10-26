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

/// <summary>A selected same-view Surface raster and independently authored HDR lighting.
/// The legacy null geometry fields reuse primary immutable programs; explicit geometry
/// packages permit an author-selected independent layout over the same Material shaders.</summary>
public sealed class RenderDeferredLayerDefinition
{
    public const int MaximumLayers = 1;
    public const string Capability = "same-view-deferred-layer-v1";
    public string Id { get; }
    public string ProducerId => "layer-" + PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(Id))[..32];
    public string ColorResourceId => "deferred-layer-" + Id + "-hdr";
    public string DepthResourceId => "deferred-layer-" + Id + "-depth";
    public string IdentityResourceId => "gbuffer-" + ProducerId + "-objectId";
    public RenderSceneSelection Selection { get; }
    public RenderGBufferLightingPackage Package { get; }
    public RenderGBufferLightingBinding Binding { get; }
    public RenderGBufferPackage? DefaultGeometry {get;}
    public IReadOnlyDictionary<string,RenderGBufferPackage>? GeometryPrograms {get;}
    public RenderDeferredLayerDefinition(string id, RenderSceneSelection selection, RenderGBufferLightingPackage package, RenderGBufferLightingBinding binding)
        :this(id,selection,package,binding,null,null) { }
    /// <summary>Explicit layer raster products. Each geometry package must use the
    /// lighting layout; the parent declaration and actual Material library still check
    /// shader/Material correspondence. Null/null preserves the original primary reuse.</summary>
    public RenderDeferredLayerDefinition(string id, RenderSceneSelection selection, RenderGBufferLightingPackage package,
        RenderGBufferLightingBinding binding,RenderGBufferPackage? defaultGeometry,
        IReadOnlyDictionary<string,RenderGBufferPackage>? geometryPrograms)
        : this(id, selection, package, binding, defaultGeometry, geometryPrograms, null) { }
    public RenderDeferredLayerDefinition(string id, RenderSceneSelection selection, RenderGBufferLightingPackage package,
        RenderGBufferLightingBinding binding, RenderGBufferPackage? defaultGeometry,
        IReadOnlyDictionary<string,RenderGBufferPackage>? geometryPrograms, RenderBudgetPolicy? deviceBudget)
    {
        deviceBudget?.ValidateInput(checked((long)(geometryPrograms?.Count ?? 0) * 256));
        RenderCompositionDeclaration.Id(id); ArgumentNullException.ThrowIfNull(selection); ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(binding);
        if (id.Length > 64) throw new RenderContractException("DEFERRED_LAYER_ID");
        if (package.Program.OutputSemantic != ShaderSemantic.LinearColor) throw new RenderContractException("DEFERRED_LAYER_LINEAR_COLOR_REQUIRED");
        GBufferLightingShaderAuthoring.ValidateBinding(package.Program, binding);
        if(defaultGeometry is null)
        {if(geometryPrograms is not null)throw new RenderContractException("DEFERRED_LAYER_GEOMETRY_CONTRACT");}
        else
        {
            if(defaultGeometry.Layout.ContentSha256!=package.Layout.ContentSha256)throw new RenderContractException("DEFERRED_LAYER_GEOMETRY_LAYOUT");
            if(deviceBudget is null && (geometryPrograms?.Count??0)>MaterialProgramLibrary.MaximumPrograms)throw new RenderContractException("GBUFFER_PROGRAM_CAPACITY");
            var owned=new Dictionary<string,RenderGBufferPackage>(StringComparer.Ordinal);
            foreach(var pair in geometryPrograms??new Dictionary<string,RenderGBufferPackage>())
            {
                _=new MaterialProgramBinding(pair.Key);ArgumentNullException.ThrowIfNull(pair.Value);
                if(pair.Value.Layout.ContentSha256!=package.Layout.ContentSha256)throw new RenderContractException("DEFERRED_LAYER_GEOMETRY_LAYOUT");
                owned.Add(pair.Key,pair.Value);
            }
            GeometryPrograms=new ReadOnlyDictionary<string,RenderGBufferPackage>(owned);
        }
        DefaultGeometry=defaultGeometry;
        Id = id; Selection = selection; Package = package; Binding = binding;
    }
    internal long LogicalBytes(int width, int height, int depthBytes) => checked(Package.Layout.LogicalBytes(width, height, depthBytes)
        + (long)width * height * 16 + 176 + 320 + (Binding.Lighting is null ? 0 : 1040) + Binding.Cubes.Values.Sum(c => (long)c.LogicalBytes)
        + Binding.Shadows.Values.Sum(s => s.IsCascaded ? s.Cascades.Sum(c => (long)c.Size * c.Size * depthBytes + 208) + 384 : (long)s.Size * s.Size * depthBytes + 80 + 208));
}

public sealed record RenderDeferredLayerOutputs(RenderColor Color, RenderDepth Depth, RenderSceneSelection Selection)
{
    private RenderIdentity? identity;
    /// <summary>Exact current ObjectId and Depth from this same selected View. No new attachment is allocated.
    /// The legacy three-argument constructor does not infer an Identity from unrelated handles.</summary>
    public RenderIdentity Identity { get => identity ?? throw new RenderContractException("DEFERRED_LAYER_IDENTITY_REQUIRED"); init => identity = value; }
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Color = ").Append(Color).Append(", Depth = ").Append(Depth).Append(", Selection = ").Append(Selection);
        if(identity is not null)builder.Append(", Identity = ").Append(identity);
        return true;
    }
}
public sealed record RenderDeferredLayerInspection(string Id, string ColorResourceId, string DepthResourceId, RenderSceneSelectionMode SelectionMode,
    uint[] ObjectIds, string SceneId, string ViewId, long CompletedSubmission, GBufferProducerInspection Geometry, GBufferLightingInspection Lighting);
