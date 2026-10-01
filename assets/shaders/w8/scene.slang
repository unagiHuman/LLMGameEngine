// One-axis debug proxies rendered on GPU; no pixel or result returns to Simulation.
struct ProxyParameters { float4 geometry; float4 color; };
[[vk::push_constant]] ConstantBuffer<ProxyParameters> proxy;
[shader("vertex")]
float4 vertexMain(uint id : SV_VertexID) : SV_Position
{
    float2 vertices[3] = { float2(-1.0,-1.0), float2(1.0,-1.0), float2(0.0,1.0) };
    return float4(proxy.geometry.x + vertices[id].x * proxy.geometry.z,
                  vertices[id].y * proxy.geometry.z, 0.0, 1.0);
}
[shader("fragment")]
float4 fragmentMain() : SV_Target0 { return proxy.color; }
