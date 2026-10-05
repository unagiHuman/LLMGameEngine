namespace Engine.Rendering;

/// <summary>Composable linear radiance. Opting in replaces the legacy Camera light; emission is still added separately.</summary>
public static class MaterialLighting
{
    public static ShaderExpr<ShaderFloat3> Direct(ShaderGraphBuilder graph,ShaderMaterialSurface surface)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(surface);
        return graph.DirectLighting(surface,graph.ReuseInput<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition),
            graph.ReuseInput<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection));
    }
    public static ShaderMaterialSurface Lit(ShaderGraphBuilder graph,ShaderMaterialSurface surface)
        => surface with{LightingRadiance=Direct(graph,surface)};
    public static ShaderExpr<ShaderFloat3> Direct(ShaderGraphBuilder graph,ShaderMaterialSurface surface,ShaderShadowMap2D shadow)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(surface);
        return graph.DirectLighting(surface,graph.ReuseInput<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition),graph.ReuseInput<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection),shadow);
    }
    public static ShaderMaterialSurface Lit(ShaderGraphBuilder graph,ShaderMaterialSurface surface,ShaderShadowMap2D shadow)
        =>surface with{LightingRadiance=Direct(graph,surface,shadow)};
    public static bool RequiresLights(ShaderProgram program)=>program.Resources.Any(r=>r.Kind=="sceneLights");
}

public sealed partial class ShaderGraphBuilder
{
    public ShaderExpr<ShaderFloat3> DirectLighting(ShaderMaterialSurface surface,ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> viewDirection,ShaderSourceSpan? source=null)
    {
        Mutable();const string name="sceneLights";
        if(!resources.ContainsKey(name))_=Resource(name,"sceneLights",ShaderValueType.Float3,ShaderSemantic.LinearColor);
        return Append<ShaderFloat3>(ShaderOperation.DirectLighting,ShaderSemantic.LinearColor,
            [Own(surface.BaseColor).Id,Own(surface.Metallic).Id,Own(surface.Roughness).Id,Own(surface.Normal).Id,Own(position).Id,Own(viewDirection).Id],[],name,source??new("<MaterialLighting.Direct>",Symbol:"MaterialLighting.Direct"));
    }
}

public static partial class MaterialShaderAuthoring
{
    public static ShaderResourceBinding[] TextureResources(ShaderProgram program)=>program.Resources.Where(r=>r.Kind is "texture2D" or "textureCube").ToArray();
    private const string LightingHelpers="""
        struct _engineMaterialLightBlock{float4 values[65];};
        [[vk::binding(6,2)]] ConstantBuffer<_engineMaterialLightBlock> _engineMaterialLights;
        float3 _engineDirectLighting(float4 color,float metallic,float roughness,float3 normal,float3 position,float3 viewDirection)
        {
            if(!_engineSurfaceFinite(color)||!_engineSurfaceFinite(metallic)||!_engineSurfaceFinite(roughness)||!_engineSurfaceFinite(normal)||!_engineSurfaceFinite(position)||!_engineSurfaceFinite(viewDirection)||dot(normal,normal)<1e-8||dot(viewDirection,viewDirection)<1e-8||metallic<0||metallic>1||roughness<0||roughness>1){_engineSurfaceInvalid=true;return float3(0);}
            float3 base=color.rgb,n=normalize(normal),v=normalize(viewDirection),sum=0;float rough=max(roughness,.045),nv=max(dot(n,v),0);
            for(int j=0;j<int(_engineMaterialLights.values[0].x);j++)
            {
                float4 p=_engineMaterialLights.values[1+j*4],dir=_engineMaterialLights.values[2+j*4],c=_engineMaterialLights.values[3+j*4],cone=_engineMaterialLights.values[4+j*4];
                float3 delta=p.xyz-position;float d2=dot(delta,delta),distance=sqrt(d2);float3 l=p.w==0?dir.xyz:normalizedOr(delta,n);float attenuation=1;
                if(p.w!=0){float window=max(1-pow(distance/dir.w,4),0);attenuation=window*window/max(d2,.0001);}
                if(p.w==2){float cosine=dot(-l,dir.xyz);float spot=saturate((cosine-cone.y)/(cone.x-cone.y));attenuation*=spot*spot*(3-2*spot);}
                float3 h=normalizedOr(v+l,n);float nl=max(dot(n,l),0),nh=max(dot(n,h),0),vh=max(dot(v,h),0);
                float alpha=rough*rough,a2=alpha*alpha,denom=nh*nh*(a2-1)+1,d=a2/(3.141592653589793*denom*denom),k=(rough+1)*(rough+1)/8;
                float g=(nv/(nv*(1-k)+k))*(nl/(nl*(1-k)+k));float3 f0=lerp(float3(.04),base,metallic),f=f0+(1-f0)*pow(1-vh,5);
                float3 diffuse=(1-f)*(1-metallic)*base/3.141592653589793,specular=nv>0&&nl>0?d*g*f/max(4*nv*nl,.0001):float3(0);
                sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation;
            }
            if(!_engineSurfaceFinite(sum))_engineSurfaceInvalid=true;return sum;
        }
        """;
}
