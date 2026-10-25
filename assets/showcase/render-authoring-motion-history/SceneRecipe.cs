using System.Numerics;
using Engine.Rendering;

namespace Showcase.CommonRendering;

/// <summary>Previous completed View color reprojected by rigid Motion, alongside independent numerical state.</summary>
public static class MotionHistoryRecipe
{
    public const string ViewHistory = "motion-view", CounterHistory = "motion-counter";
    public const string CounterResource = "user-buffer-motion-history-counter", MotionResource = "user-buffer-motion-history-packed";
    public const string SampledResource = "user-buffer-motion-history-sampled", ResolvedResource = "user-buffer-motion-history-resolved";
    public const string CounterPass = "motion-history-counter", ResolvePass = "motion-history-resolve";
    public const string StepUniform = "step", ClockUniform = "clock", RejectUniform = "rejectFrame";
    public static Vector4 ViewInitial => new(.1f, .2f, .3f, .4f);
    public static Vector4 CounterInitial => new(3, 0, 0, 0);
    private static ShaderSourceSpan Source => new("assets/showcase/render-authoring-motion-history/SceneRecipe.cs", Symbol: "MotionHistoryRecipe");

    public static RenderSceneDocument BuildScene() => MotionRecipe.BuildScene();
    public static ForwardScene MovedScene(ForwardScene scene) => MotionRecipe.MovedScene(scene);
    public static ForwardBinding Binding(RenderAuthoringPlan plan, int tick = 0, uint simEpoch = 1, uint renderEpoch = 1)
        => MotionRecipe.Binding(plan, tick, simEpoch, renderEpoch) with { RunId = "common-motion-history" };

    public static RenderAuthoringPlan BuildPlan()
    {
        var b = new RenderAuthoringBuilder();
        var view = b.History(ViewHistory, initial: ViewInitial); b.HistoryResetScope(view, RenderAuthoringHistoryResetScope.View);
        var numeric = b.NumericHistory(CounterHistory, new(1, 1), CounterInitial);
        var counter = b.StorageBuffer("motion-history-counter", new(1, 1));
        var counterGraph = new ShaderGraphBuilder();
        var previousCounter = counterGraph.Sample(counterGraph.StorageBuffer("previousCounter"), counterGraph.Input<ShaderFloat2>("uv", source: Source), counterGraph.Constant(0f));
        var step = counterGraph.Scale(counterGraph.Constant(new Vector4(1, 0, 0, 0)), counterGraph.Uniform<ShaderFloat>(StepUniform, source: Source));
        b.Compute(CounterPass, counterGraph.Build("commonMotionHistoryCounter", counterGraph.Add(previousCounter, step)), counter,
            uniforms: new Dictionary<string, float[]> { [StepUniform] = [1] },
            samples: new Dictionary<string, RenderAuthoringSample> { ["previousCounter"] = RenderAuthoringSample.NumericHistory(numeric) });
        b.NumericHistoryInput(CounterPass, StepUniform); b.StoreHistory(numeric, counter);

        var packed = b.StorageBuffer("motion-history-packed", RenderAuthoringBufferExtent.Render);
        var sampled = b.StorageBuffer("motion-history-sampled", RenderAuthoringBufferExtent.Render);
        var observation = new ShaderGraphBuilder(); var uv = observation.Input<ShaderFloat2>("uv", source: Source);
        var motion = RenderMotionShader.Sample(observation, observation.Motion2D("sceneMotion"), uv);
        var old = observation.Sample(observation.ColorBuffer("previousColor"), motion.PreviousUv, observation.Constant(0f));
        observation.RegisterNative(new("commonMotionHistoryPacked", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "valid?float4(uv,depth,1.0):float4(0)", [ShaderStage.Compute], ["float32"]));
        observation.RegisterNative(new("commonMotionHistoryColorData", ShaderValueType.Float4, ShaderSemantic.None,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "color", [ShaderStage.Compute], ["float32"]));
        var packedValue = observation.Call<ShaderFloat4>("commonMotionHistoryPacked", Source, ShaderValue.From(motion.PreviousUv), ShaderValue.From(motion.PreviousDeviceDepth), ShaderValue.From(motion.Valid));
        var sampledValue = observation.Call<ShaderFloat4>("commonMotionHistoryColorData", Source, ShaderValue.From(old));
        b.ComputePair("motion-history-observe", observation.BuildComputePair("commonMotionHistoryObservation", new("motion", packedValue), new("sampled", sampledValue)),
            new("motion", packed), new("sampled", sampled), samples: new Dictionary<string, RenderAuthoringSample>
            { ["sceneMotion"] = RenderAuthoringSample.Motion(), ["previousColor"] = RenderAuthoringSample.History(view, TextureFilter.Nearest) });

        var color = new ShaderGraphBuilder(); var colorUv = color.Input<ShaderFloat2>("uv", source: Source);
        var colorMotion = RenderMotionShader.Sample(color, color.Motion2D("sceneMotion"), colorUv);
        var previousColor = color.Sample(color.ColorBuffer("previousColor"), colorMotion.PreviousUv, color.Constant(0f));
        color.RegisterNative(new("commonMotionHistoryResolve", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("previous", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("valid", ShaderValueType.Bool), new("clock", ShaderValueType.Float), new("rejectFrame", ShaderValueType.Float)],
            "rejectFrame>0?float4(asfloat(2143289344)):(valid?lerp(color+float4(clock*.05,0,0,0),previous,.75):color+float4(clock*.05,0,0,0))", [ShaderStage.Compute], ["float32"]));
        var result = color.Call<ShaderFloat4>("commonMotionHistoryResolve", Source, ShaderValue.From(color.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor, Source)),
            ShaderValue.From(previousColor), ShaderValue.From(colorMotion.Valid), ShaderValue.From(color.Uniform<ShaderFloat>(ClockUniform, source: Source)), ShaderValue.From(color.Uniform<ShaderFloat>(RejectUniform, source: Source)));
        var resolved = b.Shader(ResolvePass, b.SceneColor, color.Build("commonMotionHistoryResolvePass", result),
            uniforms: new Dictionary<string, float[]> { [ClockUniform] = [0], [RejectUniform] = [0] }, samples: new Dictionary<string, RenderAuthoringSample>
            { ["sceneMotion"] = RenderAuthoringSample.Motion(), ["previousColor"] = RenderAuthoringSample.History(view, TextureFilter.Nearest) });
        b.HistoryClock(ResolvePass, ClockUniform); b.HistoryClock(ResolvePass, RejectUniform); b.StoreHistory(view, resolved);

        var retained = b.StorageBuffer("motion-history-resolved", RenderAuthoringBufferExtent.Render);
        var copy = new ShaderGraphBuilder();
        copy.RegisterNative(new("commonMotionHistoryRetainedColor", ShaderValueType.Float4, ShaderSemantic.None,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "color", [ShaderStage.Compute], ["float32"]));
        var read = copy.Sample(copy.ColorBuffer("resolvedColor"), copy.Input<ShaderFloat2>("uv", source: Source), copy.Constant(0f));
        b.Compute("motion-history-retain", copy.Build("commonMotionHistoryRetained", copy.Call<ShaderFloat4>("commonMotionHistoryRetainedColor", Source, ShaderValue.From(read))), retained,
            samples: new Dictionary<string, RenderAuthoringSample> { ["resolvedColor"] = RenderAuthoringSample.Color(resolved, TextureFilter.Nearest) });
        return b.Build(b.ToneMap("motion-history-tone", resolved));
    }
}
