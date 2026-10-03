// Limited FSRCNN-small x2 inference: HWIO correlation / SAME zero padding / channel PReLU / pixel shuffle.
[[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;
[[vk::binding(3,0)]] StructuredBuffer<float> weights;
[[vk::binding(4,0)]] StructuredBuffer<float> rgbSource;
struct Parameters { uint width,height,mode,kernel,inChannels,outChannels,weightOffset,biasOffset; uint alphaOffset,outputBiasOffset,outWidth,outHeight,pad0,pad1,pad2,pad3; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;
float3 rgb(int2 xy){xy=clamp(xy,int2(0),int2(p.width-1,p.height-1));uint i=(xy.y*p.width+xy.x)*4;return float3(rgbSource[i],rgbSource[i+1],rgbSource[i+2]);}
float3 bilinear(float2 xy){float2 q=clamp(xy,float2(0),float2(p.width-1,p.height-1));int2 a=int2(floor(q));float2 f=frac(q);return lerp(lerp(rgb(a),rgb(a+int2(1,0)),f.x),lerp(rgb(a+int2(0,1)),rgb(a+1),f.x),f.y);}
[shader("compute")]
[numthreads(64,1,1)]
void neuralMain(uint3 tid:SV_DispatchThreadID)
{
 uint index=tid.x;uint total=p.outWidth*p.outHeight*(p.mode==1?p.outChannels:1);if(index>=total)return;
 uint pixel=p.mode==1?index/p.outChannels:index;uint2 xy=uint2(pixel%p.outWidth,pixel/p.outWidth);
 if(p.mode==0){uint i=pixel*4;outputValues[pixel]=dot(float3(inputValues[i],inputValues[i+1],inputValues[i+2]),float3(.299,.587,.114));return;}
 if(p.mode==1)
 {
  int radius=int(p.kernel)/2;uint oc=index%p.outChannels;
   float value=p.biasOffset==0xffffffffu?0:weights[p.biasOffset+oc];
   for(uint ky=0;ky<p.kernel;ky++)for(uint kx=0;kx<p.kernel;kx++)
   {
    int2 q=int2(xy)+int2(kx,ky)-radius;if(any(q<0)||q.x>=p.width||q.y>=p.height)continue;
    uint i=(q.y*p.width+q.x)*p.inChannels;uint w=p.weightOffset+(ky*p.kernel+kx)*p.inChannels*p.outChannels+oc;
    for(uint ic=0;ic<p.inChannels;ic++)value+=inputValues[i+ic]*weights[w+ic*p.outChannels];
   }
   if(p.alphaOffset!=0xffffffffu&&value<0)value*=weights[p.alphaOffset+oc];outputValues[index]=value;
  return;
 }
 // Learned luminance replaces bilinear luminance; bilinear RGB color difference is preserved.
 uint2 q=xy/2;uint c=(xy.y%2)*2+xy.x%2;float y=inputValues[(q.y*p.width+q.x)*4+c]+weights[p.outputBiasOffset];float3 color=bilinear((float2(xy)+.5)*.5-.5);float oldY=dot(color,float3(.299,.587,.114));color=saturate(color+(y-oldY));uint o=pixel*4;outputValues[o]=color.x;outputValues[o+1]=color.y;outputValues[o+2]=color.z;outputValues[o+3]=1;
}
