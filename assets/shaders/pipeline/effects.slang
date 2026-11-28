[[vk::binding(0,0)]] Texture2D<float4> hdrImage;
[[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;
[[vk::binding(3,0)]] StructuredBuffer<float> auxiliary;
struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;
float3 srgb(float3 l) {return float3(l.x<=.0031308?l.x*12.92:1.055*pow(l.x,1/2.4)-.055,l.y<=.0031308?l.y*12.92:1.055*pow(l.y,1/2.4)-.055,l.z<=.0031308?l.z*12.92:1.055*pow(l.z,1/2.4)-.055);}
#ifdef ENGINE_FUSED_TONE_FXAA
groupshared float4 toneTile[18 * 18];
static int2 toneTileOrigin;
float4 toneAt(int2 xy)
{
 int i=(xy.y*p.width+xy.x)*4;
 float3 c=float3(inputValues[i],inputValues[i+1],inputValues[i+2])*p.exposure;
 if(p.mode==1) // explicit profile ACES with its saved exposure
 {
  float3 x=max(c,0);
  float3 numerator=x*(x*2.51+.03);
  float3 denominator=x*(x*2.43+.59)+.14;
  return float4(saturate(srgb(saturate(numerator/denominator))),1);
 }
 float l=dot(c,float3(.2126,.7152,.0722));
 c=max((lerp(float3(l),c,p.saturation)-.18)*p.contrast+.18,0);
 return float4(saturate(srgb(c/(1+c))),1);
}
float4 pixel(int2 xy)
{
 xy=clamp(xy,int2(0),int2(p.width-1,p.height-1));
 int2 offset=xy-toneTileOrigin;
 if(all(offset>=0)&&all(offset<18))return toneTile[offset.y*18+offset.x];
 return toneAt(xy);
}
#else
float4 pixel(int2 xy) { xy=clamp(xy,int2(0),int2(p.width-1,p.height-1));uint i=(xy.y*p.width+xy.x)*4;return float4(inputValues[i],inputValues[i+1],inputValues[i+2],inputValues[i+3]); }
#endif

#ifdef ENGINE_FUSED_EXTRACT_BLOOM
[[vk::binding(4,0)]] RWStructuredBuffer<float4> extractedValues;
groupshared float4 bloomTile[12 * 12];

[shader("compute")]
[numthreads(8,8,1)]
void fusedExtractBloomMain(uint3 tid:SV_DispatchThreadID, uint3 lane:SV_GroupThreadID, uint laneIndex:SV_GroupIndex)
{
 int2 origin=int2(tid.xy)-int2(lane.xy)-2;
 for(uint i=laneIndex;i<12*12;i+=64)
 {
  int2 xy=clamp(origin+int2(i%12,i/12),int2(0),int2(p.width-1,p.height-1));
  bloomTile[i]=hdrImage.Load(int3(xy,0));
 }
 GroupMemoryBarrierWithGroupSync();
 if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
 uint center=(lane.y+2)*12+lane.x+2;
 uint index=tid.y*p.outWidth+tid.x;
 float4 color=bloomTile[center];
 extractedValues[index]=color; // Retain the inspected HDR plane, including alpha.
 float3 bright=0;
 for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++)
  bright+=max(bloomTile[int(center)+y*12+x].rgb-p.threshold,0);
 color.rgb+=bright*(p.intensity/25);
 outputValues[index*4]=color.x;outputValues[index*4+1]=color.y;outputValues[index*4+2]=color.z;outputValues[index*4+3]=color.w;
}
#endif
float4 samplePixel(float2 xy) { float2 q=clamp(xy,float2(0),float2(p.width-1,p.height-1));int2 a=int2(floor(q));float2 f=frac(q);return lerp(lerp(pixel(a),pixel(a+int2(1,0)),f.x),lerp(pixel(a+int2(0,1)),pixel(a+1),f.x),f.y); }
float luma(float3 v){return dot(v,float3(.299,.587,.114));}
bool finite4(float4 v){return all((asuint(v)&uint4(0x7f800000u))!=uint4(0x7f800000u));}
float3 fxaa(int2 xy)
{
 float3 m=pixel(xy).rgb,nw=pixel(xy+int2(-1,-1)).rgb,ne=pixel(xy+int2(1,-1)).rgb,sw=pixel(xy+int2(-1,1)).rgb,se=pixel(xy+int2(1,1)).rgb;
 float lm=luma(m),lnw=luma(nw),lne=luma(ne),lsw=luma(sw),lse=luma(se);float lo=min(lm,min(min(lnw,lne),min(lsw,lse))),hi=max(lm,max(max(lnw,lne),max(lsw,lse)));if(hi-lo<max(.0312,hi*.125))return m;
 float2 dir=float2(-((lnw+lne)-(lsw+lse)),((lnw+lsw)-(lne+lse)));float reduce=max((lnw+lne+lsw+lse)*.25*.125,1.0/128);dir=clamp(dir/(min(abs(dir.x),abs(dir.y))+reduce),float2(-8),float2(8));
 float3 a=.5*(samplePixel(float2(xy)+dir*(1.0/3-.5)).rgb+samplePixel(float2(xy)+dir*(2.0/3-.5)).rgb);float3 b=a*.5+.25*(samplePixel(float2(xy)-dir*.5).rgb+samplePixel(float2(xy)+dir*.5).rgb);float lb=luma(b);return lb<lo||lb>hi?a:b;
}
[shader("compute")]
[numthreads(8,8,1)]
void effectsMain(uint3 tid:SV_DispatchThreadID)
{
 if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;int2 xy=int2(tid.xy);uint index=(tid.y*p.outWidth+tid.x)*4;float4 v=float4(0,0,0,1);
 if(p.mode==0)v=hdrImage.Load(int3(xy,0));
 else if(p.mode==1){v=pixel(xy);float3 bright=0;for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++)bright+=max(pixel(xy+int2(x,y)).rgb-p.threshold,0);v.rgb+=bright*(p.intensity/25);}
 else if(p.mode==2){float3 c=pixel(xy).rgb*p.exposure;float l=dot(c,float3(.2126,.7152,.0722));c=max((lerp(float3(l),c,p.saturation)-.18)*p.contrast+.18,0);v=float4(saturate(srgb(c/(1+c))),1);}
 else if(p.mode==3)v=float4(fxaa(xy),1);
 else if(p.mode==4){
  float2 source=(float2(xy)+.5)*float2(p.width,p.height)/float2(p.outWidth,p.outHeight)-.5;
  v=samplePixel(source);
  if(p.pad1==2){
   float4 l=samplePixel(source+float2(-1,0)),r=samplePixel(source+float2(1,0));
   float4 t=samplePixel(source+float2(0,-1)),b=samplePixel(source+float2(0,1));
   if(!finite4(v)||!finite4(l)||!finite4(r)||!finite4(t)||!finite4(b))v=float4(asfloat(0x7fc00000u));
   else {
    float gx=abs(luma(r.rgb)-luma(l.rgb)),gy=abs(luma(b.rgb)-luma(t.rgb));
    float edge=saturate(abs(gx-gy)*4);float3 along=gx>gy?(t.rgb+b.rgb)*.5:(l.rgb+r.rgb)*.5;
    float3 sharp=v.rgb+(v.rgb-(l.rgb+r.rgb+t.rgb+b.rgb)*.25)*(.15*edge);
    float3 lo=min(v.rgb,min(min(l.rgb,r.rgb),min(t.rgb,b.rgb))),hi=max(v.rgb,max(max(l.rgb,r.rgb),max(t.rgb,b.rgb)));
    v.rgb=clamp(lerp(sharp,along,.1*edge),lo,hi);
   }
  }
  if(p.pad1!=0&&!finite4(v))v=float4(asfloat(0x7fc00000u));
 }
 else if(p.mode==5){v=pixel(xy);float2 uv=(float2(xy)+.5)/float2(p.outWidth,p.outHeight);for(uint i=0;i<p.uiCount;i++){uint j=i*8;float4 rect=float4(auxiliary[j],auxiliary[j+1],auxiliary[j+2],auxiliary[j+3]);if(all(uv>=rect.xy)&&all(uv<rect.xy+rect.zw))v=float4(saturate(srgb(max(float3(auxiliary[j+4],auxiliary[j+5],auxiliary[j+6]),0))),1);}uint4 b=uint4(floor(saturate(v)*255+.5));outputValues[tid.y*p.outWidth+tid.x]=asfloat(b.x|(b.y<<8)|(b.z<<16)|(255u<<24));return;}
 outputValues[index]=v.x;outputValues[index+1]=v.y;outputValues[index+2]=v.z;outputValues[index+3]=v.w;
}

