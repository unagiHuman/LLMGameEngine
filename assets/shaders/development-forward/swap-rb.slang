struct FrameParameters { float4 viewRows[4]; float4 lightRows[4]; float4 eyeExposure; float4 viewDirectionOrtho; float4 lightDirectionIntensity; float4 lightColorAmbient; float4 shadowParameters; };
[[vk::binding(0,0)]] ConstantBuffer<FrameParameters> frame;
[[vk::binding(1,0)]] Texture2D<float> shadowMap;
[[vk::binding(2,0)]] SamplerState shadowSampler;
[[vk::binding(0,1)]] Texture2D<float4> baseMap;
[[vk::binding(1,1)]] SamplerState baseSampler;
struct VertexInput {
 [[vk::location(0)]] float3 position:POSITION; [[vk::location(1)]] float3 normal:NORMAL; [[vk::location(2)]] float2 uv:TEXCOORD0;
 [[vk::location(3)]] float4 m0:TEXCOORD1; [[vk::location(4)]] float4 m1:TEXCOORD2; [[vk::location(5)]] float4 m2:TEXCOORD3; [[vk::location(6)]] float4 m3:TEXCOORD4;
 [[vk::location(7)]] float4 n0:TEXCOORD5; [[vk::location(8)]] float4 n1:TEXCOORD6; [[vk::location(9)]] float4 n2:TEXCOORD7;
 [[vk::location(10)]] float4 color:COLOR0; [[vk::location(11)]] float4 material:TEXCOORD8; [[vk::location(12)]] uint objectId:TEXCOORD9;
};
struct VertexOutput { float4 position:SV_Position; [[vk::location(0)]] float3 world:TEXCOORD0; [[vk::location(1)]] float3 normal:TEXCOORD1; [[vk::location(2)]] float2 uv:TEXCOORD2; [[vk::location(3)]] float4 color:COLOR0; [[vk::location(4)]] float4 material:TEXCOORD3; [[vk::location(5)]] nointerpolation uint objectId:TEXCOORD4; };
float4 transformRows(float4 p,float4 rows[4]) {return p.x*rows[0]+p.y*rows[1]+p.z*rows[2]+p.w*rows[3];}
float3 normalizedOr(float3 value,float3 fallback)
{float scale=max(abs(value.x),max(abs(value.y),abs(value.z)));if(scale<=1e-20)return fallback;float3 scaled=value/scale;return scaled*rsqrt(dot(scaled,scaled));}
[shader("vertex")]
VertexOutput vertexMain(VertexInput i)
{
 VertexOutput o;float4 world=i.position.x*i.m0+i.position.y*i.m1+i.position.z*i.m2+i.m3;
 o.position=transformRows(world,frame.viewRows);o.world=world.xyz;o.normal=normalizedOr(i.normal.x*i.n0.xyz+i.normal.y*i.n1.xyz+i.normal.z*i.n2.xyz,float3(0,0,1));o.uv=i.uv;o.color=i.color;o.material=i.material;o.objectId=i.objectId;return o;
}
[shader("vertex")]
float4 shadowMain(VertexInput i):SV_Position {float4 world=i.position.x*i.m0+i.position.y*i.m1+i.position.z*i.m2+i.m3;return transformRows(world,frame.lightRows);}
float3 decodeSrgb(float3 s) {return float3(s.x<=.04045?s.x/12.92:pow((s.x+.055)/1.055,2.4),s.y<=.04045?s.y/12.92:pow((s.y+.055)/1.055,2.4),s.z<=.04045?s.z/12.92:pow((s.z+.055)/1.055,2.4));}
float3 encodeSrgb(float3 l) {return float3(l.x<=.0031308?12.92*l.x:1.055*pow(l.x,1/2.4)-.055,l.y<=.0031308?12.92*l.y:1.055*pow(l.y,1/2.4)-.055,l.z<=.0031308?12.92*l.z:1.055*pow(l.z,1/2.4)-.055);}
float visibility(float3 position)
{
 if(frame.shadowParameters.x==0)return 1;float4 clip=transformRows(float4(position,1),frame.lightRows);if(abs(clip.w)<=1e-20)return 1;float3 p=clip.xyz/clip.w;float2 uv=p.xy*.5+.5;
 if(any(uv<0)||any(uv>1)||p.z<0||p.z>1)return 1;int radius=frame.shadowParameters.z>1?1:0;float lit=0;float count=0;
 for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++){float depth=shadowMap.SampleLevel(shadowSampler,uv+float2(x,y)/frame.shadowParameters.y,0);lit+=(p.z-frame.shadowParameters.w<=depth)?1:0;count++;}return lit/count;
}
struct FragmentOutput {float4 color:SV_Target0;uint objectId:SV_Target1;};
[shader("fragment")]
FragmentOutput fragmentMain(VertexOutput i)
{
 float3 base=decodeSrgb(baseMap.Sample(baseSampler,i.uv).rgb)*i.color.rgb;float metallic=i.material.x,rough=max(i.material.y,.045);float3 n=normalizedOr(i.normal,float3(0,0,1)),v=frame.viewDirectionOrtho.w>0?normalizedOr(frame.viewDirectionOrtho.xyz,n):normalizedOr(frame.eyeExposure.xyz-i.world,n),l=normalizedOr(frame.lightDirectionIntensity.xyz,n),h=normalizedOr(v+l,n);
 float nv=max(dot(n,v),0),nl=max(dot(n,l),0),nh=max(dot(n,h),0),vh=max(dot(v,h),0);float alpha=rough*rough,a2=alpha*alpha,denom=nh*nh*(a2-1)+1;float d=a2/(3.141592653589793*denom*denom);float k=(rough+1)*(rough+1)/8;float g=(nv/(nv*(1-k)+k))*(nl/(nl*(1-k)+k));float3 f0=lerp(float3(.04),base,metallic);float one=1-vh;float3 f=f0+(1-f0)*one*one*one*one*one;
 float3 diffuse=(1-f)*(1-metallic)*base/3.141592653589793;float3 specular=nv>0&&nl>0?d*g*f/max(4*nv*nl,.0001):float3(0);
 float3 linear=((diffuse+specular)*frame.lightColorAmbient.rgb*frame.lightDirectionIntensity.w*nl*visibility(i.world)+base*frame.lightColorAmbient.w)*frame.eyeExposure.w;
 linear=max(linear,0);float3 mapped=linear/(1+linear);FragmentOutput o;o.color=float4(encodeSrgb(mapped).bgr,1);o.objectId=i.objectId;return o;
}
