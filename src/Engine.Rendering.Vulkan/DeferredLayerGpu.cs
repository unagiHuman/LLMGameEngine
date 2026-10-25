using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record DeferredLayerTarget(RenderDeferredLayerDefinition Definition, RenderGBufferProducer Geometry, RenderGBufferLightingProducer Lighting)
    { public long CompletedSubmission { get; set; } }
    private sealed record PreparedDeferredLayer(DeferredLayerTarget Layer, GBufferTarget GeometryTarget, PreparedGBufferDraw Geometry,
        GBufferLightingTarget LightingTarget, PreparedGBufferLighting Lighting) { public int DrawCalls { get; set; } }
    private readonly Dictionary<string, DeferredLayerTarget> _deferredLayers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NativeImage> _deferredLayerDepths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NativeImage> _deferredLayerIdentities = new(StringComparer.Ordinal);
    private CompiledRenderGraph[] _deferredLayerGraphs = [];

    private void CreateDeferredLayers(RenderDeferredPipelineDefinition definition)
    {
        var settings = _pipelineSettings!;
        foreach (var layer in definition.Layers.Values)
        {
            var geometry = CreateGBufferProducer(layer.ProducerId, definition.SceneId, definition.ViewId, layer.DefaultGeometry??definition.DefaultGeometry,
                layer.GeometryPrograms??definition.GeometryPrograms, settings.RenderWidth, settings.RenderHeight, definition.MemoryBudget);
            var lighting = CreateDeferredGBufferLightingProducer(layer.ProducerId, geometry, layer.Package, layer.Binding, definition.MemoryBudget, "layer-" + layer.Id);
            _deferredLayers.Add(layer.Id, new(layer, geometry, lighting));
            // Alias producer-owned resources. The terminal G-buffer/lighting ledgers own reclamation.
            _pipelineBuffers.Add(layer.ColorResourceId, GBufferLighting(lighting).Output!);
            _deferredLayerDepths.Add(layer.DepthResourceId, GBuffer(geometry).Depth!);
            _deferredLayerIdentities.Add(layer.IdentityResourceId, GBuffer(geometry).Ids!);
        }
    }
    private NativeImage PipelineDepthResource(string resource)
        => resource == "depth" ? PipelineDepth : _deferredLayerDepths.TryGetValue(resource, out var image) ? image
            : throw new RenderContractException("DEFERRED_LAYER_DEPTH_RESOURCE: " + resource);
    private NativeImage PipelineIdentityResource(string resource)
        => resource=="objectId"?PipelineObjectIds:_deferredLayerIdentities.TryGetValue(resource, out var image) ? image
            : throw new RenderContractException("DEFERRED_LAYER_IDENTITY_RESOURCE: " + resource);

    private PreparedDeferredLayer[] PrepareDeferredLayers(PreparedGBufferDraw primary)
    {
        var result = new PreparedDeferredLayer[_deferredLayers.Count]; int index = 0;
        foreach (var layer in _deferredLayers.Values)
        {
            var geometryTarget = GBuffer(layer.Geometry);
            // Keep the complete same-frame instance table and original baseInstance indices.
            // Only the draw mask and attachment target change; no second CPU preparation/upload.
            var geometry = primary with { Visible = layer.Definition.Selection.Select(primary.Instances, primary.Visible), Graph = GBufferGraph(geometryTarget) };
            var lightingTarget = GBufferLighting(layer.Lighting);
            var lighting = PrepareGBufferLighting(lightingTarget, primary.Input, primary.Uniform, preparedGeometry: geometry);
            result[index++] = new(layer, geometryTarget, geometry, lightingTarget, lighting);
        }
        return result;
    }
    private void RecordDeferredLayers(PreparedDeferredLayer[] layers)
    {
        foreach (var layer in layers)
        {
            layer.DrawCalls = RecordGBufferDraw(layer.GeometryTarget, layer.Geometry);
            RecordGBufferLighting(layer.LightingTarget, layer.Lighting);
        }
    }
    private void CompleteDeferredLayers(PreparedDeferredLayer[] layers)
    {
        foreach (var layer in layers)
        {
            CompleteGBufferDraw(layer.GeometryTarget, layer.Geometry, layer.DrawCalls);
            CompleteGBufferLighting(layer.LightingTarget,layer.Lighting);
            layer.Layer.CompletedSubmission = _completed;
        }
    }
    public RenderDeferredLayerInspection InspectDeferredLayer(string id)
    {
        Own(); var layer = DeferredLayer(id);
        return new(id, layer.Definition.ColorResourceId, layer.Definition.DepthResourceId, layer.Definition.Selection.Mode,
            layer.Definition.Selection.ObjectIds.ToArray(), layer.Geometry.SceneId, layer.Geometry.ViewId, layer.CompletedSubmission,
            InspectGBuffer(layer.Geometry), InspectGBufferLighting(layer.Lighting));
    }
    public GBufferPlaneCapture ReadDeferredLayerGBuffer(string id, string attachmentId, int x = 0, int y = 0, int width = 0, int height = 0)
    { Own(); return ReadGBuffer(DeferredLayer(id).Geometry, attachmentId, x, y, width, height); }
    public GBufferLightingCapture ReadDeferredLayerLighting(string id, int x = 0, int y = 0, int width = 0, int height = 0)
    { Own(); return ReadGBufferLighting(DeferredLayer(id).Lighting, x, y, width, height); }
    private DeferredLayerTarget DeferredLayer(string id)
    { RenderCompositionDeclaration.Id(id); return _deferredLayers.TryGetValue(id, out var layer) ? layer : throw new RenderContractException("DEFERRED_LAYER_ID: " + id); }
}

public sealed partial class PipelineDevelopmentSession
{
    public RenderDeferredLayerInspection InspectDeferredLayer(string id) { Own(); return current.InspectDeferredLayer(id); }
    public GBufferPlaneCapture ReadDeferredLayerGBuffer(string id, string attachmentId, int x = 0, int y = 0, int width = 0, int height = 0)
    { Own(); return current.ReadDeferredLayerGBuffer(id, attachmentId, x, y, width, height); }
    public GBufferLightingCapture ReadDeferredLayerLighting(string id, int x = 0, int y = 0, int width = 0, int height = 0)
    { Own(); return current.ReadDeferredLayerLighting(id, x, y, width, height); }
}
