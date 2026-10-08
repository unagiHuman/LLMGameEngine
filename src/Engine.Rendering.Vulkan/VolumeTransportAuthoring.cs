using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record ShaderVolumeTransportEvaluation(ShaderAtmosphereAerialResult Transport, ShaderExpr<ShaderFloat> DeviceDepth);
public sealed record VolumeTransportPass(string Id, RenderShaderDefinition Definition);

/// <summary>Same-view low-resolution RGB scattering/depth and RGB transmission, with an explicit reconstruction policy.</summary>
public sealed class VolumeTransportComposition
{
    public string Prefix { get; }
    public VolumeTransportResolutionOptions Options { get; }
    public RenderStorageBuffer ScatteringDepth { get; }
    public RenderStorageBuffer Transmittance { get; }
    public IReadOnlyList<VolumeTransportPass> EvaluationPasses { get; }
    internal VolumeTransportComposition(string prefix, VolumeTransportResolutionOptions options, RenderStorageBuffer s,
        RenderStorageBuffer t, VolumeTransportPass[] passes)
    { Prefix = prefix; Options = options; ScatteringDepth = s; Transmittance = t; EvaluationPasses = Array.AsReadOnly(passes); }
}

/// <summary>Public transport recipe. UseComputePair explicitly shares one evaluation across two named outputs.
/// Changes to shared transport values are accepted in one complete authoring candidate.</summary>
public static class VolumeTransportAuthoring
{
    public static VolumeTransportComposition Build(RenderAuthoringComposer composer, string prefix,
        VolumeTransportResolutionOptions options, Func<RenderShaderBuilder, ShaderVolumeTransportEvaluation> evaluate)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(evaluate); options.Validate();
        if (prefix is not { Length: > 0 and <= 24 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("VOLUME_RESOLUTION_PREFIX");
        composer.Resources.RequireVolumeResolutionCapacity(prefix, options.UseComputePair);
        var extent = RenderBufferExtent.RenderLevel(options.DownsampleLevel);
        var usage = RenderBufferUsage.StorageRead | RenderBufferUsage.StorageWrite | RenderBufferUsage.TransferRead;
        var s = composer.Resources.StorageBuffer(prefix + "-scatter", extent, usage, RenderResourceLifetime.FrameTransient);
        var t = composer.Resources.StorageBuffer(prefix + "-transmit", extent, usage, RenderResourceLifetime.FrameTransient);
        var passes = new List<VolumeTransportPass>();
        if(options.UseComputePair)
        {
            var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
            var result = evaluate(shader) ?? throw new RenderContractException("VOLUME_RESOLUTION_EVALUATION_REQUIRED");
            var scatter = VolumeTransportShader.ScatteringRecord(shader.Graph, result.Transport.ScatteringRadiance, result.DeviceDepth);
            var transmission = VolumeTransportShader.TransmissionRecord(shader.Graph, result.Transport.Transmittance);
            var definition = shader.BuildComputePair("volumeLowTransport", new("scatteringDepth", scatter), new("transmittance", transmission));
            var id = prefix + "-transport";
            composer.ComputePair(id, definition, new("scatteringDepth", s), new("transmittance", t));
            passes.Add(new("user-" + id, definition));
        }
        else for (int i = 0; i < 2; i++)
        {
            var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
            var result = evaluate(shader) ?? throw new RenderContractException("VOLUME_RESOLUTION_EVALUATION_REQUIRED");
            var record = i == 0 ? VolumeTransportShader.ScatteringRecord(shader.Graph, result.Transport.ScatteringRadiance, result.DeviceDepth)
                : VolumeTransportShader.TransmissionRecord(shader.Graph, result.Transport.Transmittance);
            var definition = shader.Build(i == 0 ? "volumeLowScattering" : "volumeLowTransmission", record);
            var id = prefix + (i == 0 ? "-scatter" : "-transmit");
            composer.Compute(id, i == 0 ? s : t, definition);
            passes.Add(new("user-" + id, definition));
        }
        return new(prefix, options, s, t, passes.ToArray());
    }
    public static RenderColor Composite(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        RenderColor input, VolumeTransportComposition transport, string prefix)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(transport);
        if (source.Depth.Owner != composer.Resources || input.Owner != composer.Resources
            || transport.ScatteringDepth.Owner != composer.Resources || transport.Transmittance.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var g = shader.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var depth = g.SampleDepth(shader.Depth("volumeCurrentDepth", source.Depth), uv);
        var low = VolumeTransportShader.Upsample(g, shader.Buffer("volumeScattering", transport.ScatteringDepth, TextureFilter.Nearest),
            shader.Buffer("volumeTransmission", transport.Transmittance, TextureFilter.Nearest), uv, depth, transport.Options);
        return composer.Color(prefix + "-composite", input,
            shader.Build("volumeLowComposite", AtmosphereShader.Composite(g, g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), low.Transport)));
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireVolumeResolutionCapacity(string prefix, bool pairOutputs = false)
    {
        int withTone = passes.Count + (pairOutputs ? 3 : 4);
        int combined = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combined)
            throw new RenderContractException("VOLUME_RESOLUTION_PASS_BUDGET");
        if (buffers.Count + 2 > BufferCapacity) throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        foreach (var suffix in new[] { "-scatter", "-transmit", "-composite" })
            if (ids.Contains(prefix + suffix) || buffers.ContainsKey(prefix + suffix))
                throw new RenderContractException("VOLUME_RESOLUTION_ID_DUPLICATE");
        if(pairOutputs && ids.Contains(prefix + "-transport")) throw new RenderContractException("VOLUME_RESOLUTION_ID_DUPLICATE");
    }
}
