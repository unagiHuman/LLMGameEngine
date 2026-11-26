// Extra lights use world space. Frame and material descriptor sets keep their original binding ABI.
[[vk::binding(0, 4)]] StructuredBuffer<float4> forwardLightData;
[[vk::binding(1, 4)]] StructuredBuffer<uint> forwardLightDfg;

#ifdef ENGINE_FORWARD_LOCAL_SHADOWS
#include "forward-local-shadows.slang"
#endif

float2 forwardLightDfgTexel(int2 pixel, int2 extent)
{
    int2 at = clamp(pixel, int2(0), extent - 1);
    uint packed = forwardLightDfg[2 + at.y * extent.x + at.x];
    uint highA = packed & 255, highB = (packed >> 8) & 255;
    uint lowA = (packed >> 16) & 255, lowB = packed >> 24;
    return float2(highA * 256 + lowA, highB * 256 + lowB) / 65535;
}

float2 forwardLightDfgSample(float roughness, float nv)
{
    int2 extent = int2(forwardLightDfg[0], forwardLightDfg[1]);
    float2 position = float2(roughness, nv) * float2(extent) - .5;
    int2 low = int2(floor(position));
    float2 fraction = frac(position);
    return lerp(
        lerp(forwardLightDfgTexel(low, extent), forwardLightDfgTexel(low + int2(1, 0), extent), fraction.x),
        lerp(forwardLightDfgTexel(low + int2(0, 1), extent), forwardLightDfgTexel(low + int2(1, 1), extent), fraction.x),
        fraction.y);
}

float forwardDistanceAttenuation(float distanceToLight, float cutoffDistance, float decay)
{
    float attenuation = rcp(max(pow(distanceToLight, decay), .01));
    if (cutoffDistance > 0)
    {
        float ratio = distanceToLight / cutoffDistance;
        float square = ratio * ratio;
        float window = saturate(1 - square * square);
        attenuation *= window * window;
    }
    return attenuation;
}

float3 forwardSceneLightContribution(float3 base, float metalness, float roughness,
    float3 normal, float3 view, float3 world, float occlusion)
{
    const float inversePi = .3183098861837907;
    float3 diffuse = base * (1 - metalness) * inversePi;
    float3 baseReflectance = lerp(float3(.04), base, metalness);
    float nv = saturate(dot(normal, view));
    float3 gradient = max(abs(ddx(normal)), abs(ddy(normal)));
#ifdef ENGINE_FORWARD_LOCAL_SHADOWS
    // Evaluate derivatives before branching on the light or the pixel's attenuation.
    float3 receiverPlane = normalizedOr(cross(ddx(world), ddy(world)), normal);
    // On meshes with explicit face normals, use the equivalent stable plane for shallow light angles.
    if (abs(dot(receiverPlane, normal)) > .9999999) receiverPlane = normal;
#endif
    roughness = min(1, roughness + max(gradient.x, max(gradient.y, gradient.z)));
    float2 dfg = forwardLightDfgSample(roughness, nv);
    float energy = max(dfg.x + dfg.y, 1e-5);
    float3 compensation = 1 + baseReflectance * (rcp(energy) - 1);
    float singleScatter = .04 * dfg.x + dfg.y;
    float averageFresnel = .04 + .96 / 21;
    float missingEnergy = 1 - energy;
    float multiScatter = singleScatter * averageFresnel * missingEnergy / max(1 - missingEnergy * averageFresnel, 1e-5);
    float alpha = roughness * roughness;
    float alphaSquared = alpha * alpha;
    float3 reflected = 0;
    uint count = uint(forwardLightData[0].x);
    for (uint index = 0; index < count; index++)
    {
        uint offset = 1 + index * 4;
        float4 source = forwardLightData[offset];
        float4 orientation = forwardLightData[offset + 1];
        float4 radiance = forwardLightData[offset + 2];
        if (source.w == 3)
        {
            reflected += lerp(source.xyz, radiance.rgb, .5 * dot(normal, orientation.xyz) + .5)
                * diffuse * max(1 - singleScatter - multiScatter, 0) * occlusion;
            continue;
        }

        float attenuation = 1;
        float3 lightDirection = orientation.xyz;
        if (source.w != 0)
        {
            float3 delta = source.xyz - world;
            float distanceToLight = length(delta);
            if (distanceToLight <= 0) continue;
            lightDirection = delta / distanceToLight;
            attenuation = forwardDistanceAttenuation(distanceToLight, orientation.w, radiance.w);
            if (source.w == 2)
            {
                float2 cone = forwardLightData[offset + 3].xy;
                float alignment = dot(lightDirection, -orientation.xyz);
                attenuation *= cone.x == cone.y ? step(cone.x, alignment) : smoothstep(cone.x, cone.y, alignment);
            }
        }
        float nl = saturate(dot(normal, lightDirection));
        if (nl <= 0 || attenuation <= 0) continue;
        float3 halfway = normalizedOr(lightDirection + view, normal);
        float nh = saturate(dot(normal, halfway));
        float vh = saturate(dot(view, halfway));
        float fresnelWeight = exp2((-5.55473 * vh - 6.98316) * vh);
        float3 fresnel = lerp(baseReflectance, float3(1), fresnelWeight);
        float diffuseFresnel = lerp(.04, 1, fresnelWeight);
        float denominator = nh * nh * (alphaSquared - 1) + 1;
        float distribution = inversePi * alphaSquared / (denominator * denominator);
        float gv = nl * sqrt((1 - alphaSquared) * nv * nv + alphaSquared);
        float gl = nv * sqrt((1 - alphaSquared) * nl * nl + alphaSquared);
        float visibility = .5 / max(gv + gl, 1e-6);
#ifdef ENGINE_FORWARD_LOCAL_SHADOWS
        uint shadow = uint(forwardLightData[offset + 3].z);
        if (shadow != 0) attenuation *= forwardLocalShadow(shadow, source.xyz, world, normal, receiverPlane, source.w == 1);
#endif
        reflected += radiance.rgb * (nl * attenuation) * (diffuse * (1 - diffuseFresnel)
            + fresnel * compensation * (distribution * visibility));
    }
    return reflected;
}
