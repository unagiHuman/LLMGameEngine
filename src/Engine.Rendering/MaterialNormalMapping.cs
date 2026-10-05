using System.Runtime.CompilerServices;

namespace Engine.Rendering;

/// <summary>Typed opaque Fragment normal-map helpers. Data RGB uses positive tangent Y and no color decoding.</summary>
public static class MaterialNormalMapping
{
    private const string DecodeFunction = "engineMaterialNormalDecode";
    private const string WorldFunction = "engineMaterialNormalToWorld";
    private const string InvalidNormal = "asfloat(uint3(2143289344))";
    private static string Finite(string value) => "all((asuint("+value+")&2139095040)!=2139095040)";
    private static ShaderSourceSpan Origin(string symbol,[CallerFilePath]string file="",[CallerLineNumber]int line=0)
        =>new(file,line,Symbol:"MaterialNormalMapping."+symbol);

    private static ShaderNativeFunction DecodeDeclaration()
    {
        const string vector="float3((data.xy*2.0-1.0)*strength,data.z*2.0-1.0)";
        string square="dot("+vector+","+vector+")";
        string valid=Finite("data")+"&&"+Finite("strength")+"&&"+Finite(vector)+"&&"+Finite(square)+"&&("+square+">0.0)";
        return new(DecodeFunction,ShaderValueType.Float3,ShaderSemantic.TangentNormal,
            [new("data",ShaderValueType.Float4),new("strength",ShaderValueType.Float)],
            "("+valid+"?normalize("+vector+"):"+InvalidNormal+")",[ShaderStage.Fragment],["float32"])
            {Source=Origin(nameof(Decode))};
    }
    private static ShaderNativeFunction WorldDeclaration()
    {
        const string vector="(mapped.x*tangent+mapped.y*bitangent+mapped.z*normal)";
        string square="dot("+vector+","+vector+")";
        string valid=Finite("mapped")+"&&"+Finite("tangent")+"&&"+Finite("bitangent")+"&&"+Finite("normal")+"&&"+Finite(vector)+"&&"+Finite(square)+"&&("+square+">0.0)";
        return new(WorldFunction,ShaderValueType.Float3,ShaderSemantic.WorldNormal,
            [new("mapped",ShaderValueType.Float3,ShaderSemantic.TangentNormal),
             new("tangent",ShaderValueType.Float3,ShaderSemantic.WorldDirection),
             new("bitangent",ShaderValueType.Float3,ShaderSemantic.WorldDirection),
             new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "("+valid+"?normalize("+vector+"):"+InvalidNormal+")",[ShaderStage.Fragment],["float32"])
            {Source=Origin(nameof(ToWorld))};
    }
    private static void Require<T>(ShaderGraphBuilder graph,ShaderExpr<T> value,ShaderSemantic meaning) where T:struct
    {
        if(!ReferenceEquals(value.Builder,graph))throw ShaderErrors.Fail("SHADER_GRAPH_OWNER","Normal-map expressions must belong to the supplied graph.");
        var node=graph.Node(value.NodeId);
        if(node.Type!=ShaderTypes.Type<T>()||node.Semantic!=meaning)
            throw ShaderErrors.Fail("MATERIAL_NORMAL_MEANING","The normal-map expression has a different type or coordinate meaning.",node,ShaderTypes.Type<T>()+"/"+meaning,node.Type+"/"+node.Semantic);
    }

    /// <summary>Decode RGB*2-1, scale tangent xy and preserve z, then normalize. Zero/nonfinite results become a NaN sentinel rejected by Surface validation.</summary>
    public static ShaderExpr<ShaderFloat3> Decode(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> sampledData,ShaderExpr<ShaderFloat> strength,
        [CallerFilePath]string file="",[CallerLineNumber]int line=0)
    {
        ArgumentNullException.ThrowIfNull(graph);Require(graph,sampledData,ShaderSemantic.None);Require(graph,strength,ShaderSemantic.None);
        graph.EnsureNative(DecodeDeclaration());
        return graph.Call<ShaderFloat3>(DecodeFunction,new(file,line,Symbol:"MaterialNormalMapping.Decode"),ShaderValue.From(sampledData),ShaderValue.From(strength));
    }

    /// <summary>Use the Fragment's worldTangent/worldBitangent/worldNormal inputs. Repeated calls reuse matching built-in inputs and helper declarations.</summary>
    public static ShaderExpr<ShaderFloat3> ToWorld(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> tangentNormal,
        [CallerFilePath]string file="",[CallerLineNumber]int line=0)
    {
        ArgumentNullException.ThrowIfNull(graph);Require(graph,tangentNormal,ShaderSemantic.TangentNormal);
        var normal=graph.ReuseInput<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal,Origin(nameof(ToWorld)));
        return ToWorld(graph,tangentNormal,normal,file,line);
    }

    /// <summary>Reuse an existing geometric World Normal while obtaining the two Fragment tangent-frame inputs.</summary>
    public static ShaderExpr<ShaderFloat3> ToWorld(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> tangentNormal,ShaderExpr<ShaderFloat3> normal,
        [CallerFilePath]string file="",[CallerLineNumber]int line=0)
    {
        ArgumentNullException.ThrowIfNull(graph);Require(graph,tangentNormal,ShaderSemantic.TangentNormal);Require(graph,normal,ShaderSemantic.WorldNormal);
        var tangent=graph.ReuseInput<ShaderFloat3>("worldTangent",ShaderSemantic.WorldDirection,Origin(nameof(ToWorld)));
        var bitangent=graph.ReuseInput<ShaderFloat3>("worldBitangent",ShaderSemantic.WorldDirection,Origin(nameof(ToWorld)));
        return ToWorld(graph,tangentNormal,tangent,bitangent,normal,file,line);
    }

    /// <summary>Transform an explicitly supplied typed tangent frame. No coordinate reinterpretation or implicit handedness change is performed.</summary>
    public static ShaderExpr<ShaderFloat3> ToWorld(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> tangentNormal,
        ShaderExpr<ShaderFloat3> tangent,ShaderExpr<ShaderFloat3> bitangent,ShaderExpr<ShaderFloat3> normal,
        [CallerFilePath]string file="",[CallerLineNumber]int line=0)
    {
        ArgumentNullException.ThrowIfNull(graph);Require(graph,tangentNormal,ShaderSemantic.TangentNormal);Require(graph,tangent,ShaderSemantic.WorldDirection);
        Require(graph,bitangent,ShaderSemantic.WorldDirection);Require(graph,normal,ShaderSemantic.WorldNormal);
        graph.EnsureNative(WorldDeclaration());
        return graph.Call<ShaderFloat3>(WorldFunction,new(file,line,Symbol:"MaterialNormalMapping.ToWorld"),ShaderValue.From(tangentNormal),ShaderValue.From(tangent),ShaderValue.From(bitangent),ShaderValue.From(normal));
    }
}
