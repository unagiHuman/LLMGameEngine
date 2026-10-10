using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A GPU numerical producer, with owned immutable medium dependencies and an independent CPU reference.</summary>
public sealed class AtmosphereLookupComposition
{
    public string Prefix { get; }
    public AtmosphereModel Model => Reference.Model;
    public AtmosphereLookupSettings Settings => Reference.Settings;
    public RenderStorageBuffer Buffer { get; }
    public RenderShaderDefinition Definition { get; }
    public string PassId => "user-" + Prefix + "-transmittance";
    public string SourceHash => Reference.SourceHash;
    public AtmosphereLookupReference Reference { get; }
    public RenderComputeUpdateMode UpdateMode { get; }

    internal AtmosphereLookupComposition(string prefix, RenderStorageBuffer buffer, RenderShaderDefinition definition,
        AtmosphereLookupReference reference, RenderComputeUpdateMode updateMode = RenderComputeUpdateMode.EveryFrame)
    { Prefix = prefix; Buffer = buffer; Definition = definition; Reference = reference; UpdateMode = updateMode; }

    /// <summary>Declare an explicit same-owner producer read. Only Color/Compute support numerical buffer sampling.</summary>
    public ShaderSampled2D Bind(RenderShaderBuilder shader, string name = "atmosphereTransmittance")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("ATMOSPHERE_LOOKUP_CONSUMER_STAGE");
        return shader.Buffer(name, Buffer, TextureFilter.Linear, TextureAddress.Clamp);
    }

    /// <summary>One convenience read with this producer's exact model, mapping, dimensions and sampler contract.</summary>
    public ShaderExpr<ShaderFloat3> Transmittance(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat> altitudeMetres, ShaderExpr<ShaderFloat> solarCosine, string name = "atmosphereTransmittance")
        => AtmosphereLookupShader.Transmittance(shader.Graph, Bind(shader, name), altitudeMetres, solarCosine, Model, Settings);
}

/// <summary>
/// Author a small fixed-extent float4 transmittance table through public Compute/StorageBuffer contracts.
/// RGB is dimensionless transmission and alpha one. Solar direction/energy remain consumer Uniforms;
/// there is no CPU table upload or readback in this authoring path.
/// </summary>
public static class AtmosphereLookupAuthoring
{
    public static AtmosphereLookupComposition Build(RenderAuthoringComposer composer, AtmosphereModel model,
        string prefix, AtmosphereLookupSettings? settings = null)
        => BuildCore(composer, model, prefix, settings, RenderComputeUpdateMode.EveryFrame);

    /// <summary>Retain the table on GPU and evaluate once per accepted input generation. A new owner starts cold.</summary>
    public static AtmosphereLookupComposition BuildReusable(RenderAuthoringComposer composer, AtmosphereModel model,
        string prefix, AtmosphereLookupSettings? settings = null)
        => BuildCore(composer, model, prefix, settings, RenderComputeUpdateMode.WhenInputsChange);

    private static AtmosphereLookupComposition BuildCore(RenderAuthoringComposer composer, AtmosphereModel model,
        string prefix, AtmosphereLookupSettings? settings, RenderComputeUpdateMode updateMode)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(model);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_LOOKUP_PREFIX");
        settings ??= new(); settings.Validate();
        composer.Resources.RequireAtmosphereLookupCapacity(prefix, settings);
        var reference = new AtmosphereLookupReference(model, settings);
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
        var output = AtmosphereLookupShader.Generate(shader.Graph, shader.Graph.Input<ShaderFloat2>("uv"), model, settings);
        var definition = shader.Build("atmosphereTransmittanceGenerate", output);
        var buffer = composer.Resources.StorageBuffer(prefix + "-transmittance",
            new(settings.Width, settings.Height), RenderBufferUsage.StorageRead | RenderBufferUsage.StorageWrite | RenderBufferUsage.TransferRead,
            updateMode == RenderComputeUpdateMode.WhenInputsChange ? RenderResourceLifetime.Retained : RenderResourceLifetime.FrameTransient,
            RenderBufferFormat.Rgba32Float);
        composer.Compute(prefix + "-transmittance", buffer, definition, updateMode);
        return new(prefix, buffer, definition, reference, updateMode);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireAtmosphereLookupCapacity(string prefix, AtmosphereLookupSettings settings)
    {
        int withTone = passes.Count + 1 + 1;
        int combinedCapacity = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combinedCapacity)
            throw new ShaderBuildException(new("ATMOSPHERE_LOOKUP_PASS_BUDGET", "error",
                "This composition has insufficient capacity for the transmittance producer and a subsequent Target Tone pass.",
                Source: new("<AtmosphereLookupAuthoring.Build>", Symbol: prefix),
                Expected: "author passes <=" + PassCapacity + "; author passes + image copies + History stores <=" + combinedCapacity,
                Actual: "author passes with Lookup and Tone=" + withTone + "; History stores=" + histories.Count));
        if (buffers.Count >= BufferCapacity) throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        if (buffers.ContainsKey(prefix + "-transmittance") || ids.Contains(prefix + "-transmittance"))
            throw new RenderContractException("ATMOSPHERE_LOOKUP_ID_DUPLICATE");
        long fixedBytes = buffers.Values.Where(b => b.Extent.Width > 0).Sum(b =>
            (long)b.Extent.Width * b.Extent.Height * (int)b.Format * sizeof(float));
        if (fixedBytes + settings.LogicalBytes > storageBufferBudget)
            throw new RenderContractException("ATMOSPHERE_LOOKUP_BUFFER_BUDGET");
        // Render-relative buffer allocations are checked together with this table by the ordinary resolved graph budget.
    }
}
