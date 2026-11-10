using Engine.Rendering;
using Engine.Rendering.Vulkan;

public static class ProfileTonemapExample
{
    // Pass this method to RenderAuthoringJob.Build with a supported profile and device facts.
    public static RenderColor Compose(RenderAuthoringComposer composer)
    {
        composer.SetToneMap(ToneMapOperator.AcesFilmic, 1.0f);
        return composer.Forward("geometry", "world", "main").Color;
    }
}
