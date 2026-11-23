#include "environment-brdf.slang"

[[vk::binding(0,2)]] TextureCube<float4> sceneEnvironmentDiffuse;
[[vk::binding(1,2)]] TextureCube<float4> sceneEnvironmentSpecular;
[[vk::binding(2,2)]] TextureCube<float4> sceneBackground;
[[vk::binding(3,2)]] SamplerState sceneEnvironmentSampler;
struct SceneEnvironmentParameters { float4 lighting; float4 background; };
[[vk::binding(4,2)]] ConstantBuffer<SceneEnvironmentParameters> sceneEnvironment;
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
    float3 reflected = environmentRotateY(reflect(-v, n), sceneEnvironment.lighting.y);
    float nv = saturate(dot(n, v));
    float3 diffuse = sceneEnvironmentDiffuse.SampleLevel(sceneEnvironmentSampler, normal, 0).rgb;
    float3 specular = sceneEnvironmentSpecular.SampleLevel(sceneEnvironmentSampler, reflected, rough * sceneEnvironment.lighting.z).rgb;
    return (diffuse * environmentDiffuseWeight(base, metal, rough, nv)
        + specular * environmentSpecularWeight(base, metal, rough, nv))
        * (sceneEnvironment.lighting.x * sceneEnvironmentDraw.draw.x);
}
