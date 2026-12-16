using System.Numerics;

namespace Engine.Rendering;

public static partial class ReflectionHistoryValidation
{
    private static string Guide(string v) => "(" + v + ".x>=0&&" + v + ".x<1&&dot(" + v + ".yzw," + v + ".yzw)>=0.99&&dot(" + v + ".yzw," + v + ".yzw)<=1.01)";

    /// <summary>
    /// Check the central reflected point in addition to the receiver donor. Store the existing lossless
    /// ScreenReflectionHitRecord in previousHits. Compare its nearest source texel with the current hit's
    /// rigid-motion prediction in pixels, device depth, exact identity and world normal. This does not
    /// prove correspondence of every GGX tap or unchanged radiance. Request a temporal reset for abrupt changes in radiance.
    /// </summary>
    public static ShaderTemporalSurface RequirePoint(ShaderGraphBuilder graph, ShaderTemporalSurface receiver,
        ShaderScreenReflectionHit currentHit, ShaderSampled2D previousHits, ShaderSampled2D currentGuide,
        ShaderSampled2D previousGuide, ShaderSampled2D previousIdentity, ShaderSampled2D motion,
        ShaderExpr<ShaderFloat> pixelTolerance, ShaderExpr<ShaderFloat> depthTolerance, ShaderExpr<ShaderFloat> normalCos)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(receiver); ArgumentNullException.ThrowIfNull(currentHit);
        if (!ReferenceEquals(receiver.Owner, graph)) throw new RenderContractException("TEMPORAL_EFFECT_OWNER");
        foreach (var resource in new[] { previousHits, currentGuide, previousGuide, previousIdentity })
            if (resource is null || resource.Kind != "storageBuffer" || resource.Semantic != ShaderSemantic.None)
                throw new RenderContractException("TEMPORAL_EFFECT_RESOURCE");
        // Validate even fields hidden by a rejected receiver or a current miss, and check every expression owner.
        currentHit = ScreenReflectionHitRecord.Read(graph, ScreenReflectionHitRecord.Encode(graph,
            new(graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor), currentHit.Hit, currentHit.Confidence, currentHit.HitUv, currentHit.HitDistance)));
        var old = ScreenReflectionHitRecord.Read(graph, previousHits, receiver.HistoryUv);
        var currentUv = RenderViewShader.TexelUv(graph, currentHit.HitUv);
        var oldUv = RenderViewShader.TexelUv(graph, old.HitUv);
        var sourceMotion = RenderMotionShader.Sample(graph, motion, currentUv);
        var currentId = RenderMotionShader.SurfaceIdentity(graph, motion, currentUv);
        var oldId = graph.Sample(previousIdentity, oldUv, graph.Constant(0f));
        var guide = graph.Sample(currentGuide, currentUv, graph.Constant(0f));
        var oldGuide = graph.Sample(previousGuide, oldUv, graph.Constant(0f));
        var delta = graph.Divide(graph.Subtract(sourceMotion.PreviousUv, oldUv), RenderViewShader.TexelSize(graph));
        string config = Finite("pixels") + "&&pixels>0&&pixels<=64&&" + Finite("depthTolerance")
            + "&&depthTolerance>0&&depthTolerance<1&&" + Finite("normalCos") + "&&normalCos>=0&&normalCos<=1";
        string accepted = "decision.z==1&&decision.w==1&&hit&&oldHit&&motionValid&&" + Guide("guide") + "&&" + Guide("oldGuide")
            + "&&" + Identity("id") + "&&" + Identity("oldId") + "&&all(id.xy==oldId.xy)&&dot(delta,delta)<=pixels*pixels"
            + "&&abs(oldGuide.x-expectedDepth)<=depthTolerance&&dot(guide.yzw,oldGuide.yzw)/max(sqrt(dot(guide.yzw,guide.yzw)*dot(oldGuide.yzw,oldGuide.yzw)),0.00000001)>=normalCos";
        graph.EnsureNative(new("reflectionHistoryPointDecision", ShaderValueType.Float4, ShaderSemantic.None,
            [new("decision", ShaderValueType.Float4), new("hit", ShaderValueType.Bool), new("oldHit", ShaderValueType.Bool),
             new("motionValid", ShaderValueType.Bool), new("delta", ShaderValueType.Float2), new("expectedDepth", ShaderValueType.Float),
             new("guide", ShaderValueType.Float4), new("oldGuide", ShaderValueType.Float4), new("id", ShaderValueType.Float4),
             new("oldId", ShaderValueType.Float4), new("pixels", ShaderValueType.Float), new("depthTolerance", ShaderValueType.Float), new("normalCos", ShaderValueType.Float)],
            "(" + config + "&&" + Finite("decision") + "&&" + Finite("delta") + "&&" + Finite("expectedDepth")
            + "&&" + Finite("guide") + "&&" + Finite("oldGuide") + "&&" + Finite("id") + "&&" + Finite("oldId") + "&&id.z==0&&oldId.z==0"
            + "&&(decision.z==0||decision.z==1)&&(decision.w==0||decision.w==1)"
            + "?float4(decision.xy,(" + accepted + "?1.0:0.0),decision.w):float4(" + Invalid + "))",
            [ShaderStage.Compute], ["float32"]) { Source = new("<ReflectionHistoryValidation>", Symbol: "RequirePoint") });
        var decision = graph.Divide(graph.Call<ShaderFloat4>("reflectionHistoryPointDecision", null,
            ShaderValue.From(receiver.Decision), ShaderValue.From(currentHit.Hit), ShaderValue.From(old.Hit), ShaderValue.From(sourceMotion.Valid),
            ShaderValue.From(delta), ShaderValue.From(sourceMotion.PreviousDeviceDepth), ShaderValue.From(guide), ShaderValue.From(oldGuide),
            ShaderValue.From(currentId), ShaderValue.From(oldId), ShaderValue.From(pixelTolerance), ShaderValue.From(depthTolerance), ShaderValue.From(normalCos)), graph.Constant(Vector4.One));
        graph.EnsureNative(new("reflectionHistoryPointAccepted", ShaderValueType.Bool, ShaderSemantic.None,
            [new("decision", ShaderValueType.Float4)], "decision.z==1&&decision.w==1", [ShaderStage.Compute], []));
        return new(graph, decision, receiver.HistoryUv, graph.Call<ShaderBool>("reflectionHistoryPointAccepted", null, ShaderValue.From(decision)));
    }
}
