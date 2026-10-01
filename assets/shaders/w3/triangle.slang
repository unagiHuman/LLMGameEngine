// W3 GPU canary. Presentation only; these floats never enter Simulation.
[shader("vertex")]
float4 vertexMain(uint id : SV_VertexID) : SV_Position
{
    float2 positions[3] = { float2(-0.65, -0.65), float2(0.65, -0.65), float2(0.0, 0.65) };
    return float4(positions[id], 0.0, 1.0);
}

[shader("fragment")]
float4 fragmentMain() : SV_Target0
{
    return float4(0.15, 0.55, 0.95, 1.0);
}
