using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record CloudTemporalHistories(RenderHistory ScatteringDepth, RenderHistory Transmittance, RenderHistory Anchor);

/// <summary>Three same-resolution numerical histories; world midpoint guides, explicit S/T resolve and optional decision diagnostics.</summary>
public sealed class CloudTemporalComposition
{
    public CloudTemporalOptions Options { get; }
    public VolumeTransportComposition Current { get; }
    public VolumeTransportComposition Resolved { get; }
    public CloudTemporalHistories Histories { get; }
    public RenderStorageBuffer Anchors { get; }
    public RenderStorageBuffer? Decision { get; }
    public VolumeTransportPass AnchorPass { get; }
    public VolumeTransportPass ResolvePass { get; }
    internal CloudTemporalComposition(CloudTemporalOptions options, VolumeTransportComposition current, VolumeTransportComposition resolved,
        CloudTemporalHistories histories, RenderStorageBuffer anchors, RenderStorageBuffer? decision, VolumeTransportPass anchorPass, VolumeTransportPass resolvePass)
    { Options = options; Current = current; Resolved = resolved; Histories = histories; Anchors = anchors; Decision = decision; AnchorPass = anchorPass; ResolvePass = resolvePass; }
}

/// <summary>Static-world cloud history. Compose physical S and T before the existing depth-aware full-resolution composite.
/// Uses previous completed Camera metadata only; object/surface Motion is never used as cloud velocity.
/// Medium, density, solar and shadow changes belong to a complete candidate; accepted Uniform changes also cause the existing conservative appearance reset.</summary>
public static class CloudTemporalAuthoring
{
    public static CloudTemporalComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        VolumeTransportComposition current, string prefix, VolumetricCloudOptions cloud, CloudTemporalOptions options)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(cloud); ArgumentNullException.ThrowIfNull(options); cloud.Validate(); options.Validate(); current.Options.Validate();
        if (prefix is not { Length: > 0 and <= 24 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RenderContractException("CLOUD_PREFIX");
        if (source.Depth.Owner != composer.Resources || source.Motion.Owner != composer.Resources
            || current.ScatteringDepth.Owner != composer.Resources || current.Transmittance.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
        var extent = RenderBufferExtent.RenderLevel(current.Options.DownsampleLevel);
        if (current.ScatteringDepth.Extent != extent || current.Transmittance.Extent != extent) throw new RenderContractException("CLOUD_TEMPORAL_EXTENT");
        var histories = new CloudTemporalHistories(composer.Resources.NumericHistory(prefix + "-cloud-s", extent),
            composer.Resources.NumericHistory(prefix + "-cloud-t", extent, Vector4.One), composer.Resources.NumericHistory(prefix + "-cloud-anchor", extent));
        var anchors = composer.Resources.StorageBuffer(prefix + "-anchor", extent);
        var guide = new RenderShaderBuilder(RenderShaderKind.Compute); var g = guide.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var depth = g.SampleDepth(guide.Depth("cloudTemporalDepth", source.Depth), uv);
        var ray = VolumeFogShader.Ray(g, uv, depth, guide.Uniform("cloudTemporalStart", cloud.StartDeviceDepth).Expression,
            guide.Uniform("cloudTemporalMaximumDistance", cloud.MaxDistance).Expression);
        var record = CloudTemporalShader.Anchor(g, ray, guide.Uniform("cloudTemporalMinimum", cloud.Medium.LayerMinimum).Expression,
            guide.Uniform("cloudTemporalMaximum", cloud.Medium.LayerMaximum).Expression,
            g.Sample(guide.Buffer("cloudCurrentT", current.Transmittance, TextureFilter.Nearest), g.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None), g.Constant(0f)));
        var guideDefinition = guide.Build("cloudTemporalAnchorMain", record);
        composer.Compute(prefix + "-anchor", anchors, guideDefinition);

        ShaderCloudTemporalResult EvaluateResolve(RenderShaderBuilder shader)
        {
            var graph = shader.Graph;
            return CloudTemporalShader.Resolve(graph, shader.Motion("cloudPreviousCamera", source.Motion),
                shader.Buffer("cloudCurrentS", current.ScatteringDepth, TextureFilter.Nearest), shader.Buffer("cloudCurrentT", current.Transmittance, TextureFilter.Nearest),
                shader.Buffer("cloudCurrentAnchor", anchors, TextureFilter.Nearest), shader.NumericHistory("cloudPreviousS", histories.ScatteringDepth),
                shader.NumericHistory("cloudPreviousT", histories.Transmittance), shader.NumericHistory("cloudPreviousAnchor", histories.Anchor),
                graph.Input<ShaderFloat2>("uv"), current.Options.DownsampleLevel,
                shader.Uniform("cloudTemporalWeight", options.HistoryWeight).Expression, shader.Uniform("cloudTemporalDepthTolerance", options.DeviceDepthTolerance).Expression,
                shader.Uniform("cloudTemporalAnchorTolerance", options.MaximumAnchorDistance).Expression);
        }
        var resolve = new RenderShaderBuilder(RenderShaderKind.Compute); var result = EvaluateResolve(resolve);
        var s = composer.Resources.StorageBuffer(prefix + "-resolved-s", extent); var t = composer.Resources.StorageBuffer(prefix + "-resolved-t", extent);
        var definition = resolve.BuildComputePair("cloudTemporalResolve", new("scatteringDepth", result.ScatteringDepth), new("transmittance", result.Transmittance));
        composer.ComputePair(prefix + "-resolve", definition, new("scatteringDepth", s), new("transmittance", t));
        RenderStorageBuffer? decision = null;
        if (options.Diagnostics)
        {
            decision = composer.Resources.StorageBuffer(prefix + "-decision", extent);
            var diagnostic = new RenderShaderBuilder(RenderShaderKind.Compute);
            composer.Compute(prefix + "-decision", decision, diagnostic.Build("cloudTemporalDecisionMain", EvaluateResolve(diagnostic).Decision));
        }
        composer.Resources.StoreHistory(histories.ScatteringDepth, s); composer.Resources.StoreHistory(histories.Transmittance, t);
        composer.Resources.StoreHistory(histories.Anchor, anchors);
        var anchorPass = new VolumeTransportPass("user-" + prefix + "-anchor", guideDefinition);
        var resolvePass = new VolumeTransportPass("user-" + prefix + "-resolve", definition);
        var resolved = new VolumeTransportComposition(prefix, current.Options, s, t, current.EvaluationPasses.Concat(new[] { anchorPass, resolvePass }).ToArray());
        return new(options, current, resolved, histories, anchors, decision, anchorPass, resolvePass);
    }
}
