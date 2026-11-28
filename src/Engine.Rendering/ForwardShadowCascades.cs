namespace Engine.Rendering;

internal sealed record ForwardExplicitShadowCascades(RenderDirectionalShadow Projection, float[]? NormalBiases);

internal sealed record ForwardShadowCascades(float[] FarDepths, int MapSize, float NearDepth, float BlendFraction,
    float CasterDepthPadding, float DepthBias, int PcfRadius, RenderShadowFilter Filter)
{
    internal RenderDirectionalShadow Fit(RenderLight light, ForwardCamera camera)
        => RenderShadowCascadeFitting.Fit("forward-sun", "main", light, camera, NearDepth, FarDepths,
            Enumerable.Repeat(MapSize, FarDepths.Length).ToArray(), CasterDepthPadding, BlendFraction, DepthBias, PcfRadius)
            .WithFilter(Filter);
}
