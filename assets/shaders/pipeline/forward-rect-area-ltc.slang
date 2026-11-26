// LTC integration after three.js r187 (MIT, see Engine.Rendering/Ltc/THREE-LICENSE.txt).
float4 rectLtcSample(uint table, float2 texel)
{
    int2 low = int2(floor(texel)), high = min(low + 1, int2(63));
    float2 fraction = frac(texel);
    return lerp(
        lerp(forwardLightData[table + low.y * 64 + low.x], forwardLightData[table + low.y * 64 + high.x], fraction.x),
        lerp(forwardLightData[table + high.y * 64 + low.x], forwardLightData[table + high.y * 64 + high.x], fraction.x),
        fraction.y);
}

struct RectLtc
{
    float3 tangent, bitangent, normal;
    float4 inverse;
    float3 fresnel;
};

RectLtc rectLtc(uint table, float3 normal, float3 view, float roughness, float3 f0, float f90)
{
    RectLtc result;
    float nv = dot(normal, view);
    float3 fallback = normalize(cross(abs(normal.y) < .9 ? float3(0, 1, 0) : float3(1, 0, 0), normal));
    result.tangent = normalizedOr(view - nv * normal, fallback);
    result.bitangent = cross(result.tangent, normal);
    result.normal = normal;
    float2 texel = 63 * float2(saturate(roughness), sqrt(1 - saturate(nv)));
    result.inverse = rectLtcSample(table, texel);
    float2 amplitude = rectLtcSample(table + 4096, texel).xy;
    result.fresnel = f0 * amplitude.x + (f90 - f0) * amplitude.y;
    return result;
}

float3 rectLtcProject(RectLtc ltc, float3 corner, float4 coefficients)
{
    float3 p = float3(dot(ltc.tangent, corner), dot(ltc.bitangent, corner), dot(ltc.normal, corner));
    return normalizedOr(float3(coefficients.x * p.x + coefficients.z * p.z, p.y,
        coefficients.y * p.x + coefficients.w * p.z), float3(0, 0, 1));
}

float3 rectLtcEdge(float3 a, float3 b)
{
    float x = dot(a, b), y = abs(x);
    float fraction = (.8543985 + (.4965155 + .0145206 * y) * y) / (3.4175940 + (4.1616724 + y) * y);
    float weight = x > 0 ? fraction : .5 * rsqrt(max(1 - x * x, 1e-7)) - fraction;
    return cross(a, b) * weight;
}

float rectLtcIntegral(RectLtc ltc, float4 inverse, float3 center, float3 right, float3 up)
{
    float3 a = rectLtcProject(ltc, center + right - up, inverse);
    float3 b = rectLtcProject(ltc, center - right - up, inverse);
    float3 c = rectLtcProject(ltc, center - right + up, inverse);
    float3 d = rectLtcProject(ltc, center + right + up, inverse);
    float3 form = rectLtcEdge(a, b) + rectLtcEdge(b, c) + rectLtcEdge(c, d) + rectLtcEdge(d, a);
    float lengthForm = length(form);
    return max((dot(form, form) + form.z) / (lengthForm + 1), 0);
}

float3 forwardRectAreaContribution(float3 baseDiffuse, float3 f0, float f90, float roughness,
    float3 normal, float3 view, float3 world, uint punctualCount, uint count
#ifdef ENGINE_STANDARD_PHYSICAL
    , ForwardCoat coat, float coatAttenuation
#endif
)
{
    uint table = uint(forwardLightData[0].z);
    RectLtc ltc = rectLtc(table, normal, view, roughness, f0, f90);
#ifdef ENGINE_STANDARD_PHYSICAL
    RectLtc coatLtc = {};
    if (coat.amount > 0) coatLtc = rectLtc(table, coat.normal, view, coat.roughness, float3(.04), 1);
#endif
    float3 reflected = 0;
    for (uint i = 0; i < count; ++i)
    {
        uint offset = 1 + 4 * (punctualCount + i);
        float3 center = forwardLightData[offset].xyz - world;
        float3 right = forwardLightData[offset + 1].xyz;
        float3 up = forwardLightData[offset + 2].xyz;
        if (dot(cross(right, up), center) <= 0) continue;
        float3 light = forwardLightData[offset + 3].xyz;
        float3 response = baseDiffuse * rectLtcIntegral(ltc, float4(1, 0, 0, 1), center, right, up)
            + ltc.fresnel * rectLtcIntegral(ltc, ltc.inverse, center, right, up);
#ifdef ENGINE_STANDARD_PHYSICAL
        response *= coatAttenuation;
        if (coat.amount > 0)
            response += coat.amount * coatLtc.fresnel * rectLtcIntegral(coatLtc, coatLtc.inverse, center, right, up);
#endif
        reflected += light * response;
    }
    return reflected;
}
