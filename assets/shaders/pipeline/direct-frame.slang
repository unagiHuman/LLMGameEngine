// Compiled by eng/generate-direct-frame.ps1. FXAA uses the same sampling math
// as effects.slang, with pixel() reading the preceding color attachment.
[[vk::binding(0,0)]] Texture2D<float4> source;
#ifdef ENGINE_HDR_INPUT
[[vk::binding(2,0)]] RWStructuredBuffer<float4> outputPixels;
#else
[[vk::binding(1,0)]] StructuredBuffer<float4> inputPixels;
#endif
struct Settings {
    uint width, height, outWidth, outHeight;
    uint mode, fromBuffer, bloom, intermediate;
    float threshold, intensity, exposure, contrast;
    float saturation, red, green, blue;
};
[[vk::push_constant]] ConstantBuffer<Settings> p;

#ifdef ENGINE_TILED_FXAA
float3 aces(float3 exposed);
[[vk::binding(0,1)]] [[vk::image_format("rgba8")]] RWTexture2D<float4> displayPixels;
groupshared float3 tile[24*24];
static int2 origin;
float3 loadDisplay(int2 xy)
{
    xy = clamp(xy, int2(0), int2(p.width-1,p.height-1));
    float3 c = inputPixels[xy.y*p.width+xy.x].rgb;
    return p.mode == 4 ? aces(c*p.exposure) : c;
}
#endif

float4 pixel(int2 xy)
{
#ifdef ENGINE_TILED_FXAA
    // FXAA reaches +/-4 pixels. The next bilinear tap at exactly +4 has zero weight.
    int2 at = clamp(xy - origin, 0, 23);
    return float4(tile[at.y*24+at.x],1);
#else
    xy = clamp(xy, int2(0), int2(p.width-1,p.height-1));
#ifndef ENGINE_HDR_INPUT
    if (p.fromBuffer != 0) return inputPixels[xy.y*p.width+xy.x];
#endif
    return source.Load(int3(xy,0));
#endif
}

// ENGINE_SAMPLE_AND_FXAA

#ifdef ENGINE_HDR_INPUT
// A display-space author may require a Float4 input. Write just that
// declared buffer, without exporting a second copy at render resolution.
[shader("compute")]
[numthreads(8,8,1)]
void main(uint3 tid:SV_DispatchThreadID)
{
    if (tid.x >= p.outWidth || tid.y >= p.outHeight) return;
    float2 q = (float2(tid.xy)+.5)*float2(p.width,p.height)/float2(p.outWidth,p.outHeight)-.5;
    float4 v = samplePixel(q);
    outputPixels[tid.y*p.outWidth+tid.x] = finite4(v) ? v : float4(asfloat(0x7fc00000u));
}
#else
float3 encode(float3 linear, float exponent)
{
    float3 c = max(linear,0);
    float3 hi = pow(c,exponent)*1.055-.055;
    return float3(c.x<=.0031308 ? c.x*12.92 : hi.x,
                  c.y<=.0031308 ? c.y*12.92 : hi.y,
                  c.z<=.0031308 ? c.z*12.92 : hi.z);
}

float3 aces(float3 exposed)
{
    float3 x = max(exposed,0);
    return saturate(encode(saturate((x*(x*2.51+.03))/(x*(x*2.43+.59)+.14)),1/2.4));
}

float3 display(int2 xy)
{
    if (p.mode == 6) return encode(float3(p.red,p.green,p.blue),1/2.4);
#ifdef ENGINE_DIRECT_FXAA
    return fxaa(xy);
#else
    if (p.mode == 5) {
        float2 q = (float2(xy)+.5)*float2(p.width,p.height)/float2(p.outWidth,p.outHeight)-.5;
        return samplePixel(q).rgb;
    }
    float3 c = pixel(xy).rgb;
    if (p.mode == 0) return c;
    if (p.mode == 1) return encode(c,1/2.4);
    if (p.mode == 2) return encode(c,.41666);
    if (p.bloom != 0) {
        float3 bright = 0;
        for (int y=-2;y<=2;y++)
            for (int x=-2;x<=2;x++)
                bright += max(pixel(xy+int2(x,y)).rgb-p.threshold,0);
        c += bright*(p.intensity/25);
    }
    c *= p.exposure;
    if (p.mode == 4) return aces(c);
    float l = dot(c,float3(.2126,.7152,.0722));
    c = max((lerp(float3(l),c,p.saturation)-.18)*p.contrast+.18,0);
    return saturate(encode(c/(1+c),1/2.4));
#endif
}

#ifdef ENGINE_TILED_FXAA
[shader("compute")]
[numthreads(16,16,1)]
void main(uint3 tid:SV_DispatchThreadID, uint3 group:SV_GroupID, uint lane:SV_GroupIndex)
{
    // Start with the rows most recently written by the previous compute pass.
    // Store unquantized display RGB so the FXAA threshold sees the same values.
    uint2 base = uint2(group.x, (p.height-1)/16-group.y)*16;
    origin = int2(base) - 4;
    for (uint i=lane; i<24*24; i+=256) tile[i] = loadDisplay(origin + int2(i%24,i/24));
    GroupMemoryBarrierWithGroupSync();
    uint2 xy = base + tid.xy%16;
    if (xy.x>=p.width || xy.y>=p.height) return;
    float3 rgb = fxaa(int2(xy));
    displayPixels[xy] = float4(floor(saturate(rgb)*255+.5)/255,1);
}
#else
[shader("fragment")]
float4 main(float4 position:SV_Position) : SV_Target0
{
    float3 c = display(int2(position.xy));
    // Bare Forward FXAA retains the input alpha, the HDR pipeline emits opaque RGBA.
    float alpha = p.bloom == 2 ? pixel(int2(position.xy)).a : 1;
    return float4(p.intermediate != 0 ? c : floor(saturate(c)*255+.5)/255,alpha);
}
#endif
#endif
