struct VertexInput { [[vk::location(0)]] float2 position : POSITION; [[vk::location(1)]] float2 uv : TEXCOORD0; };
struct VertexOutput { float4 position : SV_Position; [[vk::location(0)]] float2 uv : TEXCOORD0; };
[[vk::binding(0,0)]] Texture2D<float4> image;
[[vk::binding(1,0)]] SamplerState nearestClamp;
[shader("vertex")]
VertexOutput vertexMain(VertexInput input)
{
    VertexOutput output;
    output.position=float4(input.position,0,1);output.uv=input.uv;return output;
}
[shader("fragment")]
float4 fragmentMain(VertexOutput input) : SV_Target0 { return image.Sample(nearestClamp,input.uv); }
