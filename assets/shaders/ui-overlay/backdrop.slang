// backdrop-filter: what is drawn under a quad of the HTML screen, blurred along one axis after the other, then put back in the shape of the quad.
struct Input { float4 position : SV_Position; [[vk::location(0)]] float4 color : COLOR0; [[vk::location(1)]] float2 uv : TEXCOORD0; };
struct Push
{
    float4 region;            // the area in the target: x, y, width, height
    float4 source;            // its size in the texels of the picture that is read, then the size of that picture (its level)
    float4 blur;              // across, down, deviation in those texels, level
    float4 red, green, blue;  // the colour matrix and what is added
};
[[vk::push_constant]] Push push;
[[vk::binding(0,0)]] Texture2D<float4> image;
[[vk::binding(1,0)]] SamplerState imageSampler;
[[vk::binding(0,1)]] Texture2D<float4> shape;
[[vk::binding(1,1)]] SamplerState shapeSampler;

// Beyond the area its picture goes on mirrored, as in Chrome.
float4 at(float2 p)
{
    float2 size = push.source.xy, q = abs(p); q = q - 2 * size * floor(q / (2 * size)); q = min(q, 2 * size - q);
    return image.SampleLevel(imageSampler, clamp(q, 0.5, size - 0.5) / push.source.zw, push.blur.w);
}
[shader("fragment")]
float4 blurMain(Input input) : SV_Target0
{
    float2 p = input.position.xy; float s = push.blur.z, k = -0.5 / (s * s), sum = 1; float3 c = at(p).rgb; int reach = int(ceil(3 * s));
    // Two texels with one read, between them by their weights.
    for (int i = 1; i <= reach; i += 2)
    {
        float a = exp(k * i * i), b = exp(k * (i + 1) * (i + 1)), w = a + b; float2 d = push.blur.xy * (i + b / w);
        c += (at(p + d).rgb + at(p - d).rgb) * w; sum += 2 * w;
    }
    return float4(c / sum, 1);
}
[shader("fragment")]
float4 backdropMain(Input input) : SV_Target0
{
    float4 c = float4(at((input.position.xy - push.region.xy) / push.region.zw * push.source.xy).rgb, 1);
    return float4(saturate(float3(dot(push.red, c), dot(push.green, c), dot(push.blue, c))), shape.SampleLevel(shapeSampler, input.uv, 0).a * input.color.a);
}
