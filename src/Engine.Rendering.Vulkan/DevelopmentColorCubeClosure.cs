using System.Globalization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    private static string ColorCubeName(int index)=>"color/cube"+index.ToString("D2",CultureInfo.InvariantCulture)+".cube";
    private static Dictionary<string,string> AddColorCubes(IDictionary<string,byte[]> files,ColorPipelinePlan plan)
    {
        var cubes=plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.CubeAsset is not null).Select(s=>s.CubeAsset!)
            .DistinctBy(c=>c.ContentSha256).OrderBy(c=>c.ContentSha256,StringComparer.Ordinal).ToArray();
        if(ArchiveFor(plan) is null&&cubes.Length>14)throw new RenderContractException("COLOR_SAMPLE_CAPACITY");
        var references=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<cubes.Length;i++){string name=ColorCubeName(i);files.Add(name,CubePayload.Encode(cubes[i]));references.Add(cubes[i].ContentSha256,name);}
        return references;
    }
    private static bool ColorCubeAllowed(string reference)=>Enumerable.Range(0,14).Any(i=>reference==ColorCubeName(i));
    private static Func<string,ColorSampleBinding> ColorCubeResolver(Func<string,byte[]> read,PipelineArchiveBudget? budget=null)
    {
        var cache=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        return reference=>
        {
            if(cache.TryGetValue(reference,out var cached))return cached;
            if(!(budget is null?ColorCubeAllowed(reference):SlotReference(reference,"color/cube",".cube",2)))throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE");
            var result=ColorSampleBinding.Cube(CubePayload.Decode(read(reference)));
            if(cache.Values.Any(c=>c.ContentSha256==result.ContentSha256))throw new RenderContractException("DEV_PIPELINE_COLOR_DUPLICATE");
            cache.Add(reference,result);return result;
        };
    }
}
