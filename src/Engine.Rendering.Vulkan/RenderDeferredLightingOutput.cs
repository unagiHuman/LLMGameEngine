using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>An authored same-frame output over the declared G-buffer. No geometry reraster or HDR subtraction.</summary>
public sealed class RenderDeferredLightingOutput
{
    public const int MaximumOutputs = 4;
    public string Id { get; }
    public string ProducerId => "lighting-output-" + PostShaderPackage.Hash(System.Text.Encoding.UTF8.GetBytes(Id))[..32];
    public string ResourceId => "deferred-lighting-output-" + Id;
    public RenderGBufferLightingPackage Package { get; }
    public RenderGBufferLightingBinding Binding { get; }
    public RenderDeferredLightingOutput(string id, RenderGBufferLightingPackage package, RenderGBufferLightingBinding binding)
    {
        RenderCompositionDeclaration.Id(id); ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(binding);
        if (package.Program.OutputSemantic != ShaderSemantic.LinearColor) throw new RenderContractException("DEFERRED_OUTPUT_LINEAR_COLOR_REQUIRED: " + id);
        GBufferLightingShaderAuthoring.ValidateBinding(package.Program, binding);
        Id = id; Package = package; Binding = binding;
    }
    internal long LogicalBytes(int width, int height)
        => checked((long)width * height * 16 + 176 + 320 + (Binding.Lighting is null ? 0 : 1040) + Binding.Cubes.Values.Sum(c => (long)c.LogicalBytes)
            + Binding.Shadows.Values.Sum(s => s.IsCascaded ? 384L : 80L));
}
