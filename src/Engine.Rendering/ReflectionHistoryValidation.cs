using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit checks for the visible source of a screen reflection, in addition to the receiver's reprojection.</summary>
public static partial class ReflectionHistoryValidation
{
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static string Identity(string v) => "(" + v + ".w==1&&all(" + v + ".xy>=0)&&all(" + v + ".xy<=65535)&&all(floor(" + v + ".xy)==" + v + ".xy)&&(" + v + ".x!=0||" + v + ".y!=0))";
    private static string Record(string v) => "((" + v + ".z==0||" + v + ".z==1)&&(" + Identity(v) + "||(" + v + ".w==0&&" + v + ".z==0&&all(" + v + ".xy==0))))";

    /// <summary>Float4/None: exact visible source low/high ObjectId, source motion-valid, hit-valid. Misses are zero.</summary>
    public static ShaderExpr<ShaderFloat4> SourceRecord(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> identity, ShaderExpr<ShaderBool> hit, ShaderExpr<ShaderBool> sourceMotionValid)
    {
        ArgumentNullException.ThrowIfNull(graph);
        graph.EnsureNative(new("reflectionHistorySourceRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("id", ShaderValueType.Float4), new("hit", ShaderValueType.Bool), new("motionValid", ShaderValueType.Bool)],
            "(" + Finite("id") + "&&id.z==0&&(" + Identity("id") + "||(id.w==0&&all(id.xy==0)))?(hit&&" + Identity("id") + "?float4(id.xy,motionValid?1.0:0.0,1.0):float4(0)):float4(" + Invalid + "))",
            [ShaderStage.Compute], ["float32"]));
        return graph.Divide(graph.Call<ShaderFloat4>("reflectionHistorySourceRecord", null,
            ShaderValue.From(identity), ShaderValue.From(hit), ShaderValue.From(sourceMotionValid)), graph.Constant(Vector4.One));
    }

    /// <summary>
    /// Require the same reflected visible ObjectId at the receiver's history donor and valid current source motion.
    /// This rejects a changed object or registration, but does not prove the same reflected point, material or radiance.
    /// Authors still reset on lighting changes and camera cuts. Both records are checked even when receiver history is rejected.
    /// </summary>
    public static ShaderTemporalSurface RequireSource(ShaderGraphBuilder graph, ShaderTemporalSurface receiver,
        ShaderExpr<ShaderFloat4> currentSource, ShaderSampled2D previousSource)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(receiver);
        if (!ReferenceEquals(receiver.Owner, graph)) throw new RenderContractException("TEMPORAL_EFFECT_OWNER");
        if (previousSource is null || previousSource.Kind != "storageBuffer" || previousSource.Semantic != ShaderSemantic.None)
            throw new RenderContractException("TEMPORAL_EFFECT_RESOURCE");
        var old = graph.Sample(previousSource, receiver.HistoryUv, graph.Constant(0f));
        graph.EnsureNative(new("reflectionHistorySourceDecision", ShaderValueType.Float4, ShaderSemantic.None,
            [new("decision", ShaderValueType.Float4), new("current", ShaderValueType.Float4), new("old", ShaderValueType.Float4)],
            "(" + Finite("decision") + "&&" + Finite("current") + "&&" + Finite("old")
            + "&&" + Record("current") + "&&" + Record("old") + "&&(decision.z==0||decision.z==1)&&(decision.w==0||decision.w==1)"
            + "?float4(decision.xy,(decision.z==1&&decision.w==1&&" + Identity("current") + "&&" + Identity("old")
            + "&&current.z==1&&all(current.xy==old.xy)?1.0:0.0),decision.w):float4(" + Invalid + "))",
            [ShaderStage.Compute], ["float32"]));
        var decision = graph.Divide(graph.Call<ShaderFloat4>("reflectionHistorySourceDecision", null,
            ShaderValue.From(receiver.Decision), ShaderValue.From(currentSource), ShaderValue.From(old)), graph.Constant(Vector4.One));
        graph.EnsureNative(new("reflectionHistorySourceAccepted", ShaderValueType.Bool, ShaderSemantic.None,
            [new("decision", ShaderValueType.Float4)], "decision.z==1&&decision.w==1", [ShaderStage.Compute], []));
        return new(graph, decision, receiver.HistoryUv,
            graph.Call<ShaderBool>("reflectionHistorySourceAccepted", null, ShaderValue.From(decision)));
    }
}
