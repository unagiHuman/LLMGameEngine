namespace Engine.Rendering;

/// <summary>Owned unshadowed light values for one common deferred lighting pass. Shader code identity excludes these values.</summary>
public sealed record RenderAuthoringLightingInspection(string PassId, RenderLighting Lighting);

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringLightingInspection[] lightingBindings;
    public RenderAuthoringLightingInspection[] InspectLightingBindings() => lightingBindings.ToArray();
}

public sealed partial class RenderAuthoringBuilder
{
    private readonly Dictionary<string, RenderLighting> lightingBindings = new(StringComparer.Ordinal);

    public RenderAuthoringColor GBufferLightingBound(string id, RenderAuthoringGBuffer surface, ShaderProgram program,
        RenderGBufferLightingBinding binding)
    {
        OwnGBuffer(surface); ValidateCommonLightingBinding(program, surface.Layout, binding);
        var color = Add(id, "gbuffer-lighting", new(this, surface.ResourceId, ShaderSemantic.LinearColor), null,
            ShaderSemantic.LinearColor, program, binding.Uniforms);
        CaptureLighting(id, binding); return color;
    }

    public RenderAuthoringLayer LayerBound(string id, RenderAuthoringGBuffer source, RenderAuthoringSceneSelection selection,
        ShaderProgram lighting, RenderGBufferLightingBinding binding)
    {
        Identifier(id); OwnGBuffer(source); ArgumentNullException.ThrowIfNull(selection);
        if (layers.Count >= MaximumLayers) throw new RenderContractException("AUTHORING_LAYER_CAPACITY");
        ValidateCommonLightingBinding(lighting, source.Layout, binding);
        var color = Add(id, "gbuffer-layer", new(this, "layer-gbuffer-" + id, ShaderSemantic.LinearColor), null,
            ShaderSemantic.LinearColor, lighting, binding.Uniforms);
        var layer = new RenderAuthoringLayer(this, id, source, selection, color); layers.Add(id, layer);
        CaptureLighting(id, binding); return layer;
    }

    private static void ValidateCommonLightingBinding(ShaderProgram program, RenderGBufferLayout layout, RenderGBufferLightingBinding binding)
    {
        ArgumentNullException.ThrowIfNull(program); ArgumentNullException.ThrowIfNull(binding);
        GBufferLightingShaderAuthoring.Validate(program, layout);
        if (program.Resources.Any(r => r.Kind is not (RenderGBufferSampling.Kind or "sceneLights"))
            || program.Resources.Count(r => r.Kind == "sceneLights") > 1 || binding.Cubes.Count != 0 || binding.Shadows.Count != 0)
            throw new RenderContractException("AUTHORING_LIGHTING_RESOURCE_UNSUPPORTED");
        if (binding.Lighting?.Lights.Any(light => light.CastShadow) == true) throw new RenderContractException("AUTHORING_LIGHTING_SHADOW_UNSUPPORTED");
        if (program.OutputSemantic != ShaderSemantic.LinearColor || program.ComputePairOutputs is not null) throw new RenderContractException("AUTHORING_LIGHTING_OUTPUT");
        GBufferLightingShaderAuthoring.ValidateBinding(program, binding);
    }

    private void CaptureLighting(string id, RenderGBufferLightingBinding binding)
    {
        // RenderLighting and RenderLight are immutable; the source collection and exported bytes are defensive copies.
        if (binding.Lighting is { } lighting) lightingBindings.Add(id, lighting);
    }
}
