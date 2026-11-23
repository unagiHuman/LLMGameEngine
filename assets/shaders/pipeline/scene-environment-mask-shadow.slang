#include "scene-environment-bindings.slang"
#include "../w66-forward/forward.slang"

struct EnvironmentMaskShadowVertex
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    nointerpolation float alpha : TEXCOORD1;
};

[shader("vertex")]
EnvironmentMaskShadowVertex sceneEnvironmentMaskShadowVertex(VertexInput i)
{
    float4 world = i.position.x*i.m0 + i.position.y*i.m1 + i.position.z*i.m2 + i.m3;
    EnvironmentMaskShadowVertex output;
    output.position = transformRows(world, frame.lightRows);
    output.uv = i.uv;
    output.alpha = i.color.a;
    return output;
}

[shader("fragment")]
void sceneEnvironmentMaskShadowFragment(EnvironmentMaskShadowVertex input)
{
    if (baseMap.Sample(baseSampler, input.uv).a * input.alpha < sceneEnvironmentDraw.draw.w)
        discard;
}
