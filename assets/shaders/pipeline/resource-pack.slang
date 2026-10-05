[[vk::binding(1,0)]] StructuredBuffer<uint4> inputValues;
[[vk::binding(2,0)]] RWStructuredBuffer<uint> outputValues;
struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;
[shader("compute")]
[numthreads(8,8,1)]
void resourcePackMain(uint3 tid:SV_DispatchThreadID)
{
    if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
    uint pixel=tid.y*p.outWidth+tid.x;
    uint4 value=inputValues[pixel];
    uint index=pixel*p.pad0;
    outputValues[index]=value.x;
    if(p.pad0>=2)outputValues[index+1]=value.y;
    if(p.pad0==4){outputValues[index+2]=value.z;outputValues[index+3]=value.w;}
}
