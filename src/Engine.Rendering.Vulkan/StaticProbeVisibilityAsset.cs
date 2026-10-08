using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Saved distance-Cube data and exact Probe association; current Source validation remains explicit.</summary>
public sealed record StaticProbeVisibilityAssetInspection(int Version, string Id, StaticProbeAssetVector3 Position,
    float InfluenceRadius, int CaptureSize, float NearPlane, float FarPlane, string ProbeContentSha256,
    string SourceInputSha256, string CapturePackageSha256, string SourceStateSha256, string DistanceCubeSha256,
    string ContentSha256, int SavedBytes, bool SourceCurrentVerified, string Scope);

/// <summary>
/// Owned SPV1 distance/hit Cube associated with one exact baked diffuse Probe. R is reconstructed radial CameraDistance,
/// G is hit 1 or clear 0, B is positive zero and A is one. Clear texels have positive-zero R. This is numeric data, not radiance.
/// Hashes identify saved dependencies and integrity; neither public Create nor Load proves a GPU capture or current geometry.
/// </summary>
public sealed class StaticProbeVisibilityAsset
{
    public const int MaximumBytes = 512 * 1024;
    private const int Version = 1, HeaderBytes = 48;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] saved;
    public string Id { get; }
    public Vector3 Position { get; }
    public float InfluenceRadius { get; }
    public int CaptureSize { get; }
    public float NearPlane { get; }
    public float FarPlane { get; }
    public string ProbeContentSha256 { get; }
    public string SourceInputSha256 { get; }
    public string CapturePackageSha256 { get; }
    /// <summary>The linked Probe's creation-state receipt, rather than a latest-state assertion.</summary>
    public string SourceStateSha256 { get; }
    public TextureCubeAsset DistanceCube { get; }
    public string ContentSha256 { get; }

    private StaticProbeVisibilityAsset(string id, Vector3 position, float radius, int captureSize, float near, float far,
        string probeHash, string inputHash, string packageHash, string stateHash, TextureCubeAsset cube)
    {
        ValidateRecipe(id, position, radius, captureSize, near, far, probeHash, inputHash, packageHash, stateHash);
        ValidateCube(cube, captureSize);
        Id = id; Position = position; InfluenceRadius = radius; CaptureSize = captureSize; NearPlane = near; FarPlane = far;
        ProbeContentSha256 = probeHash; SourceInputSha256 = inputHash; CapturePackageSha256 = packageHash; SourceStateSha256 = stateHash;
        DistanceCube = cube; saved = Encode(); ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(saved));
    }

    /// <summary>Bind author-supplied owned numerical data to the Probe's exact recipe/receipts. This does not certify how the data was produced.</summary>
    public static StaticProbeVisibilityAsset Create(StaticProbeAsset probe, TextureCubeAsset distanceCube)
    {
        ArgumentNullException.ThrowIfNull(probe); ArgumentNullException.ThrowIfNull(distanceCube);
        var diffuse = probe.DiffuseProbe; var capture = diffuse.Provenance;
        return new(diffuse.Id, diffuse.Position, diffuse.InfluenceRadius, capture.CaptureSize, capture.NearPlane, capture.FarPlane,
            diffuse.ContentSha256, capture.SourceInputSha256, capture.CapturePackageSha256, capture.SourceStateSha256, distanceCube);
    }

    public byte[] Save() => saved.ToArray();

    /// <summary>Strict bounded restore without a GPU, Source or regeneration of texels.</summary>
    public static StaticProbeVisibilityAsset Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes || bytes.Length > MaximumBytes) throw new RenderContractException("PROBE_VISIBILITY_SIZE");
        if (!bytes[..4].SequenceEqual("SPV1"u8)) throw new RenderContractException("PROBE_VISIBILITY_MAGIC");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != Version) throw new RenderContractException("PROBE_VISIBILITY_VERSION");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 0) throw new RenderContractException("PROBE_VISIBILITY_SCHEMA");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]) != (uint)(bytes.Length - HeaderBytes)) throw new RenderContractException("PROBE_VISIBILITY_LENGTH");
        Span<byte> bodyHash = stackalloc byte[32]; SHA256.HashData(bytes[HeaderBytes..], bodyHash);
        if (!CryptographicOperations.FixedTimeEquals(bytes.Slice(16, 32), bodyHash)) throw new RenderContractException("PROBE_VISIBILITY_BODY_HASH");
        try
        {
            var reader = new Reader(bytes[HeaderBytes..]);
            string id = reader.String(32); var position = reader.Vector(); float radius = reader.Float();
            int size = reader.Int32(); float near = reader.Float(), far = reader.Float();
            string probe = reader.String(64), input = reader.String(64), package = reader.String(64), state = reader.String(64);
            // Validate all recipe/receipt fields before CubePayload allocates face arrays.
            ValidateRecipe(id, position, radius, size, near, far, probe, input, package, state);
            var cube = reader.Cube(size); reader.RequireEnd();
            var asset = new StaticProbeVisibilityAsset(id, position, radius, size, near, far, probe, input, package, state, cube);
            if (!bytes.SequenceEqual(asset.saved)) throw new RenderContractException("PROBE_VISIBILITY_CANONICAL");
            return asset;
        }
        catch (DecoderFallbackException) { throw new RenderContractException("PROBE_VISIBILITY_STRING"); }
        catch (OverflowException) { throw new RenderContractException("PROBE_VISIBILITY_LENGTH"); }
    }

    /// <summary>Require the exact diffuse owner/hash, placement, capture shape and creation receipts named by this saved visibility.</summary>
    public void RequireProbe(StaticDiffuseProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe); var capture = probe.Provenance;
        if (probe.ContentSha256 != ProbeContentSha256 || probe.Id != Id || !Bits(probe.Position, Position)
            || !Bits(probe.InfluenceRadius, InfluenceRadius) || capture.CaptureSize != CaptureSize
            || !Bits(capture.NearPlane, NearPlane) || !Bits(capture.FarPlane, FarPlane)
            || capture.SourceInputSha256 != SourceInputSha256 || capture.CapturePackageSha256 != CapturePackageSha256
            || capture.SourceStateSha256 != SourceStateSha256)
            throw new RenderContractException("PROBE_VISIBILITY_PROBE_MISMATCH");
    }

    /// <summary>Explicitly validate both the exact linked Probe and the caller's current package/Source; invalid inputs remain errors.</summary>
    public void RequireCurrentSource(StaticProbeAsset probe, DevelopmentPipelinePackage capturePackage, ForwardFrameInput source)
    {
        ArgumentNullException.ThrowIfNull(probe); RequireProbe(probe.DiffuseProbe); probe.RequireCurrentSource(capturePackage, source);
    }

    public StaticProbeVisibilityAssetInspection Inspect()
        => new(Version, Id, new(Position.X, Position.Y, Position.Z), InfluenceRadius, CaptureSize, NearPlane, FarPlane,
            ProbeContentSha256, SourceInputSha256, CapturePackageSha256, SourceStateSha256, DistanceCube.ContentSha256,
            ContentSha256, saved.Length, false, "Static finite-resolution radial first-hit data; explicit current-source check; no geometry ray-tracing or authenticity proof.");

    internal static long SavedSize(string id, int captureSize) => checked(372L + Utf8.GetByteCount(id) + 96L * captureSize * captureSize);
    private static bool Bits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    private static bool Bits(Vector3 a, Vector3 b) => Bits(a.X, b.X) && Bits(a.Y, b.Y) && Bits(a.Z, b.Z);
    private static void Hash(string value)
    {
        if (value is not { Length: 64 } || !value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new RenderContractException("PROBE_VISIBILITY_SHA256");
    }
    private static void ValidateRecipe(string id, Vector3 position, float radius, int size, float near, float far,
        string probe, string input, string package, string state)
    {
        StaticDiffuseProbe.IdValue(id); StaticDiffuseProbe.PositionRadius(position, radius);
        if (size is < 16 or > TextureCubeAsset.MaximumSize || !float.IsFinite(near) || !float.IsFinite(far)
            || near <= 0 || far <= near || far > 1_000_000) throw new RenderContractException("PROBE_VISIBILITY_RECIPE");
        Hash(probe); Hash(input); Hash(package); Hash(state);
        if (SavedSize(id, size) > MaximumBytes) throw new RenderContractException("PROBE_VISIBILITY_SIZE");
    }
    private static void ValidateCube(TextureCubeAsset cube, int size)
    {
        ArgumentNullException.ThrowIfNull(cube);
        if (cube.Size != size || cube.MipCount != 1) throw new RenderContractException("PROBE_VISIBILITY_CUBE_SHAPE");
        for (int face = 0; face < 6; face++)
        {
            var values = cube.CopyFace(face);
            for (int i = 0; i < values.Length; i += 4)
            {
                bool clear = Bits(values[i + 1], 0f), hit = Bits(values[i + 1], 1f);
                if ((!clear && !hit) || !Bits(values[i + 2], 0f) || !Bits(values[i + 3], 1f)
                    || !float.IsFinite(values[i]) || (clear ? !Bits(values[i], 0f) : values[i] <= 0))
                    throw new RenderContractException("PROBE_VISIBILITY_CUBE_VALUE");
            }
        }
    }
    private byte[] Encode()
    {
        using var body = new MemoryStream();
        using (var writer = new BinaryWriter(body, Utf8, true))
        {
            void String(string value) { var bytes = Utf8.GetBytes(value); writer.Write(bytes.Length); writer.Write(bytes); }
            String(Id); writer.Write(Position.X); writer.Write(Position.Y); writer.Write(Position.Z); writer.Write(InfluenceRadius);
            writer.Write(CaptureSize); writer.Write(NearPlane); writer.Write(FarPlane);
            String(ProbeContentSha256); String(SourceInputSha256); String(CapturePackageSha256); String(SourceStateSha256);
            byte[] cube = CubePayload.Encode(DistanceCube); writer.Write(cube.Length); writer.Write(cube);
        }
        int length = checked((int)body.Length);
        if (length > MaximumBytes - HeaderBytes) throw new RenderContractException("PROBE_VISIBILITY_SIZE");
        var bytes = new byte[HeaderBytes + length]; "SPV1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), (uint)length);
        var payload = body.GetBuffer().AsSpan(0, length); SHA256.HashData(payload, bytes.AsSpan(16, 32)); payload.CopyTo(bytes.AsSpan(HeaderBytes));
        return bytes;
    }

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > remaining.Length) throw new RenderContractException("PROBE_VISIBILITY_TRUNCATED");
            var value = remaining[..count]; remaining = remaining[count..]; return value;
        }
        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public float Float() => BitConverter.Int32BitsToSingle(Int32());
        public Vector3 Vector() => new(Float(), Float(), Float());
        public string String(int maximum)
        {
            int count = Int32(); if (count < 0 || count > maximum) throw new RenderContractException("PROBE_VISIBILITY_STRING_LENGTH");
            return Utf8.GetString(Take(count));
        }
        public TextureCubeAsset Cube(int size)
        {
            int count = Int32(); int expected = checked(16 + 96 * size * size);
            if (count != expected || count > CubePayload.MaximumBytes) throw new RenderContractException("PROBE_VISIBILITY_CUBE_LENGTH");
            var payload = Take(count);
            if (!payload[..4].SequenceEqual("CUB1"u8) || BinaryPrimitives.ReadInt32LittleEndian(payload[4..]) != size
                || BinaryPrimitives.ReadInt32LittleEndian(payload[8..]) != 1 || BinaryPrimitives.ReadInt32LittleEndian(payload[12..]) != expected - 16)
                throw new RenderContractException("PROBE_VISIBILITY_CUBE_SHAPE");
            return CubePayload.Decode(payload);
        }
        public void RequireEnd() { if (!remaining.IsEmpty) throw new RenderContractException("PROBE_VISIBILITY_TRAILING"); }
    }
}
