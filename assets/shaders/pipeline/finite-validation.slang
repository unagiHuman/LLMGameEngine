// Explicit development diagnostic. The normal drawing path never dispatches this shader.
[[vk::binding(0, 0)]] StructuredBuffer<float> inputValues;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint> resultFlags;
struct Parameters { uint count, countStride, resourceIndex; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;
groupshared uint groupBad;

[shader("compute")]
[numthreads(8, 8, 1)]
void finiteValidationMain(uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID)
{
    uint lane = local.y * 8u + local.x;
    if (lane == 0u) groupBad = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint first = group.x * p.countStride;
    for (uint offset = lane; offset < p.countStride; offset += 64u)
    {
        uint index = first + offset;
        if (index < p.count)
        {
            // Test IEEE-754 bits: fast-math must not remove a floating-point isfinite predicate.
            uint bits = asuint(inputValues[index]);
            if ((bits & 0x7f800000u) == 0x7f800000u) InterlockedOr(groupBad, 1u);
        }
    }
    // Every lane, including the last partial group's out-of-range lanes, reaches both barriers.
    GroupMemoryBarrierWithGroupSync();
    if (lane == 0u && groupBad != 0u)
    {
        InterlockedOr(resultFlags[0], 1u);
        InterlockedMin(resultFlags[1], p.resourceIndex);
    }
}
