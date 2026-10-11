namespace Engine.Rendering;

/// <summary>Owned light values for one common deferred lighting pass. Shader code identity excludes these values.</summary>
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
        RenderGBufferLightingBinding binding, IReadOnlyDictionary<string, RenderAuthoringCube>? cubes = null)
    {
        OwnGBuffer(surface); cubes = cubes?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal); ValidateCommonLightingBinding(program, surface.Layout, binding, cubes);
        var color = Add(id, "gbuffer-lighting", new(this, surface.ResourceId, ShaderSemantic.LinearColor), null,
            ShaderSemantic.LinearColor, program, binding.Uniforms);
        CaptureLighting(id, binding); CaptureCubes(id, cubes); return color;
    }

    public RenderAuthoringLayer LayerBound(string id, RenderAuthoringGBuffer source, RenderAuthoringSceneSelection selection,
        ShaderProgram lighting, RenderGBufferLightingBinding binding, IReadOnlyDictionary<string, RenderAuthoringCube>? cubes = null, RenderGBufferLayout? layout = null)
    {
        Identifier(id); OwnGBuffer(source); ArgumentNullException.ThrowIfNull(selection);
        cubes = cubes?.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (layers.Count >= MaximumLayers) throw new RenderContractException("AUTHORING_LAYER_CAPACITY");
        ValidateCommonLightingBinding(lighting, layout ?? source.Layout, binding, cubes);
        var color = Add(id, "gbuffer-layer", new(this, "layer-gbuffer-" + id, ShaderSemantic.LinearColor), null,
            ShaderSemantic.LinearColor, lighting, binding.Uniforms);
        var layer = new RenderAuthoringLayer(this, id, source, selection, color, layout); layers.Add(id, layer);
        CaptureLighting(id, binding); CaptureCubes(id, cubes); return layer;
    }

    private void ValidateCommonLightingBinding(ShaderProgram program, RenderGBufferLayout layout, RenderGBufferLightingBinding binding, IReadOnlyDictionary<string, RenderAuthoringCube>? cubes = null)
    {
        ArgumentNullException.ThrowIfNull(program); ArgumentNullException.ThrowIfNull(binding);
        GBufferLightingShaderAuthoring.Validate(program, layout);
        if (program.Resources.Any(r => r.Kind is not (RenderGBufferSampling.Kind or "sceneLights" or "textureCube") && !RenderShadowSampling.IsShadow(r.Kind))
            || program.Resources.Count(r => r.Kind == "sceneLights") > 1)
            throw new RenderContractException("AUTHORING_LIGHTING_RESOURCE_UNSUPPORTED");
        ValidateOwnedCubeBindings(binding, cubes);
        ValidateOwnedShadowBinding(binding);
        if (program.OutputSemantic != ShaderSemantic.LinearColor || program.ComputePairOutputs is not null) throw new RenderContractException("AUTHORING_LIGHTING_OUTPUT");
        GBufferLightingShaderAuthoring.ValidateBinding(program, binding);
    }

    private void CaptureLighting(string id, RenderGBufferLightingBinding binding)
    {
        // RenderLighting and RenderLight are immutable; the source collection and exported bytes are defensive copies.
        if (binding.Lighting is { } lighting) lightingBindings.Add(id, lighting);
        CaptureShadows(id, binding);
    }
}
