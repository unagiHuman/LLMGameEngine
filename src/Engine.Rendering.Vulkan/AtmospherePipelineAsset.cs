using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned complete atmosphere publication: Cooked DPV and the same source's direct sun.
/// Load/Save creates no compiler or GPU. The total retains the existing 512 KiB DPV bound.
/// An arbitrary author's Compose callback must actually consume the supplied bundle's Sky/IBL/transport;
/// this envelope preserves that declaration and its receipts, but cannot prove arbitrary callback behavior.</summary>
public sealed class AtmospherePipelineAsset
{
    public const int MaximumBytes = DevelopmentPipelinePackage.MaximumBytes;
    private readonly byte[] bytes;
    public DevelopmentPipelinePackage Package { get; }
    public AtmosphereUpdateSource Source { get; }
    public AtmosphereRuntimeOptions Options { get; }
    public Vector3 DirectionToSun => Source.Parameters.SunDirection;
    public Vector3 DirectSunIrradiance { get; }
    public string ModelSourceSha256 { get; }
    public string SkySha256 { get; }
    public string EnvironmentSha256 { get; }
    public string ContentSha256 { get; }
    public bool LegacyGeometryShadowDisabled { get; }

    private AtmospherePipelineAsset(byte[] payload, DevelopmentPipelinePackage package, AtmosphereUpdateSource source,
        AtmospherePipelineMetadata metadata)
    {
        bytes = payload; Package = package; Source = source; Options = metadata.Options;
        DirectSunIrradiance = metadata.DirectSunIrradiance; ModelSourceSha256 = metadata.ModelSourceSha256;
        SkySha256 = metadata.SkySha256; EnvironmentSha256 = metadata.EnvironmentSha256;
        LegacyGeometryShadowDisabled = metadata.LegacyGeometryShadowDisabled;
        ContentSha256 = PostShaderPackage.Hash(bytes);
    }

    /// <summary>Preserve one immutable complete bundle with the author's owned DPV. Validation of a candidate's
    /// actual Scene output remains the staged renderer transaction's responsibility.</summary>
    public static AtmospherePipelineAsset Create(AtmospherePreparedBundle bundle, byte[] ownedPipeline,
        bool disableLegacyGeometryShadow = false)
    {
        ArgumentNullException.ThrowIfNull(bundle); ArgumentNullException.ThrowIfNull(ownedPipeline);
        _ = DevelopmentPipelinePackage.Load(ownedPipeline);
        var metadata = new AtmospherePipelineMetadata(bundle.Source.Revision, bundle.Source.Parameters,
            bundle.Source.Settings, bundle.Options, bundle.Source.InputSha256, bundle.SourceHash,
            bundle.Sky.Radiance.ContentSha256, bundle.Environment.ContentSha256, bundle.Model.DirectSunIrradiance,
            PostShaderPackage.Hash(ownedPipeline), disableLegacyGeometryShadow);
        byte[] header = JsonSerializer.SerializeToUtf8Bytes(metadata, AtmospherePipelineJson.Default.AtmospherePipelineMetadata);
        long length = 12L + header.Length + ownedPipeline.Length;
        if (header.Length > 16384 || length > MaximumBytes) throw new RenderContractException("ATMOSPHERE_PIPELINE_SIZE");
        using var stream = new MemoryStream((int)length); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("DPA1"u8); writer.Write(header.Length); writer.Write(header); writer.Write(ownedPipeline.Length); writer.Write(ownedPipeline);
        return Load(stream.ToArray());
    }

    public byte[] Save() => bytes.ToArray();

