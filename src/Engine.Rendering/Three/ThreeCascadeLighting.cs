namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal const string ThreeCascadeGroup = "threeCascadeGroup";

    private static ShaderParameter? CascadeParameter(ShaderProgram fragment) =>
        HasOutputFog(fragment) ? fragment.Parameters.FirstOrDefault(p => p.Kind == "uniform" &&
            p.Name == ThreeCascadeGroup && p.Type == ShaderValueType.Float) : null;

    // Both the classic material response and the standard/physical response have
    // the same light attenuation hook. Preserve the original wrappers for all
    // previously saved programs, including materials not opted into this sun.
    private static string ThreeCascadeLights(string source, bool shadows, bool softSpot, bool rectangular)
    {
        const string attenuation = "float attenuation = 1;";
        const string visibility = "if (shadow != 0) attenuation *= forwardLocalShadow(shadow, source.xyz, world, normal, receiverPlane, uint(source.w));";
        if (!source.Contains(attenuation, StringComparison.Ordinal) || shadows && !source.Contains(visibility, StringComparison.Ordinal))
            throw new RenderContractException("THREE_CSM_LIGHT_SOURCE", "Expected the Forward direct-light loop. Rebuild the lit material with matching Cook tools.");
        source = source.Replace(attenuation, CascadeSelection, StringComparison.Ordinal)
            .Replace(visibility, """
                if (shadow != 0 && cascadeShadow > 0)
                {
                    float visibility = selectedSun
                        ? _engineSunPcf(shadow, world, _engineSunNormal, orientation.w < 0)
                        : forwardLocalShadow(shadow, source.xyz, world, normal, receiverPlane, uint(source.w));
                    attenuation *= lerp(1.0, visibility, cascadeShadow);
                }
                """, StringComparison.Ordinal);
        if (!shadows) return source;
        const string function = "float forwardLocalShadow(uint index,";
        int insert = source.IndexOf(function, StringComparison.Ordinal);
        if (insert < 0) throw new RenderContractException("THREE_CSM_LIGHT_SOURCE", "Expected the Forward local shadow function. Rebuild with matching Cook tools.");
        string soft = softSpot ? "" : rectangular ? SoftSpot.Replace("int size", "int2 size", StringComparison.Ordinal) : SoftSpot;
        return source.Insert(insert, soft + "\n" + (rectangular ? SunPcf.Replace("int size =", "int2 size =", StringComparison.Ordinal) : SunPcf) + "\n");
    }

    // The final interval keeps illuminating beyond shadowFar. On its far half
    // only the shadow fades, while every internal edge blends the whole direct term.
    private const string CascadeSelection = """
        float attenuation = 1;
        float cascadeShadow = 1;
        bool selectedSun = source.w == 0 && orientation.w != 0 && abs(orientation.w) == _engineSunGroup;
        if (selectedSun)
        {
            float z = dot(frame.eyeExposure.xyz - world, frame.viewDirectionOrtho.xyz) / abs(source.z);
            float middle = (source.x + source.y) * .5;
            bool last = source.y == 1;
            float edge = z < middle ? source.x : source.y;
            float width = source.z < 0 ? .25 * edge * edge : 0;
            float2 distance = float2(z - source.x, source.y - z) + .5 * width;
            if (distance.x < 0 || (!last && distance.y <= 0)) continue;
            float ramp = width > 0 ? saturate(min(distance.x, distance.y) / width) : (z < source.y ? 1 : 0);
            if (last && z >= middle) cascadeShadow = ramp;
            else attenuation = ramp;
        }
        """;

    // Two square rings (outer radius and half radius) plus the centre. Unlike
    // Forward's general directional filter these 17 taps share one reference.
    private const string SunPcf = """
        float _engineSunPcf(uint id, float3 world, float3 vertexNormal, bool soft)
        {
            uint start = 6 * (id - 1);
            float4 tuning = forwardShadowData[start + 1];
            float4 point = float4(world + vertexNormal * tuning.y, 1);
            float3 ndc = float3(dot(point, forwardShadowData[start+2]),
                                dot(point, forwardShadowData[start+3]),
                                dot(point, forwardShadowData[start+4]));
            uint layer = uint(forwardShadowData[start].w);
            int size = int(abs(tuning.w));
            if (soft) return _engineSoftSpot(ndc, layer, size, tuning.x);
            float z = ndc.z + tuning.x;
            if (any(abs(ndc.xy) > 1) || z > 1) return 1;
            float2 uv = (ndc.xy * .5 + .5) * size;
            int2 pixel = clamp(int2(uv), 0, size - 1);
            float sum = z <= forwardShadowDepth.Load(int4(pixel, layer, 0)) ? 1 : 0;
            if (tuning.z == 0) return sum;
            [unroll] for (int ring = 1; ring <= 2; ++ring)
                [unroll] for (int j = 0; j < 9; ++j)
                {
                    if (j == 4) continue;
                    int2 tap = int2(j % 3, j / 3) - 1;
                    pixel = clamp(int2(uv + tap * (.5 * ring * tuning.z)), 0, size - 1);
                    sum += z <= forwardShadowDepth.Load(int4(pixel, layer, 0)) ? 1 : 0;
                }
            return sum / 17;
        }
        """;
}
