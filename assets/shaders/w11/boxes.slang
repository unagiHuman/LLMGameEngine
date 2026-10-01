// Explicit row-vector coefficients keep .NET/Slang matrix packing conventions out of the ABI.
struct BoxParameters { float4 xCoefficient; float4 yCoefficient; float4 zCoefficient; float4 wCoefficient; float4 color; };
[[vk::push_constant]] ConstantBuffer<BoxParameters> box;
[shader("vertex")]
float4 vertexMain(uint id : SV_VertexID) : SV_Position
{
    float3 vertices[36] = {
        float3(-1,-1,-1),float3(1,-1,-1),float3(1,1,-1), float3(-1,-1,-1),float3(1,1,-1),float3(-1,1,-1),
        float3(-1,-1,1),float3(1,1,1),float3(1,-1,1), float3(-1,-1,1),float3(-1,1,1),float3(1,1,1),
        float3(-1,-1,-1),float3(-1,1,-1),float3(-1,1,1), float3(-1,-1,-1),float3(-1,1,1),float3(-1,-1,1),
        float3(1,-1,-1),float3(1,-1,1),float3(1,1,1), float3(1,-1,-1),float3(1,1,1),float3(1,1,-1),
        float3(-1,-1,-1),float3(-1,-1,1),float3(1,-1,1), float3(-1,-1,-1),float3(1,-1,1),float3(1,-1,-1),
        float3(-1,1,-1),float3(1,1,-1),float3(1,1,1), float3(-1,1,-1),float3(1,1,1),float3(-1,1,1)
    };
    float3 vertex = vertices[id];
    return vertex.x*box.xCoefficient + vertex.y*box.yCoefficient + vertex.z*box.zCoefficient + box.wCoefficient;
}
[shader("fragment")]
float4 fragmentMain() : SV_Target0 { return box.color; }
