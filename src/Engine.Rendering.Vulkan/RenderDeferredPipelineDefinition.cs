using System.Collections.ObjectModel;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned Surface raster and authored lighting intent. The byte budget covers G-buffer, HDR and dedicated lighting resources; Post resources have their existing separate budgets.</summary>
public sealed class RenderDeferredPipelineDefinition
{
    public const long DefaultMemoryBudget = 64L * 1024 * 1024;
    public const long MaximumMemoryBudget = 256L * 1024 * 1024;
    private readonly IReadOnlyDictionary<string, RenderGBufferPackage> geometryPrograms;
    public RenderBudgetPolicy? DeviceBudget { get; }
    public string Id { get; }
    public string SceneId { get; }
    public string ViewId { get; }
    /// <summary>Stable bounded ID for the dedicated guide producer, separate from authored lighting.</summary>
    public string GuidesProducerId => "guides-" + PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(Id))[..32];
    public RenderGBufferPackage DefaultGeometry { get; }
    public IReadOnlyDictionary<string, RenderGBufferPackage> GeometryPrograms => geometryPrograms;
    public RenderGBufferLightingPackage Lighting { get; }
    /// <summary>Optional owned canonical Surface-guide recipe. Old Color-only payloads do not require it.</summary>
    public RenderGBufferLightingPackage? Guides { get; }
    public RenderGBufferLightingBinding Binding { get; }
    public IReadOnlyDictionary<string, RenderDeferredLightingOutput> Outputs { get; }
    public IReadOnlyDictionary<string, RenderDeferredLayerDefinition> Layers { get; }
    public RenderDeferredGuideStorage GuideStorage { get; }
    public long MemoryBudget { get; }
    public RenderGBufferLayout Layout => DefaultGeometry.Layout;
    public RenderDeferredPipelineDefinition(string id, string sceneId, string viewId,
        RenderGBufferPackage defaultGeometry, RenderGBufferLightingPackage lighting, RenderGBufferLightingBinding binding,
        IReadOnlyDictionary<string, RenderGBufferPackage>? geometryPrograms = null, long memoryBudget = DefaultMemoryBudget,
        RenderGBufferLightingPackage? guides = null, IReadOnlyDictionary<string, RenderDeferredLightingOutput>? outputs = null,
        RenderDeferredGuideStorage guideStorage = RenderDeferredGuideStorage.Decoded,
        IReadOnlyDictionary<string, RenderDeferredLayerDefinition>? layers = null)
        : this(id, sceneId, viewId, defaultGeometry, lighting, binding, geometryPrograms, memoryBudget, guides, outputs, guideStorage, layers, null) { }
    public RenderDeferredPipelineDefinition(string id, string sceneId, string viewId,
        RenderGBufferPackage defaultGeometry, RenderGBufferLightingPackage lighting, RenderGBufferLightingBinding binding,
        IReadOnlyDictionary<string, RenderGBufferPackage>? geometryPrograms, long memoryBudget,
        RenderGBufferLightingPackage? guides, IReadOnlyDictionary<string, RenderDeferredLightingOutput>? outputs,
        RenderDeferredGuideStorage guideStorage,
        IReadOnlyDictionary<string, RenderDeferredLayerDefinition>? layers, RenderBudgetPolicy? deviceBudget)
    {
        DeviceBudget = deviceBudget; deviceBudget?.ValidateInput(checked((long)(geometryPrograms?.Count ?? 0) * 256));
        RenderCompositionDeclaration.Id(id); RenderCompositionDeclaration.Id(sceneId); RenderCompositionDeclaration.Id(viewId);
        ArgumentNullException.ThrowIfNull(defaultGeometry); ArgumentNullException.ThrowIfNull(lighting); ArgumentNullException.ThrowIfNull(binding);
        if (memoryBudget is < 1048576 or > MaximumMemoryBudget) throw new RenderContractException("DEFERRED_MEMORY_BUDGET");
        if (defaultGeometry.Layout.ContentSha256 != lighting.Layout.ContentSha256) throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH");
        if (lighting.Program.OutputSemantic != ShaderSemantic.LinearColor) throw new RenderContractException("DEFERRED_LIGHTING_RADIANCE_REQUIRED");
        if (!Enum.IsDefined(guideStorage)) throw new RenderContractException("DEFERRED_GUIDE_STORAGE");
        if (guideStorage == RenderDeferredGuideStorage.GBufferImage) _ = RenderDeferredGuideContract.Attachment(defaultGeometry.Layout);
        if (guides is not null) RenderDeferredGuidesAuthoring.Validate(guides, defaultGeometry.Layout);
        var owned = new Dictionary<string, RenderGBufferPackage>(StringComparer.Ordinal);
        if (deviceBudget is null&&(geometryPrograms?.Count ?? 0) > MaterialProgramLibrary.MaximumPrograms) throw new RenderContractException("GBUFFER_PROGRAM_CAPACITY");
        foreach (var pair in geometryPrograms ?? new Dictionary<string, RenderGBufferPackage>())
        {
            _ = new MaterialProgramBinding(pair.Key); ArgumentNullException.ThrowIfNull(pair.Value);
            if (pair.Value.Layout.ContentSha256 != defaultGeometry.Layout.ContentSha256) throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH");
            owned.Add(pair.Key, pair.Value);
        }
        GBufferLightingShaderAuthoring.ValidateBinding(lighting.Program, binding);
        foreach (var shadow in binding.Shadows.Values) if (shadow.SceneId != sceneId) throw new RenderContractException("RENDER_SHADOW_SCENE");
        var outputMap = new Dictionary<string, RenderDeferredLightingOutput>(StringComparer.Ordinal);
        if ((outputs?.Count ?? 0) > RenderDeferredLightingOutput.MaximumOutputs) throw new RenderContractException("DEFERRED_OUTPUT_CAPACITY");
        foreach (var pair in (outputs ?? new Dictionary<string, RenderDeferredLightingOutput>()).OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            if (pair.Value is null || pair.Key != pair.Value.Id) throw new RenderContractException("DEFERRED_OUTPUT_ID");
            if (pair.Value.Package.Layout.ContentSha256 != defaultGeometry.Layout.ContentSha256) throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH: " + pair.Key);
            if(pair.Value.ProducerId==id||pair.Value.ProducerId=="guides-"+PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(id))[..32])throw new RenderContractException("DEFERRED_OUTPUT_PRODUCER_ID: "+pair.Key);
            foreach (var shadow in pair.Value.Binding.Shadows.Values)
                if (!binding.Shadows.Values.Any(source => source.Id == shadow.Id && source.ContentSha256 == shadow.ContentSha256 && source.SceneId == sceneId))
                    throw new RenderContractException("DEFERRED_OUTPUT_SHADOW_PRODUCER: " + pair.Key + ":" + shadow.Id);
            outputMap.Add(pair.Key, pair.Value);
        }
        Outputs = new ReadOnlyDictionary<string, RenderDeferredLightingOutput>(outputMap);
        var layerMap = new Dictionary<string, RenderDeferredLayerDefinition>(StringComparer.Ordinal);
        if ((layers?.Count ?? 0) > RenderDeferredLayerDefinition.MaximumLayers) throw new RenderContractException("DEFERRED_LAYER_CAPACITY");
        foreach (var pair in (layers ?? new Dictionary<string, RenderDeferredLayerDefinition>()).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var layer = pair.Value;
            if (layer is null || pair.Key != layer.Id || layer.ProducerId == id || layer.ProducerId == "guides-" + PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(id))[..32] || Outputs.Values.Any(o => o.ProducerId == layer.ProducerId))
                throw new RenderContractException("DEFERRED_LAYER_ID");
            // CPU deformation correspondence is consumed by the primary Motion
            // merge. An independent layer cannot introduce an unsupported baseline.
            if(layer.Package.Layout.UsesDeformationMotion&&!defaultGeometry.Layout.UsesDeformationMotion)
                throw new RenderContractException("CPU_DEFORMATION_PRIMARY_LAYOUT_REQUIRED");
            if(layer.DefaultGeometry is null)
            {
                if(layer.Package.Layout.ContentSha256!=defaultGeometry.Layout.ContentSha256)
                    throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH: "+pair.Key);
            }
            else
            {
                // Independent attachment storage keeps the same Scene Material intent;
                // the layout can change, while shader identities and named assignments cannot.
                var layerPrograms=layer.GeometryPrograms!;
                if (deviceBudget is null && layerPrograms.Count > MaterialProgramLibrary.MaximumPrograms) throw new RenderContractException("GBUFFER_PROGRAM_CAPACITY");
                deviceBudget?.ValidateInput(checked((long)layerPrograms.Count * 256));
                if(layer.DefaultGeometry.Fragment.IrSha256!=defaultGeometry.Fragment.IrSha256
                    ||layer.DefaultGeometry.Vertex.IrSha256!=defaultGeometry.Vertex.IrSha256
                    ||!layerPrograms.Keys.OrderBy(k=>k,StringComparer.Ordinal).SequenceEqual(owned.Keys.OrderBy(k=>k,StringComparer.Ordinal)))
                    throw new RenderContractException("DEFERRED_LAYER_GEOMETRY_PROGRAMS: "+pair.Key);
                foreach(var program in owned)
                    if(layerPrograms[program.Key].Fragment.IrSha256!=program.Value.Fragment.IrSha256
                        ||layerPrograms[program.Key].Vertex.IrSha256!=program.Value.Vertex.IrSha256)
                        throw new RenderContractException("DEFERRED_LAYER_GEOMETRY_PROGRAMS: "+pair.Key+":"+program.Key);
            }
            foreach (var shadow in layer.Binding.Shadows.Values) if (shadow.SceneId != sceneId) throw new RenderContractException("RENDER_SHADOW_SCENE");
            layerMap.Add(pair.Key, layer);
        }
        Layers = new ReadOnlyDictionary<string, RenderDeferredLayerDefinition>(layerMap);
        Id = id; SceneId = sceneId; ViewId = viewId; DefaultGeometry = defaultGeometry; Lighting = lighting; Guides = guides; Binding = binding; GuideStorage = guideStorage;
        this.geometryPrograms = new ReadOnlyDictionary<string, RenderGBufferPackage>(owned); MemoryBudget = memoryBudget;
    }
    public RenderDeferredPipelineDefinition WithBinding(RenderGBufferLightingBinding binding)
        => new(Id, SceneId, ViewId, DefaultGeometry, Lighting, binding, GeometryPrograms, MemoryBudget, Guides, Outputs, GuideStorage, Layers,DeviceBudget);
    public RenderDeferredPipelineDefinition WithMemoryBudget(long bytes)
        => new(Id, SceneId, ViewId, DefaultGeometry, Lighting, Binding, GeometryPrograms, bytes, Guides, Outputs, GuideStorage, Layers,DeviceBudget);
    /// <summary>Replace only authored lighting over the identical Surface layout; Geometry, guides and memory budget remain owned.</summary>
    public RenderDeferredPipelineDefinition WithLighting(RenderGBufferLightingPackage lighting, RenderGBufferLightingBinding binding)
        => new(Id, SceneId, ViewId, DefaultGeometry, lighting, binding, GeometryPrograms, MemoryBudget, Guides, Outputs, GuideStorage, Layers,DeviceBudget);
    /// <summary>Replace selected existing lighting outputs together. Unspecified outputs and all geometry remain owned.</summary>
    public RenderDeferredPipelineDefinition WithLightingOutputs(RenderGBufferLightingPackage? lighting = null,
        RenderGBufferLightingBinding? binding = null, IReadOnlyDictionary<string, RenderDeferredLightingOutput>? outputs = null,
        IReadOnlyDictionary<string, RenderDeferredLayerDefinition>? layers = null)
    {
        var next = Outputs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var pair in outputs ?? new Dictionary<string, RenderDeferredLightingOutput>())
        {
            if (!next.ContainsKey(pair.Key) || pair.Value is null || pair.Key != pair.Value.Id)
                throw new RenderContractException("DEFERRED_OUTPUT_ID: " + pair.Key);
            next[pair.Key] = pair.Value;
        }
        var nextLayers = Layers.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var pair in layers ?? new Dictionary<string, RenderDeferredLayerDefinition>())
        {
            if (!nextLayers.ContainsKey(pair.Key) || pair.Value is null || pair.Key != pair.Value.Id) throw new RenderContractException("DEFERRED_LAYER_ID: " + pair.Key);
            nextLayers[pair.Key] = pair.Value;
        }
        return new(Id, SceneId, ViewId, DefaultGeometry, lighting ?? Lighting, binding ?? Binding,
            GeometryPrograms, MemoryBudget, Guides, next, GuideStorage, nextLayers,DeviceBudget);
    }
    /// <summary>Logical dedicated GPU bytes. Allocation alignment and requested diagnostic readback are inspected separately.</summary>
    public long LogicalBytes(int width, int height, int depthBytes = 4, bool includeSurfaceGuides = false, bool includeGuideImage = true)
    {
        try
        {
            return checked(Layout.LogicalBytes(width, height, depthBytes) + (long)width * height * 16 + 176 + 320
                + (Binding.Lighting is null ? 0 : 1040) + Binding.Cubes.Values.Sum(c => (long)c.LogicalBytes)
                + Binding.Shadows.Values.Sum(s => s.IsCascaded
                    ? s.Cascades.Sum(c => (long)c.Size * c.Size * depthBytes + 208) + 384
                    : (long)s.Size * s.Size * depthBytes + 80 + 208)
                + Outputs.Values.Sum(o => o.LogicalBytes(width, height))
                + Layers.Values.Sum(layer => layer.LogicalBytes(width, height, depthBytes))
                + (Layers.Count > 0 ? 208 : 0)
                + (includeSurfaceGuides && GuideStorage == RenderDeferredGuideStorage.Decoded ? (long)width * height * (includeGuideImage?32:16) + 176 + 320 : 0));
        }
        catch (OverflowException) { throw new RenderContractException("DEFERRED_MEMORY_BUDGET"); }
    }
    internal void ValidatePlan(ColorPipelinePlan plan)
    {
        foreach(var sample in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ImageProducer?.DeferredAttachment is not null))
        {
            var input=sample.ImageProducer!.DeferredAttachment!;
            var attachment=Layout.Attachments.SingleOrDefault(a=>a.Id==input.AttachmentId);
            if(input.ProducerId!=Id||input.LayoutHash!=Layout.ContentSha256||attachment?.Format!=input.Format)
                throw new RenderContractException("DEFERRED_ATTACHMENT_DECLARATION");
        }
        foreach (var sample in plan.Passes.SelectMany(p => p.Samples.Values).Where(s => s.Kind == "depth2D" && s.Resource != "depth"))
            if (!Layers.Values.Any(layer => layer.DepthResourceId == sample.Resource)) throw new RenderContractException("DEFERRED_LAYER_DEPTH_RESOURCE: " + sample.Resource);
        foreach(var sample in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.IdentityProducer is not null))
            if(!(sample.IdentityProducer!.DepthResourceId=="depth"&&sample.IdentityProducer.ObjectIdResourceId=="objectId")&&!Layers.Values.Any(layer=>layer.DepthResourceId==sample.IdentityProducer.DepthResourceId&&layer.IdentityResourceId==sample.IdentityProducer.ObjectIdResourceId))throw new RenderContractException("DEFERRED_LAYER_IDENTITY_DECLARATION");
        if (GuideStorage == RenderDeferredGuideStorage.GBufferImage && plan.UsesBufferGuides)
            throw new RenderContractException("DEFERRED_DIRECT_GUIDE_IMAGE_REQUIRED: use Normal/Roughness image handles");
        foreach (var pass in plan.Passes)
            if (pass.ReadsSurface && Guides is null && GuideStorage == RenderDeferredGuideStorage.Decoded)
                throw new RenderContractException("DEFERRED_GUIDE_PACKAGE_REQUIRED: pass=" + pass.Id + " resource=" + RenderSurfaceSampling.ResourceId);
    }
}
