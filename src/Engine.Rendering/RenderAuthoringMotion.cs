namespace Engine.Rendering;

public sealed partial class RenderAuthoringSample
{
    /// <summary>Current visible identity and rigid reprojection into the last successfully completed frame.
    /// The renderer owns the previous camera/pose baseline. Sampling is nearest/clamp, LOD zero.</summary>
    public static RenderAuthoringSample Motion() => new(null, RenderMotionSampling.Kind,
        RenderMotionSampling.ResourceId, ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
}

public sealed partial class RenderAuthoringPlan
{
    /// <summary>Includes previous-camera operations because they explicitly declare a Motion context.</summary>
    public bool UsesMotion => passes.Any(p => p.Program is { } program && RenderMotionSampling.RequiresMotion(program));
}
