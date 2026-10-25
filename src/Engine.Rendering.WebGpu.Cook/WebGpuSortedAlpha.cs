using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

public static partial class WebGpuRenderAuthoring
{
    private sealed record AlphaPublication(WebGpuShaderResult Fragment,WebGpuShaderCliReceipt FragmentReceipt,
        WebGpuShaderResult Vertex,WebGpuShaderCliReceipt VertexReceipt);
    private static async Task<Dictionary<string,AlphaPublication>> CookSortedAlpha(RenderAuthoringPlan plan,
        WebGpuShaderCooker cooker,string directory,WebGpuMaterialShaderSources? sources,CancellationToken token)
    {
        var result=new Dictionary<string,AlphaPublication>(StringComparer.Ordinal);
        foreach(var pass in plan.InspectPasses().Where(p=>p.TransparentSelection is not null))
        {
            if(sources is null)throw new RenderContractException("SORTED_ALPHA_HOST_SOURCES_REQUIRED");
            string source=SortedAlphaSource(pass.Program!,sources);
            var input=new WebGpuShaderRequest(source,"fragmentHdrMain",ShaderStage.Fragment);
            var fragment=await cooker.CookAsync(input,token).ConfigureAwait(false);
            var vertex=await cooker.CookAsync(input with{Source=source+"\n[shader(\"vertex\")] VertexOutput commonVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n",EntryPoint="commonVertexMain",Stage=ShaderStage.Vertex},token).ConfigureAwait(false);
            result.Add(pass.Id,new(fragment,WebGpuShaderArtifacts.Write(fragment,directory,"alpha-fragment-"+pass.Id),vertex,WebGpuShaderArtifacts.Write(vertex,directory,"alpha-vertex-"+pass.Id)));
        }
        return result;
    }
    private static string SortedAlphaSource(ShaderProgram fragment,WebGpuMaterialShaderSources sources)
    {
        string source=WebGpuShadowShader.LowerMaterial(MaterialShaderAuthoring.Wrap(fragment,MaterialShaderAuthoring.Vertex(),sources.ForwardSource,sources.HdrSource),fragment);
        source=source.Replace("baseMap.Load(","commonLoadBase(",StringComparison.Ordinal)+"\nfloat4 commonLoadBase(int3 p) { float4 t=baseMap.Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
        var textures=MaterialShaderAuthoring.TextureResources(fragment);
        for(int i=0;i<textures.Length;i++)if(textures[i].Semantic==ShaderSemantic.LinearColor)
        {string resource="_engineMaterialTexture"+i,helper="commonLoadAlpha"+i;source=source.Replace(resource+".Load(",helper+"(",StringComparison.Ordinal)+"\nfloat4 "+helper+"(int3 p) { float4 t="+resource+".Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";}
        return source;
    }
    private static void WriteSortedAlpha(Utf8JsonWriter w,AlphaPublication alpha)
    {
        w.WriteStartObject("transparency");w.WriteString("abi","sorted-alpha-layer-v1");w.WriteString("scratchFormat","rgba16float");
        Write("fragment",alpha.Fragment,alpha.FragmentReceipt);Write("vertex",alpha.Vertex,alpha.VertexReceipt);w.WriteEndObject();
        void Write(string name,WebGpuShaderResult shader,WebGpuShaderCliReceipt receipt)
        {w.WriteStartObject(name);w.WriteString("wgsl",Path.GetFileName(receipt.WgslPath));w.WriteString("wgslSha256",shader.Manifest.WgslSha256);w.WriteString("entryPoint",shader.Manifest.EntryPoint);w.WriteEndObject();}
    }
}
