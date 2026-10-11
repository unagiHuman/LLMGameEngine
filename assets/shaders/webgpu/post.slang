// Shares the Windows Forward tone/sRGB functions; the Web storage image format is explicit.
#include "../w66-forward/forward.slang"
[[vk::binding(0,2)]] Texture2D<float4> webHdr;
[[vk::binding(1,2)]] [[vk::image_format("rgba8")]] WTexture2D<float4> webLdr;
[[vk::binding(2,2)]] Texture2D<float4> webPresent;
[shader("compute")]
[numthreads(8,8,1)]
void toneMain(uint3 tid:SV_DispatchThreadID)
{
 uint width,height;webLdr.GetDimensions(width,height);
 if(tid.x>=width||tid.y>=height)return;
 float3 linear=max(webHdr.Load(int3(tid.xy,0)).rgb,0);
 webLdr.Store(tid.xy,float4(encodeSrgb(linear/(1+linear)),1));
}
struct WebPresentOutput { float4 position:SV_Position; };
[shader("vertex")]
WebPresentOutput presentVertex(uint id:SV_VertexID)
{
 WebPresentOutput o;o.position=float4(id==1?3:-1,id==2?3:-1,0,1);return o;
}
[shader("fragment")]
float4 presentFragment(WebPresentOutput i):SV_Target0
{return webPresent.Load(int3(int2(i.position.xy),0));}
