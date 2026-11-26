namespace Engine.Rendering;

internal sealed record ShaderPhysicalSurface(ShaderExpr<ShaderFloat4> CoatAnisotropy,
    ShaderExpr<ShaderFloat3> CoatNormal, ShaderExpr<ShaderFloat4> Film, ShaderExpr<ShaderFloat4> Specular,
    ShaderExpr<ShaderFloat> Ior, ShaderExpr<ShaderFloat4> Sheen);

/// <summary>Node IDs for the optional lit GLSL physical material outputs.</summary>
public sealed record ShaderPhysicalSurfaceOutputs(int CoatAnisotropy, int CoatNormal, int Film,
    int Specular, int Ior, int Sheen)
{
    internal const int Schema = 56;
}

/// <summary>CPU reference values for the opt-in lit GLSL physical surface.</summary>
public sealed record MaterialPhysicalSurfaceValue(float Clearcoat, float ClearcoatRoughness,
    System.Numerics.Vector3 ClearcoatNormal, float Anisotropy, float AnisotropyRotation,
    float Iridescence, float IridescenceIor, float IridescenceThickness,
    float Ior, System.Numerics.Vector3 SpecularColor, float SpecularIntensity,
    System.Numerics.Vector3 SheenColor, float SheenRoughness);
