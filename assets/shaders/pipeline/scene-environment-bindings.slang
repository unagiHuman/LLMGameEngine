#include "environment-multiscatter.slang"

#ifndef ENGINE_SCENE_ENVIRONMENT_SET
#define ENGINE_SCENE_ENVIRONMENT_SET 2
#endif
[[vk::binding(0,ENGINE_SCENE_ENVIRONMENT_SET)]] TextureCube<float4> sceneEnvironmentDiffuse;
[[vk::binding(1,ENGINE_SCENE_ENVIRONMENT_SET)]] TextureCube<float4> sceneEnvironmentSpecular;
#ifndef ENGINE_GLSL_LIT_SURFACE
[[vk::binding(2,ENGINE_SCENE_ENVIRONMENT_SET)]] TextureCube<float4> sceneBackground;
#endif
[[vk::binding(3,ENGINE_SCENE_ENVIRONMENT_SET)]] SamplerState sceneEnvironmentSampler;
struct SceneEnvironmentParameters { float4 lighting; float4 background; };
[[vk::binding(4,ENGINE_SCENE_ENVIRONMENT_SET)]] ConstantBuffer<SceneEnvironmentParameters> sceneEnvironment;
[[vk::binding(5,ENGINE_SCENE_ENVIRONMENT_SET)]] Texture2D<float4> sceneEnvironmentDfg;
struct SceneEnvironmentDraw { float4 draw; float4 inverseViewProjection[4]; };
[[vk::push_constant]] ConstantBuffer<SceneEnvironmentDraw> sceneEnvironmentDraw;

float3 environmentRotateY(float3 direction, float yaw)
{
    float s = sin(yaw), c = cos(yaw);
    return float3(c * direction.x - s * direction.z, direction.y, s * direction.x + c * direction.z);
}

float3 forwardEnvironmentRadiance(float3 base, float metal, float rough, float3 n, float3 v)
{
    float3 normal = environmentRotateY(n, sceneEnvironment.lighting.y);
    float3 bent = environmentBentReflection(reflect(-v, n), n, rough);
    float3 reflected = environmentRotateY(environmentSafeDirection(bent, n), sceneEnvironment.lighting.y);
    float nv = saturate(dot(n, v));
    float3 diffuse = sceneEnvironmentDiffuse.SampleLevel(sceneEnvironmentSampler, normal, 0).rgb;
    float maxMip = sceneEnvironment.lighting.z;
    float lod = sceneEnvironment.lighting.w > 0 ? environmentPerceptualLod(rough, maxMip) : rough * maxMip;
    float3 specular = sceneEnvironmentSpecular.SampleLevel(sceneEnvironmentSampler, reflected, lod).rgb;
    float2 dfg = environmentDecodeDfg(sceneEnvironmentDfg.SampleLevel(sceneEnvironmentSampler, environmentDfgUv(rough, nv), 0));
    float missing = environmentMissingEnergy(dfg);
    float3 dielectric = float3(.04);
    float3 singleDielectric = environmentSingleScatter(dielectric, dfg);
    float3 multiDielectric = environmentMultiScatter(singleDielectric, environmentAverageFresnel(dielectric), missing);
    float3 singleMetal = environmentSingleScatter(base, dfg);
    float3 multiMetal = environmentMultiScatter(singleMetal, environmentAverageFresnel(base), missing);
    float3 single = lerp(singleDielectric, singleMetal, metal);
    float3 multiple = lerp(multiDielectric, multiMetal, metal);
    float3 albedo = environmentDiffuseAlbedo(base, metal, singleDielectric, multiDielectric);
    return (specular * single + diffuse * (multiple + albedo)) * (sceneEnvironment.lighting.x * sceneEnvironmentDraw.draw.x);
}

#ifdef ENGINE_STANDARD_PHYSICAL
struct ForwardCoat
{
    float amount;
    float roughness;
    float3 normal;
};

#ifdef ENGINE_STANDARD_SHEEN
float sheenAlbedo(float cosine, float roughness)
{
    float squared = roughness * roughness;
    float inverse = rcp(roughness + .1);
    float a = -1.9362 + 1.0678 * roughness + .4573 * squared - .8469 * inverse;
    float b = -.6014 + .5538 * roughness - .4670 * squared - .1255 * inverse;
    return saturate(exp(a * cosine + b));
}

float3 sheenDirect(float4 sheen, float nv, float nl, float nh)
{
    float inverseAlpha = rcp(sheen.w * sheen.w);
    float distribution = (2 + inverseAlpha) * pow(max(1 - nh * nh, .0078125), .5 * inverseAlpha) * .1591549430918953;
    float visibility = saturate(rcp(max(4 * (nl + nv - nl * nv), 1e-6)));
    return sheen.rgb * (distribution * visibility);
}

float sheenRemainingEnergy(float4 sheen, float albedo)
{
    return 1 - max(sheen.r, max(sheen.g, sheen.b)) * albedo;
}
#endif

float physicalFresnelWeight(float cosine)
{
    return exp2((-5.55473 * cosine - 6.98316) * cosine);
}

#ifdef ENGINE_STANDARD_EXTRAS
#include "forward-physical-extras.slang"
#define FORWARD_EXTRAS_PARAMETER , ForwardPhysicalExtras extras = {}
#define FORWARD_EXTRAS_ARGUMENT , extras
#else
#define FORWARD_EXTRAS_PARAMETER
#define FORWARD_EXTRAS_ARGUMENT
#endif

