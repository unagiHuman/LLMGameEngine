#define ENGINE_SCENE_ENVIRONMENT_SET 3
#define ENGINE_GLSL_LIT_SURFACE 1
#define ENGINE_STANDARD_PHYSICAL 1
#include "scene-environment-bindings.slang"
#include "hdr.slang"
#ifdef ENGINE_FORWARD_SCENE_LIGHTS
#include "scene-environment-lights-surface.slang"
#else
#include "scene-environment-surface.slang"
#endif

struct StandardMapParameters
{
    float4 uvRows[10];
    float4 normalScaleOcclusionFlags;
    float4 emission;
#if defined(ENGINE_STANDARD_TRANSMISSION) || defined(ENGINE_STANDARD_SHEEN)
    float4 transmission;
    float4 attenuationColorFlags;
    float4 transmissionUvRows[4];
#endif
#ifdef ENGINE_STANDARD_SHEEN
    float4 sheen;
    float4 sheenFlags;
    float4 sheenUvRows[4];
#endif
#ifdef ENGINE_STANDARD_EXTRAS
    float4 anisotropy;
    float4 extraFlags;
    float4 iridescence;
    float4 extraUvRows[16];
#endif
};

[[vk::binding(0,2)]] ConstantBuffer<StandardMapParameters> standardMaps;
[[vk::binding(1,2)]] Texture2D<float4> pbrNormal;
[[vk::binding(2,2)]] Texture2D<float4> pbrMetalRough;
[[vk::binding(3,2)]] Texture2D<float4> pbrOcclusion;
[[vk::binding(4,2)]] Texture2D<float4> pbrEmission;
[[vk::binding(5,2)]] SamplerState pbrNormalSampler;
[[vk::binding(6,2)]] SamplerState pbrMetalRoughSampler;
[[vk::binding(7,2)]] SamplerState pbrOcclusionSampler;
[[vk::binding(8,2)]] SamplerState pbrEmissionSampler;

#ifdef ENGINE_STANDARD_TRANSMISSION
#include "standard-transmission.slang"
#endif

#ifdef ENGINE_STANDARD_SHEEN
[[vk::binding(15,2)]] Texture2D<float4> sheenColorMap;
[[vk::binding(16,2)]] Texture2D<float4> sheenRoughnessMap;
[[vk::binding(17,2)]] SamplerState sheenColorSampler;
[[vk::binding(18,2)]] SamplerState sheenRoughnessSampler;

float2 sheenUv(float2 uv, uint slot)
{
    return float2(dot(float3(uv, 1), standardMaps.sheenUvRows[slot * 2].xyz),
        dot(float3(uv, 1), standardMaps.sheenUvRows[slot * 2 + 1].xyz));
}
#endif

#ifdef ENGINE_STANDARD_EXTRAS
[[vk::binding(19,2)]] Texture2D<float4> anisotropyMap;
[[vk::binding(20,2)]] SamplerState anisotropySampler;
[[vk::binding(21,2)]] Texture2D<float4> iridescenceMap;
[[vk::binding(22,2)]] SamplerState iridescenceSampler;
[[vk::binding(23,2)]] Texture2D<float4> filmThicknessMap;
[[vk::binding(24,2)]] SamplerState filmThicknessSampler;
[[vk::binding(25,2)]] Texture2D<float4> coatAmountMap;
[[vk::binding(26,2)]] SamplerState coatAmountSampler;
[[vk::binding(27,2)]] Texture2D<float4> coatRoughnessMap;
[[vk::binding(28,2)]] SamplerState coatRoughnessSampler;
[[vk::binding(29,2)]] Texture2D<float4> coatNormalMap;
[[vk::binding(30,2)]] SamplerState coatNormalSampler;
[[vk::binding(31,2)]] Texture2D<float4> specularIntensityMap;
[[vk::binding(32,2)]] SamplerState specularIntensitySampler;
[[vk::binding(33,2)]] Texture2D<float4> specularColorMap;
[[vk::binding(34,2)]] SamplerState specularColorSampler;

float2 extraUv(float2 uv, uint slot)
{
    return float2(dot(float3(uv, 1), standardMaps.extraUvRows[slot * 2].xyz),
        dot(float3(uv, 1), standardMaps.extraUvRows[slot * 2 + 1].xyz));
}
#endif

