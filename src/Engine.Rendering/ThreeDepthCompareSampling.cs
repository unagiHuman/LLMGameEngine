namespace Engine.Rendering;

internal static class ThreeDepthCompareSampling
{
    internal static bool Uses(ShaderProgram program, string name)
        => program.ThreeComparisonDepthNames?.Contains(name) == true;

    internal static string Function(string name) => "_engineCompareDepth_" + name;

    internal static string Source(string name, string image, string sampler, string binding)
        => $"[[vk::binding({binding})]] SamplerComparisonState {sampler};\n" +
           $"float {Function(name)}(float2 uv, float reference){{return {image}.SampleCmpLevelZero({sampler}, uv, reference);}}\n";
}
