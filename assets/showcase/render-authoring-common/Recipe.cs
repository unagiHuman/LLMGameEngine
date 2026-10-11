using Engine.Rendering;

namespace Showcase.CommonRendering;

/// <summary>This recipe references only Engine.Rendering. It does not load Vulkan or invoke Slang.</summary>
public static class Recipe
{
    public static RenderAuthoringPlan Build()
    {
        var shader = new ShaderGraphBuilder();
        var color = shader.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var gain = shader.Uniform<ShaderFloat>("gain");
        var program = shader.Build("commonGain", shader.Scale(color, gain));
        var builder = new RenderAuthoringBuilder();
        var adjusted = builder.Shader("gain", builder.SceneColor, program,
            new Dictionary<string, float[]> { ["gain"] = [.8f] });
        return builder.Build(builder.ToneMap("tone", adjusted));
    }
}
