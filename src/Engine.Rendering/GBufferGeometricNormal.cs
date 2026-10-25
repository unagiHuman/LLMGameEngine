namespace Engine.Rendering;

public static partial class GBufferLightingShaderAuthoring
{
    // Reconstruct the actual receiver plane, before normal mapping. Never cross
    // object IDs or clear pixels. Prefer the nearer side at depth discontinuities.
    private const string GeometricNormalHelpers="""
        bool _engineReceiverPoint(int2 pixel,uint identity,out float3 point)
        {
            point=float3(0);
            if(any(pixel<0)||any(pixel>=int2(p.width,p.height)))return false;
            if(_engineGBufferIdentity.Load(int3(pixel,0))!=identity)return false;
            float depth=_engineGBufferDepth.Load(int3(pixel,0));
            if(!_engineSurfaceFinite(depth)||depth<0||depth>=1)return false;
            float2 uv=(float2(pixel)+.5)/float2(p.width,p.height);
            float4 clip=float4(uv*2-1,depth,1);
            float4 h=clip.x*_engineGBufferView.values[0]+clip.y*_engineGBufferView.values[1]+clip.z*_engineGBufferView.values[2]+_engineGBufferView.values[3];
            if(!_engineSurfaceFinite(h)||abs(h.w)<1e-8)return false;
            point=h.xyz/h.w;return _engineSurfaceFinite(point);
        }
        float3 _engineGBufferGeometricNormal(int2 pixel,uint identity,float3 position,float3 fallback)
        {
            float3 px,mx,py,my;
            bool ax=_engineReceiverPoint(pixel+int2(1,0),identity,px),bx=_engineReceiverPoint(pixel-int2(1,0),identity,mx);
            bool ay=_engineReceiverPoint(pixel+int2(0,1),identity,py),by=_engineReceiverPoint(pixel-int2(0,1),identity,my);
            if((!ax&&!bx)||(!ay&&!by))return fallback;
            float3 xp=px-position,xm=position-mx,yp=py-position,ym=position-my;
            float3 dx=ax&&(!bx||dot(xp,xp)<=dot(xm,xm))?xp:xm;
            float3 dy=ay&&(!by||dot(yp,yp)<=dot(ym,ym))?yp:ym;
            float3 normal=cross(dx,dy);float squared=dot(normal,normal);
            if(!_engineSurfaceFinite(normal)||!_engineSurfaceFinite(squared)||squared<1e-20)return fallback;
            normal/=sqrt(squared);return dot(normal,fallback)<0?-normal:normal;
        }
        """;
}
