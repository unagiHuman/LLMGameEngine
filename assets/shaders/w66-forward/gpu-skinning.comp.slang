struct SkinParameters
{
    uint vertexCount;
    uint jointCount;
    uint hasTangents;
    uint hasPrevious;
};

[[vk::push_constant]] ConstantBuffer<SkinParameters> parameters;
[[vk::binding(0,0)]] StructuredBuffer<float4> bindPose;
[[vk::binding(1,0)]] StructuredBuffer<uint4> influences;
[[vk::binding(2,0)]] StructuredBuffer<float4> palettes;
[[vk::binding(3,0)]] RWStructuredBuffer<float4> vertices;
[[vk::binding(4,0)]] RWStructuredBuffer<float4> tangents;
[[vk::binding(5,0)]] RWStructuredBuffer<float4> previousWorld;
[[vk::binding(6,0)]] RWStructuredBuffer<uint> invalid;

float4x4 blend(uint vertex, uint offset)
{
    uint4 joints0 = influences[vertex * 4];
    uint4 joints1 = influences[vertex * 4 + 1];
    float4 weights0 = asfloat(influences[vertex * 4 + 2]);
    float4 weights1 = asfloat(influences[vertex * 4 + 3]);
    float4x4 result = 0;
    [unroll]
    for (uint lane = 0; lane < 8; ++lane)
    {
        uint joint = (lane < 4 ? joints0[lane % 4] : joints1[lane % 4]) + offset;
        float weight = lane < 4 ? weights0[lane % 4] : weights1[lane % 4];
        uint row = 4 * joint;
        result += float4x4(palettes[row], palettes[row + 1], palettes[row + 2], palettes[row + 3]) * weight;
    }
    return result;
}

[shader("compute")]
[numthreads(64,1,1)]
void skinMain(uint3 invocation : SV_DispatchThreadID)
{
    uint vertex = invocation.x;
    if (vertex >= parameters.vertexCount) return;
    float4 a = bindPose[vertex * 2];
    float4 b = bindPose[vertex * 2 + 1];
    float4x4 matrix = blend(vertex, 0);
    float3 position = mul(float4(a.xyz, 1), matrix).xyz;
    float3 n = float3(a.w, b.xy);
    float3 x = matrix[0].xyz, y = matrix[1].xyz, z = matrix[2].xyz;
    float3 cx = cross(y, z), cy = cross(z, x), cz = cross(x, y);
    float determinant = dot(x, cx);
    float3 normal = (n.x * cx + n.y * cy + n.z * cz) / determinant;
    float lengthSquared = dot(normal, normal);
    bool valid = all(isfinite(position)) && isfinite(determinant) && determinant != 0 &&
        isfinite(lengthSquared) && lengthSquared >= 1e-8;
    if (parameters.hasTangents != 0)
    {
        float4 tangent = bindPose[parameters.vertexCount * 2 + vertex];
        float3 direction = mul(float4(tangent.xyz, 0), matrix).xyz;
        float squared = dot(direction, direction);
        valid = valid && isfinite(squared) && squared >= 1e-8;
        tangents[vertex] = float4(normalize(direction), determinant < 0 ? -tangent.w : tangent.w);
    }
    if (!valid)
    {
        uint ignored;
        InterlockedOr(invalid[0], 1u, ignored);
        return;
    }
    normal = normalize(normal);
    vertices[vertex * 2] = float4(position, normal.x);
    vertices[vertex * 2 + 1] = float4(normal.yz, b.zw);
    if (parameters.hasPrevious != 0)
        previousWorld[vertex] = float4(mul(float4(a.xyz, 1), blend(vertex, parameters.jointCount)).xyz, 1);
    else
        previousWorld[vertex] = float4(0, 0, 0, -1);
}
