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
float3 forwardDielectricRadiance(float3 base, float metal, float rough, float3 n, float3 v, float3 dielectricF0, float intensity)
{
    float yaw = sceneEnvironment.lighting.y;
    float3 diffuse = sceneEnvironmentDiffuse.SampleLevel(sceneEnvironmentSampler, environmentRotateY(n, yaw), 0).rgb;
    float3 bent = environmentBentReflection(reflect(-v, n), n, rough);
    float3 reflected = environmentRotateY(environmentSafeDirection(bent, n), yaw);
    float maxMip = sceneEnvironment.lighting.z;
    float lod = sceneEnvironment.lighting.w > 0 ? environmentPerceptualLod(rough, maxMip) : rough * maxMip;
    float3 specular = sceneEnvironmentSpecular.SampleLevel(sceneEnvironmentSampler, reflected, lod).rgb;
    float2 dfg = environmentDecodeDfg(sceneEnvironmentDfg.SampleLevel(sceneEnvironmentSampler,
        environmentDfgUv(rough, saturate(dot(n, v))), 0));
    float missing = environmentMissingEnergy(dfg);
    float3 f0 = lerp(dielectricF0, base, metal);
    float f90 = lerp(intensity, 1, metal);
    float3 single = f0 * dfg.x + f90 * dfg.y;
    float3 multiple = environmentMultiScatter(single, f0 + (f90 - f0) / 21, missing);
    float3 singleDielectric = dielectricF0 * dfg.x + f90 * dfg.y;
    float3 multipleDielectric = environmentMultiScatter(singleDielectric, dielectricF0 + (f90 - dielectricF0) / 21, missing);
    float3 albedo = environmentDiffuseAlbedo(base, metal, singleDielectric, multipleDielectric);
    return (specular * single + diffuse * (multiple + albedo)) * (sceneEnvironment.lighting.x * sceneEnvironmentDraw.draw.x);
}
#endif
