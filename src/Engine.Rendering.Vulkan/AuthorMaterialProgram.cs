using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A cooked GLSL material program and its optional additional scene material IDs and initial author uniforms.</summary>
public sealed record AuthorMaterialProgram(string Id, MaterialShaderPackage Package,
    IReadOnlyList<string>? MaterialIds = null, IReadOnlyDictionary<string, float[]>? InitialUniforms = null);
