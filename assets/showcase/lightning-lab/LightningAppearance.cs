using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.Lightning;

public static class LightningAppearance
{
    public const string GainUniform = "lightningGain";
    public static RenderShaderDefinition Emissive(string entry, Vector3 radiance, bool soft = false)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        var gain = b.Uniform(GainUniform, 0f);
        var uv = g.Input<ShaderFloat2>("uv");
        g.EnsureNative(new("lightningCrossSection", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2)], soft ? "pow(saturate(1.0-abs(uv.y*2.0-1.0)),1.7)" : "smoothstep(0.0,0.18,min(uv.y,1.0-uv.y))",
            [ShaderStage.Fragment], ["float32"]) { Source = new ShaderSourceSpan("<LightningAppearance>") { Symbol = "lightningCrossSection" } });
        var coverage = g.Call<ShaderFloat>("lightningCrossSection", new("<LightningAppearance>"), ShaderValue.From(uv));
        var emission = g.Scale(g.Constant(radiance, ShaderSemantic.LinearColor), g.Multiply(gain.Expression, coverage));
        var surface = new ShaderMaterialSurface(g.Constant(new Vector4(0, 0, 0, 1), ShaderSemantic.LinearColor),
            g.Constant(0f), g.Constant(1f), emission, g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)) {
            LightingRadiance = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return b.BuildSurface(entry, surface);
    }
    public static MaterialProgramBinding Binding(RenderShaderDefinition definition, string program, float gain)
        => definition.MaterialBinding(program).WithUniforms(new Dictionary<string, float[]> { [GainUniform] = [gain] });

    public static RenderLighting Lighting(float time)
    {
        float pulse = LightningGeometry.Evaluate(time).Illumination;
        return new([RenderLight.Directional("night", new(-2, 5, 3), new(.25f, .32f, .55f), .35f),
            RenderLight.Directional("sky-flash", new(.1f, 4, -.3f), new(.60f, .72f, 1), pulse * 5),
            RenderLight.Point("strike", new(0, .65f, 0), new(.32f, .52f, 1), pulse * 12, 3.5f)]);
    }
    public static RenderShaderDefinition Opaque()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        b.SetLighting(Lighting(0));
        surface = surface with { LightingRadiance = g.Add(MaterialLighting.Direct(g, surface),
            g.Scale(g.Rgb(surface.BaseColor), g.Constant(.08f))) };
        return b.BuildSurface("lightningOpaque", surface);
    }
}
