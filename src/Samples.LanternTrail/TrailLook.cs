using System.Numerics;
using Engine.Rendering;

namespace Samples.LanternTrail;

public sealed record TrailLook(string Id, Vector3 Sun, Vector3 LightColor, float Intensity, float Ambient,
    Vector4 Floor, Vector4 Stone, Vector4 Tint)
{
    public static TrailLook Day { get; } = new("day-v1", new(-5, 9, -5), new(1, .86f, .65f), 2.4f, .20f,
        new(.18f, .35f, .32f, 1), new(.46f, .57f, .48f, 1), new(1.06f, 1.02f, .95f, 1));
    public static TrailLook Night { get; } = new("night-v1", new(5, 7, 1), new(.45f, .65f, 1), .95f, .055f,
        new(.045f, .12f, .18f, 1), new(.18f, .29f, .40f, 1), new(.78f, .95f, 1.15f, 1));
    public static RenderFeatureInput<TrailLook> Input { get; } = new("look", "Lighting, palette and custom linear-color tint");

    // Plain game-side C#, with a common plan as the result. No Vulkan type or engine patch is needed.
    public static RenderAuthoringPlan BuildPlan(RenderFeatureBindings inputs)
    {
        var look = inputs.Get(Input);
        if (look.Id is not { Length: > 0 and <= 80 }) throw new RenderContractException("TRAIL_LOOK_ID");
        var b = new RenderAuthoringBuilder();
        b.MaterialProgram("lanternGlow", Glow());
        var shader = new ShaderGraphBuilder();
        var color = shader.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var tinted = shader.Multiply(color, shader.Uniform<ShaderFloat4>("tint"));
        var program = shader.Build("trailTint", tinted);
        var output = b.Shader("look", b.SceneColor, program,
            new Dictionary<string, float[]> { ["tint"] = [look.Tint.X, look.Tint.Y, look.Tint.Z, 1] });
        return b.Build(b.Fxaa("antialias", b.ToneMap("tone", b.Bloom("bloom", output))));
    }
    public static ShaderProgram Glow()
    {
        var b = new ShaderGraphBuilder();
        var color = b.Multiply(b.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor), b.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor));
        return b.BuildSurface("trailLantern", new ShaderMaterialSurface(color, b.Uniform<ShaderFloat>("metallic"),
            b.Uniform<ShaderFloat>("roughness"), b.Scale(b.Rgb(color), b.Constant(2.2f)),
            b.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)));
    }
    // Explicit author-selected Web fallback, shared by the host's catalog export.
    public static RenderAuthoringPlan BuildPortablePlan(TrailLook look)
    {
        var b = new RenderAuthoringBuilder(); b.MaterialProgram("lanternGlow", Glow());
        var shader = new ShaderGraphBuilder(); var color = shader.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var program = shader.Build("trailTint", shader.Multiply(color, shader.Uniform<ShaderFloat4>("tint")));
        var tint = b.Shader("look", b.SceneColor, program, new Dictionary<string,float[]> { ["tint"]=[look.Tint.X,look.Tint.Y,look.Tint.Z,1] });
        return b.Build(b.ToneMap("tone",tint));
    }
}
