#include "scene-environment-bindings.slang"
#include "../w66-forward/forward.slang"

struct BackgroundVertex { float4 position : SV_Position; float2 ndc : TEXCOORD0; };

[shader("vertex")]
BackgroundVertex environmentBackgroundVertex(uint index : SV_VertexID)
{
    float2 ndc = float2((index << 1) & 2, index & 2) * 2.0 - 1.0;
    BackgroundVertex output;
    output.position = float4(ndc, 1, 1);
    output.ndc = ndc;
    return output;
}

[shader("fragment")]
float4 environmentBackgroundFragment(BackgroundVertex input) : SV_Target0
{
    float4 far = transformRows(float4(input.ndc, 1, 1), sceneEnvironmentDraw.inverseViewProjection);
    float3 ray = frame.viewDirectionOrtho.w > 0 ? -frame.viewDirectionOrtho.xyz
        : far.xyz - frame.eyeExposure.xyz * far.w;
    ray = environmentRotateY(ray, sceneEnvironment.background.y);
    float3 color = sceneBackground.SampleLevel(sceneEnvironmentSampler, ray, sceneEnvironment.background.z).rgb;
    return float4(color * (sceneEnvironment.background.x * frame.eyeExposure.w), 1);
}
