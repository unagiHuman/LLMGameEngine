namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    // Project the receiver plane into shadow (u,v,depth). The signed depth at each
    // PCF texel center removes the slope error without pushing the receiver away.
    // No screen derivatives: the same helper works in fragment and compute.
    private const string ReceiverPlaneHelpers="""
        float2 _engineReceiverPlaneGradient(float3 normal,float3 projected,float w,float4 r0,float4 r1,float4 r2)
        {
            float squared=dot(normal,normal);
            if(!_engineSurfaceFinite(normal)||!_engineSurfaceFinite(squared)||squared<1e-12){_engineSurfaceInvalid=true;return float2(0);}
            normal/=sqrt(squared);
            float3 u=(float3(r0.x,r1.x,r2.x)-projected.x*float3(r0.w,r1.w,r2.w))*(.5/w);
            float3 v=(float3(r0.y,r1.y,r2.y)-projected.y*float3(r0.w,r1.w,r2.w))*(.5/w);
            float3 z=(float3(r0.z,r1.z,r2.z)-projected.z*float3(r0.w,r1.w,r2.w))/w;
            float3 plane=float3(dot(normal,cross(v,z)),dot(normal,cross(z,u)),dot(normal,cross(u,v)));
            float scale=max(abs(plane.x),max(abs(plane.y),abs(plane.z)));
            if(!_engineSurfaceFinite(plane)||!_engineSurfaceFinite(scale)){_engineSurfaceInvalid=true;return float2(0);}
            // Nearly edge-on receivers have no stable local depth graph. Retain
            // the authored constant bias instead of introducing unbounded offsets.
            if(scale<1e-20||abs(plane.z)<scale*1e-4)return float2(0);
            return -plane.xy/plane.z;
        }
        """;
}
