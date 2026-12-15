using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>How the main Forward TAA cache responds to changing appearance values.</summary>
public enum ForwardTaaAppearancePolicy
{
    /// <summary>Reset in explicit pipelines, preserve when selected through SkeletonPostSettings.</summary>
    Default,
    ResetOnValueChange,
    PreserveOnValueChange
}

/// <summary>Depth-checked HDR history resolve for the main Windows Forward view.</summary>
public sealed record ForwardTemporalAntialiasingSettings(
    float HistoryWeight = ForwardTemporalAntialiasing.DefaultHistoryWeight, float DeviceDepthThreshold = .001f)
{
    public ForwardTaaAppearancePolicy AppearancePolicy { get; init; }
}

public static class ForwardTemporalAntialiasing
{
    internal const string ResolveEntry = RenderMotionSampling.ForwardTaaEntry;
    internal const string Implementation = "taa-v1";
    internal const string HistoryJitterDelta = "taaHistoryJitterDelta";
    internal const string StationaryHistoryWeight = "taaStationaryHistoryWeight";
    internal const float DefaultHistoryWeight = .85f;
    internal const int StationarySampleLimit = 32;

    /// <summary>Build the temporal AA pass and both History stores. Select WindowsForwardTaa when compiling.</summary>
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardTemporalAntialiasingSettings? settings = null, CancellationToken cancellationToken = default)
        => AddCore(colors, cooker, id, input, settings, stableHistory: false, cancellationToken);

    internal static RenderColor AddWithStableHistory(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardTemporalAntialiasingSettings settings)
        => AddCore(colors, cooker, id, input, settings, stableHistory: true, default);

    private static RenderColor AddCore(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardTemporalAntialiasingSettings? settings, bool stableHistory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        settings ??= new();
        if (!Enum.IsDefined(settings.AppearancePolicy) ||
            !float.IsFinite(settings.HistoryWeight) || settings.HistoryWeight is < 0 or > TemporalAntiAliasing.MaximumHistoryWeight ||
            !float.IsFinite(settings.DeviceDepthThreshold) || settings.DeviceDepthThreshold is <= 0 or >= 1)
            throw new RenderContractException("FORWARD_TAA_SETTINGS");
        if (input.Owner != colors || input.ColorSpace != ShaderSemantic.LinearColor ||
            input.OutputEncoding != ColorOutputEncoding.SceneLinear)
            throw new RenderContractException("FORWARD_TAA_COLOR_INPUT");

        string depthId = id + "-depth";
        var currentDepth = colors.StorageBuffer(depthId, RenderBufferExtent.Render);
        var depthShader = new RenderShaderBuilder(RenderShaderKind.Compute);
        var g = depthShader.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var depth = depthShader.Build("forwardTaaDepth", TemporalAntiAliasing.DepthRecord(g,
            g.SampleDepth(depthShader.Depth("sceneDepth", colors.SceneDepth), uv)));
        colors.Compute(depthId, cooker.Cook(depth.Program, RenderShaderKind.Compute, cancellationToken).Package,
            currentDepth, depth.Uniforms, depth.Samples);

        var previousColor = colors.History(id + "-color");
        var previousDepth = colors.NumericHistory(depthId, new(1, 0, 0, 0));
        if (settings.AppearancePolicy == ForwardTaaAppearancePolicy.PreserveOnValueChange)
        {
            previousColor.PreserveTaaOnValueChange = true;
            previousDepth.PreserveTaaOnValueChange = true;
        }
        var resolve = new RenderShaderBuilder();
        g = resolve.Graph;
        ShaderExpr<ShaderFloat2>? jitterDelta = stableHistory
            ? resolve.Uniform(HistoryJitterDelta, Vector2.Zero).Expression : null;
        // Explicitly lower history weights also reduce stationary accumulation.
        ShaderExpr<ShaderFloat>? stationaryWeight = stableHistory && settings.HistoryWeight > 0
            ? g.Multiply(resolve.Uniform(StationaryHistoryWeight, 0f).Expression,
                g.Constant(Math.Min(settings.HistoryWeight / DefaultHistoryWeight, 1f))) : null;
        string motionName = stableHistory && colors.SceneScaleBudget is not null
            ? RenderMotionSampling.BudgetedTaaResource : "motion";
        var result = TemporalAntiAliasing.Resolve(g, g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
            resolve.Color("current", input, TextureFilter.Nearest),
            resolve.History("previousColor", previousColor, TextureFilter.Nearest),
            resolve.NumericHistory("previousDepth", previousDepth),
            resolve.Motion(motionName, colors.SceneMotion),
            g.Constant(settings.HistoryWeight), g.Constant(settings.DeviceDepthThreshold),
            jitterDelta, stationaryWeight);
        var shader = resolve.Build(ResolveEntry, result.Color);
        var output = colors.Shader(id, input, cooker.Cook(shader.Program, RenderShaderKind.Color, cancellationToken).Package,
            shader.Uniforms, samples: shader.Samples);
        colors.StoreHistory(previousColor, output);
        colors.StoreHistory(previousDepth, currentDepth);
        return output;
    }

    // The engine alone owns this pair. A custom consumer must still see the
    // regular History initialization contract, even in a legacy TAA plan.
    internal static ColorHistoryDefinition[] PrivateHistories(ColorPipelinePlan plan)
    {
        var taa = plan.Passes.Where(p => p.Shader?.Program.EntryPoint == ResolveEntry).ToArray();
        if (taa is not [var resolve] || !resolve.ReadsMotion ||
            !resolve.Samples.TryGetValue("previousColor", out var color) || color.HistoryHandle is null ||
            !resolve.Samples.TryGetValue("previousDepth", out var depth) || depth.HistoryHandle is null)
            return [];
        var colorHistory = plan.Histories.SingleOrDefault(h => h.Resource == color.Resource);
        var depthHistory = plan.Histories.SingleOrDefault(h => h.Resource == depth.Resource);
        if (colorHistory is null || depthHistory is null ||
            colorHistory.Space != ShaderSemantic.LinearColor || colorHistory.Source != resolve.Output ||
            depthHistory.Space != ShaderSemantic.None ||
            !plan.Passes.Any(p => p.Output == depthHistory.Source && p.Shader?.Program.EntryPoint == "forwardTaaDepth") ||
            plan.Passes.Any(p => p != resolve && p.Samples.Values.Any(s => s.HistoryHandle is not null &&
                (s.Resource == color.Resource || s.Resource == depth.Resource))))
            return [];
        return [colorHistory, depthHistory];
    }
}

