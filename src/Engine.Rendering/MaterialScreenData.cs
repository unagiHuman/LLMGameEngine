namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    /// <summary>Optional graphics product. The four original products and their source stay byte-identical.</summary>
    public static string WrapScreenData(ShaderProgram fragment,ShaderProgram vertex,string fixedForwardSource,string fixedHdrSource)
    {
        if(IsStraightAlpha(fragment))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_SCREEN_DATA_UNSUPPORTED");
        string source=Wrap(fragment,vertex,fixedForwardSource,fixedHdrSource);
        if(fragment.EntryPoint=="fragmentSurfaceMain"||fragment.NativeFunctions.Any(f=>f.Name=="fragmentSurfaceMain"))throw new RenderContractException("MATERIAL_SCREEN_DATA_RESERVED_SYMBOL");
        const string declaration="uint objectId:SV_Target1;";
        if(!source.Contains(declaration,StringComparison.Ordinal))throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        string surfaceData = fragment.SurfaceOutputs?.Raster is null ? "float4 surfaceData:SV_Target2;"
            : "[[vk::location(2)]] float4 surfaceData:SV_Target2;";
        source=source.Replace(declaration,declaration+surfaceData,StringComparison.Ordinal);
        string roughness=fragment.SurfaceOutputs is not null?"_engineAuthoredSurface.roughness":"i.material.y";
        const string result="o.objectId=i.objectId;return o;";
        foreach(string entry in new[]{"fragmentMain","fragmentHdrMain"})
        {
            int signature=source.IndexOf("FragmentOutput "+entry+"(",StringComparison.Ordinal);
            if(signature<0)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
            int start=source.IndexOf('{',signature),end=start,depth=0;
            do{char c=source[end++];if(c=='{')depth++;else if(c=='}')depth--;}while(depth>0&&end<source.Length);
            if(depth!=0)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
            string body=source[start..end];
            if(!body.Contains(result,StringComparison.Ordinal))throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
            body=body.Replace(result,"o.objectId=i.objectId;o.surfaceData=float4(n,"+roughness+");return o;",StringComparison.Ordinal)
                .Replace("invalid.objectId=i.objectId;return invalid;","invalid.objectId=i.objectId;invalid.surfaceData=asfloat(uint4(0x7fc00000u));return invalid;",StringComparison.Ordinal);
            source=source[..start]+body+source[end..];
        }
        return source.Replace("FragmentOutput fragmentHdrMain(","FragmentOutput fragmentSurfaceMain(",StringComparison.Ordinal);
    }
}
