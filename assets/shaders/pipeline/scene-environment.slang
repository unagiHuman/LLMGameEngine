#include "scene-environment-bindings.slang"
#include "hdr.slang"

[shader("fragment")]
FragmentOutput sceneEnvironmentFragment(VertexOutput i)
{
    float2 engineHdrPlane = engineHdrReceiverPlane(i.world);
    float4 sampled = baseMap.Sample(baseSampler, i.uv);
    float3 base = (sceneEnvironmentDraw.draw.y > 0 ? sampled.rgb : decodeSrgb(sampled.rgb)) * i.color.rgb;
    float metallic = i.material.x, roughness = max(i.material.y, .045);
    float3 n = normalizedOr(i.normal, float3(0,0,1));
    float3 v = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, n)
        : normalizedOr(frame.eyeExposure.xyz - i.world, n);
    float3 l = normalizedOr(frame.lightDirectionIntensity.xyz, n), h = normalizedOr(v + l, n);
    float nv = max(dot(n,v),0), nl = max(dot(n,l),0), nh = max(dot(n,h),0), vh = max(dot(v,h),0);
    float alpha = roughness * roughness, a2 = alpha * alpha;
    float denom = nh * nh * (a2 - 1) + 1;
    float d = a2 / (3.141592653589793 * denom * denom);
    float k = (roughness + 1) * (roughness + 1) / 8;
    float g = (nv / (nv * (1-k) + k)) * (nl / (nl * (1-k) + k));
    float3 f0 = lerp(float3(.04), base, metallic);
    float one = 1 - vh;
    float3 f = f0 + (1-f0) * one * one * one * one * one;
    float3 diffuse = (1-f) * (1-metallic) * base / 3.141592653589793;
    float3 specular = nv > 0 && nl > 0 ? d*g*f/max(4*nv*nl,.0001) : float3(0);
    float3 direct = (diffuse + specular) * frame.lightColorAmbient.rgb * frame.lightDirectionIntensity.w * nl * visibility(i.world);
    float3 environment = forwardEnvironmentRadiance(base, metallic, roughness, n, v);
    float3 linear = (direct + base * frame.lightColorAmbient.w + environment) * frame.eyeExposure.w;
    float opacity = sampled.a * i.color.a;
    if (sceneEnvironmentDraw.draw.w >= 0 && opacity < sceneEnvironmentDraw.draw.w) discard;
    FragmentOutput output;
    output.color = float4(max(linear, 0), sceneEnvironmentDraw.draw.z > 0 ? opacity : 1);
    output.objectId = i.objectId;
    return output;
}
