struct ForwardPhysicalExtras
{
    float anisotropy;
    float3 tangent;
    float3 bitangent;
    float iridescence;
    float3 filmDielectric;
    float3 filmMetallic;
};

ForwardPhysicalExtras anisotropyFrame(float3 geometricNormal, float4 vertexTangent,
    float3 world, float2 uv, float2 direction, float strength)
{
    float3 dx = ddx(world), dy = ddy(world);
    float2 du = ddx(uv), dv = ddy(uv);
    float3 t, b;
    const float epsilon = 1e-20;
    if (abs(vertexTangent.w) > .5)
    {
        t = normalizedOr(vertexTangent.xyz, float3(0));
        b = normalizedOr(cross(geometricNormal, t), float3(0)) * sign(vertexTangent.w);
        if (dot(b, b) <= epsilon) return {};
    }
    else
    {
        if (abs(du.x * dv.y - du.y * dv.x) <= epsilon) return {};
        // Use the r187 cotangent frame and the authored UV convention, including the relative axis lengths.
        float3 dyPerp = cross(dy, geometricNormal), dxPerp = cross(geometricNormal, dx);
        t = dyPerp * du.x + dxPerp * dv.x;
        b = dyPerp * du.y + dxPerp * dv.y;
        float greatest = max(dot(t, t), dot(b, b));
        if (greatest <= epsilon) return {};
        float scale = rsqrt(greatest);
        t *= scale;
        b *= scale;
    }
    ForwardPhysicalExtras result = {};
    result.anisotropy = strength;
    result.tangent = t * direction.x + b * direction.y;
    result.bitangent = b * direction.x - t * direction.y;
    return result;
}

float anisotropicGgx(float rough, float nh, float nl, float nv, float3 view, float3 light,
    float3 halfway, ForwardPhysicalExtras extras)
{
    float alphaB = rough * rough;
    float alphaT = lerp(alphaB, 1, extras.anisotropy * extras.anisotropy);
    float2 v = float2(dot(extras.tangent, view), dot(extras.bitangent, view));
    float2 l = float2(dot(extras.tangent, light), dot(extras.bitangent, light));
    float2 h = float2(dot(extras.tangent, halfway), dot(extras.bitangent, halfway));
    float a2 = alphaT * alphaB;
    float3 axis = float3(alphaB * h.x, alphaT * h.y, a2 * nh);
    float ratio = a2 / max(dot(axis, axis), 1e-20);
    float distribution = .3183098861837907 * a2 * ratio * ratio;
    float2 alphas = float2(alphaT, alphaB);
    float gv = nl * length(float3(alphas * v, nv));
    float gl = nv * length(float3(alphas * l, nl));
    return distribution * (.5 / max(gv + gl, 1e-6));
}

float3 anisotropicReflectionNormal(float3 normal, float3 view, float rough, ForwardPhysicalExtras extras)
{
    if (extras.anisotropy <= 0) return normal;
    float3 bent = normalizedOr(cross(cross(extras.bitangent, view), extras.bitangent), normal);
    float blend = 1 - extras.anisotropy * (1 - rough);
    float squared = blend * blend;
    return normalizedOr(lerp(bent, normal, squared * squared), normal);
}

// Belcour thin-film model, with the XYZ Fourier fit and two harmonics used by Three.js r187.
float3 thinFilmSensitivity(float phase, float3 shift)
{
    if (phase >= .0002) return 0;
    float3 variance = float3(4.3278e9, 9.3046e9, 6.6121e9);
    float3 weights = float3(5.4856e-13, 4.4201e-13, 5.2481e-13);
    float3 frequency = float3(1.6810e6, 1.7953e6, 2.2084e6);
    float phaseSquared = phase * phase;
    const float tau = 6.283185307179586;
    float3 xyz = weights * sqrt(tau * variance) * cos(frequency * phase + shift) * exp(-variance * phaseSquared);
    xyz.x += 9.7470e-14 * sqrt(tau * 4.5282e9) * cos(2.2399e6 * phase + shift.x) * exp(-4.5282e9 * phaseSquared);
    xyz /= 1.0685e-7;
    return float3(dot(xyz, float3(3.2404542, -1.5371385, -.4985314)),
        dot(xyz, float3(-.9692660, 1.8760108, .0415560)),
        dot(xyz, float3(.0556434, -.2040259, 1.0572252)));
}

float3 thinFilmFresnel(float cosine, float ior, float thickness, float3 substrateF0)
{
    const float pi = 3.141592653589793;
    float filmIor = lerp(1, ior, smoothstep(0, .03, thickness));
    float inverseIor = rcp(filmIor);
    float cosineFilm = sqrt(max(1 - inverseIor * inverseIor * (1 - cosine * cosine), 0));
    float top = (filmIor - 1) / (filmIor + 1);
    float first = lerp(top * top, 1, physicalFresnelWeight(cosine));
    float transmitted = 1 - first;
    float3 root = sqrt(clamp(substrateF0, 0, .9999));
    float3 substrateIor = (1 + root) / (1 - root);
    float3 bottom = (substrateIor - filmIor) / (substrateIor + filmIor);
    float3 second = lerp(bottom * bottom, float3(1), physicalFresnelWeight(cosineFilm));
    float3 product = clamp(first * second, 1e-5, .9999);
    float3 series = transmitted * transmitted * second / (1 - product);
    float3 reflection = first + series;
    float3 harmonic = series - transmitted;
    float3 shift = pi * (1 + float3(substrateIor < filmIor));
    float phase = (4 * pi * 1e-9) * thickness * cosineFilm * filmIor;
    for (int order = 1; order <= 2; order++)
    {
        harmonic *= sqrt(product);
        reflection += harmonic * 2 * thinFilmSensitivity(order * phase, order * shift);
    }
    return max(reflection, 0);
}

void prepareThinFilm(inout ForwardPhysicalExtras extras, float amount, float ior, float thickness, float cosine,
    float3 dielectricF0, float3 base)
{
    if (amount <= 0 || thickness <= 0) return;
    extras.iridescence = amount;
    extras.filmDielectric = thinFilmFresnel(cosine, ior, thickness, dielectricF0);
    extras.filmMetallic = thinFilmFresnel(cosine, ior, thickness, base);
}

float3 thinFilmF0(float3 fresnel, float cosine)
{
    float weight = min(pow(1 - cosine, 5), .9999);
    return max(fresnel - weight, 0) / (1 - weight);
}
