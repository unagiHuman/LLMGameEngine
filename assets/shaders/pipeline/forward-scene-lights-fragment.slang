#if ENGINE_FORWARD_HDR_ALPHA
#include "hdr-alpha.slang"
#else
#include "hdr.slang"
#endif
#include "forward-scene-lights.slang"

FragmentOutput sceneLightsOutput(VertexOutput input)
{
    FragmentOutput result = fragmentHdrMain(input);
    float3 base = decodeSrgb(baseMap.Sample(baseSampler, input.uv).rgb) * input.color.rgb;
    float3 normal = normalizedOr(input.normal, float3(0, 0, 1));
    float3 view = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, normal)
        : normalizedOr(frame.eyeExposure.xyz - input.world, normal);
    result.color.rgb += forwardSceneLightContribution(base, input.material.x, max(input.material.y, .045), normal, view, input.world, 1)
        * frame.eyeExposure.w;
#if !ENGINE_FORWARD_HDR_ALPHA && !ENGINE_FORWARD_HDR
    result.color.rgb = encodeSrgb(result.color.rgb / (1 + result.color.rgb));
#endif
    return result;
}

[shader("fragment")]
FragmentOutput sceneLightsFragment(VertexOutput input)
{
    return sceneLightsOutput(input);
}

[shader("fragment")]
FragmentOutput sceneLightsFacingFragment(VertexOutput input, bool front : SV_IsFrontFace)
{
    input.normal *= front ? 1 : -1;
    return sceneLightsOutput(input);
}
