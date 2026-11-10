using Engine.Rendering;

public static class TonemapExample
{
    public static RenderAuthoringPlan Build()
    {
        var b = new RenderAuthoringBuilder();
        return b.Build(b.ToneMap("display", b.SceneColor, ToneMapOperator.AcesFilmic));
    }
}
