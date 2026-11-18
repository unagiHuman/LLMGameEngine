using System.Globalization;

namespace Engine.Rendering;

internal static class ShaderGlslVertexChecks
{
    // All four channels remain quiet NaNs. The raw Forward HDR extract preserves these
    // bits so the existing finite-output check can look up the actual GPU failure site.
    internal const uint NaN = 0x7fc00000u;
    internal const uint Marker = NaN | 0x15ce01u;
    internal const uint PayloadMask = 0x003fffffu;

    internal static (uint Low,uint High) Signature(ShaderProgram vertex)
    {
        ulong hash=ulong.Parse(vertex.IrSha256.AsSpan(0,11),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        return ((uint)hash&PayloadMask,(uint)(hash>>22));
    }

    internal static ShaderSourceSpan? Source(ShaderProgram vertex,uint site,out int? nodeId)
    {
        var origin=vertex.GlslVertexSource??vertex.GlslTranslucentSource;
        nodeId=null;
        if(site==0)return origin;
        int id=(int)site-1;
        if(id<vertex.NodeData.Length)
        {
            nodeId=id;
            return GlslSource(vertex.NodeData[id].Source);
        }
        id-=vertex.NodeData.Length;
        foreach(var function in vertex.GraphFunctionData)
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
        source.Add("static uint _engineVertexFault;");
        source.Add("void _engineVertexRecordFault(uint site) { if(_engineVertexFault==0u) _engineVertexFault=site; }");
        foreach(string type in new[]{"float","float2","float3","float4"})
        {
            string any(string condition)=>type=="float"?condition:$"any({condition})";
            source.Add($"bool _engineVertexFinite({type} v) {{ return all((asuint(v)&0x7f800000u)!=0x7f800000u); }}");
            source.Add($"{type} _engineVertexChecked({type} v,uint site) {{ if(!_engineVertexFinite(v)) {{ _engineVertexRecordFault(site); return {type}(0); }} return v; }}");
            if(vertex.NumericChecks==ShaderNumericChecks.PerNode)
            {
                source.Add($"{type} _engineVertexDivide({type} a,{type} b,uint site) {{ if({any("(asuint(b)&0x7fffffffu)==0u")}) {{ _engineVertexRecordFault(site); return {type}(0); }} return _engineVertexChecked(a/b,site); }}");
                source.Add($"{type} _engineVertexSqrt({type} a,uint site) {{ if({any("a<0")}) {{ _engineVertexRecordFault(site); return {type}(0); }} return _engineVertexChecked(sqrt(a),site); }}");
                source.Add($"{type} _engineVertexLog({type} a,uint site) {{ if({any("a<=0")}) {{ _engineVertexRecordFault(site); return {type}(0); }} return _engineVertexChecked(log(a),site); }}");
            }
        }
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

    internal static string CheckedExpression(ShaderNode node,string expression,int site,string prefix="_engineVertex")
        =>node.Operation switch
        {
            ShaderOperation.Divide=>FormattableString.Invariant($"{prefix}Divide(_engineN{node.Arguments[0]},_engineN{node.Arguments[1]},{site}u)"),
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
