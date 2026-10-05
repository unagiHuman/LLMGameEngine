using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class MaterialEnvironment
{
    /// <summary>One ordinary GGX-prefiltered Cube, roughness mip and the existing analytic split-sum BRDF. A declared sample direction allows public box projection.</summary>
    public static ShaderExpr<ShaderFloat3> SpecularRadiance(ShaderGraphBuilder graph,ShaderMaterialSurface surface,
        ShaderSampledCube specular,int specularMips,ShaderExpr<ShaderFloat> intensity,ShaderExpr<ShaderFloat> worldToEnvironmentYaw,
        ShaderExpr<ShaderFloat3>? sampleDirection=null)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(surface);
        if(specularMips is <1 or >7)throw new RenderContractException("ENVIRONMENT_MIP_COUNT");
        var source=new ShaderSourceSpan("<MaterialEnvironment.SpecularRadiance>",Symbol:"MaterialEnvironment.SpecularRadiance");
        EnsureFunctions(graph,source);
        var view=graph.ReuseInput<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection,source);
        var normal=graph.Call<ShaderFloat3>("environmentNormalize",source,ShaderValue.From(surface.Normal));
        var reflected=sampleDirection??graph.Call<ShaderFloat3>("environmentReflect",source,ShaderValue.From(view),ShaderValue.From(surface.Normal));
        var direction=graph.Call<ShaderFloat3>("environmentRotate",source,ShaderValue.From(reflected),ShaderValue.From(worldToEnvironmentYaw));
        var color=graph.Rgb(graph.SampleCube(specular,direction,graph.Multiply(surface.Roughness,graph.Constant(specularMips-1f)),source));
        var nv=graph.Saturate(graph.Dot(normal,view));
        var weight=graph.Call<ShaderFloat3>("environmentSpecularWeight",source,ShaderValue.From(graph.Rgb(surface.BaseColor)),
            ShaderValue.From(surface.Metallic),ShaderValue.From(surface.Roughness),ShaderValue.From(nv));
        return graph.Scale(graph.Multiply(color,weight),intensity,source);
    }
    private static void EnsureFunctions(ShaderGraphBuilder graph,ShaderSourceSpan source)
    {
        void Native(string name,ShaderSemantic semantic,ShaderNativeParameter[] args,string expression)=>graph.EnsureNative(new(name,ShaderValueType.Float3,semantic,args,expression,graph.UsesGBufferSurface?[ShaderStage.Compute]:[ShaderStage.Fragment],[]){Source=source});
        Native("environmentNormalize",ShaderSemantic.WorldDirection,[new("direction",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"normalize(direction)");
        Native("environmentReflect",ShaderSemantic.WorldDirection,[new("view",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"normalize(2.0*normalize(normal)*dot(normalize(view),normalize(normal))-normalize(view))");
        Native("environmentRotate",ShaderSemantic.WorldDirection,[new("direction",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("yaw",ShaderValueType.Float)],"float3(cos(yaw)*direction.x-sin(yaw)*direction.z,direction.y,sin(yaw)*direction.x+cos(yaw)*direction.z)");
        Native("environmentDiffuseWeight",ShaderSemantic.LinearColor,[new("base",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("metal",ShaderValueType.Float),new("rough",ShaderValueType.Float),new("nv",ShaderValueType.Float)],"base*(1.0-metal)*(1.0-(lerp(float3(0.04),base,metal)+(max(float3(1.0-rough),lerp(float3(0.04),base,metal))-lerp(float3(0.04),base,metal))*pow(1.0-nv,5.0)))");
        // The same analytic split-sum fit used by the existing public full IBL recipe.
        Native("environmentSpecularWeight",ShaderSemantic.LinearColor,[new("base",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("metal",ShaderValueType.Float),new("rough",ShaderValueType.Float),new("nv",ShaderValueType.Float)],
            "max(lerp(float3(0.04),base,metal)*(-1.04*(min((1.0-rough)*(1.0-rough),exp2(-9.28*nv))*(1.0-rough)+0.0425-0.0275*rough)+1.04-0.572*rough)+float3(1.04*(min((1.0-rough)*(1.0-rough),exp2(-9.28*nv))*(1.0-rough)+0.0425-0.0275*rough)-0.04+0.022*rough),float3(0))");
    }
}
