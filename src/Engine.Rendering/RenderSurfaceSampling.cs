namespace Engine.Rendering;

/// <summary>Current Forward surface values. Normal is the final unit world normal; roughness is the authored [0,1] value before the lighting floor.</summary>
public static class RenderSurfaceSampling
{
    public const string NormalKind = "normal2D";
    public const string RoughnessKind = "roughness2D";
    public const string NormalBufferKind = "normalBuffer";
    public const string RoughnessBufferKind = "roughnessBuffer";
    public const string SurfaceUvBufferKind = "surfaceUvBuffer";
    public const string ResourceId = "surface-data";
    public const string BufferResourceId = "deferred-guide-buffer";
    public static bool IsBufferResource(string kind) => kind is NormalBufferKind or RoughnessBufferKind or SurfaceUvBufferKind or RenderLayerSampling.DepthBufferKind;
    public static bool IsSurfaceResource(string kind) => kind is NormalKind or RoughnessKind || IsBufferResource(kind);
    public static bool RequiresBuffer(ShaderProgram program) => program.Resources.Any(r => IsBufferResource(r.Kind));
    public static bool RequiresImage(ShaderProgram program) => program.Resources.Any(r => r.Kind is NormalKind or RoughnessKind);
    public static bool IsStorageSample(string kind) => kind is "colorBuffer" or "storageBuffer" || IsBufferResource(kind);
    public static bool RequiresSurface(ShaderProgram program)
    { ArgumentNullException.ThrowIfNull(program); return program.Resources.Any(r => IsSurfaceResource(r.Kind)); }
}
