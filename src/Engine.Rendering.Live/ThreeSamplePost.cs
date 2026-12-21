using Engine.Rendering.Vulkan;
using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

public abstract partial class ThreePostModule<TScene> where TScene : THREE.IScene
{
    // Retain the cooked identity fallback for an adjacent ordinary RenderPass
    // and existing packages. Active sampling uses the Vulkan blend pipeline.
    private static RenderColor CookSamples(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker)
    {
        var graph = new ShaderGraphBuilder();
        var input = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var sum = graph.Input<ShaderFloat4>("auxColor", ShaderSemantic.LinearColor);
        var factors = graph.Uniform<ShaderFloat2>("factors");
        var clear = graph.Uniform<ShaderFloat4>("clearValue", ShaderSemantic.LinearColor);
        var result = graph.Add(graph.Add(graph.Scale(input, graph.Component(factors, 0)),
            graph.Scale(sum, graph.Component(factors, 1))), clear);
        var shader = graph.Build(ThreeSampleFrame.Entry, result);
        return colors.Shader(ThreeSampleFrame.PassId, colors.SceneColor,
            cooker.Cook(shader, RenderShaderKind.Color).Package, new Dictionary<string, float[]>
            {
                ["factors"] = [1, 0], ["clearValue"] = [0, 0, 0, 0]
            }, colors.SceneColor);
    }
}
