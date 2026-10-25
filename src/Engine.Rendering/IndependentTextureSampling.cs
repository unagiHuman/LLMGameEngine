namespace Engine.Rendering;

/// <summary>Versioned extension of the existing default base-map wrapper; legacy uniform codes retain the old float interpolation.</summary>
public static class IndependentTextureSampling
{
    public const int Version = 2;
    public static string UpgradeMaterialSource(string source)
    {
        const string declaration="float4 engineSampleMaterial(float2 uv,float filter,float address)";
        int start=source.IndexOf(declaration,StringComparison.Ordinal);
        if(start<0||source.IndexOf(declaration,start+declaration.Length,StringComparison.Ordinal)>=0)throw new RenderContractException("MATERIAL_SAMPLER_WRAPPER");
        int body=source.IndexOf('{',start+declaration.Length);
        if(body<0)throw new RenderContractException("MATERIAL_SAMPLER_WRAPPER");
        return source.Insert(body+1,"\n            if(filter>=2||address>=2)return baseMap.Sample(baseSampler,uv); // independent texture sampler v2\n");
    }
}
