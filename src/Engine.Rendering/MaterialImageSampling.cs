namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal static bool SamplesImageImplicitly(ShaderProgram program, string name)
        => program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleImageImplicit && node.Name == name);

    /// <summary>Image samplers used by the implicit image operations in the material program.</summary>
    internal static (string Name, int Binding)[] ImageSamplers(ShaderProgram program, ShaderProgram vertex, bool projectedMip = false)
    {
        var names = program.NodeData.ToArray().Where(node => node.Operation == ShaderOperation.SampleImageImplicit)
            .Select(node => node.Name!).ToHashSet(StringComparer.Ordinal);
        if (projectedMip) names.UnionWith(ProjectedMipSamples(program).Select(node => node.Name!));
        if (names.Count == 0) return [];
        var textures = TextureResources(program);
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

    private static void ValidateImplicitImageCoverage(ShaderProgram program, IReadOnlyDictionary<string, Texture2DAsset> images)
    {
        if (!program.UsesImplicitImageSampling || !IsGlslDiscard(program) || program.SurfaceOutputs is not { } surface)
            return;
        var nodes = program.NodeData;
        HashSet<int> visited = [];
        Stack<int> pending = new();
        var color = nodes[surface.BaseColor];
        if (color.Operation != ShaderOperation.Compose || color.Arguments.Length != 2)
            throw DiscardShadowError("coverage", "missing cutout output", ShadowInputSource(program, "coverage"));
        pending.Push(color.Arguments[1]);
        while (pending.TryPop(out int id))
        {
            if (!visited.Add(id)) continue;
            var node = nodes[id];
            if (node.Operation == ShaderOperation.SampleImageImplicit && images[node.Name!].GenerateMips)
                throw DiscardShadowError(node.Name!, "implicit texture LOD", node.Source);
            foreach (int argument in node.Arguments) pending.Push(argument);
        }
    }
}
