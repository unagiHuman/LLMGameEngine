#include "scene-environment-bindings.slang"
#include "hdr.slang"
#ifdef ENGINE_FORWARD_SCENE_LIGHTS
#include "scene-environment-lights-surface.slang"
#else
#include "scene-environment-surface.slang"
#endif

[shader("fragment")]
FragmentOutput sceneEnvironmentFragment(VertexOutput i)
{
    float2 engineHdrPlane = engineHdrReceiverPlane(i.world);
    float4 sampled = baseMap.Sample(baseSampler, i.uv);
    float3 base = (sceneEnvironmentDraw.draw.y > 0 ? sampled.rgb : decodeSrgb(sampled.rgb)) * i.color.rgb;
    float metallic = i.material.x, roughness = max(i.material.y, .045);
    float3 n = normalizedOr(i.normal, float3(0,0,1));
    float3 linear = forwardEnvironmentSurface(base, metallic, roughness, n, i.world, engineHdrPlane) * frame.eyeExposure.w;
    float opacity = sampled.a * i.color.a;
    if (sceneEnvironmentDraw.draw.w >= 0 && opacity < sceneEnvironmentDraw.draw.w) discard;
    FragmentOutput output;
    output.color = float4(max(linear, 0), sceneEnvironmentDraw.draw.z > 0 ? opacity : 1);
    output.objectId = i.objectId;
    return output;
}

[shader("fragment")]
FragmentOutput sceneEnvironmentFacingFragment(VertexOutput input, bool front : SV_IsFrontFace)
{
    input.normal *= front ? 1 : -1;
    return sceneEnvironmentFragment(input);
}
