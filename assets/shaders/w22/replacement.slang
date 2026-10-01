struct VertexOutput { float4 position : SV_Position; [[vk::location(0)]] float2 uv : TEXCOORD0; };
[[vk::binding(0,0)]] Texture2D<float4> image;
[[vk::binding(1,0)]] SamplerState nearestClamp;
[shader("fragment")]
float4 fragmentMain(VertexOutput input) : SV_Target0 { return image.Sample(nearestClamp,input.uv).bgra; }
