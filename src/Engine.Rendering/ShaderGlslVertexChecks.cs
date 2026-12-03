using System.Globalization;

namespace Engine.Rendering;

internal static class ShaderGlslVertexChecks
{
    // All four channels remain quiet NaNs. The raw Forward HDR extract preserves these
    // bits so the existing finite-output check can look up the actual GPU failure site.
    internal const uint NaN = 0x7fc00000u;
    internal const uint Marker = NaN | 0x15ce01u;
    internal const uint PayloadMask = 0x003fffffu;
    internal const uint DisplacementSite = PayloadMask;
    internal const string DisplacementDiagnostic = "SHADER_GLSL_VERTEX_DISPLACEMENT_EXCEEDED";

    internal static bool AuditsDisplacement(ShaderProgram vertex)
        => vertex.DisplacementBound.HasValue && Environment.GetEnvironmentVariable("ENGINE_SHADER_AUDIT_VERTEX_DISPLACEMENT") == "1";

    internal static string DisplacementAudit(ShaderProgram vertex)
    {
        if (!AuditsDisplacement(vertex)) return "";
        float bound = vertex.DisplacementBound!.Value;
        return FormattableString.Invariant($$"""
            if (_engineVertex.fault == 0u) {
                float3 displacement = _engineVertex.position.xyz - i.position;
                float limit = {{bound:R}}f;
                if (limit == 0 ? any(displacement != 0) : length(displacement / limit) > 1.000001f)
                    _engineVertex.fault = {{DisplacementSite}}u;
            }
            """);
    }

