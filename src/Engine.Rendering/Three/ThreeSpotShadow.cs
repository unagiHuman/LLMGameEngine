namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal const string RectangularShadowMarker = "rSm_";
    internal const string ThreeSoftSpotMarker = "sSp_";
    // The same receivers with ThreeLambertMarker. One marker carries both to stay inside the identifier limit.
    internal const string RectangularLambertMarker = "rQm_";
    internal const string ThreeSoftLambertMarker = "sQp_";

    internal static bool UsesRectangularShadow(ShaderProgram program) =>
        program.EntryPoint.Contains(RectangularShadowMarker, StringComparison.Ordinal) ||
        program.EntryPoint.Contains(RectangularLambertMarker, StringComparison.Ordinal);

    internal static bool UsesThreeSoftSpot(ShaderProgram program) =>
        program.EntryPoint.Contains(ThreeSoftSpotMarker, StringComparison.Ordinal) ||
        program.EntryPoint.Contains(ThreeSoftLambertMarker, StringComparison.Ordinal);

    private static string SquareShadowSource(string source)
    {
        string square = System.Text.RegularExpressions.Regex.Replace(source,
            @"(?m)^    // BEGIN RECTANGULAR (SLOPE|HEIGHT)\r?\n[\s\S]*?^    // END RECTANGULAR \1\r?\n", "");
        return square.Replace("int2 size = int2(int(abs(settings.w)));", "int size = int(abs(settings.w));", StringComparison.Ordinal)
            .Replace("int2 size,", "int size,", StringComparison.Ordinal)
            .Replace("float3 down, int2 size)", "float3 down, int size)", StringComparison.Ordinal)
            .Replace("abs(planeDistance) * size.x,", "abs(planeDistance) * size,", StringComparison.Ordinal);
    }

    // Only a cooked Three spot receiver opts in. Keep the native Forward PCF/PcfSoft
    // alias and previously saved light sources intact.
    private static (string Surface, string Lights) ApplyThreeSoftSpot(string surface, string lights, bool rectangular)
    {
        const string normal = "float3 geometricNormal=normalizedOr(i.normal,float3(0,0,1));";
        const string receiver = "float3 receiver = world + normal * settings.y;";
        const string project = "float3 projected = clip.xyz / clip.w;";
        const string function = "float forwardLocalShadow(uint index,";
        int start = lights.IndexOf(function, StringComparison.Ordinal);
        int end = start < 0 ? -1 : lights.IndexOf("return samples / 9;", start, StringComparison.Ordinal);
        int projection = end < 0 ? -1 : lights.IndexOf(project, start, end - start, StringComparison.Ordinal);
        if (projection < 0 || !surface.Contains(normal, StringComparison.Ordinal) ||
            !lights.AsSpan(start, projection - start).Contains(receiver, StringComparison.Ordinal))
            throw new RenderContractException("THREE_SPOT_SHADOW_SOURCE");

        // Projection is linear in the biased homogeneous position. The interpolated
        // vertex normal must precede face orientation, normalization and normal maps.
        surface = "static float3 _engineSpotNormal;\n" + surface.Replace(normal,
            "_engineSpotNormal=i.normal;" + normal, StringComparison.Ordinal);
        string body = lights[start..projection].Replace(receiver,
            "float3 receiver = world + (lightType == 2 ? _engineSpotNormal : normal) * settings.y;", StringComparison.Ordinal);
        return (surface, lights[..start] + (rectangular ? SoftSpot.Replace("int size", "int2 size", StringComparison.Ordinal) : SoftSpot) + "\n" + body + project +
            "\n        if (lightType == 2) return _engineSoftSpot(projected, firstLayer, size, settings.x);" +
            lights[(projection + project.Length)..]);
    }

    // A sliding 3x3 box of depth comparisons has four contributing texels per axis.
    // Only the outer taps have fractional weights. All taps use the same biased depth.
    private const string SoftSpot = """
        float _engineSoftSpot(float3 projected, uint layer, int size, float bias)
        {
            float reference = projected.z + bias;
            if (reference > 1 || any(abs(projected.xy) > 1)) return 1;
            float2 p = (projected.xy * .5 + .5) * size - .5;
            int2 origin = int2(floor(p)) - 1;
            float2 f = frac(p);
            float4 xWeight = float4(1-f.x,1,1,f.x);
            float4 yWeight = float4(1-f.y,1,1,f.y);
            float sum = 0;
            [unroll] for (int y = 0; y < 4; y++)
            {
                float row = 0;
                [unroll] for (int x = 0; x < 4; x++)
                {
                    int2 pixel = clamp(origin+int2(x,y),0,size-1);
                    float z = forwardShadowDepth.Load(int4(pixel,layer,0));
                    row += reference <= z ? xWeight[x] : 0;
                }
                sum += row * yWeight[y];
            }
            return sum / 9;
        }
        """;
}
