namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal const string ThreeCascadeGroup = "threeCascadeGroup";
    internal const string IndexedSunMarker = "iSun_";

    private static ShaderParameter? CascadeParameter(ShaderProgram fragment) =>
        HasOutputFog(fragment) ? fragment.Parameters.FirstOrDefault(p => p.Kind == "uniform" &&
            p.Name == ThreeCascadeGroup && p.Type == ShaderValueType.Float) : null;

    // Both the classic material response and the standard/physical response have
    // the same light attenuation hook. Preserve the original wrappers for all
    // previously saved programs, including materials not opted into this sun.
    private static string ThreeCascadeLights(string source, bool shadows, bool softSpot, bool rectangular, bool indexed)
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
        if (indexed)
        {
            const string loop = "for (uint index = 0; index < count; index++)";
            if (!source.Contains(loop, StringComparison.Ordinal))
                throw new RenderContractException("THREE_CSM_LIGHT_SOURCE", "Expected the Forward direct-light loop.");
            int start = source.IndexOf("float3 _engineClassicRadiance(", StringComparison.Ordinal);
            if (start >= 0)
            {
                int at = source.IndexOf(loop, start, StringComparison.Ordinal);
                if (at < 0) throw new RenderContractException("THREE_CSM_LIGHT_SOURCE", "Expected the classic direct-light loop.");
                source = source[..at] + IndexedSunLoop.Replace("// CLASSIC_SUN", ClassicSun, StringComparison.Ordinal) +
                    source[(at + loop.Length)..];
            }
            source = source.Replace(loop, IndexedSunLoop, StringComparison.Ordinal);
        }
        if (!shadows) return source;
        const string function = "float forwardLocalShadow(uint index,";
        int insert = source.IndexOf(function, StringComparison.Ordinal);
        if (insert < 0) throw new RenderContractException("THREE_CSM_LIGHT_SOURCE", "Expected the Forward local shadow function. Rebuild with matching Cook tools.");
        string soft = softSpot ? "" : rectangular ? SoftSpot.Replace("int size", "int2 size", StringComparison.Ordinal) : SoftSpot;
        string sun = rectangular ? SunPcf.Replace("int size =", "int2 size =", StringComparison.Ordinal) : SunPcf;
        if (indexed && source.Contains("float4 forwardShadowGather(", StringComparison.Ordinal))
            sun = sun.Insert(sun.IndexOf("float sum =", StringComparison.Ordinal), GatherUnitSun + "\n");
        return source.Insert(insert, soft + "\n" + sun + "\n");
    }

    // For one ordered group, evaluate just the selected light. Keep its original
    // interval tests (including the last unshadowed range) and individual settings.
    // Mixed lights, holes, fade and different receivers retain the full loop.
    private const string IndexedSunLoop = """
        uint first = 0;
        uint afterSun = uint(forwardLightData[0].w);
        if (afterSun > 0 && abs(forwardLightData[min(count, 1u) * 2].w) == _engineSunGroup)
        {
            float depth = dot(frame.eyeExposure.xyz - world, frame.viewDirectionOrtho.xyz) / forwardLightData[1].z;
            for (uint i = 1; i < afterSun; i += 4)
            {
                [unroll] for (uint j = 0; j < 4; j++)
                    if (i + j < afterSun && depth >= forwardLightData[1 + 4 * min(i + j, afterSun - 1)].x) first++;
            }
            // CLASSIC_SUN
        }
        else afterSun = 0;
        for (uint index = first; index < count; index = max(index + 1, afterSun))
        """;

    private const string ClassicSun = """
        {
            uint row = 1 + first * 4;
            float4 sun = forwardLightData[row + 1];
            float3 response = _engineClassicResponse(diffuse, normal, view, sun.xyz, specular, shininess);
            float strength = 1;
        #ifdef ENGINE_FORWARD_LOCAL_SHADOWS
            uint map = uint(forwardLightData[row + 3].z);
            if (map != 0 && depth < 1) strength = _engineSunPcf(map, world, _engineSunNormal, sun.w < 0);
        #endif
            if (depth >= 0) reflected += forwardLightData[row + 2].rgb * strength * response;
            for (uint h = afterSun; h < count; h++)
            {
                uint baseRow = 1 + h * 4;
                reflected += lerp(forwardLightData[baseRow].xyz, forwardLightData[baseRow + 2].rgb,
                    .5 * dot(normal, forwardLightData[baseRow + 1].xyz) + .5) * diffuse;
            }
            return reflected;
        }
        """;

    // Radius one visits the whole 3x3 block once. The inner ring adds the
    // centre three times, two axial neighbours twice and one diagonal once.
    // Keep the literal taps for clamping and float rounding across a texel.
    private const string GatherUnitSun = """
        if (tuning.z == 1 && all(pixel > 0) && all(pixel + 1 < size) &&
            all(int2(uv + 1) == pixel + 1) && all(int2(uv - 1) == pixel - 1))
        {
            float4 a = step(z, forwardShadowGather(pixel - 1, layer));
            float4 b = step(z, forwardShadowGather(pixel - int2(0, 1), layer));
            float4 c = step(z, forwardShadowGather(pixel - int2(1, 0), layer));
            float4 d = step(z, forwardShadowGather(pixel, layer));
            float outer = dot(a, float4(1)) + b.y + b.z + c.x + c.y + d.y;
            bool2 high = frac(uv) >= .5;
            float axial = (high.x ? b.y : a.x) + (high.y ? c.y : a.z);
            float corner = high.y ? (high.x ? d.y : c.x) : (high.x ? b.z : a.w);
            return (outer + a.y * 3 + axial * 2 + corner) / 17;
        }
        """;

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