struct PbrVertexOutput
{
    float4 position : SV_Position;
    [[vk::location(0)]] float3 world : TEXCOORD0;
    [[vk::location(1)]] float3 normal : TEXCOORD1;
    [[vk::location(2)]] float2 uv : TEXCOORD2;
    [[vk::location(3)]] float4 color : COLOR0;
    [[vk::location(4)]] float4 material : TEXCOORD3;
    [[vk::location(5)]] nointerpolation uint objectId : TEXCOORD4;
    [[vk::location(6)]] float4 tangent : TEXCOORD10;
#ifdef ENGINE_STANDARD_TRANSMISSION
    [[vk::location(7)]] nointerpolation float3 modelScale : TEXCOORD11;
#endif
};

PbrVertexOutput standardVertex(VertexInput input, float4 tangent)
{
    VertexOutput v = vertexMain(input);
    PbrVertexOutput output;
    output.position = v.position;
    output.world = v.world;
    output.normal = v.normal;
    output.uv = v.uv;
    output.color = v.color;
    output.material = v.material;
    output.objectId = v.objectId;
    output.tangent = tangent;
#ifdef ENGINE_STANDARD_TRANSMISSION
    output.modelScale = float3(length(input.m0.xyz), length(input.m1.xyz), length(input.m2.xyz));
#endif
    return output;
}

[shader("vertex")]
PbrVertexOutput pbrVertex(VertexInput input)
{
    return standardVertex(input, float4(0));
}

[shader("vertex")]
PbrVertexOutput pbrTangentVertex([[vk::location(0)]] VertexInput input, [[vk::location(13)]] float4 tangent : TANGENT)
{
    float3 t = tangent.x * input.m0.xyz + tangent.y * input.m1.xyz + tangent.z * input.m2.xyz;
    float handedness = dot(cross(input.m0.xyz, input.m1.xyz), input.m2.xyz) < 0 ? -tangent.w : tangent.w;
    return standardVertex(input, float4(normalizedOr(t, float3(0)), handedness));
}

float2 standardUv(float2 uv, uint map)
{
    float3 coordinate = float3(uv, 1);
    return float2(dot(coordinate, standardMaps.uvRows[2 * map].xyz),
        dot(coordinate, standardMaps.uvRows[2 * map + 1].xyz));
}

float3 mappedNormal(float3 n, float4 tangent, float3 position, float2 uv, float3 mapped)
{
    if (abs(tangent.w) > .5)
    {
        float3 t = normalizedOr(tangent.xyz - n * dot(tangent.xyz, n), float3(0));
        float3 b = cross(n, t) * (tangent.w < 0 ? -1 : 1);
        return normalizedOr(t * mapped.x + b * mapped.y + n * mapped.z, n);
    }
    float3 dx = ddx(position), dy = ddy(position);
    float2 du = ddx(uv), dv = ddy(uv);
    float3 dyPerp = cross(dy, n), dxPerp = cross(n, dx);
    float3 t = dyPerp * du.x + dxPerp * dv.x;
    float3 b = dyPerp * du.y + dxPerp * dv.y;
    float greatest = max(dot(t, t), dot(b, b));
    if (greatest <= 1e-20) return n;
    float sign = dot(cross(dx, dy), n) < 0 ? -1 : 1;
    // glTF normal maps use +Y toward decreasing V, while texture UVs have a top-left origin.
    return normalizedOr((t * mapped.x - b * mapped.y) * (sign * rsqrt(greatest)) + n * mapped.z, n);
}

float3 standardNormal(float3 n, float4 tangent, float3 position, float2 uv)
{
    float3 mapped = pbrNormal.Sample(pbrNormalSampler, uv).xyz * 2 - 1;
    mapped.xy *= standardMaps.normalScaleOcclusionFlags.xy;
    return mappedNormal(n, tangent, position, uv, mapped);
}