    public static AtmospherePipelineAsset Load(byte[] payload)
    {
        if (payload is null || payload.Length is < 13 or > MaximumBytes) throw new RenderContractException("ATMOSPHERE_PIPELINE_SIZE");
        byte[] owned = payload.ToArray();
        try
        {
            using var stream = new MemoryStream(owned, false); using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            if (!reader.ReadBytes(4).AsSpan().SequenceEqual("DPA1"u8)) throw new RenderContractException("ATMOSPHERE_PIPELINE_VERSION");
            int headerLength = reader.ReadInt32();
            if (headerLength is <= 0 or > 16384 || headerLength > stream.Length - stream.Position - 4)
                throw new RenderContractException("ATMOSPHERE_PIPELINE_METADATA");
            var metadata = JsonSerializer.Deserialize(reader.ReadBytes(headerLength), AtmospherePipelineJson.Default.AtmospherePipelineMetadata)
                ?? throw new RenderContractException("ATMOSPHERE_PIPELINE_METADATA");
            if (metadata.Parameters is null || metadata.Settings is null || metadata.Options is null)
                throw new RenderContractException("ATMOSPHERE_PIPELINE_METADATA");
            var source = new AtmosphereUpdateSource(metadata.SourceRevision, metadata.Parameters, metadata.Settings);
            // Validate recipe/payload bound without preparing Sky, IBL or CPU multiple-scattering tables.
            if (metadata.Options.EstimatePreparedPayloadBytes(source) > metadata.Options.MaximumPreparedPayloadBytes)
                throw new RenderContractException("ATMOSPHERE_RUNTIME_PAYLOAD_BUDGET");
            if (source.InputSha256 != metadata.SourceInputSha256 || !Hash(metadata.ModelSourceSha256)
                || !Hash(metadata.SkySha256) || !Hash(metadata.EnvironmentSha256) || !Hash(metadata.PipelineSha256)
                || !Finite(metadata.DirectSunIrradiance) || metadata.DirectSunIrradiance.X < 0f
                || metadata.DirectSunIrradiance.Y < 0f || metadata.DirectSunIrradiance.Z < 0f)
                throw new RenderContractException("ATMOSPHERE_PIPELINE_METADATA");
            int pipelineLength = reader.ReadInt32();
            if (pipelineLength <= 0 || pipelineLength != stream.Length - stream.Position)
                throw new RenderContractException("ATMOSPHERE_PIPELINE_LENGTH");
            byte[] pipeline = reader.ReadBytes(pipelineLength);
            if (PostShaderPackage.Hash(pipeline) != metadata.PipelineSha256)
                throw new RenderContractException("ATMOSPHERE_PIPELINE_HASH");
            var package = DevelopmentPipelinePackage.Load(pipeline);
            if (package.ColorPipeline?.Composition is null) throw new RenderContractException("ATMOSPHERE_PIPELINE_COMPOSITION_REQUIRED");
            return new(owned, package, source, metadata);
        }
        catch (Exception error) when (error is JsonException or EndOfStreamException or OverflowException or ArgumentException)
        { throw new RenderContractException("ATMOSPHERE_PIPELINE_METADATA"); }
    }

    /// <summary>Use the saved same-generation sun for diagnostic and shared-display Frames, including exact Restart.
    /// View/projection, gameplay, geometry and motion identity are preserved. A legacy geometry-shadow Frame is
    /// refused unless its saved author explicitly chose disableLegacyGeometryShadow; its old sun projection is not reused.</summary>
    public ForwardFrameInput ApplySun(ForwardFrameInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.ShadowEnabled && !LegacyGeometryShadowDisabled)
            throw new RenderContractException("ATMOSPHERE_PIPELINE_SHADOW_GENERATION_UNSUPPORTED");
        var camera = input.Scene.Camera with { DirectionToLight = DirectionToSun, LightColor = DirectSunIrradiance,
            LightIntensity = 1f, Ambient = 0f };
        return input with { Scene = input.Scene with { Camera = camera }, ShadowEnabled = input.ShadowEnabled && !LegacyGeometryShadowDisabled };
    }
    private static bool Hash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}

internal sealed record AtmospherePipelineMetadata(long SourceRevision, AtmosphereParameters Parameters,
    AtmosphereIntegrationSettings Settings, AtmosphereRuntimeOptions Options, string SourceInputSha256,
    string ModelSourceSha256, string SkySha256, string EnvironmentSha256, Vector3 DirectSunIrradiance, string PipelineSha256,
    bool LegacyGeometryShadowDisabled);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, IncludeFields = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(AtmospherePipelineMetadata))]
internal partial class AtmospherePipelineJson : JsonSerializerContext;