float physicalGgx(float rough, float nh, float nl, float nv)
{
    float alpha = rough * rough, a2 = alpha * alpha;
    float denom = nh * nh * (a2 - 1) + 1;
    float distribution = .3183098861837907 * a2 / (denom * denom);
    float gv = nl * sqrt((1 - a2) * nv * nv + a2);
    float gl = nv * sqrt((1 - a2) * nl * nl + a2);
    return distribution * (.5 / max(gv + gl, 1e-6));
}

float coatDirect(ForwardCoat coat, float3 view, float3 light)
{
    if (coat.amount <= 0) return 0;
    float nl = saturate(dot(coat.normal, light));
    if (nl <= 0) return 0;
    float3 h = normalizedOr(view + light, coat.normal);
    float nv = saturate(dot(coat.normal, view)), nh = saturate(dot(coat.normal, h));
    float fresnel = lerp(.04, 1, physicalFresnelWeight(saturate(dot(view, h))));
    return coat.amount * nl * fresnel * physicalGgx(coat.roughness, nh, nl, nv);
}

float coatTransmission(ForwardCoat coat, float3 view)
{
    return 1 - coat.amount * lerp(.04, 1, physicalFresnelWeight(saturate(dot(coat.normal, view))));
}

float3 coatIndirect(ForwardCoat coat, float3 view)
{
    if (coat.amount <= 0) return 0;
    float rough = coat.roughness;
    float3 bent = environmentBentReflection(reflect(-view, coat.normal), coat.normal, rough);
    float3 reflected = environmentRotateY(environmentSafeDirection(bent, coat.normal), sceneEnvironment.lighting.y);
    float maxMip = sceneEnvironment.lighting.z;
    float lod = sceneEnvironment.lighting.w > 0 ? environmentPerceptualLod(rough, maxMip) : rough * maxMip;
    float2 dfg = environmentDecodeDfg(sceneEnvironmentDfg.SampleLevel(sceneEnvironmentSampler,
        environmentDfgUv(rough, saturate(dot(coat.normal, view))), 0));
    return sceneEnvironmentSpecular.SampleLevel(sceneEnvironmentSampler, reflected, lod).rgb
        * (.04 * dfg.x + dfg.y) * (coat.amount * sceneEnvironment.lighting.x * sceneEnvironmentDraw.draw.x);
}

float3 forwardDielectricRadiance(float3 base, float metal, float rough, float3 n, float3 v, float3 dielectricF0, float intensity, float diffuseScale = 1, float4 sheen = float4(0) FORWARD_EXTRAS_PARAMETER)
{
    float yaw = sceneEnvironment.lighting.y;
    float3 diffuse = sceneEnvironmentDiffuse.SampleLevel(sceneEnvironmentSampler, environmentRotateY(n, yaw), 0).rgb;
    float3 reflectionNormal = n;
#ifdef ENGINE_STANDARD_EXTRAS
    reflectionNormal = anisotropicReflectionNormal(n, v, rough, extras);
#endif
    float3 bent = environmentBentReflection(reflect(-v, reflectionNormal), reflectionNormal, rough);
    float3 reflected = environmentRotateY(environmentSafeDirection(bent, n), yaw);
    float maxMip = sceneEnvironment.lighting.z;
    float lod = sceneEnvironment.lighting.w > 0 ? environmentPerceptualLod(rough, maxMip) : rough * maxMip;
    float3 specular = sceneEnvironmentSpecular.SampleLevel(sceneEnvironmentSampler, reflected, lod).rgb;
    float2 dfg = environmentDecodeDfg(sceneEnvironmentDfg.SampleLevel(sceneEnvironmentSampler,
        environmentDfgUv(rough, saturate(dot(n, v))), 0));
    float missing = environmentMissingEnergy(dfg);
    float3 f0 = lerp(dielectricF0, base, metal);
    float f90 = lerp(intensity, 1, metal);
#ifdef ENGINE_STANDARD_EXTRAS
    if (extras.iridescence > 0)
    {
        float nv = saturate(dot(n, v));
        float3 filmedMetal = lerp(base, thinFilmF0(extras.filmMetallic, nv), extras.iridescence);
        dielectricF0 = lerp(dielectricF0, thinFilmF0(extras.filmDielectric, nv), extras.iridescence);
        f0 = lerp(dielectricF0, filmedMetal, metal);
    }
#endif
    float3 single = f0 * dfg.x + f90 * dfg.y;
    float3 multiple = environmentMultiScatter(single, f0 + (f90 - f0) / 21, missing);
    float3 singleDielectric = dielectricF0 * dfg.x + f90 * dfg.y;
    float3 multipleDielectric = environmentMultiScatter(singleDielectric, dielectricF0 + (f90 - dielectricF0) / 21, missing);
    float3 albedo = environmentDiffuseAlbedo(base, metal, singleDielectric, multipleDielectric) * diffuseScale;
#ifdef ENGINE_STANDARD_SHEEN
    float fabricAlbedo = sheenAlbedo(saturate(dot(n, v)), sheen.w);
    albedo = albedo * sheenRemainingEnergy(sheen, fabricAlbedo) + sheen.rgb * fabricAlbedo;
#endif
    return (specular * single + diffuse * (multiple + albedo)) * (sceneEnvironment.lighting.x * sceneEnvironmentDraw.draw.x);
}
#endif
