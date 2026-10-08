using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>
/// One retained, packed XYZ table of cloud-to-sun RGB transmission. X is the fastest atlas axis;
/// the table contains no solar energy, phase, albedo, atmosphere transmission or world Shadow.
/// A changed shared medium or density declaration requires one complete authoring candidate.
/// </summary>
public sealed class VolumetricCloudLightingLutComposition
{
    public string Prefix { get; }
    public VolumetricCloudParameters Medium { get; }
    public VolumetricCloudLightingLutSettings Settings { get; }
    public RenderStorageBuffer Buffer { get; }
    public RenderShaderDefinition Definition { get; }
    public string PassId => "user-" + Prefix + "-cloud-lighting";
    public RenderComputeUpdateMode UpdateMode => RenderComputeUpdateMode.WhenInputsChange;
    private readonly VolumetricCloudDensityFactory? density;

    internal VolumetricCloudLightingLutComposition(string prefix, VolumetricCloudParameters medium,
        VolumetricCloudLightingLutSettings settings, RenderStorageBuffer buffer, RenderShaderDefinition definition,
        VolumetricCloudDensityFactory? density)
    { Prefix = prefix; Medium = medium; Settings = settings; Buffer = buffer; Definition = definition; this.density = density; }

    /// <summary>Nearest reads are intentional: typed sampling reconstructs all eight XYZ knots explicitly.</summary>
    public ShaderSampled2D Bind(RenderShaderBuilder shader, string name = "cloudLighting")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("CLOUD_LIGHTING_LUT_CONSUMER_STAGE");
        return shader.Buffer(name, Buffer, TextureFilter.Nearest, TextureAddress.Clamp);
    }

    /// <summary>
    /// Read this exact packed table using explicit current box bounds. No implicit clamp/fallback is supplied for an outside point.
    /// The consumer must publish bounds and all shared density dependencies in the same complete candidate as the producer.
    /// </summary>
    public ShaderExpr<ShaderFloat3> Transmittance(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> minimum,
        ShaderExpr<ShaderFloat3> maximum, string name = "cloudLighting")
    {
        ArgumentNullException.ThrowIfNull(shader);
        return VolumetricCloudLightingLutShader.Transmittance(shader.Graph, Bind(shader, name),
            worldPosition, minimum, maximum, Settings);
    }

    internal void ValidateConsumer(ColorPipelineBuilder owner, VolumetricCloudParameters medium,
        VolumetricCloudDensityFactory? densityFactory)
    {
        if (!ReferenceEquals(Buffer.Owner, owner)) throw new RenderContractException("COLOR_PLAN_OWNER");
        if (!ReferenceEquals(density, densityFactory)) throw new RenderContractException("CLOUD_LIGHTING_LUT_DENSITY_SOURCE");
        if (!SameDependencies(medium)) throw new RenderContractException("CLOUD_LIGHTING_LUT_MEDIUM_SOURCE");
    }

    internal void RequireUnchangedDependencies(VolumetricCloudParameters medium)
    {
        if (!SameDependencies(medium)) throw new RenderContractException("CLOUD_LIGHTING_LUT_REAUTHOR_REQUIRED");
    }

    private bool SameDependencies(VolumetricCloudParameters value)
        => Same(Medium.LayerMinimum, value.LayerMinimum) && Same(Medium.LayerMaximum, value.LayerMaximum)
            && Same(Medium.ExtinctionPerWorldUnit, value.ExtinctionPerWorldUnit) && Same(Medium.SunDirection, value.SunDirection)
            && Same(Medium.Coverage, value.Coverage)
            && (density is not null || Same(Medium.DetailFrequency, value.DetailFrequency) && Same(Medium.DensityOffset, value.DensityOffset));
    private static bool Same(float left, float right) => BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);
    private static bool Same(Vector3 left, Vector3 right) => Same(left.X, right.X) && Same(left.Y, right.Y) && Same(left.Z, right.Z);
}

