#include "environment-multiscatter.slang"

[[vk::binding(0,2)]] TextureCube<float4> sceneEnvironmentDiffuse;
[[vk::binding(1,2)]] TextureCube<float4> sceneEnvironmentSpecular;
[[vk::binding(2,2)]] TextureCube<float4> sceneBackground;
[[vk::binding(3,2)]] SamplerState sceneEnvironmentSampler;
struct SceneEnvironmentParameters { float4 lighting; float4 background; };
[[vk::binding(4,2)]] ConstantBuffer<SceneEnvironmentParameters> sceneEnvironment;
[[vk::binding(5,2)]] Texture2D<float4> sceneEnvironmentDfg;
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