FragmentOutput standardFragment(PbrVertexOutput i, bool hdr
#ifdef ENGINE_FORWARD_FACING
    , float faceSign = 1
#endif
)
{
    uint flags = uint(standardMaps.normalScaleOcclusionFlags.w);
    float4 sampled = baseMap.Sample(baseSampler, standardUv(i.uv, 0));
    float3 base = (sceneEnvironmentDraw.draw.y > 0 ? sampled.rgb : decodeSrgb(sampled.rgb)) * i.color.rgb;
    float opacity = sampled.a * i.color.a;
    if ((flags & 16) != 0)
    {
        if (sceneEnvironmentDraw.draw.w >= 0 && opacity < sceneEnvironmentDraw.draw.w) discard;
        float3 unlit = max(base * frame.eyeExposure.w, 0);
        FragmentOutput unlitOutput;
        unlitOutput.color = float4(hdr ? unlit : encodeSrgb(unlit / (1 + unlit)), sceneEnvironmentDraw.draw.z > 0 ? opacity : 1);
        unlitOutput.objectId = i.objectId;
        return unlitOutput;
    }
    float3 normal = normalizedOr(i.normal, float3(0, 0, 1));
    float3 coatNormal = normal;
    if ((flags & 1) != 0) normal = standardNormal(normal, i.tangent, i.world, standardUv(i.uv, 1));
#ifdef ENGINE_FORWARD_FACING
    normal *= faceSign;
    coatNormal *= faceSign;
#endif
#ifdef ENGINE_STANDARD_EXTRAS
    ForwardPhysicalExtras extras = {};
    uint extraFlags = uint(standardMaps.extraFlags.x);
    float3 mappedCoatNormal = coatNormal;
    if ((extraFlags & 32) != 0 && standardMaps.uvRows[4].w > 0)
    {
        float2 coatUv = extraUv(i.uv, 5);
        float3 mapped = coatNormalMap.Sample(coatNormalSampler, coatUv).rgb * 2 - 1;
        mapped.xy *= standardMaps.extraFlags.yz;
#ifdef ENGINE_FORWARD_FACING
        mappedCoatNormal = mappedNormal(coatNormal * faceSign, i.tangent, i.world, coatUv, mapped) * faceSign;
#else
        mappedCoatNormal = mappedNormal(coatNormal, i.tangent, i.world, coatUv, mapped);
#endif
    }
    // Compute the derivative basis before the alpha-test discard.
    if (standardMaps.anisotropy.x > 0)
    {
        float2 direction = standardMaps.anisotropy.yz;
        float strength = standardMaps.anisotropy.x;
        if ((extraFlags & 1) != 0)
        {
            float3 mapped = anisotropyMap.Sample(anisotropySampler, extraUv(i.uv, 0)).rgb;
            float2 polar = mapped.rg * 2 - 1;
            float magnitude = length(polar);
            polar = magnitude > 1e-5 ? polar / magnitude : float2(1, 0);
            direction = float2(direction.x * polar.x - direction.y * polar.y, direction.y * polar.x + direction.x * polar.y);
            strength *= mapped.b;
        }
        float2 basisUv = i.uv;
        if ((flags & 1) != 0) basisUv = standardUv(i.uv, 1);
        else if ((extraFlags & 32) != 0) basisUv = extraUv(i.uv, 5);
        extras = anisotropyFrame(normalizedOr(i.normal, float3(0, 0, 1)), i.tangent, i.world, basisUv, direction, strength);
    }
#endif
    float metallic = i.material.x, roughness = i.material.y;
    if ((flags & 2) != 0)
    {
        float2 mr = pbrMetalRough.Sample(pbrMetalRoughSampler, standardUv(i.uv, 2)).gb;
        roughness *= mr.x;
        metallic *= mr.y;
    }
    float occlusion = 1;
    if ((flags & 4) != 0)
        occlusion = lerp(1, pbrOcclusion.Sample(pbrOcclusionSampler, standardUv(i.uv, 3)).r, standardMaps.normalScaleOcclusionFlags.z);
    float3 emission = standardMaps.emission.rgb;
    if ((flags & 8) != 0)
        emission *= pbrEmission.Sample(pbrEmissionSampler, standardUv(i.uv, 4)).rgb;
    if (sceneEnvironmentDraw.draw.w >= 0 && opacity < sceneEnvironmentDraw.draw.w) discard;
    float2 receiverPlane = engineHdrReceiverPlane(i.world);
    roughness = max(roughness, .045);
    float3 shaded;
    float3 transmitted = 0;
#if defined(ENGINE_STANDARD_TRANSMISSION) || defined(ENGINE_STANDARD_SHEEN)
    {
#else
    if ((flags & (32 | 64)) != 0)
    {
#endif
        float3 dielectricF0 = float3(.04);
        float intensity = 1;
        if ((flags & 32) != 0)
        {
            dielectricF0 = float3(standardMaps.uvRows[0].w, standardMaps.uvRows[1].w, standardMaps.uvRows[2].w);
            intensity = standardMaps.uvRows[3].w;
#ifdef ENGINE_STANDARD_EXTRAS
            if ((extraFlags & 64) != 0)
            {
                float specularIntensity = specularIntensityMap.Sample(specularIntensitySampler, extraUv(i.uv, 6)).a;
                intensity *= specularIntensity;
                dielectricF0 *= specularIntensity;
            }
            if ((extraFlags & 128) != 0)
                dielectricF0 *= specularColorMap.Sample(specularColorSampler, extraUv(i.uv, 7)).rgb;
#endif
        }
        float3 gradient = max(abs(ddx(coatNormal)), abs(ddy(coatNormal)));
        float geometryRoughness = max(gradient.x, max(gradient.y, gradient.z));
        float coatAmount = standardMaps.uvRows[4].w;
        float coatRoughness = standardMaps.uvRows[5].w;
#ifdef ENGINE_STANDARD_EXTRAS
        if ((extraFlags & 8) != 0) coatAmount *= coatAmountMap.Sample(coatAmountSampler, extraUv(i.uv, 3)).r;
        if ((extraFlags & 16) != 0) coatRoughness *= coatRoughnessMap.Sample(coatRoughnessSampler, extraUv(i.uv, 4)).g;
        coatNormal = mappedCoatNormal;
#endif
        ForwardCoat coat = { coatAmount, min(1, max(.045, coatRoughness) + geometryRoughness), coatNormal };
        float3 view = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, normal)
            : normalizedOr(frame.eyeExposure.xyz - i.world, normal);
#ifdef ENGINE_STANDARD_EXTRAS
        float4 film = standardMaps.iridescence;
        if (film.x > 0)
        {
            if ((extraFlags & 2) != 0) film.x *= iridescenceMap.Sample(iridescenceSampler, extraUv(i.uv, 1)).r;
            if ((extraFlags & 4) != 0)
                film.w = lerp(film.z, film.w, filmThicknessMap.Sample(filmThicknessSampler, extraUv(i.uv, 2)).g);
            prepareThinFilm(extras, film.x, film.y, film.w, saturate(dot(normal, view)), dielectricF0, base);
        }
#endif
        float diffuseScale = 1;
#ifdef ENGINE_STANDARD_TRANSMISSION
        uint volumeFlags = uint(standardMaps.attenuationColorFlags.w);
        float amount = standardMaps.transmission.x;
        if ((volumeFlags & 1) != 0) amount *= transmissionAmountMap.Sample(transmissionAmountSampler, transmissionUv(i.uv, 0)).r;
        float thickness = standardMaps.transmission.y;
        if ((volumeFlags & 2) != 0) thickness *= transmissionThicknessMap.Sample(transmissionThicknessSampler, transmissionUv(i.uv, 1)).g;
        diffuseScale = 1 - amount;
        float3 attenuation = base * ((1 - metallic) * amount);
        float3 incident = transmissionRadiance(i.world, normal, view, i.modelScale, i.position.xy,
            roughness, thickness, lerp(dielectricF0, base, metallic), lerp(intensity, 1, metallic), attenuation);
        transmitted = incident * attenuation * coatTransmission(coat, view);
#endif
        float4 sheen = 0;
#ifdef ENGINE_STANDARD_SHEEN
        sheen = standardMaps.sheen;
        uint sheenFlags = uint(standardMaps.sheenFlags.x);
        if ((sheenFlags & 1) != 0) sheen.rgb *= sheenColorMap.Sample(sheenColorSampler, sheenUv(i.uv, 0)).rgb;
        if ((sheenFlags & 2) != 0) sheen.w *= sheenRoughnessMap.Sample(sheenRoughnessSampler, sheenUv(i.uv, 1)).a;
        sheen.w = max(.0001, sheen.w);
#endif
        shaded = forwardDielectricSurface(base, metallic, roughness, normal, i.world, receiverPlane, occlusion, dielectricF0, intensity, coat, diffuseScale, sheen FORWARD_EXTRAS_ARGUMENT);
        emission *= coatTransmission(coat, view);
    }
#if !defined(ENGINE_STANDARD_TRANSMISSION) && !defined(ENGINE_STANDARD_SHEEN)
    else shaded = forwardEnvironmentSurface(base, metallic, roughness, normal, i.world, receiverPlane, occlusion);
#endif
    float3 linear = (shaded + emission) * frame.eyeExposure.w;
#ifdef ENGINE_STANDARD_TRANSMISSION
    // The snapshot has already received the frame exposure.
    linear += transmitted;
#endif
    linear = max(linear, 0);
    FragmentOutput o;
    o.color = float4(hdr ? linear : encodeSrgb(linear / (1 + linear)), sceneEnvironmentDraw.draw.z > 0 ? opacity : 1);
    o.objectId = i.objectId;
    return o;
}

