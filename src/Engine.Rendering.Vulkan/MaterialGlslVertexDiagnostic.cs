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
        var translucent=_materialProgramLibrary?.Programs.Values.Where(p=>p.Fragment.HasGlslTranslucentMaterial).ToArray()??[];
        string branchSamples=ShaderGlslBranchSamples.Hint(_materialProgramLibrary?.Programs.Values.Select(p=>p.Fragment)??[]);
        if(vertices.Count==0&&translucent.Length==0)return branchSamples.Length==0?new(code):new(code,branchSamples.TrimStart());

        var signatures=vertices.DistinctBy(v=>v.IrSha256).ToLookup(ShaderGlslVertexChecks.Signature);
        extracted??=ReadPipelineTensor("extracted");
        if(translucent.Length!=0)
        {
            var programs=translucent.Select(p=>p.Fragment).Concat(translucent.Where(p=>p.Vertex.HasGlslVertex).Select(p=>p.Vertex))
                .DistinctBy(p=>p.IrSha256).ToLookup(p=>(int)ShaderGlslTranslucentChecks.Signature(p)+1+
                    (p.HasGlslVertex?ShaderGlslTranslucentChecks.VertexTag:0));
            for(int i=0;i+3<extracted.Length;i+=4)
            {
                float marker=-extracted[i+1],payload=-extracted[i+2];
                if(!float.IsNaN(extracted[i])||marker<1||marker>2*ShaderGlslTranslucentChecks.VertexTag||
                    payload<1||payload>ShaderGlslTranslucentChecks.VertexTag||marker!=(int)marker||payload!=(int)payload)continue;
                var matches=programs[(int)marker];
                if(matches.Count()!=1)continue;
                var program=matches.First();
                if(ShaderGlslVertexChecks.Source(program,(uint)payload-1,out int? node) is {} source)
                    return new(code,$"Invalid translucent GLSL {program.Stage} value at {source.File}:{source.Line}:{source.Column}."+ShaderGlslBranchSamples.Hint([program]),source,node);
            }
        }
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
            if (site == ShaderGlslVertexChecks.DisplacementSite)
                return VertexDisplacementError(program);
            if(site!=0&&ShaderGlslVertexChecks.Source(program,site,out int? nodeId) is {} source)
                return new(code,$"Non-finite GLSL vertex value at {source.File}:{source.Line}:{source.Column}.",source,nodeId);
            withoutSite??=program;
        }
        if(withoutSite?.GlslVertexSource is {} origin)
            return new(code,$"Non-finite GLSL vertex values from multiple source sites reached the same primitive in {origin.File}.",origin,null);
        return branchSamples.Length==0?new(code):new(code,branchSamples.TrimStart());
    }

    private static RenderContractException VertexDisplacementError(ShaderProgram vertex)
    {
        var source = vertex.GlslVertexSource;
        string detail = $"GLSL vertex program '{source?.File ?? vertex.EntryPoint}' moved a vertex more than its declared local displacementBound ({vertex.DisplacementBound:R}).";
        return source is null ? new(ShaderGlslVertexChecks.DisplacementDiagnostic, detail)
            : new(ShaderGlslVertexChecks.DisplacementDiagnostic, detail, source, null);
    }
}