/// <summary>
/// Public Compute/Resource recipe for a reusable packed 3D cloud lighting table. The default pure density depends on the
/// finite box and analytic detail values; custom factories must declare their dependencies identically for producer and consumers.
/// Passing the same delegate detects accidental declaration mixing, and does not prove that a mutable closure is unchanged.
/// </summary>
public static class VolumetricCloudLightingLutAuthoring
{
    public static VolumetricCloudLightingLutComposition Build(RenderAuthoringComposer composer, string prefix,
        VolumetricCloudParameters medium, VolumetricCloudLightingLutSettings? settings = null,
        VolumetricCloudDensityFactory? density = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(medium);
        if (prefix is not { Length: > 0 and <= 25 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("CLOUD_LIGHTING_LUT_PREFIX");
        medium.Validate(); settings ??= new(); settings.Validate();
        composer.Resources.RequireCloudLightingLutCapacity(prefix, settings);
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = shader.Graph;
        var minimum = shader.Uniform("cloudMinimum", medium.LayerMinimum);
        var maximum = shader.Uniform("cloudMaximum", medium.LayerMaximum);
        var extinction = shader.Uniform("cloudExtinctionValue", medium.ExtinctionPerWorldUnit);
        var sun = shader.Uniform("cloudSun", medium.SunDirection);
        var coverage = shader.Uniform("cloudCoverage", medium.Coverage);
        VolumetricCloudDensityBuilder samples;
        if (density is null)
        {
            var frequency = shader.Uniform("cloudFrequency", medium.DetailFrequency);
            var offset = shader.Uniform("cloudOffset", medium.DensityOffset);
            samples = position => VolumetricCloudShader.AnalyticDensity(graph, position, minimum.Expression,
                maximum.Expression, frequency.Expression, offset.Expression);
        }
        else samples = density(shader) ?? throw new RenderContractException("CLOUD_DENSITY_REQUIRED");
        // Irrelevant transport fields are constants: declaring their Uniforms would regenerate an unchanged table.
        var parameters = new ShaderVolumetricCloudParameters(minimum.Expression, maximum.Expression, extinction.Expression,
            graph.Constant(Vector3.One), sun.Expression, graph.Constant(Vector3.One, ShaderSemantic.LinearColor),
            graph.Constant(0f), coverage.Expression);
        var value = VolumetricCloudLightingLutShader.Generate(graph, graph.Input<ShaderFloat2>("uv"), parameters, samples, settings);
        var definition = shader.Build("cloudLightingGenerate", value);
        var buffer = composer.Resources.StorageBuffer(prefix + "-cloud-lighting", new(settings.AtlasWidth, settings.AtlasHeight),
            RenderBufferUsage.StorageRead | RenderBufferUsage.StorageWrite | RenderBufferUsage.TransferRead,
            RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        composer.Compute(prefix + "-cloud-lighting", buffer, definition, RenderComputeUpdateMode.WhenInputsChange);
        return new(prefix, medium, settings, buffer, definition, density);
    }
}

public sealed partial class ColorPipelineBuilder
{
    internal void RequireCloudLightingLutCapacity(string prefix, VolumetricCloudLightingLutSettings settings)
    {
        int withTone = passes.Count + 2;
        int combined = ResourceProfile == RenderResourceProfile.Extended ? 32 : 17;
        if (withTone > PassCapacity || withTone + images.Count + histories.Count > combined)
            throw new RenderContractException("CLOUD_LIGHTING_LUT_PASS_BUDGET");
        if (buffers.Count >= BufferCapacity) throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        if (buffers.ContainsKey(prefix + "-cloud-lighting") || ids.Contains(prefix + "-cloud-lighting"))
            throw new RenderContractException("CLOUD_LIGHTING_LUT_ID_DUPLICATE");
        long fixedBytes = buffers.Values.Where(b => b.Extent.Width > 0).Sum(b =>
            (long)b.Extent.Width * b.Extent.Height * (int)b.Format * sizeof(float));
        if (fixedBytes + settings.LogicalBytes > storageBufferBudget)
            throw new RenderContractException("CLOUD_LIGHTING_LUT_BUFFER_BUDGET");
    }
}
