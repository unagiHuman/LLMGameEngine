using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum StaticProbeAssetKind { Diffuse, Specular }

/// <summary>A JSON-friendly immutable vector whose components retain their authored float values.</summary>
public sealed record StaticProbeAssetVector3(float X, float Y, float Z);
public sealed record StaticProbeAssetParallaxBoxInspection(StaticProbeAssetVector3 Minimum, StaticProbeAssetVector3 Maximum);
public sealed record StaticProbeAssetRecipeInspection(int CaptureSize, int DiffuseSize, int? SpecularSize, int Samples,
    float NearPlane, float FarPlane, StaticProbeAssetVector3 BackgroundRadiance, StaticDiffuseProbeSource Source,
    bool IncludeDeclaredShadows, StaticProbeAssetParallaxBoxInspection? ParallaxBox);
public sealed record StaticProbeAssetCaptureInspection(string SourceInputSha256, string SourceStateSha256,
    string CapturePackageSha256, string CapturedRadianceSha256, string SourceIntent, bool Shadows,
    string ShadowDeclarationSha256, string ShadowSelectionSha256);

/// <summary>Saved creation receipts and validated recipe, without claiming that a current Scene matches them.</summary>
public sealed record StaticProbeAssetInspection(int Version, StaticProbeAssetKind Kind, string Id,
    StaticProbeAssetVector3 Position, float InfluenceRadius, StaticProbeAssetRecipeInspection Recipe,
    StaticProbeAssetCaptureInspection Capture, string DiffuseProbeContentSha256, string? SpecularProbeContentSha256,
    string DiffuseCubeSha256, string? SpecularCubeSha256, int? SpecularMipCount,
    string? EnvironmentSourceContentSha256, int? EnvironmentSamples, string? EnvironmentContentSha256,
    string? SpecularSourceInputSha256, string ContentSha256, int SavedBytes);

/// <summary>A new immutable asset and the existing explicit six-face capture observations after normal teardown.</summary>
public sealed record StaticProbeRebakeResult(StaticProbeAsset Asset, TextureCubeAsset CapturedRadiance,
    int CapturedFaces, long ExplicitLinearTensorReadbackBytes, ForwardNativeResources Teardown);

