struct GeometryValidationParameters
{
    uint count; uint streamIndex; uint gridWidth; uint gridHeight;
    float4 minimum; float4 maximum;
};
[[vk::push_constant]] ConstantBuffer<GeometryValidationParameters> parameters;
[[vk::binding(0,0)]] StructuredBuffer<float4> sourceVertices;
[[vk::binding(1,0)]] RWStructuredBuffer<float4> safeVertices;
[[vk::binding(2,0)]] RWStructuredBuffer<uint> validation;

[shader("compute")]
[numthreads(64,1,1)]
void geometryValidationMain(uint3 invocation:SV_DispatchThreadID)
{
    uint vertex=invocation.x;
    if(vertex>=parameters.count)return;
    float4 a=sourceVertices[vertex*2];
    float4 b=sourceVertices[vertex*2+1];
    float3 normal=float3(a.w,b.x,b.y);
    float squared=dot(normal,normal);
    uint reasons=0;
    if(!all(isfinite(a))||!all(isfinite(b)))reasons|=1u;
    if(!isfinite(squared)||squared<1e-8)reasons|=2u;
    if(all(isfinite(a.xyz))&&(!all(a.xyz>=parameters.minimum.xyz)||!all(a.xyz<=parameters.maximum.xyz)))reasons|=4u;
    // Zero pads retain the original stream contract. Opt-in world grids retain
    // exact fixed UV correspondence rather than trusting a mutable GPU producer.
    if(parameters.gridWidth!=0||parameters.gridHeight!=0)
    {
        uint width=parameters.gridWidth,height=parameters.gridHeight;
        bool validGrid=width>=2&&height>=2&&width*height==parameters.count;
        if(!validGrid)reasons|=8u;
        if(validGrid&&all(isfinite(b.zw))&&!all(b.zw==float2(float(vertex%width)/float(width-1),float(vertex/width)/float(height-1))))reasons|=16u;
    }
    bool valid=reasons==0;
    if(valid)
    {
        // The vertex ABI consumes a normal direction. Unit length also bounds the
        // inverse-transpose multiplication proven by the rigid World preflight.
        normal*=rsqrt(squared);
        a.w=normal.x;b.xy=normal.yz;
    }
    else
    {
        uint ignored;
        InterlockedOr(validation[0],1,ignored);
        InterlockedMin(validation[1],parameters.streamIndex,ignored);
        InterlockedMin(validation[2],vertex,ignored);
        // The fourth word starts at UINT_MAX. Clearing bits preserves the old
        // sixteen-byte ABI and deterministically accumulates the stream's reasons.
        InterlockedAnd(validation[3],~reasons,ignored);
        // Invalid authored data never reaches vertex fetch. The frame is rejected
        // from the tiny flag receipt after the common Fence, before publication.
        a=float4(parameters.minimum.xyz,0);
        b=float4(1,0,0,0);
    }
    safeVertices[vertex*2]=a;
    safeVertices[vertex*2+1]=b;
}