#ifdef ENGINE_FUSED_OUTPUT_PACK
[[vk::binding(4,0)]] RWStructuredBuffer<float> scaledValues;

[shader("compute")]
[numthreads(8,8,1)]
void fusedOutputPackMain(uint3 tid : SV_DispatchThreadID)
{
 if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
 int2 xy=int2(tid.xy);
 float2 source=(float2(xy)+.5)*float2(p.width,p.height)/float2(p.outWidth,p.outHeight)-.5;
 float4 v=samplePixel(source);
 uint offset=tid.y*p.outWidth+tid.x;
 uint index=offset*4;
 // Retain the pre-UI float tensor for public inspection.
 scaledValues[index]=v.x;scaledValues[index+1]=v.y;scaledValues[index+2]=v.z;scaledValues[index+3]=v.w;

 float2 uv=(float2(xy)+.5)/float2(p.outWidth,p.outHeight);
 for(uint i=0;i<p.uiCount;i++)
 {
  uint j=i*8;
  float4 rect=float4(auxiliary[j],auxiliary[j+1],auxiliary[j+2],auxiliary[j+3]);
  if(all(uv>=rect.xy)&&all(uv<rect.xy+rect.zw))
   v=float4(saturate(srgb(max(float3(auxiliary[j+4],auxiliary[j+5],auxiliary[j+6]),0))),1);
 }
 uint4 b=uint4(floor(saturate(v)*255+.5));
 outputValues[offset]=asfloat(b.x|(b.y<<8)|(b.z<<16)|(255u<<24));
}
#endif

