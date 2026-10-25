// Opt-in HDR variant; the legacy forward entry point and its reload contract stay intact.
#include "../w66-forward/forward.slang"
float2 engineHdrReceiverPlane(float3 position)
{
 float4 clip=transformRows(float4(position,1),frame.lightRows);
 float3 p=clip.xyz/(abs(clip.w)>1e-20?clip.w:1);float2 uv=p.xy*.5+.5;
 // Compare each nearest texel against the receiver plane at that texel's centre.
 // A centre-depth comparison at every PCF tap makes a tilted, unoccluded face shadow itself.
 float2 du=ddx(uv),dv=ddy(uv);float dzdu=ddx(p.z),dzdv=ddy(p.z);
 float determinant=du.x*dv.y-du.y*dv.x;
 return abs(determinant)>1e-12?float2(dzdu*dv.y-dzdv*du.y,du.x*dzdv-dv.x*dzdu)/determinant:float2(0);
}
float engineHdrVisibility(float3 position,float2 gradient)
{
 if(frame.shadowParameters.x==0)return 1;float4 clip=transformRows(float4(position,1),frame.lightRows);if(abs(clip.w)<=1e-20)return 1;float3 p=clip.xyz/clip.w;float2 uv=p.xy*.5+.5;
 if(any(uv<0)||any(uv>1)||p.z<0||p.z>1)return 1;int radius=frame.shadowParameters.z>1?1:0;float lit=0;float count=0;
 float size=frame.shadowParameters.y;float2 pixel=uv*size-.5,low=floor(pixel),f=frac(pixel);
 // Bilinear interpolation of the PCF comparisons removes discrete 1/9 coverage steps (16 taps for Desktop).
 for(int y=-radius;y<=radius+1;y++)for(int x=-radius;x<=radius+1;x++){
  float weight=(x==-radius?1-f.x:x==radius+1?f.x:1)*(y==-radius?1-f.y:y==radius+1?f.y:1);
  float2 tap=(clamp(low+float2(x,y),0,size-1)+.5)/size;
  float depth=shadowMap.SampleLevel(shadowSampler,tap,0);
  float receiver=p.z+clamp(dot(gradient,tap-uv),-.02,.02);
  lit+=((receiver-frame.shadowParameters.w<=depth)?1:0)*weight;count+=weight;
 }return lit/count;
}
#define visibility(position) engineHdrVisibility(position,engineHdrPlane)
[shader("fragment")]
FragmentOutput fragmentHdrMain(VertexOutput i)
{
 // Derivatives must execute before authored-material validity branches, including on WebGPU.
 float2 engineHdrPlane=engineHdrReceiverPlane(i.world);
 float3 base=decodeSrgb(baseMap.Sample(baseSampler,i.uv).rgb)*i.color.rgb;float metallic=i.material.x,rough=max(i.material.y,.045);float3 n=normalizedOr(i.normal,float3(0,0,1)),v=frame.viewDirectionOrtho.w>0?normalizedOr(frame.viewDirectionOrtho.xyz,n):normalizedOr(frame.eyeExposure.xyz-i.world,n),l=normalizedOr(frame.lightDirectionIntensity.xyz,n),h=normalizedOr(v+l,n);
 float nv=max(dot(n,v),0),nl=max(dot(n,l),0),nh=max(dot(n,h),0),vh=max(dot(v,h),0);float alpha=rough*rough,a2=alpha*alpha,denom=nh*nh*(a2-1)+1;float d=a2/(3.141592653589793*denom*denom);float k=(rough+1)*(rough+1)/8;float g=(nv/(nv*(1-k)+k))*(nl/(nl*(1-k)+k));float3 f0=lerp(float3(.04),base,metallic);float one=1-vh;float3 f=f0+(1-f0)*one*one*one*one*one;
 float3 diffuse=(1-f)*(1-metallic)*base/3.141592653589793;float3 specular=nv>0&&nl>0?d*g*f/max(4*nv*nl,.0001):float3(0);
 float3 linear=((diffuse+specular)*frame.lightColorAmbient.rgb*frame.lightDirectionIntensity.w*nl*visibility(i.world)+base*frame.lightColorAmbient.w)*frame.eyeExposure.w;
 FragmentOutput o;o.color=float4(max(linear,0),1);o.objectId=i.objectId;return o;
}
