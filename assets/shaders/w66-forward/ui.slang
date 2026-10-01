struct Input {[[vk::location(0)]] float2 position:POSITION;[[vk::location(1)]] float4 color:COLOR0;};
struct Output {float4 position:SV_Position;[[vk::location(0)]] float4 color:COLOR0;};
[shader("vertex")]
Output vertexMain(Input i) {Output o;o.position=float4(i.position,0,1);o.color=i.color;return o;}
struct FragmentOutput {float4 color:SV_Target0;uint objectId:SV_Target1;};
[shader("fragment")]
FragmentOutput fragmentMain(Output i) {float3 l=i.color.rgb;float3 s=float3(l.x<=.0031308?l.x*12.92:1.055*pow(l.x,1/2.4)-.055,l.y<=.0031308?l.y*12.92:1.055*pow(l.y,1/2.4)-.055,l.z<=.0031308?l.z*12.92:1.055*pow(l.z,1/2.4)-.055);FragmentOutput o;o.color=float4(s,1);o.objectId=0;return o;}
