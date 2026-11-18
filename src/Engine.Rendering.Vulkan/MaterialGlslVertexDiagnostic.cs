using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    internal RenderContractException MaterialNonfiniteError(string code,float[]? extracted=null)
    {
        var vertices=new List<ShaderProgram>();
        if(_defaultMaterialPackage?.Vertex is {HasGlslVertex:true} vertex)vertices.Add(vertex);
        if(_materialProgramLibrary is {} library)
            vertices.AddRange(library.Programs.Values.Select(p=>p.Vertex).Where(v=>v.HasGlslVertex));
        if(vertices.Count==0)return new(code);

        var signatures=vertices.DistinctBy(v=>v.IrSha256).ToLookup(ShaderGlslVertexChecks.Signature);
        extracted??=ReadPipelineTensor("extracted");
        ShaderProgram? withoutSite=null;
        for(int i=0;i+3<extracted.Length;i+=4)
        {
            if(BitConverter.SingleToUInt32Bits(extracted[i])!=ShaderGlslVertexChecks.Marker)continue;
            uint low=BitConverter.SingleToUInt32Bits(extracted[i+1]),high=BitConverter.SingleToUInt32Bits(extracted[i+2]);
            uint payload=BitConverter.SingleToUInt32Bits(extracted[i+3]);
            const uint mask=ShaderGlslVertexChecks.PayloadMask;
            const uint nan=ShaderGlslVertexChecks.NaN;
            if((low&~mask)!=nan||(high&~mask)!=nan||(payload&~mask)!=nan)continue;
            var matching=signatures[(low&mask,high&mask)];
            if(matching.Count()!=1)continue;
            var program=matching.First();uint site=payload&mask;
            if(site!=0&&ShaderGlslVertexChecks.Source(program,site,out int? nodeId) is {} source)
                return new(code,$"Non-finite GLSL vertex value at {source.File}:{source.Line}:{source.Column}.",source,nodeId);
            withoutSite??=program;
        }
        if(withoutSite?.GlslVertexSource is {} origin)
            return new(code,$"Non-finite GLSL vertex values from multiple source sites reached the same primitive in {origin.File}.",origin,null);
        return new(code);
    }
}
