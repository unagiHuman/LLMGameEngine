[[vk::binding(0, 0)]] [[vk::input_attachment_index(0)]] SubpassInputMS<uint> sourceId;
[[vk::binding(1, 0)]] [[vk::input_attachment_index(1)]] SubpassInputMS<float> sourceDepth;
#ifdef ENGINE_MSAA_SURFACE
[[vk::binding(2, 0)]] [[vk::input_attachment_index(2)]] SubpassInputMS<float4> sourceSurface;
#endif

[shader("vertex")]
float4 resolveVertex(uint vertex : SV_VertexID) : SV_Position
{
    float2 uv = float2((vertex << 1) & 2, vertex & 2);
    return float4(uv * 2 - 1, 0, 1);
}

struct ResolveOutput
{
    uint id : SV_Target0;
    float depth : SV_Depth;
#ifdef ENGINE_MSAA_SURFACE
    float4 surface : SV_Target1;
#endif
};

[shader("fragment")]
ResolveOutput resolveGuides()
{
    ResolveOutput output;
    output.id = sourceId.SubpassLoad(0);
    output.depth = sourceDepth.SubpassLoad(0);
#ifdef ENGINE_MSAA_SURFACE
    output.surface = sourceSurface.SubpassLoad(0);
#endif
    return output;
}