[shader("fragment")]
FragmentOutput pbrHdrFragment(PbrVertexOutput i) { return standardFragment(i, true); }

[shader("fragment")]
FragmentOutput pbrLdrFragment(PbrVertexOutput i) { return standardFragment(i, false); }

#ifdef ENGINE_STANDARD_SHADOW_CATCHER
// Three.js ShadowMaterial: the base color with alpha = opacity * (1 - shadow), the product of the
// visibility of every shadowed light (getShadowMask). Without shadowed lights the surface is invisible.
FragmentOutput shadowCatcherFragment(PbrVertexOutput i, bool hdr, float faceSign)
{
    // Derivatives execute before any branch.
    float2 engineHdrPlane = engineHdrReceiverPlane(i.world);
    float4 sampled = baseMap.Sample(baseSampler, standardUv(i.uv, 0));
    float3 color = (sceneEnvironmentDraw.draw.y > 0 ? sampled.rgb : decodeSrgb(sampled.rgb)) * i.color.rgb;
    float opacity = sampled.a * i.color.a;
    float3 normal = normalizedOr(i.normal, float3(0, 0, 1)) * faceSign;
    float lit = frame.lightDirectionIntensity.w > 0 ? visibility(i.world) : 1;
#ifdef ENGINE_FORWARD_LOCAL_SHADOWS
    float3 receiverPlane = normalizedOr(cross(ddx(i.world), ddy(i.world)), normal);
    if (abs(dot(receiverPlane, normal)) > .9999999) receiverPlane = normal;
    uint count = uint(forwardLightData[0].x);
    for (uint index = 0; index < count; index++)
    {
        uint offset = 1 + index * 4;
        float4 source = forwardLightData[offset];
        if (source.w == 3) continue;
        uint shadowIndex = uint(forwardLightData[offset + 3].z);
        if (shadowIndex != 0) lit *= forwardLocalShadow(shadowIndex, source.xyz, i.world, normal, receiverPlane, uint(source.w));
    }
#endif
    float3 linear = max(color * frame.eyeExposure.w, 0);
    FragmentOutput o;
    o.color = float4(hdr ? linear : encodeSrgb(linear / (1 + linear)), saturate(opacity * (1 - lit)));
    o.objectId = i.objectId;
    return o;
}

