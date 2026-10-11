namespace Engine.Rendering.PipelineProbe;

internal static class ShowcaseProgram
{
    private static int Main(string[] args)
        => args is ["free-camera-check"] ? ShowcaseFreeCameraChecks.Run()
            : GraphicsShowcase.Run(args.Length > 0 && args[0] == "graphics-showcase" ? args[1..] : args);
}
