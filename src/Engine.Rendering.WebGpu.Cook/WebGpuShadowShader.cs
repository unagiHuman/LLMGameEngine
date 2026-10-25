using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Depth-only opaque caster raster and suffix-only shared Shadow array lowering.</summary>
public static class WebGpuShadowShader
{
    public const string RasterAbi = "engine-webgpu-shadow-raster-v1", ArrayAbi = "engine-webgpu-shadow-array-v1";
    public const string VertexEntry = "commonShadowMain", FragmentEntry = "shadowDepthMain";
    public const string RasterSource = """
struct _engineShadowProjection { float4 rows[4]; };
[[vk::binding(0,0)]] ConstantBuffer<_engineShadowProjection> shadowProjection;
struct _engineShadowVertex {
    [[vk::location(0)]] float3 position:POSITION;
    [[vk::location(3)]] float4 m0:TEXCOORD1;
    [[vk::location(4)]] float4 m1:TEXCOORD2;
    [[vk::location(5)]] float4 m2:TEXCOORD3;
    [[vk::location(6)]] float4 m3:TEXCOORD4;
};
[shader("vertex")]
float4 commonShadowMain(_engineShadowVertex i):SV_Position {
    float4 world=i.position.x*i.m0+i.position.y*i.m1+i.position.z*i.m2+i.m3;
    float4 clip=world.x*shadowProjection.rows[0]+world.y*shadowProjection.rows[1]+world.z*shadowProjection.rows[2]+world.w*shadowProjection.rows[3];
    clip.y=-clip.y;return clip;
}
[shader("fragment")]
float shadowDepthMain(float4 position:SV_Position):SV_Target0 { return position.z; }
""";

    internal static string LowerGenericSuffix(string suffix, WebGpuRenderResourceLayout layout,bool receiverPlane=false)
    {
        if (!layout.HasShadow) return suffix;
        int slot = Array.FindIndex(layout.Samples, s => RenderShadowSampling.IsShadow(s.Kind));
        string root = "sampleResource" + slot;
        string declaration = "Texture2D<float> " + root + ";";
        if (suffix.Split(declaration, StringSplitOptions.None).Length != 2) throw Fail("The first Shadow texture declaration is not unique.");
        suffix = suffix.Replace(declaration, "Texture2DArray<float> " + root + ";", StringComparison.Ordinal);
        int extra = 5 + layout.Samples.Length + (layout.MotionTableBinding is null ? 0 : 1);
        for (int i = 0; i < (layout.HasShadowCascades ? 4 : 1); i++)
        {
            string resource = i == 0 ? root : "sampleResource" + (extra + i - 1);
            if (i > 0)
            {
                string line = "[[vk::binding(" + (extra + i - 1) + ",0)]] Texture2D<float> " + resource + ";";
                if (suffix.Split(line, StringSplitOptions.None).Length != 2) throw Fail("The legacy Cascade texture declaration is not unique.");
                suffix = suffix.Replace(line, "", StringComparison.Ordinal);
            }
            string load = resource + ".Load(int3(texel,0))";
            if (suffix.Split(load, StringSplitOptions.None).Length != (receiverPlane?3:2)) throw Fail("The shared Shadow Load count must match the declared sampling overloads.");
            string layer = layout.HasShadowCascades ? "min(" + i + ",int(uniformValues[" + (layout.ShadowUniformOffset + 92) + "])-1)" : "0";
            suffix = suffix.Replace(load, root + ".Load(int4(texel," + layer + ",0))", StringComparison.Ordinal);
        }
        return suffix;
    }
    internal static string LowerGBuffer(string wrapped, ShaderBuildResult generated, ShaderProgram program)
    {
        if (!RenderShadowSampling.RequiresShadow(program)) return wrapped;
        string prefix = generated.GeneratedSource + Environment.NewLine;
        if (!wrapped.StartsWith(prefix, StringComparison.Ordinal)) throw Fail("The shared lighting authoring prefix is not byte-exact.");
        return prefix + LowerMaterial(wrapped[prefix.Length..], program);
    }
    internal static string LowerMaterial(string suffix, ShaderProgram program)
    {
        if (!RenderShadowSampling.RequiresShadow(program)) return suffix;
        bool cascade = RenderShadowSampling.RequiresCascades(program);
        for (int i = 0; i < (cascade ? 4 : 1); i++)
        {
            string resource = "_engineMaterialShadowMap" + (cascade ? i.ToString() : "");
            string declaration = "[[vk::binding(" + (8 + i) + ",2)]] Texture2D<float> " + resource + ";";
            if (suffix.Split(declaration, StringSplitOptions.None).Length != 2) throw Fail("The shared lighting Shadow declaration is not unique.");
            suffix = suffix.Replace(declaration, i == 0 ? "[[vk::binding(8,2)]] Texture2DArray<float> _engineWebGpuShadowArray;" : "", StringComparison.Ordinal);
            string load = resource + ".Load(int3(texel,0))";
            if (suffix.Split(load, StringSplitOptions.None).Length != (RenderShadowSampling.RequiresReceiverPlane(program)?3:2)) throw Fail("The shared lighting Shadow Load count must match the declared sampling overloads.");
            string layer = cascade ? "min(" + i + ",int(_engineMaterialShadowParameters.values[23].x)-1)" : "0";
            suffix = suffix.Replace(load, "_engineWebGpuShadowArray.Load(int4(texel," + layer + ",0))", StringComparison.Ordinal);
        }
        return suffix;
    }
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_SHADOW_ARRAY_ABI", message);
}
