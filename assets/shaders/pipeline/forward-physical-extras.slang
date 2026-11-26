struct ForwardPhysicalExtras
{
    float anisotropy;
    float3 tangent;
    float3 bitangent;
};

ForwardPhysicalExtras anisotropyFrame(float3 n, float3 geometricNormal, float4 vertexTangent,
    float3 world, float2 uv, float2 direction, float strength)
{
    float3 dx = ddx(world), dy = ddy(world);
    float2 du = ddx(uv), dv = ddy(uv);
    float3 t, b;
    const float epsilon = 1e-20;
    if (abs(vertexTangent.w) > .5)
    {
        t = vertexTangent.xyz;
        b = cross(geometricNormal, t) * vertexTangent.w;
    }
    else
    {
        float determinant = du.x * dv.y - du.y * dv.x;
        if (abs(determinant) <= epsilon) return {};
        float orientation = determinant < 0 ? -1 : 1;
        t = (dx * dv.y - dy * du.y) * orientation;
        // glTF tangent-space Y points toward decreasing V in the engine's UV0.
        b = (dy * du.x - dx * dv.x) * -orientation;
    }
    t -= n * dot(n, t);
    float lengthSquared = dot(t, t);
    if (lengthSquared <= epsilon) return {};
    t *= rsqrt(lengthSquared);
    float3 perpendicular = cross(n, t);
    b = dot(perpendicular, b) < 0 ? -perpendicular : perpendicular;
    ForwardPhysicalExtras result = { strength, t * direction.x + b * direction.y, b * direction.x - t * direction.y };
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
