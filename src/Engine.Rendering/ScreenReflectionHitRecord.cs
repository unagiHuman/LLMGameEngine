using System.Numerics;

namespace Engine.Rendering;

/// <summary>Validated current-frame hit fields, without sampling the reflected color.</summary>
public sealed record ShaderScreenReflectionHit(ShaderExpr<ShaderFloat2> HitUv,
    ShaderExpr<ShaderFloat> HitDistance, ShaderExpr<ShaderFloat> Confidence, ShaderExpr<ShaderBool> Hit);

/// <summary>Share one SSR trace through an explicit numeric Float4 resource; this does not allocate a Pass or History.</summary>
public static class ScreenReflectionHitRecord
{
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute], ["float32"]) { Source = new("<ScreenReflectionHitRecord>", Symbol: name) });

    /// <summary>
    /// Float4/None contains (hit UV.xy, positive hit distance, confidence). A finite miss is canonical zero.
    /// Validate all fields even on a miss; a hit with zero confidence remains a hit for source validation.
    /// Radiance is not stored or sampled by this helper. Store all four float32 channels without loss.
    /// </summary>
    public static ShaderExpr<ShaderFloat4> Encode(ShaderGraphBuilder graph, ShaderScreenReflection reflection)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(reflection);
        // Even the deliberately unused Radiance belongs to the trace's graph; do not accept a mixed-owner record.
        if (!ReferenceEquals(reflection.Radiance.Builder, graph))
            throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "The reflection radiance belongs to another graph or is a default value.");
        Function(graph, "screenReflectionHitEncode", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), new("distance", ShaderValueType.Float),
             new("confidence", ShaderValueType.Float), new("hit", ShaderValueType.Bool)],
            "(" + Finite("uv") + "&&" + Finite("distance") + "&&" + Finite("confidence")
            + "&&all(uv>=0)&&all(uv<=1)&&distance>=0&&confidence>=0&&confidence<=1&&(!hit||distance>0)"
            + "?(hit?float4(uv,distance,confidence):float4(0)):float4(" + Invalid + "))");
        return graph.Divide(graph.Call<ShaderFloat4>("screenReflectionHitEncode", null,
            ShaderValue.From(reflection.HitUv), ShaderValue.From(reflection.HitDistance),
            ShaderValue.From(reflection.Confidence), ShaderValue.From(reflection.Hit)), graph.Constant(Vector4.One));
    }

    /// <summary>
    /// Read a numeric storage-buffer record at explicit UV and LOD zero, without a scene-color fetch.
    /// The caller binds the record with nearest sampling and the same extent as its trace producer.
    /// </summary>
    public static ShaderScreenReflectionHit Read(ShaderGraphBuilder graph, ShaderSampled2D record,
        ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (record is null || record.Kind != "storageBuffer" || record.Semantic != ShaderSemantic.None)
            throw new RenderContractException("SCREEN_REFLECTION_HIT_RESOURCE");
        return Read(graph, graph.Sample(record, uv, graph.Constant(0f)));
    }

    /// <summary>
    /// Validate and unpack an already sampled Float4/None. Only an all-zero miss or a finite in-bounds positive
    /// distance with confidence in [0,1] is valid. The Divide checkpoint retains rejection if a later branch
    /// hides the bad field. Hit is established by distance, rather than confidence.
    /// </summary>
    public static ShaderScreenReflectionHit Read(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> record)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "screenReflectionHitValidate", ShaderValueType.Float4, [new("value", ShaderValueType.Float4)],
            "(" + Finite("value") + "&&(all(value==0)||(value.z>0&&all(value.xy>=0)&&all(value.xy<=1)"
            + "&&value.w>=0&&value.w<=1))?value:float4(" + Invalid + "))");
        var checkedRecord = graph.Divide(graph.Call<ShaderFloat4>("screenReflectionHitValidate", null,
            ShaderValue.From(record)), graph.Constant(Vector4.One));
        Function(graph, "screenReflectionHitUv", ShaderValueType.Float2, [new("value", ShaderValueType.Float4)], "value.xy");
        Function(graph, "screenReflectionHitDistance", ShaderValueType.Float, [new("value", ShaderValueType.Float4)], "value.z");
        Function(graph, "screenReflectionHitConfidence", ShaderValueType.Float, [new("value", ShaderValueType.Float4)], "value.w");
        var distance = graph.Call<ShaderFloat>("screenReflectionHitDistance", null, ShaderValue.From(checkedRecord));
        return new(graph.Call<ShaderFloat2>("screenReflectionHitUv", null, ShaderValue.From(checkedRecord)), distance,
            graph.Call<ShaderFloat>("screenReflectionHitConfidence", null, ShaderValue.From(checkedRecord)),
            graph.Less(graph.Constant(0f), distance));
    }

    /// <summary>
    /// Recover the same current incident-HDR reflection using the validated hit UV and the caller's scene-color
    /// binding. Color is fetched only for a hit, including a hit with confidence zero; misses return zero.
    /// Bind scene color with the same nearest sampler used by the original trace to preserve its radiance.
    /// </summary>
    public static ShaderScreenReflection Decode(ShaderGraphBuilder graph, ShaderSampled2D record,
        ShaderSampled2D sceneLinearHdr, ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (sceneLinearHdr is null || sceneLinearHdr.Kind != "colorBuffer" || sceneLinearHdr.Semantic != ShaderSemantic.LinearColor)
            throw new RenderContractException("SCREEN_REFLECTION_HIT_COLOR_RESOURCE");
        var hit = Read(graph, record, uv);
        var radiance = graph.Rgb(graph.SampleWhen(sceneLinearHdr, hit.HitUv, graph.Constant(0f), hit.Hit,
            graph.Constant(Vector4.Zero, ShaderSemantic.LinearColor)));
        return new(radiance, hit.Hit, hit.Confidence, hit.HitUv, hit.HitDistance);
    }
}
