namespace Engine.Rendering;

/// <summary>An owned same-view, lighting-free Surface raster declaration. It allocates no native resources.</summary>
public sealed class RenderAuthoringGBuffer
{
    internal RenderAuthoringBuilder Owner { get; }
    public string Id { get; }
    public RenderGBufferLayout Layout { get; }
    public string ResourceId => "gbuffer-" + Id;
    public string GuidesResourceId => "gbuffer-guides-" + Id;
    public string SurfaceUvResourceId => "gbuffer-surface-uv-" + Id;
    public string DeformationResourceId => "gbuffer-deformation-" + Id;
    internal RenderAuthoringGBuffer(RenderAuthoringBuilder owner, string id, RenderGBufferLayout layout)
    { Owner = owner; Id = id; Layout = layout; }
}

public sealed record RenderAuthoringGBufferInspection(string Id, RenderGBufferLayout Layout)
{
    public string ResourceId => "gbuffer-" + Id;
    public string GuidesResourceId => "gbuffer-guides-" + Id;
    public string SurfaceUvResourceId => "gbuffer-surface-uv-" + Id;
    public string DeformationResourceId => "gbuffer-deformation-" + Id;
}

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringGBufferInspection? gbuffer;
    public RenderAuthoringGBufferInspection? InspectGBuffer() => gbuffer;
}

public sealed partial class RenderAuthoringBuilder
{
    private RenderAuthoringGBuffer? gbuffer;
    public RenderAuthoringGBuffer GBuffer(string id, RenderGBufferLayout layout)
    {
        Identifier(id); ArgumentNullException.ThrowIfNull(layout);
        if (gbuffer is not null) throw new RenderContractException("AUTHORING_GBUFFER_CAPACITY");
        gbuffer = new(this, id, layout); return gbuffer;
    }

    /// <summary>The expression returns Linear HDR; emission, exposure and lighting are never added implicitly.</summary>
    public RenderAuthoringColor GBufferLighting(string id, RenderAuthoringGBuffer surface, ShaderProgram program,
        IReadOnlyDictionary<string, float[]>? uniforms = null)
    {
        OwnGBuffer(surface); ArgumentNullException.ThrowIfNull(program);
        GBufferLightingShaderAuthoring.Validate(program, surface.Layout);
        if (program.Resources.Any(r => r.Kind != RenderGBufferSampling.Kind))
            throw new RenderContractException("AUTHORING_GBUFFER_LIGHTING_RESOURCES");
        if (program.OutputSemantic != ShaderSemantic.LinearColor || program.ComputePairOutputs is not null)
            throw new RenderContractException("AUTHORING_GBUFFER_LIGHTING_OUTPUT");
        var binding = new RenderGBufferLightingBinding(uniforms);
        GBufferLightingShaderAuthoring.ValidateBinding(program, binding);
        return Add(id, "gbuffer-lighting", new(this, surface.ResourceId, ShaderSemantic.LinearColor), null,
            ShaderSemantic.LinearColor, program, binding.Uniforms);
    }

    private void OwnGBuffer(RenderAuthoringGBuffer? value)
    {
        if (value is null || !ReferenceEquals(value.Owner, this) || !ReferenceEquals(value, gbuffer))
            throw new RenderContractException("AUTHORING_GBUFFER_OWNER");
    }

    private void ValidateGBufferResources(string[] geometryPrepasses, string[] materialPrepasses)
    {
        if (gbuffer is null) return;
        if (!passes.Any(p => p.Kind == "gbuffer-lighting")) throw new RenderContractException("AUTHORING_GBUFFER_LIGHTING_REQUIRED");
        if (passes.Any(p => p.Input == SceneColor.ResourceId || p.AuxiliaryInput == SceneColor.ResourceId
            || p.Samples.Values.Any(s => s.Kind == "colorBuffer" && s.ResourceId == SceneColor.ResourceId))
            || historySources.Values.Contains(SceneColor.ResourceId, StringComparer.Ordinal))
            throw new RenderContractException("AUTHORING_GBUFFER_FORWARD_COLOR_UNAVAILABLE");
        foreach (string id in geometryPrepasses.Concat(materialPrepasses))
            if (passes.Single(p => p.Id == id).Samples.Values.Any(s => s.ResourceId == gbuffer.GuidesResourceId || s.ResourceId == gbuffer.SurfaceUvResourceId || s.ResourceId == gbuffer.DeformationResourceId))
                throw new RenderContractException("AUTHORING_GBUFFER_PREPASS_DEPENDENCY");
    }
}

public sealed partial class RenderAuthoringSample
{
    /// <summary>Exact current raw raster attachment. Same-frame numeric channels retain their declared format.</summary>
    public static RenderAuthoringSample Attachment(RenderAuthoringGBuffer surface, string attachmentId)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (!surface.Layout.Attachments.Any(a => a.Id == attachmentId)) throw new RenderContractException("AUTHORING_GBUFFER_ATTACHMENT");
        return new(surface.Owner, "texture2D", "gbuffer-" + surface.Id + "-" + attachmentId, ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
    }
    /// <summary>Prior successful world position and correspondence flag from the current triangle raster.</summary>
    public static RenderAuthoringSample Deformation(RenderAuthoringGBuffer surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (!surface.Layout.UsesDeformationMotion) throw new RenderContractException("AUTHORING_GBUFFER_DEFORMATION_LAYOUT_REQUIRED");
        return new(surface.Owner, "storageBuffer", surface.DeformationResourceId, ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
    }
    /// <summary>Nearest/clamp final unit world Normal, decoded from the same-view G-buffer. Background is zero.</summary>
    public static RenderAuthoringSample Normal(RenderAuthoringGBuffer surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return new(surface.Owner, RenderSurfaceSampling.NormalBufferKind, surface.GuidesResourceId,
            ShaderSemantic.WorldNormal, TextureFilter.Nearest, TextureAddress.Clamp);
    }

    /// <summary>Nearest/clamp authored roughness before the lighting floor. Read current Depth at the same UV for validity.</summary>
    public static RenderAuthoringSample Roughness(RenderAuthoringGBuffer surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return new(surface.Owner, RenderSurfaceSampling.RoughnessBufferKind, surface.GuidesResourceId,
            ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
    }

    /// <summary>Nearest/clamp full-precision perspective-correct raster UV. Background is zero; Depth establishes validity.</summary>
    public static RenderAuthoringSample SurfaceUv(RenderAuthoringGBuffer surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (!surface.Layout.UsesSurfaceUv) throw new RenderContractException("AUTHORING_GBUFFER_SURFACE_UV_LAYOUT_REQUIRED");
        return new(surface.Owner, RenderSurfaceSampling.SurfaceUvBufferKind, surface.SurfaceUvResourceId,
            ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
    }
}
