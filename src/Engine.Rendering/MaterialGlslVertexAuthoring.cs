using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    private static string ScopeGlslVertexFunctions(string source,ShaderProgram program)
    {
        if(!program.HasGlslVertex)return source;
        foreach(var function in program.GraphFunctionData)
            source=Regex.Replace(source,"\\b"+Regex.Escape(function.Name)+"\\b","_engineVertexGraph_"+function.Name);
        return source;
    }
    private static bool IsGlslVaryingInput(ShaderProgram fragment,ShaderParameter parameter)
        => GlslVaryingLocation(fragment,parameter)>=0;

    private static int GlslVaryingLocation(ShaderProgram fragment,ShaderParameter parameter)
    {
        var varyings=fragment.GlslVaryingData;
        for(int i=0;i<varyings.Length;i++)
            if(fragment.NodeData[varyings[i].NodeId!.Value].Name==parameter.Name)return i;
        return -1;
    }

    private static string? GlslVaryingArgument(ShaderProgram fragment,ShaderParameter parameter)
    {
        int index=GlslVaryingLocation(fragment,parameter);
        return index<0?null:FormattableString.Invariant($"i._engineVarying{index}");
    }

    private static void ValidateGlslVertexMaterial(ShaderProgram fragment,ShaderProgram vertex)
    {
        if(vertex.HasGlslVertex)
        {
            const string hint=ShaderGlslVaryings.ForwardSupport;
            if(IsStraightAlpha(fragment))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED",hint+" "+GlslTranslucentSupport);
            if(RenderGrassWind.IsMaterial(fragment))throw new RenderContractException("MATERIAL_GLSL_VERTEX_GRASS_WIND_UNSUPPORTED",
                "The grass wind material owns its vertex deformation. "+hint+" "+GlslTranslucentSupport);
            if(IsPremultiplied(fragment)&&!fragment.HasGlslTranslucentMaterial||IsTemporal(fragment)||CastsMaskedShadow(fragment)&&!IsGlslDiscard(fragment)&&!IsAlphaToCoverage(fragment))
                throw new RenderContractException("MATERIAL_GLSL_VERTEX_OPAQUE_REQUIRED",
                    "This material uses a separate layer, temporal vertex, or masked shadow path. "+hint+" "+GlslTranslucentSupport);

        }
        foreach(var input in fragment.GlslVaryingData)
        {
            var output=vertex.GlslVaryings.FirstOrDefault(v=>v.Name==input.Name);
            if(output?.NodeId is null||output.Type!=input.Type||output.Flat!=input.Flat)
                throw ShaderGlslVaryings.Mismatch(input,output,input.Source);
        }
    }

    private static string GlslVertexForwardSource(string source,ShaderProgram fragment,ShaderProgram vertex)
    {
        if(!vertex.HasGlslVertex)return source;
        const string outputEnd="uint objectId:TEXCOORD4; };";
        var declarations=new StringBuilder(outputEnd[..^3]);
        if (!vertex.UsesThreeGpuMath)
            declarations.Append(CultureInfo.InvariantCulture,
                $" [[vk::location({ShaderGlslVaryings.StatusLocation})]] noperspective float4 _engineVertexStatus:TEXCOORD5;");
        var writes=new StringBuilder(vertex.UsesThreeGpuMath ? "" : "o._engineVertexStatus=_engineVertexFaultVarying(_engineVertex.fault);");
        var outputs=vertex.GlslVaryings;
        var inputs=fragment.GlslVaryingData;
        for(int i=0;i<inputs.Length;i++)
        {
            var varying=inputs[i];
            int field=Array.FindIndex(outputs,v=>v.Name==varying.Name);
            string type=ShaderTypes.Slang(varying.Type);
            string interpolation = varying.Flat ? "nointerpolation " : "";
            declarations.Append(CultureInfo.InvariantCulture,
                $" [[vk::location({ShaderGlslVaryings.FirstLocation+i})]] {interpolation}{type} _engineVarying{i}:TEXCOORD{6+i};");
            writes.Append(vertex.UsesThreeGpuMath
                ? FormattableString.Invariant($"o._engineVarying{i}=_engineVertex.varying{field};")
                : FormattableString.Invariant($"o._engineVarying{i}=_engineVertex.fault==0u?_engineVertex.varying{field}:{type}(0);"));
        }
        declarations.Append(" };");
        source=ReplaceGlslVertexTemplate(source,outputEnd,declarations.ToString());
        return ReplaceGlslVertexTemplate(source,"o.objectId=i.objectId;return o;\n}",
            "o.objectId=i.objectId;"+writes+"return o;\n}",firstOnly:true);
    }

    private static string ReplaceGlslVertexTemplate(string source,string original,string replacement,bool firstOnly=false)
    {
        int index=source.IndexOf(original,StringComparison.Ordinal);
        if(index<0||!firstOnly&&source.IndexOf(original,index+original.Length,StringComparison.Ordinal)>=0)
            throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        return source[..index]+replacement+source[(index+original.Length)..];
    }

    private static string GlslVertexLocal(ShaderProgram vertex,string call)
        =>vertex.HasGlslVertex&&!vertex.UsesThreeGpuMath?call.Replace("float4 local=_engineVertex.position;",
            ShaderGlslVertexChecks.DisplacementAudit(vertex)+
            "if(_engineVertex.fault!=0u){_engineVertex.position=float4(i.position,1);_engineVertex.normal=i.normal;}float4 local=_engineVertex.position;",StringComparison.Ordinal):call;

    private static string GlslVertexInvalidFragment(ShaderProgram vertex)
        =>vertex.HasGlslVertex&&!vertex.UsesThreeGpuMath?
            "if(i._engineVertexStatus.x>0){FragmentOutput invalid;invalid.color=_engineVertexInvalidColor(i._engineVertexStatus);invalid.objectId=i.objectId;return invalid;}\n ":"";

    private static string GlslVertexFragmentBody(string source,string entry,ShaderProgram vertex)
    {
        if(!vertex.HasGlslVertex)return source;
        string start="FragmentOutput "+entry+"(VertexOutput i)\n{\n ";
        return ReplaceGlslVertexTemplate(source,start,start+GlslVertexInvalidFragment(vertex));
    }
}