public sealed partial class RenderAuthoringComposer
{
    /// <summary>Append the Forward TAA resolve in scene-linear HDR before tone mapping.</summary>
    public RenderColor TemporalAntialiasing(string id, RenderColor input, ForwardTemporalAntialiasingSettings? settings = null)
        => ForwardTemporalAntialiasing.Add(Resources, cooker, id, input, settings, cancellation);
}

public sealed unsafe partial class ForwardRenderer
{
    private bool UsesForwardTaa => _pipelinePaths?.ColorPipeline?.Composition?.Profile.HasForwardTaa == true;
    private ColorHistoryDefinition[] _privateTaaHistories = [];
    private bool PreservesTaaAppearance => _privateTaaHistories is [{ PreserveTaaOnValueChange: true }, _];
    private byte[]? _completedTaaAppearanceIdentity;
    private RenderViews? _completedTaaViews;

    private void WriteForwardTaaUniforms(ForwardCamera camera, RenderMotionTable? motion)
    {
        if (!UsesForwardTaa) return;
        var pass = _pipelinePaths!.ColorPipeline!.Passes.FirstOrDefault(p =>
            p.Shader?.Program.EntryPoint == ForwardTemporalAntialiasing.ResolveEntry &&
            p.Uniforms.ContainsKey(ForwardTemporalAntialiasing.HistoryJitterDelta));
        if (pass is null) return;

        // The motion table and both histories use the same scheduled predecessor.
        var delta = motion?.Valid == true && TemporalMotionPrevious is { } previous
            ? camera.JitterPixels - previous.Camera.JitterPixels : default;
        Span<float> values = [delta.X / _renderWidth, delta.Y / _renderHeight, 0f];
        int count = 2;
        if (pass.Uniforms.ContainsKey(ForwardTemporalAntialiasing.StationaryHistoryWeight))
        {
            // Motion age follows the same predecessor and resets as reprojection.
            long previousFrames = _scheduledTemporalValid ? _scheduledMotionFrames : _motionFrames;
            long samples = Math.Min(previousFrames + 1, ForwardTemporalAntialiasing.StationarySampleLimit);
            values[count++] = 1f - 1f / samples;
        }
        Write(_pipelineBuffers[ColorUniformId(pass.Id)], MemoryMarshal.AsBytes(values[..count]));
    }

    private string? ForwardTaaViewDiscontinuity(RenderViews? next)
    {
        var previous = _scheduledTemporalValid ? _scheduledTaaViews : _completedTaaViews;
        if (ReferenceEquals(previous, next)) return null;
        if (previous?.MainLayers != next?.MainLayers ||
            (next?.MainLayers is not null && !previous!.InstanceLayers.SequenceEqual(next.InstanceLayers)))
            return "taa-main-layers-change";

        // Compare output rectangles and producer identities, independent of camera motion and cube revisions.
        if (!(previous?.Views ?? []).Select(view => (view.Id, view.Extent, view.ColorFormat, view.RetainDepth, view.Msaa, view.Layers, view.Reflection))
                .SequenceEqual((next?.Views ?? []).Select(view => (view.Id, view.Extent, view.ColorFormat, view.RetainDepth, view.Msaa, view.Layers, view.Reflection))) ||
            !(previous?.OutputViews ?? []).Select(view => (view.Id, view.Viewport, view.EffectiveScissor, view.Layers))
                .SequenceEqual((next?.OutputViews ?? []).Select(view => (view.Id, view.Viewport, view.EffectiveScissor, view.Layers))) ||
            (previous?.CubeCapture?.Id, previous?.CubeCapture?.FaceSize) != (next?.CubeCapture?.Id, next?.CubeCapture?.FaceSize) ||
            !(previous?.MaterialInputs ?? []).SequenceEqual(next?.MaterialInputs ?? []) ||
            !(previous?.PostInputs ?? []).SequenceEqual(next?.PostInputs ?? []) ||
            !(previous?.CubeMaterialInputs ?? []).SequenceEqual(next?.CubeMaterialInputs ?? []) ||
            !SameColorSchedule(previous?.ColorSchedule, next?.ColorSchedule))
            return "taa-view-layout-change";
        return null;
    }

    private static bool SameColorSchedule(RenderColorSchedule? previous, RenderColorSchedule? next)
        => ReferenceEquals(previous, next) || previous is not null && next is not null &&
            previous.BypassedPasses.SequenceEqual(next.BypassedPasses) && previous.Samples.SequenceEqual(next.Samples) &&
            previous.TargetExtents.AsSpan().SequenceEqual(next.TargetExtents) &&
            previous.OmittedComputes.SequenceEqual(next.OmittedComputes) && previous.HeldPasses.SequenceEqual(next.HeldPasses);
}
