// Extra lights use world space. Frame and material descriptor sets keep their original binding ABI.
[[vk::binding(0, 4)]] StructuredBuffer<float4> forwardLightData;
[[vk::binding(1, 4)]] StructuredBuffer<uint> forwardLightDfg;

#ifdef ENGINE_FORWARD_LOCAL_SHADOWS
#include "forward-local-shadows.slang"
#endif
// BEGIN RECT AREA
#include "forward-rect-area-ltc.slang"
// END RECT AREA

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

float3 forwardCookieTexel(uint start, int2 pixel, int2 extent, bool srgb)
{
    int2 at = clamp(pixel, int2(0), extent - 1);
    uint index = uint(at.y * extent.x + at.x);
    uint packed = asuint(forwardLightData[start + (index >> 2)][index & 3]);
    float3 rgb = float3(packed & 255, (packed >> 8) & 255, (packed >> 16) & 255) / 255;
    return srgb ? decodeSrgb(rgb) : rgb;
}

float3 forwardSpotCookie(uint offset, float3 world)
{
    float4 p = float4(world, 1);
    float4 clip = float4(dot(p, forwardLightData[offset + 1]), dot(p, forwardLightData[offset + 2]),
        dot(p, forwardLightData[offset + 3]), dot(p, forwardLightData[offset + 4]));
    if (clip.w <= 0) return 1;
    float3 projected = clip.xyz / clip.w;
    if (any(abs(projected.xy) >= 1) || projected.z <= 0 || projected.z >= 1) return 1;
    float4 settings = forwardLightData[offset];
    int2 extent = int2(settings.xy);
    float2 pixel = (projected.xy * .5 + .5) * float2(extent);
    bool srgb = settings.w != 0;
    uint texels = offset + 5;
    if (settings.z == 0) return forwardCookieTexel(texels, int2(pixel), extent, srgb);
    float2 position = pixel - .5;
    int2 low = int2(floor(position));
    float2 weight = frac(position);
    return lerp(
        lerp(forwardCookieTexel(texels, low, extent, srgb), forwardCookieTexel(texels, low + int2(1, 0), extent, srgb), weight.x),
        lerp(forwardCookieTexel(texels, low + int2(0, 1), extent, srgb), forwardCookieTexel(texels, low + 1, extent, srgb), weight.x),
        weight.y);
}