[shader("fragment")]
FragmentOutput pbrHdrShadowCatcherFragment(PbrVertexOutput i) { return shadowCatcherFragment(i, true, 1); }

[shader("fragment")]
FragmentOutput pbrLdrShadowCatcherFragment(PbrVertexOutput i) { return shadowCatcherFragment(i, false, 1); }

[shader("fragment")]
FragmentOutput pbrHdrShadowCatcherFacingFragment(PbrVertexOutput i, bool front : SV_IsFrontFace)
{ return shadowCatcherFragment(i, true, front ? 1 : -1); }

[shader("fragment")]
FragmentOutput pbrLdrShadowCatcherFacingFragment(PbrVertexOutput i, bool front : SV_IsFrontFace)
{ return shadowCatcherFragment(i, false, front ? 1 : -1); }
#endif

#ifdef ENGINE_FORWARD_FACING
[shader("fragment")]
FragmentOutput pbrHdrFacingFragment(PbrVertexOutput i, bool front : SV_IsFrontFace)
{ return standardFragment(i, true, front ? 1 : -1); }

[shader("fragment")]
FragmentOutput pbrLdrFacingFragment(PbrVertexOutput i, bool front : SV_IsFrontFace)
{ return standardFragment(i, false, front ? 1 : -1); }
#endif

struct PbrShadowVertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    nointerpolation float alpha : TEXCOORD1;
};

[shader("fragment")]
void pbrMaskShadowFragment(PbrShadowVertexOutput input)
{
    if (baseMap.Sample(baseSampler, standardUv(input.uv, 0)).a * input.alpha < sceneEnvironmentDraw.draw.w)
        discard;
}
