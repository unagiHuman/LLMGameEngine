#include "standard-pbr-maps.slang"

[[vk::binding(6,0)]] StructuredBuffer<float4> _engineAttributes;

float4 engineVertexColor(uint colorOffset, uint vertexId)
{
    return colorOffset == 0xffffffffu ? float4(1) : _engineAttributes[colorOffset + vertexId];
}

[shader("vertex")]
PbrVertexOutput pbrColorVertex(VertexInput input, uint vertexId : SV_VertexID,
    [[vk::location(14)]] uint3 offsets : TEXCOORD16)
{
    PbrVertexOutput output = pbrVertex(input);
    output.color *= engineVertexColor(offsets.z, vertexId);
    return output;
}

[shader("vertex")]
PbrVertexOutput pbrColorTangentVertex(VertexInput input, [[vk::location(13)]] float4 tangent : TANGENT,
    uint vertexId : SV_VertexID, [[vk::location(14)]] uint3 offsets : TEXCOORD16)
{
    PbrVertexOutput output = pbrTangentVertex(input, tangent);
    output.color *= engineVertexColor(offsets.z, vertexId);
    return output;
}

struct PbrColorShadowOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float alpha : TEXCOORD1;
};

[shader("vertex")]
PbrColorShadowOutput pbrColorMaskVertex(VertexInput input, uint vertexId : SV_VertexID,
    [[vk::location(14)]] uint3 offsets : TEXCOORD16)
{
    return { shadowMain(input), input.uv, input.color.a * engineVertexColor(offsets.z, vertexId).a };
}

[shader("fragment")]
void pbrColorMaskFragment(PbrColorShadowOutput input)
{
    if (baseMap.Sample(baseSampler, standardUv(input.uv, 0)).a * input.alpha < sceneEnvironmentDraw.draw.w)
        discard;
}
