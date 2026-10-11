using System.Numerics;
using Engine.Rendering;

namespace Showcase.CommonRendering;

/// <summary>Uncooked numerical state and generated geometry; only Engine.Rendering is required.</summary>
public static class ResourceRecipe
{
    public static RenderAuthoringPlan Build(bool invalidGeometry = false)
    {
        var b = new RenderAuthoringBuilder();
        var history = b.NumericHistory("counter", new RenderAuthoringBufferExtent(8, 1));
        var counter = b.StorageBuffer("counter", new(8, 1));
        var g = new ShaderGraphBuilder();
        var previous = g.Sample(g.StorageBuffer("previous"), g.Input<ShaderFloat2>("uv"), g.Constant(0f));
        var value = g.Add(previous, g.Uniform<ShaderFloat4>("step"));
        value = g.Add(value, g.Scale(g.Constant(Vector4.One), g.Multiply(g.Uniform<ShaderFloat>("time"), g.Constant(0f))));
        b.Compute("counter", g.Build("commonCounter", value), counter,
            uniforms: new Dictionary<string, float[]> { ["step"] = [1, 1, 1, 1], ["time"] = [0] },
            samples: new Dictionary<string, RenderAuthoringSample> { ["previous"] = RenderAuthoringSample.NumericHistory(history) });
        b.NumericHistoryInput("counter", "step"); b.HistoryClock("counter", "time");
        b.StoreHistory(history, counter);

        var source = b.StorageBuffer("vertex-source", new(8, 1));
        var vertices = b.StorageBuffer("vertices", new(8, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        var geometry = new ShaderGraphBuilder();
        geometry.RegisterNative(new("quadElement", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("state", ShaderValueType.Float4)],
            "frac(uv.x*4.0)<0.5 ? float4((uv.x>=0.25&&uv.x<0.75)?0.5:-0.5,uv.x>=0.5?0.5:-0.5,state.x*0.01,0) : float4(0,1,(uv.x>=0.25&&uv.x<0.75)?1:0,uv.x>=0.5?1:0)",
            [ShaderStage.Compute], ["compute", "float32"]));
        var uv = geometry.Input<ShaderFloat2>("uv");
        var state = geometry.Sample(geometry.StorageBuffer("state"), uv, geometry.Constant(0f));
        var element = geometry.Call<ShaderFloat4>("quadElement", null, ShaderValue.From(uv), ShaderValue.From(state));
        if (invalidGeometry) element = geometry.Divide(element, geometry.Constant(Vector4.Zero));
        b.Compute("vertices", geometry.Build("commonQuad", element), source,
            samples: new Dictionary<string, RenderAuthoringSample> { ["state"] = RenderAuthoringSample.Buffer(counter, TextureFilter.Nearest) });
        b.Copy("vertex-copy", source, vertices);
        b.GeometryVertices("plane", vertices, new(new(-.5f, -.5f, -.2f), new(.5f, .5f, .2f)));

        var trail = b.History("trail", initial: new(.1f, .2f, .3f, .4f));
        b.HistoryResetScope(trail, RenderAuthoringHistoryResetScope.View);
        var blend = new ShaderGraphBuilder();
        var old = blend.Sample(blend.ColorBuffer("previous"), blend.Input<ShaderFloat2>("uv"), blend.Constant(0f));
        var color = blend.Lerp(blend.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), old, blend.Constant(.5f));
        var result = b.Shader("blend", b.SceneColor, blend.Build("commonTrail", color),
            samples: new Dictionary<string, RenderAuthoringSample> { ["previous"] = RenderAuthoringSample.History(trail, TextureFilter.Nearest) });
        b.StoreHistory(trail, result);
        return b.Build(b.ToneMap("tone", result));
    }
}
