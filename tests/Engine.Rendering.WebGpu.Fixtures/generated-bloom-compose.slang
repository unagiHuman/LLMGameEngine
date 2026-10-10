// Generated Shader IR schema 24. Explicit scoped Compute conditionals and finite literal proof policy.
float _engineSampleDivide(float a, float b);
float2 _engineSampleDivide(float2 a, float2 b);
float3 _engineSampleDivide(float3 a, float3 b);
float4 _engineSampleDivide(float4 a, float4 b);
float4 _engineSample_bloomNarrow(float2 uv, float lod);
float4 _engineSample_bloomWide(float2 uv, float lod);
float3 _engineEncodeSrgb(float3 c) { return float3(c.x<=0.0031308?c.x*12.92:1.055*pow(c.x,1.0/2.4)-0.055,c.y<=0.0031308?c.y*12.92:1.055*pow(c.y,1.0/2.4)-0.055,c.z<=0.0031308?c.z*12.92:1.055*pow(c.z,1.0/2.4)-0.055); }
float4 bloomComposite(float4 source, float4 narrow, float4 wide, float intensity, float fraction) { return ((all((asuint(source)&2139095040)!=2139095040)&&all(source.rgb>=0.0)&&all(source.rgb<=65504.0)&&source.a>=0.0&&source.a<=1.0&&all((asuint(narrow)&2139095040)!=2139095040)&&all((asuint(wide)&2139095040)!=2139095040)&&all(narrow.rgb>=0.0)&&all(wide.rgb>=0.0)&&narrow.a==0.0&&wide.a==0.0?float4(source.rgb+intensity*((1.0-fraction)*narrow.rgb+fraction*wide.rgb),source.a):float4(asfloat(2143289344)))); }
float4 multiScaleBloomComposeMain(float2 uv, float4 color)
{
    float2 _engineN0 = uv;
    float4 _engineN1 = color;
    float _engineN2 = 0.0;
    float4 _engineN3 = _engineSample_bloomNarrow(_engineN0, _engineN2);
    float _engineN4 = 0.0;
    float4 _engineN5 = _engineSample_bloomWide(_engineN0, _engineN4);
    float _engineN6 = 0.62;
    float _engineN7 = 0.4;
    float4 _engineN8 = bloomComposite(_engineN1,_engineN3,_engineN5,_engineN6,_engineN7);
    return _engineN8;
}

