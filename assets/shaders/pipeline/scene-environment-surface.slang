// Shared Forward BRDF for standard surface inputs and authored GLSL surface inputs.
float3 forwardEnvironmentSurface(float3 base, float metallic, float roughness, float3 n, float3 world, float2 receiverPlane, float occlusion = 1)
{
    float3 v = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, n)
        : normalizedOr(frame.eyeExposure.xyz - world, n);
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
    float3 direct = (diffuse + specular) * frame.lightColorAmbient.rgb * frame.lightDirectionIntensity.w * nl
        * engineHdrVisibility(world, receiverPlane);
#ifdef ENGINE_GLSL_LIT_SURFACE
    if (sceneEnvironment.lighting.x == 0) return direct + base * frame.lightColorAmbient.w * occlusion;
#endif
    float3 environment = forwardEnvironmentRadiance(base, metallic, roughness, n, v);
    return direct + base * frame.lightColorAmbient.w * occlusion + environment * occlusion;
}

#ifdef ENGINE_STANDARD_PHYSICAL
float3 forwardDielectricCamera(float3 base, float metal, float rough, float3 n, float3 v, float3 world,
    float2 receiverPlane, float occlusion, float3 dielectricF0, float intensity, ForwardCoat coat, float diffuseScale = 1, float4 sheen = float4(0) FORWARD_EXTRAS_PARAMETER)
{
    const float inversePi = .3183098861837907;
    float3 l = normalizedOr(frame.lightDirectionIntensity.xyz, n), h = normalizedOr(v + l, n);
    float nv = saturate(dot(n,v)), nl = saturate(dot(n,l)), nh = saturate(dot(n,h)), vh = saturate(dot(v,h));
    float3 f0 = lerp(dielectricF0, base, metal);
    float f90 = lerp(intensity, 1, metal);
    float weight = physicalFresnelWeight(vh);
    float3 f = lerp(f0, float3(f90), weight);
    float3 diffuse = (1 - lerp(dielectricF0, float3(f90), weight)) * (1-metal) * base * inversePi * diffuseScale;
    float transmit = coatTransmission(coat, v);
    float specular = physicalGgx(rough, nh, nl, nv);
#ifdef ENGINE_STANDARD_EXTRAS
    if (extras.anisotropy > 0)
        specular = anisotropicGgx(rough, nh, nl, nv, v, l, h, extras);
    if (extras.iridescence > 0)
        f = lerp(f, lerp(extras.filmDielectric, extras.filmMetallic, metal), extras.iridescence);
#endif
    float3 directBrdf = diffuse + specular * f;
#ifdef ENGINE_STANDARD_SHEEN
    directBrdf = directBrdf * sheenRemainingEnergy(sheen, max(sheenAlbedo(nv, sheen.w), sheenAlbedo(nl, sheen.w)))
        + sheenDirect(sheen, nv, nl, nh);
#endif
    float3 direct = (directBrdf * (nl * transmit) + coatDirect(coat, v, l))
        * frame.lightColorAmbient.rgb * frame.lightDirectionIntensity.w * engineHdrVisibility(world, receiverPlane);
    float3 ambient = base * (1-metal) * (1-dielectricF0) * frame.lightColorAmbient.w * occlusion * diffuseScale;
    if (sceneEnvironment.lighting.x == 0) return direct + ambient * transmit;
    return direct + ambient * transmit
        + (forwardDielectricRadiance(base, metal, rough, n, v, dielectricF0, intensity, diffuseScale, sheen FORWARD_EXTRAS_ARGUMENT) * transmit + coatIndirect(coat, v)) * occlusion;
}

#ifndef ENGINE_FORWARD_SCENE_LIGHTS
float3 forwardDielectricSurface(float3 base, float metal, float rough, float3 n, float3 world,
    float2 receiverPlane, float occlusion, float3 dielectricF0, float intensity, ForwardCoat coat, float diffuseScale = 1, float4 sheen = float4(0) FORWARD_EXTRAS_PARAMETER)
{
    float3 v = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, n)
        : normalizedOr(frame.eyeExposure.xyz - world, n);
    return forwardDielectricCamera(base, metal, rough, n, v, world, receiverPlane, occlusion, dielectricF0, intensity, coat, diffuseScale, sheen FORWARD_EXTRAS_ARGUMENT);
}
#endif
#endif
