using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Depth-checked HDR history resolve for the main Windows Forward view.</summary>
public sealed record ForwardTemporalAntialiasingSettings(float HistoryWeight = .85f, float DeviceDepthThreshold = .001f);

public static class ForwardTemporalAntialiasing
{
    internal const string ResolveEntry = "forwardTaaResolve";
    internal const string Implementation = "taa-v1";

    /// <summary>Build the temporal AA pass and both History stores. Select WindowsForwardTaa when compiling.</summary>
    public static RenderColor Add(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, string id,
        RenderColor input, ForwardTemporalAntialiasingSettings? settings = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(input);
        settings ??= new();
        if (!float.IsFinite(settings.HistoryWeight) || settings.HistoryWeight is < 0 or > TemporalAntiAliasing.MaximumHistoryWeight ||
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
        var resolve = new RenderShaderBuilder();
        g = resolve.Graph;
        var result = TemporalAntiAliasing.Resolve(g, g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
            resolve.Color("current", input, TextureFilter.Nearest),
            resolve.History("previousColor", previousColor, TextureFilter.Nearest),
            resolve.NumericHistory("previousDepth", previousDepth),
            resolve.Motion("motion", colors.SceneMotion), g.Constant(settings.HistoryWeight), g.Constant(settings.DeviceDepthThreshold));
        var shader = resolve.Build(ResolveEntry, result.Color);
        var output = colors.Shader(id, input, cooker.Cook(shader.Program, RenderShaderKind.Color, cancellationToken).Package,
            shader.Uniforms, samples: shader.Samples);
        colors.StoreHistory(previousColor, output);
        colors.StoreHistory(previousDepth, currentDepth);
        return output;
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
    private RenderViews? _completedTaaViews;

    private string? ForwardTaaViewDiscontinuity(RenderViews? next)
    {
        var previous = _completedTaaViews;
        if (ReferenceEquals(previous, next)) return null;
        if (previous?.MainLayers != next?.MainLayers ||
            (next?.MainLayers is not null && !previous!.InstanceLayers.SequenceEqual(next.InstanceLayers)))
            return "taa-main-layers-change";

        // Compare output rectangles and producer identities, independent of camera motion and cube revisions.
        if (!(previous?.Views ?? []).Select(view => (view.Id, view.Extent, view.ColorFormat, view.RetainDepth, view.Layers, view.Reflection))
                .SequenceEqual((next?.Views ?? []).Select(view => (view.Id, view.Extent, view.ColorFormat, view.RetainDepth, view.Layers, view.Reflection))) ||
            !(previous?.OutputViews ?? []).Select(view => (view.Id, view.Viewport, view.EffectiveScissor, view.Layers))
                .SequenceEqual((next?.OutputViews ?? []).Select(view => (view.Id, view.Viewport, view.EffectiveScissor, view.Layers))) ||
            (previous?.CubeCapture?.Id, previous?.CubeCapture?.FaceSize) != (next?.CubeCapture?.Id, next?.CubeCapture?.FaceSize) ||
            !(previous?.MaterialInputs ?? []).SequenceEqual(next?.MaterialInputs ?? []) ||
            !(previous?.PostInputs ?? []).SequenceEqual(next?.PostInputs ?? []) ||
            !(previous?.CubeMaterialInputs ?? []).SequenceEqual(next?.CubeMaterialInputs ?? []))
            return "taa-view-layout-change";
        return null;
    }
}
