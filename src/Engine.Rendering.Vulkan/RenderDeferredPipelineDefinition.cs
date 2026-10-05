using System.Collections.ObjectModel;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned Surface raster and authored lighting intent. The byte budget covers G-buffer, HDR and dedicated lighting resources; Post resources have their existing separate budgets.</summary>
public sealed class RenderDeferredPipelineDefinition
{
    public const long DefaultMemoryBudget = 64L * 1024 * 1024;
    public const long MaximumMemoryBudget = 256L * 1024 * 1024;
    private readonly IReadOnlyDictionary<string, RenderGBufferPackage> geometryPrograms;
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
    public long MemoryBudget { get; }
    public RenderGBufferLayout Layout => DefaultGeometry.Layout;
    public RenderDeferredPipelineDefinition(string id, string sceneId, string viewId,
        RenderGBufferPackage defaultGeometry, RenderGBufferLightingPackage lighting, RenderGBufferLightingBinding binding,
        IReadOnlyDictionary<string, RenderGBufferPackage>? geometryPrograms = null, long memoryBudget = DefaultMemoryBudget,
        RenderGBufferLightingPackage? guides = null)
    {
        RenderCompositionDeclaration.Id(id); RenderCompositionDeclaration.Id(sceneId); RenderCompositionDeclaration.Id(viewId);
        ArgumentNullException.ThrowIfNull(defaultGeometry); ArgumentNullException.ThrowIfNull(lighting); ArgumentNullException.ThrowIfNull(binding);
        if (memoryBudget is < 1048576 or > MaximumMemoryBudget) throw new RenderContractException("DEFERRED_MEMORY_BUDGET");
        if (defaultGeometry.Layout.ContentSha256 != lighting.Layout.ContentSha256) throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH");
        if (lighting.Program.OutputSemantic != ShaderSemantic.LinearColor) throw new RenderContractException("DEFERRED_LIGHTING_RADIANCE_REQUIRED");
        if (guides is not null) RenderDeferredGuidesAuthoring.Validate(guides, defaultGeometry.Layout);
        var owned = new Dictionary<string, RenderGBufferPackage>(StringComparer.Ordinal);
        if ((geometryPrograms?.Count ?? 0) > MaterialProgramLibrary.MaximumPrograms) throw new RenderContractException("GBUFFER_PROGRAM_CAPACITY");
        foreach (var pair in geometryPrograms ?? new Dictionary<string, RenderGBufferPackage>())
        {
            _ = new MaterialProgramBinding(pair.Key); ArgumentNullException.ThrowIfNull(pair.Value);
            if (pair.Value.Layout.ContentSha256 != defaultGeometry.Layout.ContentSha256) throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH");
            owned.Add(pair.Key, pair.Value);
        }
        GBufferLightingShaderAuthoring.ValidateBinding(lighting.Program, binding);
        foreach (var shadow in binding.Shadows.Values) if (shadow.SceneId != sceneId) throw new RenderContractException("RENDER_SHADOW_SCENE");
        Id = id; SceneId = sceneId; ViewId = viewId; DefaultGeometry = defaultGeometry; Lighting = lighting; Guides = guides; Binding = binding;
        this.geometryPrograms = new ReadOnlyDictionary<string, RenderGBufferPackage>(owned); MemoryBudget = memoryBudget;
    }
    public RenderDeferredPipelineDefinition WithBinding(RenderGBufferLightingBinding binding)
        => new(Id, SceneId, ViewId, DefaultGeometry, Lighting, binding, GeometryPrograms, MemoryBudget, Guides);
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
                + (includeSurfaceGuides ? (long)width * height * (includeGuideImage?32:16) + 176 + 320 : 0));
        }
        catch (OverflowException) { throw new RenderContractException("DEFERRED_MEMORY_BUDGET"); }
    }
    internal void ValidatePlan(ColorPipelinePlan plan)
    {
        foreach (var pass in plan.Passes)
            if (pass.ReadsSurface && Guides is null)
                throw new RenderContractException("DEFERRED_GUIDE_PACKAGE_REQUIRED: pass=" + pass.Id + " resource=" + RenderSurfaceSampling.ResourceId);
    }
}