float3 forwardSceneLightContribution(float3 base, float metalness, float roughness,
    float3 normal, float3 view, float3 world, float occlusion
#ifdef ENGINE_STANDARD_PHYSICAL
    , bool physical = false, float3 dielectricF0 = float3(.04), float intensity = 1,
    ForwardCoat coat = { 0, 1, float3(0, 0, 1) }, float diffuseScale = 1, float4 sheen = float4(0) FORWARD_EXTRAS_PARAMETER
#endif
)
{
    const float inversePi = .3183098861837907;
    float3 diffuse = base * (1 - metalness) * inversePi;
#ifdef ENGINE_STANDARD_PHYSICAL
    diffuse *= diffuseScale;
#endif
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
#ifdef ENGINE_STANDARD_PHYSICAL
    float f90 = lerp(intensity, 1, metalness);
    float coatAttenuation = coatTransmission(coat, view);
    float3 indirectDiffuse = max(1 - singleScatter - multiScatter, 0);
    if (physical)
    {
        baseReflectance = lerp(dielectricF0, base, metalness);
        compensation = 1 + baseReflectance * (rcp(energy) - 1);
        float3 single = dielectricF0 * dfg.x + f90 * dfg.y;
        float3 average = dielectricF0 + (f90 - dielectricF0) / 21;
        indirectDiffuse = max(1 - single - environmentMultiScatter(single, average, missingEnergy), 0);
    }
#endif
    float alpha = roughness * roughness;
    float alphaSquared = alpha * alpha;
    float3 reflected = 0;
#ifdef ENGINE_STANDARD_SHEEN
    float fabricAlbedo = sheenAlbedo(nv, sheen.w);
#endif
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
#ifdef ENGINE_STANDARD_PHYSICAL
#ifdef ENGINE_STANDARD_SHEEN
                * (diffuse * indirectDiffuse * sheenRemainingEnergy(sheen, fabricAlbedo)
                    + sheen.rgb * fabricAlbedo * inversePi) * (occlusion * coatAttenuation);
#else
                * diffuse * indirectDiffuse * (occlusion * coatAttenuation);
#endif
#else
                * diffuse * max(1 - singleScatter - multiScatter, 0) * occlusion;
#endif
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
#ifdef ENGINE_STANDARD_PHYSICAL
        float coatLight = coatDirect(coat, view, lightDirection);
        if ((nl <= 0 && coatLight <= 0) || attenuation <= 0) continue;
#else
        if (nl <= 0 || attenuation <= 0) continue;
#endif
        float3 halfway = normalizedOr(lightDirection + view, normal);
        float nh = saturate(dot(normal, halfway));
        float vh = saturate(dot(view, halfway));
        float fresnelWeight = exp2((-5.55473 * vh - 6.98316) * vh);
        float3 fresnel = lerp(baseReflectance, float3(1), fresnelWeight);
#ifdef ENGINE_STANDARD_PHYSICAL
        float3 diffuseFresnel = lerp(.04, 1, fresnelWeight);
        if (physical)
        {
            fresnel = lerp(baseReflectance, float3(f90), fresnelWeight);
            diffuseFresnel = lerp(dielectricF0, float3(f90), fresnelWeight);
        }
#else
        float diffuseFresnel = lerp(.04, 1, fresnelWeight);
#endif
        float denominator = nh * nh * (alphaSquared - 1) + 1;
        float distribution = inversePi * alphaSquared / (denominator * denominator);
        float gv = nl * sqrt((1 - alphaSquared) * nv * nv + alphaSquared);
        float gl = nv * sqrt((1 - alphaSquared) * nl * nl + alphaSquared);
        float visibility = .5 / max(gv + gl, 1e-6);
#ifdef ENGINE_FORWARD_LOCAL_SHADOWS
        uint shadow = uint(forwardLightData[offset + 3].z);
        if (shadow != 0) attenuation *= forwardLocalShadow(shadow, source.xyz, world, normal, receiverPlane, uint(source.w));
#endif
        float3 lightColor = radiance.rgb;
        uint cookie = uint(forwardLightData[offset + 3].w);
        if (cookie != 0) lightColor *= forwardSpotCookie(cookie, world);
#ifdef ENGINE_STANDARD_PHYSICAL
        if (physical)
        {
            float specular = distribution * visibility;
#ifdef ENGINE_STANDARD_EXTRAS
            if (extras.anisotropy > 0)
                specular = anisotropicGgx(roughness, nh, nl, nv, view, lightDirection, halfway, extras);
            if (extras.iridescence > 0)
                fresnel = lerp(fresnel, lerp(extras.filmDielectric, extras.filmMetallic, metalness), extras.iridescence);
#endif
            float3 brdf = diffuse * (1 - diffuseFresnel) + fresnel * compensation * specular;
#ifdef ENGINE_STANDARD_SHEEN
            brdf = brdf * sheenRemainingEnergy(sheen, max(fabricAlbedo, sheenAlbedo(nl, sheen.w)))
                + sheenDirect(sheen, nv, nl, nh);
#endif
            reflected += lightColor * attenuation * (nl * coatAttenuation * brdf + coatLight);
        }
        else
#endif
            reflected += lightColor * (nl * attenuation) * (diffuse * (1 - diffuseFresnel)
                + fresnel * compensation * (distribution * visibility));
    }
// BEGIN RECT AREA
    uint rectCount = uint(forwardLightData[0].y);
    if (rectCount != 0)
        reflected += forwardRectAreaContribution(base * (1 - metalness), baseReflectance,
#ifdef ENGINE_STANDARD_PHYSICAL
            physical ? f90 : 1, roughness, normal, view, world, count, rectCount, coat, coatAttenuation
#else
            1, roughness, normal, view, world, count, rectCount
#endif
        );
// END RECT AREA
    return reflected;
}
