//------------------------------------------------------------------------------------------------------------------------------
// FidelityFX Super Resolution Sample
//
// Copyright (c) 2021 Advanced Micro Devices, Inc. All rights reserved.
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files(the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and / or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions :
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//------------------------------------------------------------------------------------------------------------------------------
// MIT LICENSE
// ===========
// Copyright (c) 2014 Michal Drobot (for concepts used in "FLOAT APPROXIMATIONS").
// -----------
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation
// files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy,
// modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
// -----------
// The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
// Software.
// -----------
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
// WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.  IN NO EVENT SHALL THE AUTHORS OR
// COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE,
// ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

[[vk::binding(0,0)]] Texture2D<float4> hdrImage;
#ifdef ENGINE_COMPACT_UPSCALE
[[vk::binding(1,0)]] StructuredBuffer<uint> inputWords;
[[vk::binding(2,0)]] RWStructuredBuffer<uint> outputWords;
#else
[[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;
#endif
[[vk::binding(3,0)]] StructuredBuffer<float> auxiliary;
struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
[[vk::push_constant]] ConstantBuffer<Parameters> params18;
#define AF1 float
#define AF2 float2
#define AF3 float3
#define AF4 float4
#define AU1 uint
#define AU2 uint2
#define AU4 uint4
#define ASU2 int2
#define AP1 bool
#define AF1_(x) float(x)
#define AF2_(x) float2(x,x)
#define AF3_(x) float3(x,x,x)
#define AF4_(x) float4(x,x,x,x)
#define AF1_AU1(x) asfloat(x)
#define AF2_AU2(x) asfloat(x)
#define ASatF1(x) saturate(x)
#define AMin3F1(a,b,c) min(min(a,b),c)
#define AMax3F1(a,b,c) max(max(a,b),c)
#define AMin3F3(a,b,c) min(min(a,b),c)
#define AMax3F3(a,b,c) max(max(a,b),c)
#define ARcpF1(x) (1.0/(x))
#define FSR_RCAS_LIMIT (0.25-(1.0/16.0))
float APrxLoRcpF1(float x){return asfloat(0x7ef07ebbu-asuint(x));}
float APrxLoRsqF1(float x){return asfloat(0x5f347d74u-(asuint(x)>>1));}
float APrxMedRcpF1(float x){float b=asfloat(0x7ef19fffu-asuint(x));return b*(-b*x+2.0);}
bool validColor(float4 v){return all((asuint(v)&uint4(0x7f800000u))!=uint4(0x7f800000u))&&all(v.rgb>=0)&&all(v.rgb<=1);}
#ifdef ENGINE_COMPACT_UPSCALE
// Between the two passes a pixel is one word: 10 bits a channel, and the top two bits set where the color was valid.
uint packed(float3 c){uint3 v=uint3(floor(saturate(c)*1023+.5));return v.x|(v.y<<10)|(v.z<<20)|(3u<<30);}
float4 unpacked(uint v){return (v>>30)==0?float4(asfloat(0x7fc00000u)):float4(float(v&1023u),float((v>>10)&1023u),float((v>>20)&1023u),1023)/1023;}
int wordIndex(int2 xy){xy=clamp(xy,int2(0),int2(params18.width-1,params18.height-1));return xy.y*int(params18.width)+xy.x;}
float4 pixel(int2 xy){return unpacked(inputWords[wordIndex(xy)]);}
float4 wide(int2 xy){int i=wordIndex(xy)*4;return float4(asfloat(inputWords[i]),asfloat(inputWords[i+1]),asfloat(inputWords[i+2]),asfloat(inputWords[i+3]));}
// The sixteen pixels around the sample are read once; the four gathers take theirs from here.
static float4 around[16];
float near(int x,int y,int channel){return around[clamp(y+1,0,3)*4+x+1][channel];}
float4 quad(int x,int y,int channel){return float4(near(x,y+1,channel),near(x+1,y+1,channel),near(x+1,y,channel),near(x,y,channel));}
float4 gather_p0(int c){return quad(0,-2,c);} float4 gather_p1(int c){return quad(-1,0,c);} float4 gather_p2(int c){return quad(1,0,c);} float4 gather_p3(int c){return quad(0,2,c);}
#define FsrEasuRF(at) gather_##at(0)
#define FsrEasuGF(at) gather_##at(1)
#define FsrEasuBF(at) gather_##at(2)
#else
float4 pixel(int2 xy){xy=clamp(xy,int2(0),int2(params18.width-1,params18.height-1));uint i=(xy.y*params18.width+xy.x)*4;return float4(inputValues[i],inputValues[i+1],inputValues[i+2],inputValues[i+3]);}
float4 gatherChannel(float2 uv,int channel){int2 a=int2(floor(uv*float2(params18.width,params18.height)-.5));return float4(pixel(a+int2(0,1))[channel],pixel(a+int2(1,1))[channel],pixel(a+int2(1,0))[channel],pixel(a)[channel]);}
float4 FsrEasuRF(float2 uv){return gatherChannel(uv,0);} float4 FsrEasuGF(float2 uv){return gatherChannel(uv,1);} float4 FsrEasuBF(float2 uv){return gatherChannel(uv,2);}
#endif
float4 FsrRcasLoadF(int2 p){return pixel(p);} void FsrRcasInputF(inout float r,inout float g,inout float b){}
 void FsrEasuTapF(
 inout AF3 aC, // Accumulated color, with negative lobe.
 inout AF1 aW, // Accumulated weight.
 AF2 off, // Pixel offset from resolve position to tap.
 AF2 dir, // Gradient direction.
 AF2 len, // Length.
 AF1 lob, // Negative lobe strength.
 AF1 clp, // Clipping point.
 AF3 c){ // Tap color.
  // Rotate offset by direction.
  AF2 v;
  v.x=(off.x*( dir.x))+(off.y*dir.y);
  v.y=(off.x*(-dir.y))+(off.y*dir.x);
  // Anisotropy.
  v*=len;
  // Compute distance^2.
  AF1 d2=v.x*v.x+v.y*v.y;
  // Limit to the window as at corner, 2 taps can easily be outside.
  d2=min(d2,clp);
  // Approximation of lancos2 without sin() or rcp(), or sqrt() to get x.
  //  (25/16 * (2/5 * x^2 - 1)^2 - (25/16 - 1)) * (1/4 * x^2 - 1)^2
  //  |_______________________________________|   |_______________|
  //                   base                             window
  // The general form of the 'base' is,
  //  (a*(b*x^2-1)^2-(a-1))
  // Where 'a=1/(2*b-b^2)' and 'b' moves around the negative lobe.
  AF1 wB=AF1_(2.0/5.0)*d2+AF1_(-1.0);
  AF1 wA=lob*d2+AF1_(-1.0);
  wB*=wB;
  wA*=wA;
  wB=AF1_(25.0/16.0)*wB+AF1_(-(25.0/16.0-1.0));
  AF1 w=wB*wA;
  // Do weighted average.
  aC+=c*w;aW+=w;}
//------------------------------------------------------------------------------------------------------------------------------
 // Accumulate direction and length.
 void FsrEasuSetF(
 inout AF2 dir,
 inout AF1 len,
 AF2 pp,
 AP1 biS,AP1 biT,AP1 biU,AP1 biV,
 AF1 lA,AF1 lB,AF1 lC,AF1 lD,AF1 lE){
  // Compute bilinear weight, branches factor out as predicates are compiler time immediates.
  //  s t
  //  u v
  AF1 w = AF1_(0.0);
  if(biS)w=(AF1_(1.0)-pp.x)*(AF1_(1.0)-pp.y);
  if(biT)w=           pp.x *(AF1_(1.0)-pp.y);
  if(biU)w=(AF1_(1.0)-pp.x)*           pp.y ;
  if(biV)w=           pp.x *           pp.y ;
  // Direction is the '+' diff.
  //    a
  //  b c d
  //    e
  // Then takes magnitude from abs average of both sides of 'c'.
  // Length converts gradient reversal to 0, smoothly to non-reversal at 1, shaped, then adding horz and vert terms.
  AF1 dc=lD-lC;
  AF1 cb=lC-lB;
  AF1 lenX=max(abs(dc),abs(cb));
  lenX=APrxLoRcpF1(lenX);
  AF1 dirX=lD-lB;
  dir.x+=dirX*w;
  lenX=ASatF1(abs(dirX)*lenX);
  lenX*=lenX;
  len+=lenX*w;
  // Repeat for the y axis.
  AF1 ec=lE-lC;
  AF1 ca=lC-lA;
  AF1 lenY=max(abs(ec),abs(ca));
  lenY=APrxLoRcpF1(lenY);
  AF1 dirY=lE-lA;
  dir.y+=dirY*w;
  lenY=ASatF1(abs(dirY)*lenY);
  lenY*=lenY;
  len+=lenY*w;}
//------------------------------------------------------------------------------------------------------------------------------
 void FsrEasuF(
 out AF3 pix,
 AU2 ip, // Integer pixel position in output.
 AU4 con0, // Constants generated by FsrEasuCon().
 AU4 con1,
 AU4 con2,
 AU4 con3){
//------------------------------------------------------------------------------------------------------------------------------
  // Get position of 'f'.
  AF2 pp=AF2(ip)*AF2_AU2(con0.xy)+AF2_AU2(con0.zw);
  AF2 fp=floor(pp);
  pp-=fp;
//------------------------------------------------------------------------------------------------------------------------------
  // 12-tap kernel.
  //    b c
  //  e f g h
  //  i j k l
  //    n o
  // Gather 4 ordering.
  //  a b
  //  r g
  // For packed FP16, need either {rg} or {ab} so using the following setup for gather in all versions,
  //    a b    <- unused (z)
  //    r g
  //  a b a b
  //  r g r g
  //    a b
  //    r g    <- unused (z)
  // Allowing dead-code removal to remove the 'z's.
  AF2 p0=fp*AF2_AU2(con1.xy)+AF2_AU2(con1.zw);
  // These are from p0 to avoid pulling two constants on pre-Navi hardware.
  AF2 p1=p0+AF2_AU2(con2.xy);
  AF2 p2=p0+AF2_AU2(con2.zw);
  AF2 p3=p0+AF2_AU2(con3.xy);
  AF4 bczzR=FsrEasuRF(p0);
  AF4 bczzG=FsrEasuGF(p0);
  AF4 bczzB=FsrEasuBF(p0);
  AF4 ijfeR=FsrEasuRF(p1);
  AF4 ijfeG=FsrEasuGF(p1);
  AF4 ijfeB=FsrEasuBF(p1);
  AF4 klhgR=FsrEasuRF(p2);
  AF4 klhgG=FsrEasuGF(p2);
  AF4 klhgB=FsrEasuBF(p2);
  AF4 zzonR=FsrEasuRF(p3);
  AF4 zzonG=FsrEasuGF(p3);
  AF4 zzonB=FsrEasuBF(p3);
//------------------------------------------------------------------------------------------------------------------------------
  // Simplest multi-channel approximate luma possible (luma times 2, in 2 FMA/MAD).
  AF4 bczzL=bczzB*AF4_(0.5)+(bczzR*AF4_(0.5)+bczzG);
  AF4 ijfeL=ijfeB*AF4_(0.5)+(ijfeR*AF4_(0.5)+ijfeG);
  AF4 klhgL=klhgB*AF4_(0.5)+(klhgR*AF4_(0.5)+klhgG);
  AF4 zzonL=zzonB*AF4_(0.5)+(zzonR*AF4_(0.5)+zzonG);
  // Rename.
  AF1 bL=bczzL.x;
  AF1 cL=bczzL.y;
  AF1 iL=ijfeL.x;
  AF1 jL=ijfeL.y;
  AF1 fL=ijfeL.z;
  AF1 eL=ijfeL.w;
  AF1 kL=klhgL.x;
  AF1 lL=klhgL.y;
  AF1 hL=klhgL.z;
  AF1 gL=klhgL.w;
  AF1 oL=zzonL.z;
  AF1 nL=zzonL.w;
  // Accumulate for bilinear interpolation.
  AF2 dir=AF2_(0.0);
  AF1 len=AF1_(0.0);
  FsrEasuSetF(dir,len,pp,true, false,false,false,bL,eL,fL,gL,jL);
  FsrEasuSetF(dir,len,pp,false,true ,false,false,cL,fL,gL,hL,kL);
  FsrEasuSetF(dir,len,pp,false,false,true ,false,fL,iL,jL,kL,nL);
  FsrEasuSetF(dir,len,pp,false,false,false,true ,gL,jL,kL,lL,oL);
//------------------------------------------------------------------------------------------------------------------------------
  // Normalize with approximation, and cleanup close to zero.
  AF2 dir2=dir*dir;
  AF1 dirR=dir2.x+dir2.y;
  AP1 zro=dirR<AF1_(1.0/32768.0);
  dirR=APrxLoRsqF1(dirR);
  dirR=zro?AF1_(1.0):dirR;
  dir.x=zro?AF1_(1.0):dir.x;
  dir*=AF2_(dirR);
  // Transform from {0 to 2} to {0 to 1} range, and shape with square.
  len=len*AF1_(0.5);
  len*=len;
  // Stretch kernel {1.0 vert|horz, to sqrt(2.0) on diagonal}.
  AF1 stretch=(dir.x*dir.x+dir.y*dir.y)*APrxLoRcpF1(max(abs(dir.x),abs(dir.y)));
  // Anisotropic length after rotation,
  //  x := 1.0 lerp to 'stretch' on edges
  //  y := 1.0 lerp to 2x on edges
  AF2 len2=AF2(AF1_(1.0)+(stretch-AF1_(1.0))*len,AF1_(1.0)+AF1_(-0.5)*len);
  // Based on the amount of 'edge',
  // the window shifts from +/-{sqrt(2.0) to slightly beyond 2.0}.
  AF1 lob=AF1_(0.5)+AF1_((1.0/4.0-0.04)-0.5)*len;
  // Set distance^2 clipping point to the end of the adjustable window.
  AF1 clp=APrxLoRcpF1(lob);
//------------------------------------------------------------------------------------------------------------------------------
  // Accumulation mixed with min/max of 4 nearest.
  //    b c
  //  e f g h
  //  i j k l
  //    n o
  AF3 min4=min(AMin3F3(AF3(ijfeR.z,ijfeG.z,ijfeB.z),AF3(klhgR.w,klhgG.w,klhgB.w),AF3(ijfeR.y,ijfeG.y,ijfeB.y)),
               AF3(klhgR.x,klhgG.x,klhgB.x));
  AF3 max4=max(AMax3F3(AF3(ijfeR.z,ijfeG.z,ijfeB.z),AF3(klhgR.w,klhgG.w,klhgB.w),AF3(ijfeR.y,ijfeG.y,ijfeB.y)),
               AF3(klhgR.x,klhgG.x,klhgB.x));
  // Accumulation.
  AF3 aC=AF3_(0.0);
  AF1 aW=AF1_(0.0);
  FsrEasuTapF(aC,aW,AF2( 0.0,-1.0)-pp,dir,len2,lob,clp,AF3(bczzR.x,bczzG.x,bczzB.x)); // b
  FsrEasuTapF(aC,aW,AF2( 1.0,-1.0)-pp,dir,len2,lob,clp,AF3(bczzR.y,bczzG.y,bczzB.y)); // c
  FsrEasuTapF(aC,aW,AF2(-1.0, 1.0)-pp,dir,len2,lob,clp,AF3(ijfeR.x,ijfeG.x,ijfeB.x)); // i
  FsrEasuTapF(aC,aW,AF2( 0.0, 1.0)-pp,dir,len2,lob,clp,AF3(ijfeR.y,ijfeG.y,ijfeB.y)); // j
  FsrEasuTapF(aC,aW,AF2( 0.0, 0.0)-pp,dir,len2,lob,clp,AF3(ijfeR.z,ijfeG.z,ijfeB.z)); // f
  FsrEasuTapF(aC,aW,AF2(-1.0, 0.0)-pp,dir,len2,lob,clp,AF3(ijfeR.w,ijfeG.w,ijfeB.w)); // e
  FsrEasuTapF(aC,aW,AF2( 1.0, 1.0)-pp,dir,len2,lob,clp,AF3(klhgR.x,klhgG.x,klhgB.x)); // k
  FsrEasuTapF(aC,aW,AF2( 2.0, 1.0)-pp,dir,len2,lob,clp,AF3(klhgR.y,klhgG.y,klhgB.y)); // l
  FsrEasuTapF(aC,aW,AF2( 2.0, 0.0)-pp,dir,len2,lob,clp,AF3(klhgR.z,klhgG.z,klhgB.z)); // h
  FsrEasuTapF(aC,aW,AF2( 1.0, 0.0)-pp,dir,len2,lob,clp,AF3(klhgR.w,klhgG.w,klhgB.w)); // g
  FsrEasuTapF(aC,aW,AF2( 1.0, 2.0)-pp,dir,len2,lob,clp,AF3(zzonR.z,zzonG.z,zzonB.z)); // o
  FsrEasuTapF(aC,aW,AF2( 0.0, 2.0)-pp,dir,len2,lob,clp,AF3(zzonR.w,zzonG.w,zzonB.w)); // n
//------------------------------------------------------------------------------------------------------------------------------
  // Normalize and dering.
  pix=min(max4,max(min4,aC*AF3_(ARcpF1(aW))));}
 void FsrRcasF(
 out AF1 pixR, // Output values, non-vector so port between RcasFilter() and RcasFilterH() is easy.
 out AF1 pixG,
 out AF1 pixB,
 #ifdef FSR_RCAS_PASSTHROUGH_ALPHA
  out AF1 pixA,
 #endif
 AU2 ip, // Integer pixel position in output.
 AU4 con){ // Constant generated by RcasSetup().
  // Algorithm uses minimal 3x3 pixel neighborhood.
  //    b
  //  d e f
  //    h
  ASU2 sp=ASU2(ip);
  AF3 b=FsrRcasLoadF(sp+ASU2( 0,-1)).rgb;
  AF3 d=FsrRcasLoadF(sp+ASU2(-1, 0)).rgb;
  #ifdef FSR_RCAS_PASSTHROUGH_ALPHA
   AF4 ee=FsrRcasLoadF(sp);
   AF3 e=ee.rgb;pixA=ee.a;
  #else
   AF3 e=FsrRcasLoadF(sp).rgb;
  #endif
  AF3 f=FsrRcasLoadF(sp+ASU2( 1, 0)).rgb;
  AF3 h=FsrRcasLoadF(sp+ASU2( 0, 1)).rgb;
  // Rename (32-bit) or regroup (16-bit).
  AF1 bR=b.r;
  AF1 bG=b.g;
  AF1 bB=b.b;
  AF1 dR=d.r;
  AF1 dG=d.g;
  AF1 dB=d.b;
  AF1 eR=e.r;
  AF1 eG=e.g;
  AF1 eB=e.b;
  AF1 fR=f.r;
  AF1 fG=f.g;
  AF1 fB=f.b;
  AF1 hR=h.r;
  AF1 hG=h.g;
  AF1 hB=h.b;
  // Run optional input transform.
  FsrRcasInputF(bR,bG,bB);
  FsrRcasInputF(dR,dG,dB);
  FsrRcasInputF(eR,eG,eB);
  FsrRcasInputF(fR,fG,fB);
  FsrRcasInputF(hR,hG,hB);
  // Luma times 2.
  AF1 bL=bB*AF1_(0.5)+(bR*AF1_(0.5)+bG);
  AF1 dL=dB*AF1_(0.5)+(dR*AF1_(0.5)+dG);
  AF1 eL=eB*AF1_(0.5)+(eR*AF1_(0.5)+eG);
  AF1 fL=fB*AF1_(0.5)+(fR*AF1_(0.5)+fG);
  AF1 hL=hB*AF1_(0.5)+(hR*AF1_(0.5)+hG);
  // Noise detection.
  AF1 nz=AF1_(0.25)*bL+AF1_(0.25)*dL+AF1_(0.25)*fL+AF1_(0.25)*hL-eL;
  nz=ASatF1(abs(nz)*APrxMedRcpF1(AMax3F1(AMax3F1(bL,dL,eL),fL,hL)-AMin3F1(AMin3F1(bL,dL,eL),fL,hL)));
  nz=AF1_(-0.5)*nz+AF1_(1.0);
  // Min and max of ring.
  AF1 mn4R=min(AMin3F1(bR,dR,fR),hR);
  AF1 mn4G=min(AMin3F1(bG,dG,fG),hG);
  AF1 mn4B=min(AMin3F1(bB,dB,fB),hB);
  AF1 mx4R=max(AMax3F1(bR,dR,fR),hR);
  AF1 mx4G=max(AMax3F1(bG,dG,fG),hG);
  AF1 mx4B=max(AMax3F1(bB,dB,fB),hB);
  // Immediate constants for peak range.
  AF2 peakC=AF2(1.0,-1.0*4.0);
  // Limiters, these need to be high precision RCPs.
  AF1 hitMinR=min(mn4R,eR)*ARcpF1(AF1_(4.0)*mx4R);
  AF1 hitMinG=min(mn4G,eG)*ARcpF1(AF1_(4.0)*mx4G);
  AF1 hitMinB=min(mn4B,eB)*ARcpF1(AF1_(4.0)*mx4B);
  AF1 hitMaxR=(peakC.x-max(mx4R,eR))*ARcpF1(AF1_(4.0)*mn4R+peakC.y);
  AF1 hitMaxG=(peakC.x-max(mx4G,eG))*ARcpF1(AF1_(4.0)*mn4G+peakC.y);
  AF1 hitMaxB=(peakC.x-max(mx4B,eB))*ARcpF1(AF1_(4.0)*mn4B+peakC.y);
  AF1 lobeR=max(-hitMinR,hitMaxR);
  AF1 lobeG=max(-hitMinG,hitMaxG);
  AF1 lobeB=max(-hitMinB,hitMaxB);
  AF1 lobe=max(AF1_(-FSR_RCAS_LIMIT),min(AMax3F1(lobeR,lobeG,lobeB),AF1_(0.0)))*AF1_AU1(con.x);
  // Apply noise removal.
  #ifdef FSR_RCAS_DENOISE
   lobe*=nz;
  #endif
  // Resolve, which needs the medium precision rcp approximation to avoid visible tonality changes.
  AF1 rcpL=APrxMedRcpF1(AF1_(4.0)*lobe+AF1_(1.0));
  pixR=(lobe*bR+lobe*dR+lobe*hR+lobe*fR+eR)*rcpL;
  pixG=(lobe*bG+lobe*dG+lobe*hG+lobe*fG+eG)*rcpL;
  pixB=(lobe*bB+lobe*dB+lobe*hB+lobe*fB+eB)*rcpL;
  return;}

#ifdef ENGINE_COMPACT_UPSCALE
float3 displayColor(float3 l){return float3(l.x<=.0031308?l.x*12.92:1.055*pow(l.x,1/2.4)-.055,l.y<=.0031308?l.y*12.92:1.055*pow(l.y,1/2.4)-.055,l.z<=.0031308?l.z*12.92:1.055*pow(l.z,1/2.4)-.055);}
// Mode 4 enlarges into words. Mode 5 sharpens, lays the UI over it and writes the final RGBA8, so no full-size float plane is needed.
[shader("compute")][numthreads(8,8,1)]
void fsrCompactMain(uint3 tid:SV_DispatchThreadID)
{
 if(tid.x>=params18.outWidth||tid.y>=params18.outHeight)return;
 uint index=tid.y*params18.outWidth+tid.x;float3 result;bool ok=true;
 if(params18.mode==4)
 {
  float2 dim=float2(params18.width,params18.height),outDim=float2(params18.outWidth,params18.outHeight),r=1.0/dim;
  uint4 c0=asuint(float4(dim/outDim,.5*dim/outDim-.5)),c1=asuint(float4(r,r.x,-r.y)),c2=asuint(float4(-r.x,2*r.y,r.x,2*r.y)),c3=asuint(float4(0,4*r.y,0,0));
  int2 a=int2(floor(float2(tid.xy)*(dim/outDim)+(.5*dim/outDim-.5)));
  [unroll]for(int i=0;i<16;i++){around[i]=wide(a+int2(i%4-1,i/4-1));ok=ok&&validColor(around[i]);}
  FsrEasuF(result,tid.xy,c0,c1,c2,c3);
  outputWords[index]=ok?packed(result):0;return;
 }
 int2 at=int2(tid.xy);
 ok=validColor(pixel(at))&&validColor(pixel(at+int2(-1,0)))&&validColor(pixel(at+int2(1,0)))&&validColor(pixel(at+int2(0,-1)))&&validColor(pixel(at+int2(0,1)));
 FsrRcasF(result.r,result.g,result.b,tid.xy,uint4(asuint(exp2(-params18.pad2)),0,0,0));
 if(!ok)result=0;
 float2 uv=(float2(at)+.5)/float2(params18.outWidth,params18.outHeight);
 for(uint i=0;i<params18.uiCount;i++){uint j=i*8;float4 rect=float4(auxiliary[j],auxiliary[j+1],auxiliary[j+2],auxiliary[j+3]);if(all(uv>=rect.xy)&&all(uv<rect.xy+rect.zw))result=displayColor(max(float3(auxiliary[j+4],auxiliary[j+5],auxiliary[j+6]),0));}
 uint3 b=uint3(floor(saturate(result)*255+.5));outputWords[index]=b.x|(b.y<<8)|(b.z<<16)|(255u<<24);
}
#else
[shader("compute")][numthreads(8,8,1)]
void fsrMain(uint3 tid:SV_DispatchThreadID){if(tid.x>=params18.outWidth||tid.y>=params18.outHeight)return;float3 result;
if(params18.mode==4){float2 dim=float2(params18.width,params18.height),outDim=float2(params18.outWidth,params18.outHeight),r=1.0/dim;uint4 c0=asuint(float4(dim/outDim,.5*dim/outDim-.5)),c1=asuint(float4(r,r.x,-r.y)),c2=asuint(float4(-r.x,2*r.y,r.x,2*r.y)),c3=asuint(float4(0,4*r.y,0,0));FsrEasuF(result,tid.xy,c0,c1,c2,c3);}
else {uint4 c=uint4(asuint(exp2(-params18.pad2)),0,0,0);FsrRcasF(result.r,result.g,result.b,tid.xy,c);}
bool ok=true;
if(params18.mode==4){float2 q=(float2(tid.xy)+.5)*float2(params18.width,params18.height)/float2(params18.outWidth,params18.outHeight)-.5;int2 a=int2(floor(q));for(int y=-1;y<=2;y++)for(int x=-1;x<=2;x++)ok=ok&&validColor(pixel(a+int2(x,y)));}
else {int2 a=int2(tid.xy);ok=validColor(pixel(a))&&validColor(pixel(a+int2(-1,0)))&&validColor(pixel(a+int2(1,0)))&&validColor(pixel(a+int2(0,-1)))&&validColor(pixel(a+int2(0,1)));}
if(!ok)result=asfloat(uint3(0x7fc00000u));
uint i=(tid.y*params18.outWidth+tid.x)*4;outputValues[i]=result.r;outputValues[i+1]=result.g;outputValues[i+2]=result.b;outputValues[i+3]=1.0;}
#endif
