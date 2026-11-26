#define forwardEnvironmentSurface legacyEnvironmentSurface
#include "scene-environment-surface.slang"
#undef forwardEnvironmentSurface
#include "forward-scene-lights.slang"

float3 forwardEnvironmentSurface(float3 base, float metallic, float roughness, float3 normal, float3 world,
    float2 receiverPlane, float occlusion = 1)
{
    float3 view = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, normal)
        : normalizedOr(frame.eyeExposure.xyz - world, normal);
    return legacyEnvironmentSurface(base, metallic, roughness, normal, world, receiverPlane, occlusion)
        + forwardSceneLightContribution(base, metallic, roughness, normal, view, world, occlusion);
}

#ifdef ENGINE_STANDARD_PHYSICAL
float3 forwardDielectricSurface(float3 base, float metal, float rough, float3 n, float3 world,
    float2 receiverPlane, float occlusion, float3 dielectricF0, float intensity, ForwardCoat coat, float diffuseScale = 1, float4 sheen = float4(0) FORWARD_EXTRAS_PARAMETER)
{
    float3 v = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, n)
        : normalizedOr(frame.eyeExposure.xyz - world, n);
    return forwardDielectricCamera(base, metal, rough, n, v, world, receiverPlane, occlusion, dielectricF0, intensity, coat, diffuseScale, sheen FORWARD_EXTRAS_ARGUMENT)
        + forwardSceneLightContribution(base, metal, rough, n, v, world, occlusion, true, dielectricF0, intensity, coat, diffuseScale, sheen FORWARD_EXTRAS_ARGUMENT);
}
#endif
