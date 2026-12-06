namespace Engine.Rendering;

public static partial class ColorShaderAuthoring
{
    private static string PreviousViewRaySource() => """
    float4 _enginePreviousViewRay(float2 uv)
    {
        if(!_engineSampleFinite(uv)){_engineSampleInvalid=true;return float4(0);}
        if(_engineMotionValues[35]==0||any(uv<0)||any(uv>1))return float4(0);
        uint tail=44+uint(_engineMotionValues[39])*20;
        float3 forward=float3(_engineMotionValues[36],_engineMotionValues[37],_engineMotionValues[38]);
        if(_engineMotionValues[tail+16]!=0)return float4(forward,1);
        float4 world=_engineMotionTransform(float4(uv*2-1,0.5,1),tail);
        if(!_engineSampleFinite(world)||abs(world.w)<1e-8)return float4(0);
        float3 eye=float3(_engineMotionValues[32],_engineMotionValues[33],_engineMotionValues[34]);
        float3 delta=world.xyz/world.w-eye;
        float squared=dot(delta,delta);
        if(!_engineSampleFinite(delta)||!_engineSampleFinite(squared)||squared<1e-16)return float4(0);
        float3 direction=delta/sqrt(squared);
        if(!_engineSampleFinite(direction))return float4(0);
        return float4(direction,1);
    }
    """ + "\n";
    private static string PreviousViewSource() => """
    float4 _enginePreviousViewProject(float3 worldPosition)
    {
        if(!_engineSampleFinite(worldPosition)){_engineSampleInvalid=true;return float4(0);}
        if(_engineMotionValues[35]==0)return float4(0);
        float3 eye=float3(_engineMotionValues[32],_engineMotionValues[33],_engineMotionValues[34]);
        float3 forward=float3(_engineMotionValues[36],_engineMotionValues[37],_engineMotionValues[38]);
        float forwardDepth=dot(worldPosition-eye,forward);
        float4 clip=_engineMotionTransform(float4(worldPosition,1),16);
        if(!_engineSampleFinite(clip)||!_engineSampleFinite(forwardDepth)){_engineSampleInvalid=true;return float4(0);}
        if(forwardDepth<0||clip.w<1e-8)return float4(0);
        float3 ndc=clip.xyz/clip.w;
        if(!_engineSampleFinite(ndc)){_engineSampleInvalid=true;return float4(0);}
        float2 uv=ndc.xy*.5+.5;
        if(any(uv<0)||any(uv>1)||ndc.z<0||ndc.z>=1)return float4(0);
        return float4(uv,ndc.z,1);
    }
    """ + "\n";
    private static string MotionSource(int descriptor, int searchSteps)=>"[[vk::binding("+descriptor+",0)]] StructuredBuffer<float> _engineMotionValues;\n"+$$"""
    float4 _engineMotionTransform(float4 value,uint start)
    {
        float4 r0=float4(_engineMotionValues[start],_engineMotionValues[start+1],_engineMotionValues[start+2],_engineMotionValues[start+3]);
        float4 r1=float4(_engineMotionValues[start+4],_engineMotionValues[start+5],_engineMotionValues[start+6],_engineMotionValues[start+7]);
        float4 r2=float4(_engineMotionValues[start+8],_engineMotionValues[start+9],_engineMotionValues[start+10],_engineMotionValues[start+11]);
        float4 r3=float4(_engineMotionValues[start+12],_engineMotionValues[start+13],_engineMotionValues[start+14],_engineMotionValues[start+15]);
        return value.x*r0+value.y*r1+value.z*r2+value.w*r3;
    }
    float4 _engineMotionReproject(uint id,float2 uv,float depth)
    {
        if(_engineMotionValues[35]==0||id==0||!_engineSampleFinite(depth)||depth<0||depth>=1)return float4(0);
        uint count=uint(_engineMotionValues[39]),lo=0,hi=count,found=count;
        [loop] for(uint search=0;search<{{searchSteps}}&&lo<hi;search++)
        {
            uint middle=lo+(hi-lo)/2,key=asuint(_engineMotionValues[44+middle*20]);
            if(key==id){found=middle;break;}if(key<id)lo=middle+1;else hi=middle;
        }
        if(found==count||_engineMotionValues[44+found*20+1]==0)return float4(0);
        float4 current=_engineMotionTransform(float4(uv*2-1,depth,1),0);
        if(!_engineSampleFinite(current)||abs(current.w)<1e-8)return float4(0);
        float4 previous=_engineMotionTransform(float4(current.xyz/current.w,1),48+found*20);
        if(!_engineSampleFinite(previous)||abs(previous.w)<1e-8)return float4(0);
        float3 world=previous.xyz/previous.w;
        float3 eye=float3(_engineMotionValues[32],_engineMotionValues[33],_engineMotionValues[34]);
        float3 forward=float3(_engineMotionValues[36],_engineMotionValues[37],_engineMotionValues[38]);
        float forwardDepth=dot(world-eye,forward);
        float4 clip=_engineMotionTransform(float4(world,1),16);
        if(!_engineSampleFinite(clip)||!_engineSampleFinite(forwardDepth)||forwardDepth<0||clip.w<1e-8)return float4(0);
        float3 ndc=clip.xyz/clip.w;float2 projected=ndc.xy*.5+.5;
        if(!_engineSampleFinite(ndc)||any(projected<0)||any(projected>1)||ndc.z<0||ndc.z>=1)return float4(0);
        return float4(projected,ndc.z,1);
    }
    """+"\n";
}