#ifdef ENGINE_FUSED_TONE_FXAA
[[vk::binding(4,0)]] RWStructuredBuffer<float4> toneValues;

[shader("compute")]
[numthreads(8,8,1)]
void fusedToneFxaaMain(uint3 group : SV_GroupID, uint3 lane : SV_GroupThreadID, uint laneIndex : SV_GroupIndex)
{
 int2 origin=int2(group.xy)*16;
 toneTileOrigin=origin-1;
 for(uint i=laneIndex;i<18*18;i+=64)
 {
  int2 xy=clamp(toneTileOrigin+int2(i%18,i/18),int2(0),int2(p.width-1,p.height-1));
  toneTile[i]=toneAt(xy);
 }
 GroupMemoryBarrierWithGroupSync();
 // Recompute the uncommon wide FXAA taps that extend past the shared tile.
 // The axial/diagonal taps used to find edges fit in the one-pixel halo.
 for(int dy=0;dy<2;dy++)for(int dx=0;dx<2;dx++)
 {
  int2 xy=origin+int2(lane.xy)+int2(dx,dy)*8;
  if(xy.x>=int(p.outWidth)||xy.y>=int(p.outHeight))continue;
  uint index=xy.y*p.outWidth+xy.x;
  toneValues[index]=pixel(xy);
  float3 color=fxaa(xy);
  outputValues[index*4]=color.x;outputValues[index*4+1]=color.y;outputValues[index*4+2]=color.z;outputValues[index*4+3]=1;
 }
}
#endif
