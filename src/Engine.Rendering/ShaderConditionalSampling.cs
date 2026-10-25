namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    /// <summary>Execute this fetch only when enabled. Upstream expressions still execute; this is not a lazy subgraph.</summary>
    public ShaderExpr<ShaderFloat4> SampleWhen(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat> lod,ShaderExpr<ShaderBool> enabled,ShaderExpr<ShaderFloat4> fallback,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);
        if(binding.Type!=ShaderValueType.Float4||binding.Kind==RenderMotionSampling.Kind)
            throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleWhen supports ordinary float4 resources; use SampleDepthWhen for depth.");
        return Append<ShaderFloat4>(ShaderOperation.Sample2DWhen,binding.Semantic,
            [Own(uv).Id,Own(lod).Id,Own(enabled).Id,Own(fallback).Id],[],binding.Name,source??new("<SampleWhen>"));
    }
    /// <summary>Conditional nearest Depth fetch. False returns the explicit fallback, normally background depth one.</summary>
    public ShaderExpr<ShaderFloat> SampleDepthWhen(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderBool> enabled,ShaderExpr<ShaderFloat> fallback,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);
        if(binding.Kind is not ("depth2D" or RenderIdentitySampling.Kind or RenderLayerSampling.DepthBufferKind))throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleDepthWhen requires depth2D, identityDepth2D or layerDepthBuffer.");
        return Append<ShaderFloat>(ShaderOperation.Sample2DWhen,ShaderSemantic.None,
            [Own(uv).Id,Constant(0f).NodeId,Own(enabled).Id,Own(fallback).Id],[],binding.Name,source??new("<SampleDepthWhen>"));
    }
    /// <summary>Conditional typed surface fetch with explicit same-type fallback and constant zero LOD.</summary>
    public ShaderExpr<ShaderFloat3> SampleNormalWhen(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderBool> enabled,ShaderExpr<ShaderFloat3> fallback,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);if(binding.Kind!=RenderSurfaceSampling.NormalBufferKind)throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleNormalWhen requires normalBuffer.");
        return Append<ShaderFloat3>(ShaderOperation.Sample2DWhen,ShaderSemantic.WorldNormal,[Own(uv).Id,Constant(0f).NodeId,Own(enabled).Id,Own(fallback).Id],[],binding.Name,source??new("<SampleNormalWhen>"));
    }
    public ShaderExpr<ShaderFloat> SampleRoughnessWhen(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderBool> enabled,ShaderExpr<ShaderFloat> fallback,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);if(binding.Kind!=RenderSurfaceSampling.RoughnessBufferKind)throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleRoughnessWhen requires roughnessBuffer.");
        return Append<ShaderFloat>(ShaderOperation.Sample2DWhen,ShaderSemantic.None,[Own(uv).Id,Constant(0f).NodeId,Own(enabled).Id,Own(fallback).Id],[],binding.Name,source??new("<SampleRoughnessWhen>"));
    }
    public ShaderExpr<ShaderFloat2> SampleSurfaceUvWhen(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderBool> enabled,ShaderExpr<ShaderFloat2> fallback,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);if(binding.Kind!=RenderSurfaceSampling.SurfaceUvBufferKind)throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleSurfaceUvWhen requires surfaceUvBuffer.");
        return Append<ShaderFloat2>(ShaderOperation.Sample2DWhen,ShaderSemantic.None,[Own(uv).Id,Constant(0f).NodeId,Own(enabled).Id,Own(fallback).Id],[],binding.Name,source??new("<SampleSurfaceUvWhen>"));
    }
}
