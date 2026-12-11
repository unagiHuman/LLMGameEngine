namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal static bool SamplesImageImplicitly(ShaderProgram program, string name)
        => program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleImageImplicit && node.Name == name);

    /// <summary>Image samplers used by the implicit image operations in the material program.</summary>
    internal static (string Name, int Binding)[] ImageSamplers(ShaderProgram program, ShaderProgram vertex, bool projectedMip = false)
    {
        var names = program.NodeData.ToArray().Where(node => node.Operation is ShaderOperation.SampleImageImplicit or ShaderOperation.ThreeDepthCompare)
            .Select(node => node.Name!).ToHashSet(StringComparer.Ordinal);
        var textures = TextureResources(program);
        if (program.UsesThreeGpuMath) names.UnionWith(textures.Where(texture => texture.Kind == "texture2D").Select(texture => texture.Name));
        if (projectedMip) names.UnionWith(ProjectedMipSamples(program).Select(node => node.Name!));
        if (names.Count == 0) return [];
        int start = UsesDeviceAbi(program) ? FieldBinding(program, FieldResources(program, vertex).Length) : 16;
        return textures.Select((texture, index) => (texture.Name, Binding: start + index))
            .Where(sampler => names.Contains(sampler.Name)).ToArray();
    }

    private static string ImageHelper(string name, string image, string metadata, int binding, bool implicitRead, bool gradientRead)
    {
        string sampler = "_engineMaterialImageSampler_" + name;
        string body = $$"""
            float4 metadata = {{metadata}};
            if (metadata.x == 1) return _engineSample_{{name}}(uv, 0);
            if (!_engineSurfaceFinite(uv) || !_engineSurfaceFinite(dx) || !_engineSurfaceFinite(dy))
            {
                _engineSurfaceInvalid = true;
                return float4(0);
            }
            float4 value;
            if (metadata.w > 1)
                value = {{image}}.SampleGrad({{sampler}}, uv, dx, dy);
            else
            {
                uint w, h, mips;
                {{image}}.GetDimensions(0, w, h, mips);
                dx *= float2(w, h);
                dy *= float2(w, h);
                float lod = 0.5 * log2(max(1.0, max(dot(dx, dx), dot(dy, dy))));
                if (!_engineSurfaceFinite(lod))
                {
                    _engineSurfaceInvalid = true;
                    return float4(0);
                }
                value = _engineSample_{{name}}(uv, min(lod, metadata.x - 1));
            }
            if (!_engineSurfaceFinite(value)) _engineSurfaceInvalid = true;
            return value;
        """;
        var source = $$"""
        [[vk::binding({{binding}},2)]] SamplerState {{sampler}};

        """;
        if (implicitRead) source += $$"""
        float4 _engineSampleImage_{{name}}(float2 uv)
        {
            float2 dx = ddx(uv), dy = ddy(uv);
        {{body}}
        }
        """;
        if (gradientRead) source += (implicitRead ? "\n" : "") + $$"""
        float4 _engineSampleImage_{{name}}(float2 uv, float2 dx, float2 dy)
        {
        {{body}}
        }
        """;
        return source;
    }

}
