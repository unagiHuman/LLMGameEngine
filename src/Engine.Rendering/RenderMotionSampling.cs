using System.Numerics;

namespace Engine.Rendering;

/// <summary>Rigid current-surface reprojection into the previous completed render frame. Validity excludes disocclusion testing.</summary>
public static class RenderMotionSampling
{
    public const string Kind="motion2D";
    public const string ResourceId="objectId";
    public const string TableResourceId="temporal-motion-table";
    // New skeleton TAA packages opt in without changing the generated source of saved packages.
    internal const string BudgetedTaaResource = "taaBudgetedMotion";
    internal const string ForwardTaaEntry = "forwardTaaResolve";
    public static bool RequiresMotion(ShaderProgram program)=>program.Resources.Any(r=>r.Kind==Kind);
    public static bool RequiresSurfaceIdentity(ShaderProgram program)=>program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.SampleSurfaceIdentity);
}
public sealed record ShaderMotionSample(ShaderExpr<ShaderFloat2> PreviousUv,ShaderExpr<ShaderFloat> PreviousDeviceDepth,
    ShaderExpr<ShaderBool> Valid,ShaderExpr<ShaderFloat2> Delta);
public static class RenderMotionShader
{
    /// <summary>Current visible ObjectId as exact low/high 16-bit values, zero, validity. Independent of previous-frame reprojection validity.</summary>
    public static ShaderExpr<ShaderFloat4> SurfaceIdentity(ShaderGraphBuilder graph,ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv)
    {ArgumentNullException.ThrowIfNull(graph);return graph.SampleSurfaceIdentity(resource,uv);}
    public static ShaderMotionSample Sample(ShaderGraphBuilder graph,ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(graph);var value=graph.SampleMotion(resource,uv);
        graph.EnsureNative(new("motionPreviousUv",ShaderValueType.Float2,ShaderSemantic.None,[new("value",ShaderValueType.Float4,ShaderSemantic.None)],"value.xy",[ShaderStage.Compute],[]));
        graph.EnsureNative(new("motionPreviousDepth",ShaderValueType.Float,ShaderSemantic.None,[new("value",ShaderValueType.Float4,ShaderSemantic.None)],"value.z",[ShaderStage.Compute],[]));
        graph.EnsureNative(new("motionValid",ShaderValueType.Bool,ShaderSemantic.None,[new("value",ShaderValueType.Float4,ShaderSemantic.None)],"value.w>0.5",[ShaderStage.Compute],[]));
        var previous=graph.Call<ShaderFloat2>("motionPreviousUv",null,ShaderValue.From(value));
        return new(previous,graph.Call<ShaderFloat>("motionPreviousDepth",null,ShaderValue.From(value)),graph.Call<ShaderBool>("motionValid",null,ShaderValue.From(value)),graph.Subtract(previous,RenderViewShader.TexelUv(graph,uv)));
    }
}
public sealed partial class ShaderGraphBuilder
{
    public ShaderSampled2D Motion2D(string name)=>Resource(name,RenderMotionSampling.Kind,ShaderValueType.Float4,ShaderSemantic.None);
    public ShaderExpr<ShaderFloat4> SampleMotion(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,ShaderSourceSpan? source=null)
    {
        if(Own(resource).Kind!=RenderMotionSampling.Kind)throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleMotion requires a motion2D resource.");
        return Sample(resource,uv,Constant(0f),source);
    }
    /// <summary>Current visible uint ObjectId split into exact low/high 16-bit Float4 / None components, zero, validity. Nearest LOD zero; background and out-of-view return zero.</summary>
    public ShaderExpr<ShaderFloat4> SampleSurfaceIdentity(ShaderSampled2D resource,ShaderExpr<ShaderFloat2> uv,ShaderSourceSpan? source=null)
    {
        if(Own(resource).Kind is not (RenderMotionSampling.Kind or RenderIdentitySampling.Kind))throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE","SampleSurfaceIdentity requires motion2D or identityDepth2D.");
        var coordinate=Own(uv);
        if(coordinate.Semantic!=ShaderSemantic.None)throw ShaderErrors.Fail("SHADER_SEMANTIC_MISMATCH","Surface identity coordinates require normalized UV with None semantic.",coordinate);
        return Append<ShaderFloat4>(ShaderOperation.SampleSurfaceIdentity,ShaderSemantic.None,[coordinate.Id],[],resource.Name,source??new("<ShaderGraphBuilder.SampleSurfaceIdentity>",Symbol:resource.Name));
    }
}
/// <summary>Pixel offsets in Vulkan's normalized image coordinates. Apply to a fresh unjittered camera each frame.</summary>
public static class CameraJitter
{
    public static Vector2 Halton8(long renderFrameIndex)
    {
        if(renderFrameIndex<0)throw new RenderContractException("CAMERA_JITTER_FRAME");
        int i=(int)(renderFrameIndex%8)+1;
        static float Radical(int n,int b){float value=0,f=1f/b;while(n>0){value+=(n%b)*f;n/=b;f/=b;}return value;}
        return new(Radical(i,2)-.5f,Radical(i,3)-.5f);
    }
    public static ForwardCamera ApplyPixels(ForwardCamera camera,Vector2 jitterPixels,int width,int height)
    {
        ArgumentNullException.ThrowIfNull(camera);camera.Validate();
        if(width is <1 or >4096||height is <1 or >4096||!float.IsFinite(jitterPixels.X)||!float.IsFinite(jitterPixels.Y)||MathF.Abs(jitterPixels.X)>1||MathF.Abs(jitterPixels.Y)>1||camera.JitterPixels!=Vector2.Zero)throw new RenderContractException("CAMERA_JITTER_INPUT");
        var shift=Matrix4x4.Identity;shift.M41=2*jitterPixels.X/width;shift.M42=2*jitterPixels.Y/height;
        var result=camera with{ViewProjection=camera.ViewProjection*shift,JitterPixels=jitterPixels};result.Validate();return result;
    }
}