    internal static (uint Low,uint High) Signature(ShaderProgram program)
    {
        ulong hash=ulong.Parse(program.IrSha256.AsSpan(0,11),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        return ((uint)hash&PayloadMask,(uint)(hash>>22));
    }

    internal static ShaderSourceSpan? Source(ShaderProgram program,uint site,out int? nodeId)
    {
        var origin=program.GlslVertexSource??program.GlslTranslucentSource;
        nodeId=null;
        if(site==0)return origin;
        int id=(int)site-1;
        if(id<program.NodeData.Length)
        {
            nodeId=id;
            return GlslSource(program.NodeData[id].Source);
        }
        id-=program.NodeData.Length;
        foreach(var function in program.GraphFunctionData)
        {
            if(id<function.NodeData.Length)return GlslSource(function.NodeData[id].Source);
            id-=function.NodeData.Length;
        }
        return null;

        ShaderSourceSpan? GlslSource(ShaderSourceSpan source)
            =>source.File==origin?.File&&source.Line>0?source:origin;
    }

    internal static void EmitHelpers(List<string> source,ShaderProgram vertex)
    {
        var (low,high)=Signature(vertex);
        EmitFiniteHelpers(source,vertex,"_engineVertex", outline: vertex.DevelopmentCheckedFunction is not null);
        source.Add("""
            uint _engineVertexFaultChecksum(uint site) { return ((site*2654435761u)^(site>>7))&1023u; }
            float4 _engineVertexFaultVarying(uint site)
            {
                if(site==0u)return float4(0);
                return float4(1,float(site&2047u),float(site>>11),float(_engineVertexFaultChecksum(site)));
            }
            """);
        source.Add(FormattableString.Invariant($$"""
            float4 _engineVertexInvalidColor(float4 status)
            {
                float3 encoded=status.yzw/status.x;
                uint3 rounded=uint3(round(encoded));
                uint site=rounded.x|(rounded.y<<11);
                // Interpolation may combine distinct failure sites. Reject the fragment
                // regardless, but attach a site only when the encoded components agree.
                if(any(abs(encoded-float3(rounded))>0.01)||rounded.z!=_engineVertexFaultChecksum(site))site=0u;
                return asfloat(uint4({{Marker}}u,{{NaN|low}}u,{{NaN|high}}u,{{NaN}}u|site));
            }
            """));
    }

    internal static void EmitFiniteHelpers(List<string> source,ShaderProgram program,string prefix,bool outline=false)
    {
        string attribute = outline ? "[noinline] " : "";
        source.Add($"static uint {prefix}Fault;");
        source.Add($"void {prefix}RecordFault(uint site) {{ if({prefix}Fault==0u) {prefix}Fault=site; }}");
        foreach(string type in new[]{"float","float2","float3","float4"})
        {
            string any(string condition)=>type=="float"?condition:$"any({condition})";
            source.Add($"bool {prefix}Finite({type} v) {{ return all((asuint(v)&0x7f800000u)!=0x7f800000u); }}");
            source.Add($"{attribute}{type} {prefix}Checked({type} v,uint site) {{ if(!{prefix}Finite(v)) {{ {prefix}RecordFault(site); return {type}(0); }} return v; }}");
            if(program.NumericChecks==ShaderNumericChecks.PerNode)
            {
                source.Add($"{attribute}{type} {prefix}Divide({type} a,{type} b,uint site) {{ if({any("(asuint(b)&0x7fffffffu)==0u")}) {{ {prefix}RecordFault(site); return {type}(0); }} return {prefix}Checked(a/b,site); }}");
                source.Add($"{attribute}{type} {prefix}Sqrt({type} a,uint site) {{ if({any("a<0")}) {{ {prefix}RecordFault(site); return {type}(0); }} return {prefix}Checked(sqrt(a),site); }}");
                source.Add($"{attribute}{type} {prefix}Log({type} a,uint site) {{ if({any("a<=0")}) {{ {prefix}RecordFault(site); return {type}(0); }} return {prefix}Checked(log(a),site); }}");
                if (program.DevelopmentCheckedFunction is not null)
                    source.Add($"{attribute}{type} {prefix}Pow({type} a,float b,uint site) {{ if({any("a<0")}||(b<=0&&{any("a==0")})) {{ {prefix}RecordFault(site); return {type}(0); }} return {prefix}Checked(pow(a,b),site); }}");
            }
        }
    }

    internal static string CheckedExpression(ShaderNode node,string expression,int site,string prefix="_engineVertex",bool checkPowDomain=false)
        =>node.Operation switch
        {
            ShaderOperation.Divide=>FormattableString.Invariant($"{prefix}Divide(_engineN{node.Arguments[0]},_engineN{node.Arguments[1]},{site}u)"),
            ShaderOperation.Pow when checkPowDomain=>FormattableString.Invariant($"{prefix}Pow(_engineN{node.Arguments[0]},_engineN{node.Arguments[1]},{site}u)"),
            ShaderOperation.Sqrt or ShaderOperation.Log=>FormattableString.Invariant($"{prefix}{node.Operation}(_engineN{node.Arguments[0]},{site}u)"),
            _=>FormattableString.Invariant($"{prefix}Checked({expression},{site}u)")
        };

    internal static HashSet<int> DiscardedNodes(ShaderProgram program,HashSet<string>? usedVaryings)
    {
        if(usedVaryings is null)return [];
        var outputs=program.GlslVaryings.Where(v=>v.NodeId is not null).ToArray();
        var nodes=program.NodeData.ToArray();
        var discarded=Closure(outputs.Where(v=>!usedVaryings.Contains(v.Name)).Select(v=>v.NodeId!.Value));
        if(discarded.Count==0)return discarded;
        discarded.ExceptWith(Closure(nodes.Where(n=>!discarded.Contains(n.Id)).Select(n=>n.Id)
            .Concat(outputs.Where(v=>usedVaryings.Contains(v.Name)).Select(v=>v.NodeId!.Value))
            .Append(program.OutputNodeId).Append(program.VertexNormalNodeId!.Value)));
        return discarded;

        HashSet<int> Closure(IEnumerable<int> roots)
        {
            var seen=new HashSet<int>();
            var pending=new Stack<int>(roots);
            while(pending.TryPop(out int id))
                if(seen.Add(id))
                    foreach(int argument in nodes[id].Arguments)pending.Push(argument);
            return seen;
        }
    }
}