/// <summary>
/// Owned SPB1 baked Cubes, complete creation provenance and an explicit rebake recipe. Capture radiance, source Scene,
/// and capture package bytes are not stored; their hashes are creation receipts. Load never captures or convolves.
/// </summary>
public sealed class StaticProbeAsset
{
    public const int MaximumBytes = 1024 * 1024;
    private const int Version = 1;
    private const int HeaderBytes = 48;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] saved;

    public StaticProbeAssetKind Kind { get; }
    /// <summary>The diffuse asset, including the diffuse component of a specular asset.</summary>
    public StaticDiffuseProbe DiffuseProbe { get; }
    public StaticSpecularProbe? SpecularProbe { get; }
    public StaticDiffuseProbeCaptureOptions DiffuseOptions { get; }
    public StaticSpecularProbeCaptureOptions? SpecularOptions { get; }
    /// <summary>SHA256 of the complete canonical SPB1 byte sequence.</summary>
    public string ContentSha256 { get; }

    private StaticProbeAsset(StaticDiffuseProbe diffuse, StaticDiffuseProbeCaptureOptions diffuseOptions,
        StaticSpecularProbe? specular, StaticSpecularProbeCaptureOptions? specularOptions)
    {
        DiffuseProbe = diffuse; DiffuseOptions = diffuseOptions with { };
        SpecularProbe = specular; SpecularOptions = specularOptions is null ? null : specularOptions with { };
        Kind = specular is null ? StaticProbeAssetKind.Diffuse : StaticProbeAssetKind.Specular;
        saved = Encode(); ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(saved));
    }

    public static StaticProbeAsset Create(StaticDiffuseProbe probe, StaticDiffuseProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(probe); ArgumentNullException.ThrowIfNull(options);
        ValidateDiffuse(probe, options);
        return new(probe, options, null, null);
    }

    public static StaticProbeAsset Create(StaticSpecularProbe probe, StaticSpecularProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(probe); ArgumentNullException.ThrowIfNull(options);
        var capture = options.CaptureOptions(); ValidateDiffuse(probe.DiffuseProbe, capture); ValidateSpecular(probe, options);
        return new(probe.DiffuseProbe, capture, probe, options);
    }

    /// <summary>Return an independent owned byte array. Mutating it cannot change this asset.</summary>
    public byte[] Save() => saved.ToArray();

    /// <summary>Strict bounded restore of baked bytes and receipts. No GPU work or integral regeneration occurs.</summary>
    public static StaticProbeAsset Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes || bytes.Length > MaximumBytes) throw new RenderContractException("PROBE_ASSET_SIZE");
        if (!bytes[..4].SequenceEqual("SPB1"u8)) throw new RenderContractException("PROBE_ASSET_MAGIC");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != Version) throw new RenderContractException("PROBE_ASSET_VERSION");
        uint encodedKind = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
        if (encodedKind > (uint)StaticProbeAssetKind.Specular) throw new RenderContractException("PROBE_ASSET_KIND");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]) != (uint)(bytes.Length - HeaderBytes))
            throw new RenderContractException("PROBE_ASSET_LENGTH");
        Span<byte> bodyHash = stackalloc byte[32]; SHA256.HashData(bytes[HeaderBytes..], bodyHash);
        if (!CryptographicOperations.FixedTimeEquals(bytes.Slice(16, 32), bodyHash)) throw new RenderContractException("PROBE_ASSET_BODY_HASH");
        try
        {
            var reader = new Reader(bytes[HeaderBytes..]);
            var options = reader.CaptureOptions();
            StaticSpecularProbeCaptureOptions? specularOptions = null;
            if (encodedKind == (uint)StaticProbeAssetKind.Specular)
                specularOptions = new(options.Id, options.Position, options.InfluenceRadius, options.CaptureSize, options.Source)
                {
                    DiffuseSize = options.DiffuseSize, Samples = options.Samples, NearPlane = options.NearPlane,
                    FarPlane = options.FarPlane, BackgroundRadiance = options.BackgroundRadiance,
                    IncludeDeclaredShadows = options.IncludeDeclaredShadows, SpecularSize = reader.Int32(), ParallaxBox = reader.Box()
                };
            // Validate recipe before allocating any Cube face arrays.
            options.Validate(); _ = specularOptions?.CaptureOptions();
            var capture = reader.CaptureProvenance(); ValidateCapture(capture, options);
            string diffuseContent = reader.String(), diffuseCubeHash = reader.String();
            Hash(diffuseContent); Hash(diffuseCubeHash);
            var diffuseCube = reader.Cube();
            if (diffuseCube.ContentSha256 != diffuseCubeHash) throw new RenderContractException("PROBE_ASSET_CUBE_HASH");
            var diffuse = new StaticDiffuseProbe(options.Id, options.Position, options.InfluenceRadius, diffuseCube, capture);
            if (diffuse.ContentSha256 != diffuseContent) throw new RenderContractException("PROBE_ASSET_CONTENT_HASH");
            StaticProbeAsset asset;
            if (specularOptions is null) asset = Create(diffuse, options);
            else
            {
                string sourceHash = reader.String(); int specularSize = reader.Int32();
                string specularCubeHash = reader.String(), environmentHash = reader.String(), specularContent = reader.String();
                string environmentSource = reader.String(); int environmentSamples = reader.Int32();
                Hash(sourceHash); Hash(specularCubeHash); Hash(environmentHash); Hash(specularContent); Hash(environmentSource);
                var specularCube = reader.Cube();
                if (specularCube.ContentSha256 != specularCubeHash) throw new RenderContractException("PROBE_ASSET_CUBE_HASH");
                var environment = EnvironmentLighting.FromBaked(diffuseCube, specularCube, environmentSource, environmentSamples);
                if (environment.ContentSha256 != environmentHash) throw new RenderContractException("PROBE_ASSET_ENVIRONMENT_HASH");
                var provenance = new StaticSpecularProbeProvenance(capture, sourceHash, specularSize, specularCubeHash, environmentHash);
                var specular = new StaticSpecularProbe(diffuse, environment, specularOptions.ParallaxBox, provenance);
                if (specular.ContentSha256 != specularContent) throw new RenderContractException("PROBE_ASSET_CONTENT_HASH");
                asset = Create(specular, specularOptions);
            }
            reader.RequireEnd();
            if (!bytes.SequenceEqual(asset.saved)) throw new RenderContractException("PROBE_ASSET_CANONICAL");
            return asset;
        }
        catch (DecoderFallbackException) { throw new RenderContractException("PROBE_ASSET_STRING"); }
        catch (IOException) { throw new RenderContractException("PROBE_ASSET_TRUNCATED"); }
        catch (OverflowException) { throw new RenderContractException("PROBE_ASSET_LENGTH"); }
    }

    /// <summary>Validate the caller's explicit current package and source against the saved recipe using the existing bake job.</summary>
    public void RequireCurrentSource(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source)
    {
        if (SpecularProbe is null) StaticDiffuseProbeBakeJob.RequireCurrentSource(DiffuseProbe, capturePackage, source, DiffuseOptions);
        else StaticSpecularProbeBakeJob.RequireCurrentSource(SpecularProbe, capturePackage, source, SpecularOptions!);
    }

    /// <summary>Explicitly capture a new current source/package with the saved recipe. The old immutable asset and its receipts remain intact.</summary>
    public StaticProbeRebakeResult Rebake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput currentSource,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(capturePackage); ArgumentNullException.ThrowIfNull(currentSource);
        cancellation.ThrowIfCancellationRequested();
        if (SpecularProbe is null)
        {
            var result = new StaticDiffuseProbeBakeJob().Bake(capturePackage, currentSource, DiffuseOptions, cancellation);
            cancellation.ThrowIfCancellationRequested(); var asset = Create(result.Probe, DiffuseOptions);
            cancellation.ThrowIfCancellationRequested();
            return new(asset, result.CapturedRadiance, result.CapturedFaces,
                result.ExplicitLinearTensorReadbackBytes, result.Teardown);
        }
        else
        {
            var result = new StaticSpecularProbeBakeJob().Bake(capturePackage, currentSource, SpecularOptions!, cancellation);
            cancellation.ThrowIfCancellationRequested(); var asset = Create(result.Probe, SpecularOptions!);
            cancellation.ThrowIfCancellationRequested();
            return new(asset, result.CapturedRadiance, result.CapturedFaces,
                result.ExplicitLinearTensorReadbackBytes, result.Teardown);
        }
    }

    /// <summary>Explicit budget-gated rebake with the saved recipe. Budget/source rejection occurs before allocating a capture renderer.</summary>
    public StaticProbeRebakeResult Rebake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput currentSource,
        StaticProbeBakeBudget budget, CancellationToken cancellation = default)
        => SpecularOptions is { } specular
            ? StaticProbeBakePlanning.Bake(capturePackage, currentSource, specular, budget, cancellation)
            : StaticProbeBakePlanning.Bake(capturePackage, currentSource, DiffuseOptions, budget, cancellation);

    public StaticProbeAssetInspection Inspect()
    {
        var capture = DiffuseProbe.Provenance; var box = SpecularOptions?.ParallaxBox;
        return new(Version, Kind, DiffuseProbe.Id, Vector(DiffuseProbe.Position), DiffuseProbe.InfluenceRadius,
            new(DiffuseOptions.CaptureSize, DiffuseOptions.DiffuseSize, SpecularOptions?.SpecularSize, DiffuseOptions.Samples,
                DiffuseOptions.NearPlane, DiffuseOptions.FarPlane, Vector(DiffuseOptions.BackgroundRadiance), DiffuseOptions.Source,
                DiffuseOptions.IncludeDeclaredShadows, box is null ? null : new(Vector(box.Minimum), Vector(box.Maximum))),
            new(capture.SourceInputSha256, capture.SourceStateSha256, capture.CapturePackageSha256, capture.CapturedRadianceSha256,
                capture.SourceIntent, capture.Shadows, capture.ShadowDeclarationSha256, capture.ShadowSelectionSha256),
            DiffuseProbe.ContentSha256, SpecularProbe?.ContentSha256, DiffuseProbe.DiffuseCube.ContentSha256,
            SpecularProbe?.SpecularCube.ContentSha256, SpecularProbe?.SpecularCube.MipCount,
            SpecularProbe?.Environment.SourceContentSha256, SpecularProbe?.Environment.Samples,
            SpecularProbe?.Environment.ContentSha256, SpecularProbe?.Provenance.SourceInputSha256, ContentSha256, saved.Length);
    }

    private static StaticProbeAssetVector3 Vector(Vector3 value) => new(value.X, value.Y, value.Z);
    private static bool Bits(float left, float right) => BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);
    private static bool Bits(Vector3 left, Vector3 right) => Bits(left.X, right.X) && Bits(left.Y, right.Y) && Bits(left.Z, right.Z);
    private static bool BoxEqual(StaticProbeParallaxBox? left, StaticProbeParallaxBox? right)
        => left is null ? right is null : right is not null && Bits(left.Minimum, right.Minimum) && Bits(left.Maximum, right.Maximum);
    private static void Hash(string value)
    {
        if (value is not { Length: 64 } || !value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new RenderContractException("PROBE_ASSET_SHA256");
    }
    private static void ValidateCapture(StaticDiffuseProbeProvenance capture, StaticDiffuseProbeCaptureOptions options)
    {
        Hash(capture.SourceInputSha256); Hash(capture.SourceStateSha256); Hash(capture.CapturePackageSha256); Hash(capture.CapturedRadianceSha256);
        if (capture.SourceIntent != "direct-and-emission-only" || capture.Shadows != options.IncludeDeclaredShadows)
            throw new RenderContractException("PROBE_ASSET_PROVENANCE");
        if (capture.Shadows) { Hash(capture.ShadowDeclarationSha256); Hash(capture.ShadowSelectionSha256); }
        else if (capture.ShadowDeclarationSha256 != "" || capture.ShadowSelectionSha256 != "")
            throw new RenderContractException("PROBE_ASSET_PROVENANCE");
        if (capture.CaptureSize != options.CaptureSize || capture.DiffuseSize != options.DiffuseSize || capture.Samples != options.Samples
            || !Bits(capture.NearPlane, options.NearPlane) || !Bits(capture.FarPlane, options.FarPlane)
            || !Bits(capture.BackgroundRadiance, options.BackgroundRadiance)) throw new RenderContractException("PROBE_ASSET_RECIPE");
    }
    private static void ValidateDiffuse(StaticDiffuseProbe probe, StaticDiffuseProbeCaptureOptions options)
    {
        options.Validate();
        if (probe.Id != options.Id || !Bits(probe.Position, options.Position) || !Bits(probe.InfluenceRadius, options.InfluenceRadius)
            || probe.DiffuseCube.Size != options.DiffuseSize || probe.DiffuseCube.MipCount != 1)
            throw new RenderContractException("PROBE_ASSET_RECIPE");
        ValidateCapture(probe.Provenance, options); Hash(probe.ContentSha256); Hash(probe.DiffuseCube.ContentSha256);
        var verified = new StaticDiffuseProbe(probe.Id, probe.Position, probe.InfluenceRadius, probe.DiffuseCube, probe.Provenance);
        if (verified.ContentSha256 != probe.ContentSha256) throw new RenderContractException("PROBE_ASSET_CONTENT_HASH");
    }
    private static void ValidateSpecular(StaticSpecularProbe probe, StaticSpecularProbeCaptureOptions options)
    {
        var capture = probe.DiffuseProbe.Provenance; var provenance = probe.Provenance; var environment = probe.Environment;
        Hash(probe.ContentSha256); Hash(provenance.SourceInputSha256); Hash(provenance.SpecularCubeSha256); Hash(provenance.EnvironmentSha256);
        Hash(environment.SourceContentSha256); Hash(environment.ContentSha256); Hash(probe.SpecularCube.ContentSha256);
        // Require the same capture receipt by complete field/float-bit comparison, rather than record equality's signed-zero equivalence.
        if (!CaptureEqual(capture, provenance.Capture) || provenance.SpecularSize != options.SpecularSize
            || probe.SpecularCube.Size != options.SpecularSize || probe.SpecularCube.MipCount != TextureCubeAsset.FullMipCount(options.SpecularSize)
            || !BoxEqual(probe.ParallaxBox, options.ParallaxBox) || environment.DiffuseCube.ContentSha256 != probe.DiffuseProbe.DiffuseCube.ContentSha256
            || environment.SourceContentSha256 != capture.CapturedRadianceSha256 || environment.Samples != capture.Samples)
            throw new RenderContractException("PROBE_ASSET_RECIPE");
        if (provenance.SpecularCubeSha256 != probe.SpecularCube.ContentSha256 || provenance.EnvironmentSha256 != environment.ContentSha256)
            throw new RenderContractException("PROBE_ASSET_PROVENANCE");
        if (StaticSpecularProbe.SourceHash(capture, options) != provenance.SourceInputSha256)
            throw new RenderContractException("PROBE_ASSET_SOURCE_HASH");
        var restored = EnvironmentLighting.FromBaked(environment.DiffuseCube, environment.SpecularCube, environment.SourceContentSha256, environment.Samples);
        if (restored.ContentSha256 != environment.ContentSha256) throw new RenderContractException("PROBE_ASSET_ENVIRONMENT_HASH");
        var verified = new StaticSpecularProbe(probe.DiffuseProbe, restored, probe.ParallaxBox, provenance);
        if (verified.ContentSha256 != probe.ContentSha256) throw new RenderContractException("PROBE_ASSET_CONTENT_HASH");
    }
    private static bool CaptureEqual(StaticDiffuseProbeProvenance left, StaticDiffuseProbeProvenance right)
        => left.SourceInputSha256 == right.SourceInputSha256 && left.SourceStateSha256 == right.SourceStateSha256
        && left.CapturePackageSha256 == right.CapturePackageSha256 && left.CapturedRadianceSha256 == right.CapturedRadianceSha256
        && left.CaptureSize == right.CaptureSize && left.DiffuseSize == right.DiffuseSize && left.Samples == right.Samples
        && Bits(left.NearPlane, right.NearPlane) && Bits(left.FarPlane, right.FarPlane) && Bits(left.BackgroundRadiance, right.BackgroundRadiance)
        && left.SourceIntent == right.SourceIntent && left.Shadows == right.Shadows
        && left.ShadowDeclarationSha256 == right.ShadowDeclarationSha256 && left.ShadowSelectionSha256 == right.ShadowSelectionSha256;

    private byte[] Encode()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Utf8, true))
        {
            Write(writer, DiffuseOptions.Id); StaticDiffuseProbe.Vector(writer, DiffuseOptions.Position); writer.Write(DiffuseOptions.InfluenceRadius);
            writer.Write(DiffuseOptions.CaptureSize); writer.Write(DiffuseOptions.DiffuseSize); writer.Write(DiffuseOptions.Samples);
            writer.Write(DiffuseOptions.NearPlane); writer.Write(DiffuseOptions.FarPlane); StaticDiffuseProbe.Vector(writer, DiffuseOptions.BackgroundRadiance);
            writer.Write((int)DiffuseOptions.Source); writer.Write(DiffuseOptions.IncludeDeclaredShadows);
            if (SpecularOptions is not null) { writer.Write(SpecularOptions.SpecularSize); Write(writer, SpecularOptions.ParallaxBox); }
            var provenance = DiffuseProbe.Provenance;
            Write(writer, provenance.SourceInputSha256); Write(writer, provenance.SourceStateSha256); Write(writer, provenance.CapturePackageSha256); Write(writer, provenance.CapturedRadianceSha256);
            writer.Write(provenance.CaptureSize); writer.Write(provenance.DiffuseSize); writer.Write(provenance.Samples);
            writer.Write(provenance.NearPlane); writer.Write(provenance.FarPlane); StaticDiffuseProbe.Vector(writer, provenance.BackgroundRadiance);
            Write(writer, provenance.SourceIntent); writer.Write(provenance.Shadows); Write(writer, provenance.ShadowDeclarationSha256); Write(writer, provenance.ShadowSelectionSha256);
            Write(writer, DiffuseProbe.ContentSha256); Write(writer, DiffuseProbe.DiffuseCube.ContentSha256); Write(writer, DiffuseProbe.DiffuseCube);
            if (SpecularProbe is not null)
            {
                Write(writer, SpecularProbe.Provenance.SourceInputSha256); writer.Write(SpecularProbe.Provenance.SpecularSize);
                Write(writer, SpecularProbe.Provenance.SpecularCubeSha256); Write(writer, SpecularProbe.Provenance.EnvironmentSha256); Write(writer, SpecularProbe.ContentSha256);
                Write(writer, SpecularProbe.Environment.SourceContentSha256); writer.Write(SpecularProbe.Environment.Samples); Write(writer, SpecularProbe.SpecularCube);
            }
        }
        int bodyLength = checked((int)stream.Length);
        if (bodyLength > MaximumBytes - HeaderBytes) throw new RenderContractException("PROBE_ASSET_SIZE");
        var bytes = new byte[HeaderBytes + bodyLength]; "SPB1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), Version); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)Kind);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), (uint)bodyLength);
        var body = stream.GetBuffer().AsSpan(0, bodyLength); SHA256.HashData(body, bytes.AsSpan(16, 32)); body.CopyTo(bytes.AsSpan(HeaderBytes));
        return bytes;
    }
    private static void Write(BinaryWriter writer, string value)
    { var bytes = Utf8.GetBytes(value); writer.Write(bytes.Length); writer.Write(bytes); }
    private static void Write(BinaryWriter writer, TextureCubeAsset cube)
    { var bytes = CubePayload.Encode(cube); writer.Write(bytes.Length); writer.Write(bytes); }
    private static void Write(BinaryWriter writer, StaticProbeParallaxBox? box)
    { writer.Write(box is not null); if (box is not null) { StaticDiffuseProbe.Vector(writer, box.Minimum); StaticDiffuseProbe.Vector(writer, box.Maximum); } }

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > remaining.Length) throw new RenderContractException("PROBE_ASSET_TRUNCATED");
            var value = remaining[..count]; remaining = remaining[count..]; return value;
        }
        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        private float Float() => BitConverter.Int32BitsToSingle(Int32());
        private Vector3 Vector() => new(Float(), Float(), Float());
        private bool Boolean()
        { byte value = Take(1)[0]; return value switch { 0 => false, 1 => true, _ => throw new RenderContractException("PROBE_ASSET_BOOLEAN") }; }
        public string String()
        {
            int count = Int32();
            if (count < 0 || count > 64) throw new RenderContractException("PROBE_ASSET_STRING_LENGTH");
            return Utf8.GetString(Take(count));
        }
        public StaticDiffuseProbeCaptureOptions CaptureOptions()
        {
            string id = String(); Vector3 position = Vector(); float radius = Float();
            int captureSize = Int32(), diffuseSize = Int32(), samples = Int32(); float near = Float(), far = Float(); Vector3 background = Vector();
            var source = (StaticDiffuseProbeSource)Int32(); bool shadows = Boolean();
            return new(id, position, radius, captureSize, source)
            { DiffuseSize = diffuseSize, Samples = samples, NearPlane = near, FarPlane = far, BackgroundRadiance = background, IncludeDeclaredShadows = shadows };
        }
        public StaticProbeParallaxBox? Box() => Boolean() ? new(Vector(), Vector()) : null;
        public StaticDiffuseProbeProvenance CaptureProvenance()
        {
            string source = String(), state = String(), package = String(), radiance = String();
            int capture = Int32(), diffuse = Int32(), samples = Int32(); float near = Float(), far = Float(); Vector3 background = Vector();
            string intent = String(); bool shadows = Boolean(); string declaration = String(), selection = String();
            return new(source, state, package, radiance, capture, diffuse, samples, near, far, background, intent, shadows, declaration, selection);
        }
        public TextureCubeAsset Cube()
        {
            int count = Int32();
            if (count < 16 || count > CubePayload.MaximumBytes) throw new RenderContractException("PROBE_ASSET_CUBE_LENGTH");
            return CubePayload.Decode(Take(count));
        }
        public void RequireEnd()
        { if (!remaining.IsEmpty) throw new RenderContractException("PROBE_ASSET_TRAILING"); }
    }
}
