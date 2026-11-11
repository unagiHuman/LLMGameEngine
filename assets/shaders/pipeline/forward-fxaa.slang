// Display-referred RGBA8 Forward attachment. Read-only source and packed RGBA8 destination.
[[vk::binding(0,0)]] Texture2D<float4> sourceImage;
[[vk::binding(1,0)]] RWStructuredBuffer<uint> outputPixels;
struct Parameters { uint width, height; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;
float4 pixel(int2 xy) { return sourceImage.Load(int3(clamp(xy,int2(0),int2(p.width-1,p.height-1)),0)); }
float4 samplePixel(float2 xy) {
    float2 q=clamp(xy,float2(0),float2(p.width-1,p.height-1));int2 a=int2(floor(q));float2 f=frac(q);
    return lerp(lerp(pixel(a),pixel(a+int2(1,0)),f.x),lerp(pixel(a+int2(0,1)),pixel(a+1),f.x),f.y);
}
float luma(float3 v){return dot(v,float3(.299,.587,.114));}
[shader("compute")]
[numthreads(8,8,1)]
void forwardFxaaMain(uint3 tid:SV_DispatchThreadID) {
    if(tid.x>=p.width||tid.y>=p.height)return; int2 xy=int2(tid.xy);
    float4 center=pixel(xy);float3 m=center.rgb,nw=pixel(xy+int2(-1,-1)).rgb,ne=pixel(xy+int2(1,-1)).rgb,sw=pixel(xy+int2(-1,1)).rgb,se=pixel(xy+int2(1,1)).rgb;
    float lm=luma(m),lnw=luma(nw),lne=luma(ne),lsw=luma(sw),lse=luma(se);float lo=min(lm,min(min(lnw,lne),min(lsw,lse))),hi=max(lm,max(max(lnw,lne),max(lsw,lse)));
    float3 result=m;
    if(hi-lo>=max(.0312,hi*.125)) {
        float2 dir=float2(-((lnw+lne)-(lsw+lse)),((lnw+lsw)-(lne+lse)));float reduce=max((lnw+lne+lsw+lse)*.25*.125,1.0/128);dir=clamp(dir/(min(abs(dir.x),abs(dir.y))+reduce),float2(-8),float2(8));
        float3 a=.5*(samplePixel(float2(xy)+dir*(1.0/3-.5)).rgb+samplePixel(float2(xy)+dir*(2.0/3-.5)).rgb);float3 b=a*.5+.25*(samplePixel(float2(xy)-dir*.5).rgb+samplePixel(float2(xy)+dir*.5).rgb);float lb=luma(b);result=lb<lo||lb>hi?a:b;
    }
    uint4 v=uint4(floor(saturate(float4(result,center.a))*255+.5));outputPixels[tid.y*p.width+tid.x]=v.x|(v.y<<8)|(v.z<<16)|(v.w<<24);
}
