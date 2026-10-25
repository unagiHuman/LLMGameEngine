struct Input { [[vk::location(0)]] float2 position : POSITION; [[vk::location(1)]] float4 color : COLOR0; [[vk::location(2)]] float2 uv : TEXCOORD0; };
struct Output { float4 position : SV_Position; [[vk::location(0)]] float4 color : COLOR0; [[vk::location(1)]] float2 uv : TEXCOORD0; };
[[vk::binding(0,0)]] Texture2D<float4> image;
[[vk::binding(1,0)]] SamplerState imageSampler;
[shader("vertex")]
Output vertexMain(Input input) { Output output; output.position=float4(input.position,0,1); output.color=input.color; output.uv=input.uv; return output; }
[shader("fragment")]
float4 fragmentMain(Output input) : SV_Target0 { return image.SampleLevel(imageSampler,input.uv,0)*input.color; }
