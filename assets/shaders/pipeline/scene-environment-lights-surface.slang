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
