// Opt-in HDR variant; the legacy forward entry point and its reload contract stay intact.
#include "../w66-forward/forward.slang"
[shader("fragment")]
FragmentOutput fragmentHdrMain(VertexOutput i)
{
 float3 base=decodeSrgb(baseMap.Sample(baseSampler,i.uv).rgb)*i.color.rgb;float metallic=i.material.x,rough=max(i.material.y,.045);float3 n=normalizedOr(i.normal,float3(0,0,1)),v=frame.viewDirectionOrtho.w>0?normalizedOr(frame.viewDirectionOrtho.xyz,n):normalizedOr(frame.eyeExposure.xyz-i.world,n),l=normalizedOr(frame.lightDirectionIntensity.xyz,n),h=normalizedOr(v+l,n);
 float nv=max(dot(n,v),0),nl=max(dot(n,l),0),nh=max(dot(n,h),0),vh=max(dot(v,h),0);float alpha=rough*rough,a2=alpha*alpha,denom=nh*nh*(a2-1)+1;float d=a2/(3.141592653589793*denom*denom);float k=(rough+1)*(rough+1)/8;float g=(nv/(nv*(1-k)+k))*(nl/(nl*(1-k)+k));float3 f0=lerp(float3(.04),base,metallic);float one=1-vh;float3 f=f0+(1-f0)*one*one*one*one*one;
 float3 diffuse=(1-f)*(1-metallic)*base/3.141592653589793;float3 specular=nv>0&&nl>0?d*g*f/max(4*nv*nl,.0001):float3(0);
 float3 linear=((diffuse+specular)*frame.lightColorAmbient.rgb*frame.lightDirectionIntensity.w*nl*visibility(i.world)+base*frame.lightColorAmbient.w)*frame.eyeExposure.w;
 FragmentOutput o;o.color=float4(max(linear,0),baseMap.Sample(baseSampler,i.uv).a*i.color.a);o.objectId=i.objectId;return o;
}
