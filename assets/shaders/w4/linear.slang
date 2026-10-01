// W4 generic Compute canary. Presentation only; no output enters Simulation.
[[vk::binding(0, 0)]] StructuredBuffer<float> inputValues;
[[vk::binding(1, 0)]] RWStructuredBuffer<float> outputValues;

struct LinearParameters { uint count; };
[[vk::push_constant]] ConstantBuffer<LinearParameters> parameters;

[shader("compute")]
[numthreads(64, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= parameters.count) return;
    outputValues[id.x] = 2.0 * inputValues[id.x] + 1.0;
}
