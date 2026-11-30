using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Cook-before snapshot of a Shader supplied to the public Composer. It retains no game callback,
/// Graph owner or GPU object. Direct cooked-package connections are outside this authoring receipt scope.</summary>
public sealed record RenderAuthoredShaderInspection(string Subject, string EntryPoint, ShaderStage Stage,
    string IrSha256, bool HasComponentAuthoringMetadata, ShaderExpressionCost Cost,
    ShaderComponentDeclaration[] Components)
{
    /// <summary>Shader declaration capacity and its selected input budget.</summary>
    public ShaderCapacity Capacity { get; init; }
    public long InputBudgetBytes { get; init; }
    public string BudgetSource { get; init; } = "shader-program";
    /// <summary>Producer/resource identities copied from ordinary RenderShaderDefinition.Samples.
    /// Separate lighting/Cube/Shadow bindings and direct package wiring are not inferred here.</summary>
    public RenderAuthoredResourceInspection[] Bindings { get; init; } = [];
    /// <summary>Pure declaration costs, separate from execution timings. Null for older/manual snapshots.</summary>
    public ShaderNativeBudgetInspection? NativeExpressions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShaderGlslControlInspection? GlslControl { get; init; }
    internal static RenderAuthoredShaderInspection Copy(RenderAuthoredShaderInspection shader)
        => shader with { Bindings = [.. shader.Bindings],
            NativeExpressions = shader.NativeExpressions is {} native ? native with { Functions = [.. native.Functions] } : null,
            GlslControl = shader.GlslControl is { } control ? control with
            { EagerSites = [.. control.EagerSites], LegacyDerivativeSites = [.. control.LegacyDerivativeSites] } : null,
            Components = shader.Components.Select(c => c with {
            Inputs = [.. c.Inputs], Outputs = [.. c.Outputs], ResourcePorts = [.. c.ResourcePorts],
            Structure = c.Structure with { Resources = [.. c.Structure.Resources], NativeFunctions = [.. c.Structure.NativeFunctions],
                OutputNodeIds = [.. c.Structure.OutputNodeIds], Stages = [.. c.Structure.Stages] } }).ToArray() };
}
public sealed record RenderAuthoredResourceInspection(string BindingName, string Kind, string ResourceId,
    TextureFilter Filter, TextureAddress Address);