[[vk::binding(0,0)]] Texture2D<float> depthValues;
[[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
[[vk::binding(2,0)]] RWStructuredBuffer<uint> outputValues;
[[vk::binding(3,0)]] StructuredBuffer<float> uniformValues;
[[vk::binding(4,0)]] StructuredBuffer<float> auxValues;
static bool _engineSampleInvalid; bool _engineSampleFinite(float v){return (asuint(v)&0x7f800000u)!=0x7f800000u;} bool _engineSampleFinite(float2 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);} bool _engineSampleFinite(float3 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);} bool _engineSampleFinite(float4 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
[noinline] float _engineSampleDivide(float a,float b){if(!_engineSampleFinite(a)||!_engineSampleFinite(b)||((asuint(b)&0x7fffffffu)==0)){_engineSampleInvalid=true;return float(0);}return a/b;}
[noinline] float2 _engineSampleDivide(float2 a,float2 b){if(!_engineSampleFinite(a)||!_engineSampleFinite(b)||any((asuint(b)&0x7fffffffu)==0)){_engineSampleInvalid=true;return float2(0);}return a/b;}
[noinline] float3 _engineSampleDivide(float3 a,float3 b){if(!_engineSampleFinite(a)||!_engineSampleFinite(b)||any((asuint(b)&0x7fffffffu)==0)){_engineSampleInvalid=true;return float3(0);}return a/b;}
[noinline] float4 _engineSampleDivide(float4 a,float4 b){if(!_engineSampleFinite(a)||!_engineSampleFinite(b)||any((asuint(b)&0x7fffffffu)==0)){_engineSampleInvalid=true;return float4(0);}return a/b;}
int _engineSampleIndex(int i,int size,bool repeat){return repeat?(i<0?i+size:(i>=size?i-size:i)):clamp(i,0,size-1);}
[[vk::binding(5,0)]] StructuredBuffer<float4> sampleResource0;
float4 _engineSampleLevel0(float2 uv,int level){ int width=max(1,int(uniformValues[0])>>level),height=max(1,int(uniformValues[1])>>level); bool repeat=uniformValues[4]!=0; uv=repeat?frac(uv):saturate(uv);float2 xy=uv*float2(width,height);
if(uniformValues[3]==0){int x=_engineSampleIndex(int(floor(xy.x)),width,repeat),y=_engineSampleIndex(int(floor(xy.y)),height,repeat);return sampleResource0[y*width+x];}
xy-=.5;int2 origin=int2(floor(xy));float2 weight=frac(xy);int x0=_engineSampleIndex(origin.x,width,repeat),x1=_engineSampleIndex(origin.x+1,width,repeat),y0=_engineSampleIndex(origin.y,height,repeat),y1=_engineSampleIndex(origin.y+1,height,repeat);
return lerp(lerp(sampleResource0[y0*width+x0],sampleResource0[y0*width+x1],weight.x),lerp(sampleResource0[y1*width+x0],sampleResource0[y1*width+x1],weight.x),weight.y);}
float4 _engineSample_bloomNarrow(float2 uv,float lod){if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)){_engineSampleInvalid=true;return float4(0);}lod=clamp(lod,0,uniformValues[2]-1);if(uniformValues[3]==0)return _engineSampleLevel0(uv,int(floor(lod+.5))); int lo=int(floor(lod)),hi=min(lo+1,int(uniformValues[2])-1);return lerp(_engineSampleLevel0(uv,lo),_engineSampleLevel0(uv,hi),lod-lo);}
[[vk::binding(6,0)]] StructuredBuffer<float4> sampleResource1;
float4 _engineSampleLevel1(float2 uv,int level){ int width=max(1,int(uniformValues[16])>>level),height=max(1,int(uniformValues[17])>>level); bool repeat=uniformValues[20]!=0; uv=repeat?frac(uv):saturate(uv);float2 xy=uv*float2(width,height);
if(uniformValues[19]==0){int x=_engineSampleIndex(int(floor(xy.x)),width,repeat),y=_engineSampleIndex(int(floor(xy.y)),height,repeat);return sampleResource1[y*width+x];}
xy-=.5;int2 origin=int2(floor(xy));float2 weight=frac(xy);int x0=_engineSampleIndex(origin.x,width,repeat),x1=_engineSampleIndex(origin.x+1,width,repeat),y0=_engineSampleIndex(origin.y,height,repeat),y1=_engineSampleIndex(origin.y+1,height,repeat);
return lerp(lerp(sampleResource1[y0*width+x0],sampleResource1[y0*width+x1],weight.x),lerp(sampleResource1[y1*width+x0],sampleResource1[y1*width+x1],weight.x),weight.y);}
float4 _engineSample_bloomWide(float2 uv,float lod){if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)){_engineSampleInvalid=true;return float4(0);}lod=clamp(lod,0,uniformValues[18]-1);if(uniformValues[19]==0)return _engineSampleLevel1(uv,int(floor(lod+.5))); int lo=int(floor(lod)),hi=min(lo+1,int(uniformValues[18])-1);return lerp(_engineSampleLevel1(uv,lo),_engineSampleLevel1(uv,hi),lod-lo);}
struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;
[shader("compute")]
[numthreads(8,8,1)]
void authoredMain(uint3 tid:SV_DispatchThreadID)
{
    if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
    uint index=(tid.y*p.outWidth+tid.x)*4;
    float4 color=float4(inputValues[index],inputValues[index+1],inputValues[index+2],inputValues[index+3]);
    float4 auxColor=float4(auxValues[index],auxValues[index+1],auxValues[index+2],auxValues[index+3]);
    float depth=depthValues.Load(int3(tid.xy,0));
    float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
    _engineSampleInvalid=false;
    float4 result=multiScaleBloomComposeMain(uv,color);
    uint4 bits=(_engineSampleInvalid||!_engineSampleFinite(result))?uint4(0x7fc00000u):asuint(result);
    outputValues[index]=bits.x;outputValues[index+1]=bits.y;outputValues[index+2]=bits.z;outputValues[index+3]=bits.w;
}
