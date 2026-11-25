struct CubeFilterParameters
{
    uint size;
    uint sourceSize;
    uint integrationSize;
    uint sampleCount;
    uint mode;
    float roughness;
};

[[vk::push_constant]] ConstantBuffer<CubeFilterParameters> parameters;
[[vk::binding(0, 0)]] TextureCube<float4> sourceCube;
[[vk::binding(1, 0)]] SamplerState cubeSampler;
[[vk::binding(2, 0)]] Texture2DArray<float4> sourceFaces;
[[vk::binding(3, 0)]] RWTexture2DArray<float4> outputFaces;
static const float pi = 3.14159265358979323846;

float3 faceDirection(uint face, float2 uv)
{
    switch (face)
    {
        case 0: return normalize(float3(1, -uv.y, -uv.x));
        case 1: return normalize(float3(-1, -uv.y, uv.x));
        case 2: return normalize(float3(uv.x, 1, uv.y));
        case 3: return normalize(float3(uv.x, -1, -uv.y));
        case 4: return normalize(float3(uv.x, -uv.y, 1));
        default: return normalize(float3(-uv.x, -uv.y, -1));
    }
}

float2 texelCenter(uint2 texel, uint size)
{
    return (float2(texel) + 0.5) * (2.0 / float(size)) - 1.0;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void cubeDownsample(uint3 location : SV_DispatchThreadID)
{
    if (any(location.xy >= parameters.size)) return;
    float4 sum = 0;
    for (uint y = 0; y < 2; y++)
    for (uint x = 0; x < 2; x++)
    {
        uint2 source = location.xy * 2 + uint2(x, y);
        float2 uv = texelCenter(source, parameters.size * 2);
        float corner = 1.0 + dot(uv, uv);
        float weight = rsqrt(corner) / corner;
        sum += float4(sourceFaces.Load(int4(source, location.z, 0)).rgb * weight, weight);
    }
    outputFaces[location] = float4(sum.rgb / sum.a, 1);
}

float angularEdge(float2 uv)
{
    return atan2(uv.x * uv.y, sqrt(1.0 + dot(uv, uv)));
}

float3 integrateRough(float3 normal, float alphaSquared)
{
    float4 sum = 0;
    uint size = parameters.integrationSize;
    float width = 2.0 / float(size);
    for (uint face = 0; face < 6; face++)
    for (uint y = 0; y < size; y++)
    for (uint x = 0; x < size; x++)
    {
        float2 low = float2(x, y) * width - 1;
        float2 high = low + width;
        float solidAngle = angularEdge(high) - angularEdge(float2(low.x, high.y))
            - angularEdge(float2(high.x, low.y)) + angularEdge(low);
        float3 direction = faceDirection(face, (low + high) * .5);
        float nl = dot(normal, direction);
        if (nl <= 0) continue;
        float denominator = 1 + (alphaSquared - 1) * (.5 + .5 * nl);
        float weight = solidAngle * nl / (denominator * denominator);
        sum += float4(sourceFaces.Load(int4(x, y, face, 0)).rgb * weight, weight);
    }
    return sum.rgb / sum.a;
}

float3 convolveFiltered(float3 normal, float alphaSquared)
{
    float3 up = abs(normal.z) < .999 ? float3(0, 0, 1) : float3(1, 0, 0);
    float3 tangent = normalize(cross(up, normal));
    float3 bitangent = cross(normal, tangent);
    float texelArea = 4 * pi / (6 * parameters.sourceSize * parameters.sourceSize);
    float4 sum = 0;
    for (uint i = 0; i < parameters.sampleCount; i++)
    {
        float u = float(reversebits(i)) * 2.3283064365386963e-10;
        float phi = 2 * pi * i / parameters.sampleCount;
        float z = sqrt((1 - u) / (1 + (alphaSquared - 1) * u));
        float radius = sqrt(max(0, 1 - z * z));
        float3 halfVector = tangent * (radius * cos(phi)) + bitangent * (radius * sin(phi)) + normal * z;
        float3 direction = 2 * z * halfVector - normal;
        float weight = max(0, dot(normal, direction));
        if (weight <= 0) continue;
        float denominator = z * z * (alphaSquared - 1) + 1;
        float pdf = alphaSquared / (4 * pi * denominator * denominator);
        float lod = .5 * log2(1 / (parameters.sampleCount * texelArea * max(pdf, 1e-8)));
        sum += float4(sourceCube.SampleLevel(cubeSampler, direction, lod).rgb * weight, weight);
    }
    return sum.rgb / sum.a;
}

[shader("compute")]
[numthreads(8, 8, 1)]
void cubePrefilter(uint3 location : SV_DispatchThreadID)
{
    if (any(location.xy >= parameters.size)) return;
    float3 normal = faceDirection(location.z, texelCenter(location.xy, parameters.size));
    float alpha = parameters.roughness * parameters.roughness;
    float3 radiance;
    if (parameters.mode == 0) radiance = sourceCube.SampleLevel(cubeSampler, normal, 0).rgb;
    else if (parameters.mode == 1) radiance = integrateRough(normal, alpha * alpha);
    else radiance = convolveFiltered(normal, alpha * alpha);
    outputFaces[location] = float4(radiance, 1);
}
