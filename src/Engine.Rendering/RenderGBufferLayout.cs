using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Scalar Surface fields. Required material fields occur exactly once; UV and deformation fields are explicit optional groups.</summary>
public enum RenderGBufferChannel
{
    Zero, BaseColorR, BaseColorG, BaseColorB, Metallic, NormalX, NormalY, NormalZ,
    Roughness, EmissionR, EmissionG, EmissionB, Coverage, SurfaceUvX, SurfaceUvY,
    PreviousWorldX, PreviousWorldY, PreviousWorldZ, DeformationValid
}

/// <summary>Explicit Surface attachment storage; shader inputs and outputs remain float32.</summary>
public enum RenderGBufferAttachmentFormat { Rgba32Float, Rgba16Float, Rg32Float }

/// <summary>One owned floating-point RGBA attachment. Half storage is an explicit precision choice.</summary>
public sealed class RenderGBufferAttachment
{
    private readonly RenderGBufferChannel[] channels;
    public string Id { get; }
    public RenderGBufferAttachmentFormat StorageFormat { get; }
    public string Format => StorageFormat switch { RenderGBufferAttachmentFormat.Rgba16Float => "RGBA16_SFLOAT", RenderGBufferAttachmentFormat.Rg32Float => "RG32_SFLOAT", _ => "RGBA32_SFLOAT" };
    public int BytesPerPixel => StorageFormat == RenderGBufferAttachmentFormat.Rgba32Float ? 16 : 8;
    public Vector4 Clear => Vector4.Zero;
    public RenderGBufferChannel[] Channels => channels.ToArray();
    public RenderGBufferAttachment(string id, params RenderGBufferChannel[] channels)
        : this(id, RenderGBufferAttachmentFormat.Rgba32Float, channels) { }
    public RenderGBufferAttachment(string id, RenderGBufferAttachmentFormat format, params RenderGBufferChannel[] channels)
    {
        RenderGBufferLayout.ValidateId(id);
        if (!Enum.IsDefined(format)) throw new RenderContractException("GBUFFER_FORMAT");
        if (channels is not { Length: 4 } || channels.Any(c => !Enum.IsDefined(c)))
            throw new RenderContractException("GBUFFER_CHANNEL_TYPE");
        if (format == RenderGBufferAttachmentFormat.Rg32Float && (channels[2] != RenderGBufferChannel.Zero || channels[3] != RenderGBufferChannel.Zero))
            throw new RenderContractException("GBUFFER_RG_PADDING");
        Id = id; StorageFormat = format; this.channels = channels.ToArray();
    }
    public RenderGBufferChannel Channel(int component)
        => component is >= 0 and < 4 ? channels[component] : throw new RenderContractException("GBUFFER_CHANNEL_COMPONENT");
}

/// <summary>Immutable lighting-free Surface storage. Locations follow attachment order; uint ObjectId follows all color planes.</summary>
public sealed class RenderGBufferLayout
{
    public const int MaximumAttachments = 8;
    private readonly RenderGBufferAttachment[] attachments;
    public string Id { get; }
    public int Version => UsesDeformationMotion ? 4 : UsesSurfaceUv || attachments.Any(a => a.StorageFormat == RenderGBufferAttachmentFormat.Rg32Float) ? 3 : attachments.Any(a => a.StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float) ? 2 : 1;
    public bool UsesSurfaceUv => attachments.Any(a => a.Channels.Contains(RenderGBufferChannel.SurfaceUvX));
    /// <summary>Previous successful CPU-deformed World position with same-current-triangle perspective-correct interpolation.</summary>
    public bool UsesDeformationMotion => attachments.Any(a => a.Channels.Contains(RenderGBufferChannel.PreviousWorldX));
    public RenderGBufferAttachment[] Attachments => attachments.ToArray();
    public int ColorAttachmentCount => attachments.Length;
    public int ObjectIdLocation => attachments.Length;
    public string ObjectIdFormat => "R32_UINT";
    public uint ObjectIdClear => 0;
    public float DepthClear => 1;
    public string DepthMeaning => "device-depth-zero-to-one";
    public string ContentSha256 { get; }
    public string CanonicalJson => ToJson();
    public RenderGBufferLayout(string id, IEnumerable<RenderGBufferAttachment> attachments)
    {
        ValidateId(id); this.attachments = attachments?.ToArray() ?? throw new RenderContractException("GBUFFER_ATTACHMENTS");
        if (this.attachments.Length is < 1 or > MaximumAttachments || this.attachments.Any(a => a is null))
            throw new RenderContractException("GBUFFER_ATTACHMENTS");
        if (this.attachments.Select(a => a.Id).Distinct(StringComparer.Ordinal).Count() != this.attachments.Length)
            throw new RenderContractException("GBUFFER_ATTACHMENT_ID_DUPLICATE");
        var fields = this.attachments.SelectMany(a => a.Channels).Where(c => c != RenderGBufferChannel.Zero).ToArray();
        if (fields.Distinct().Count() != fields.Length) throw new RenderContractException("GBUFFER_FIELD_DUPLICATE");
        if (Enum.GetValues<RenderGBufferChannel>().Where(c => !Optional(c)).Any(c => !fields.Contains(c)))
            throw new RenderContractException("GBUFFER_FIELD_MISSING");
        if (fields.Contains(RenderGBufferChannel.SurfaceUvX) != fields.Contains(RenderGBufferChannel.SurfaceUvY))
            throw new RenderContractException("GBUFFER_SURFACE_UV_PAIR");
        RenderGBufferChannel[] deformation=[RenderGBufferChannel.PreviousWorldX,RenderGBufferChannel.PreviousWorldY,
            RenderGBufferChannel.PreviousWorldZ,RenderGBufferChannel.DeformationValid];
        if(deformation.Any(fields.Contains)&&!deformation.All(fields.Contains))throw new RenderContractException("GBUFFER_DEFORMATION_GROUP");
        if(this.attachments.Any(a=>a.Channels.Any(deformation.Contains)&&a.StorageFormat!=RenderGBufferAttachmentFormat.Rgba32Float))
            throw new RenderContractException("GBUFFER_DEFORMATION_FULL_PRECISION");
        Id = id; ContentSha256 = ShaderTypes.Hash("gbuffer-layout-v" + Version + "\n" + ToJson());
    }
    private static bool Optional(RenderGBufferChannel c)=>c is RenderGBufferChannel.Zero or RenderGBufferChannel.SurfaceUvX
        or RenderGBufferChannel.SurfaceUvY or RenderGBufferChannel.PreviousWorldX or RenderGBufferChannel.PreviousWorldY
        or RenderGBufferChannel.PreviousWorldZ or RenderGBufferChannel.DeformationValid;
    internal static void ValidateId(string id)
    {
        if (id is not { Length: > 0 and <= 48 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || id is "depth" or "objectId")
            throw new RenderContractException("GBUFFER_ID");
    }
    public static RenderGBufferLayout Standard => new("surface-standard", [
        new("base-metal", RenderGBufferChannel.BaseColorR, RenderGBufferChannel.BaseColorG, RenderGBufferChannel.BaseColorB, RenderGBufferChannel.Metallic),
        new("normal-rough", RenderGBufferChannel.NormalX, RenderGBufferChannel.NormalY, RenderGBufferChannel.NormalZ, RenderGBufferChannel.Roughness),
        new("emission-coverage", RenderGBufferChannel.EmissionR, RenderGBufferChannel.EmissionG, RenderGBufferChannel.EmissionB, RenderGBufferChannel.Coverage)]);
    /// <summary>Three RGBA16F planes. Values must remain finite and representable in [-65504,65504]; ObjectId/depth retain their native precision.</summary>
    public static RenderGBufferLayout StandardHalf => new("surface-standard-half", [
        new("base-metal", RenderGBufferAttachmentFormat.Rgba16Float, RenderGBufferChannel.BaseColorR, RenderGBufferChannel.BaseColorG, RenderGBufferChannel.BaseColorB, RenderGBufferChannel.Metallic),
        new("normal-rough", RenderGBufferAttachmentFormat.Rgba16Float, RenderGBufferChannel.NormalX, RenderGBufferChannel.NormalY, RenderGBufferChannel.NormalZ, RenderGBufferChannel.Roughness),
        new("emission-coverage", RenderGBufferAttachmentFormat.Rgba16Float, RenderGBufferChannel.EmissionR, RenderGBufferChannel.EmissionG, RenderGBufferChannel.EmissionB, RenderGBufferChannel.Coverage)]);
    /// <summary>Standard Half Surface plus two full-precision perspective-correct raster UV channels (eight bytes per pixel).</summary>
    public static RenderGBufferLayout StandardHalfWithSurfaceUv => new("surface-standard-half-uv", [.. StandardHalf.Attachments,
        new("surface-uv", RenderGBufferAttachmentFormat.Rg32Float, RenderGBufferChannel.SurfaceUvX, RenderGBufferChannel.SurfaceUvY, RenderGBufferChannel.Zero, RenderGBufferChannel.Zero)]);
    /// <summary>Standard Half/Surface UV plus one RGBA32F previous World/validity plane (sixteen additional bytes per pixel).
    /// This is a current raster attachment, not an additional Temporal History.</summary>
    public static RenderGBufferLayout StandardHalfWithSurfaceUvAndDeformation => new("surface-standard-half-uv-deformation", [.. StandardHalfWithSurfaceUv.Attachments,
        new("deformation", RenderGBufferAttachmentFormat.Rgba32Float, RenderGBufferChannel.PreviousWorldX,RenderGBufferChannel.PreviousWorldY,
            RenderGBufferChannel.PreviousWorldZ,RenderGBufferChannel.DeformationValid)]);
    public (int Attachment, int Component) Find(RenderGBufferChannel field)
    {
        if (!Enum.IsDefined(field) || field == RenderGBufferChannel.Zero) throw new RenderContractException("GBUFFER_FIELD");
        for (int a = 0; a < attachments.Length; a++) for (int c = 0; c < 4; c++) if (attachments[a].Channel(c) == field) return (a, c);
        throw new RenderContractException("GBUFFER_FIELD_MISSING");
    }
    public static string Meaning(RenderGBufferChannel channel) => channel switch
    {
        RenderGBufferChannel.Zero => "padding-zero",
        RenderGBufferChannel.BaseColorR or RenderGBufferChannel.BaseColorG or RenderGBufferChannel.BaseColorB => "linear-base-color",
        RenderGBufferChannel.EmissionR or RenderGBufferChannel.EmissionG or RenderGBufferChannel.EmissionB => "linear-emission-no-exposure",
        RenderGBufferChannel.NormalX or RenderGBufferChannel.NormalY or RenderGBufferChannel.NormalZ => "normalized-world-normal",
        RenderGBufferChannel.Metallic => "metallic-zero-to-one",
        RenderGBufferChannel.Roughness => "authored-roughness-zero-to-one-before-lighting-floor",
        RenderGBufferChannel.Coverage => "opaque-coverage-one-background-zero",
        RenderGBufferChannel.SurfaceUvX or RenderGBufferChannel.SurfaceUvY => "perspective-correct-raster-surface-uv",
        RenderGBufferChannel.PreviousWorldX or RenderGBufferChannel.PreviousWorldY or RenderGBufferChannel.PreviousWorldZ
            => "previous-success-world-position-current-triangle-perspective-interpolation",
        RenderGBufferChannel.DeformationValid => "cpu-fixed-topology-correspondence-one-valid-minus-one-invalid-zero-rigid",
        _ => throw new RenderContractException("GBUFFER_CHANNEL_TYPE")
    };
    public long LogicalBytes(int width, int height, int depthBytes = 4)
    {
        if (width < 1 || height < 1 || depthBytes is not (2 or 4)) throw new RenderContractException("GBUFFER_EXTENT");
        try { return checked((long)width * height * (attachments.Sum(a => a.BytesPerPixel) + 4 + depthBytes)); }
        catch (OverflowException) { throw new RenderContractException("GBUFFER_MEMORY_BUDGET"); }
    }
    public string ToJson()
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) WriteTo(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer); writer.WriteStartObject(); writer.WriteNumber("schemaVersion", Version); writer.WriteString("id", Id);
        writer.WriteStartArray("attachments");
        foreach (var a in attachments)
        {
            writer.WriteStartObject(); writer.WriteString("id", a.Id); writer.WriteString("format", a.Format);
            writer.WriteStartArray("channels"); foreach (var c in a.Channels) writer.WriteStringValue(c.ToString()); writer.WriteEndArray();
            writer.WriteStartArray("clear"); for (int i = 0; i < 4; i++) writer.WriteNumberValue(0); writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteNumber("objectIdLocation", ObjectIdLocation); writer.WriteString("objectIdFormat", ObjectIdFormat);
        writer.WriteNumber("objectIdClear", 0); writer.WriteString("depthMeaning", DepthMeaning); writer.WriteNumber("depthClear", 1); writer.WriteEndObject();
    }
    public static RenderGBufferLayout ParseJson(string json)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > 65536) throw new RenderContractException("GBUFFER_JSON_SIZE");
        try
        {
            using var doc = JsonDocument.Parse(json, new() { MaxDepth = 5 }); var root = doc.RootElement;
            Fields(root, "schemaVersion", "id", "attachments", "objectIdLocation", "objectIdFormat", "objectIdClear", "depthMeaning", "depthClear");
            int version = root.GetProperty("schemaVersion").GetInt32();
            if (version is not (1 or 2 or 3 or 4)) throw new RenderContractException("GBUFFER_JSON_VERSION");
            var values = root.GetProperty("attachments"); if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() is < 1 or > MaximumAttachments) throw new RenderContractException("GBUFFER_ATTACHMENTS");
            var list = new List<RenderGBufferAttachment>();
            foreach (var item in values.EnumerateArray())
            {
                Fields(item, "id", "format", "channels", "clear");
                var format = item.GetProperty("format").GetString() switch
                {
                    "RGBA32_SFLOAT" => RenderGBufferAttachmentFormat.Rgba32Float,
                    "RGBA16_SFLOAT" when version >= 2 => RenderGBufferAttachmentFormat.Rgba16Float,
                    "RG32_SFLOAT" when version >= 3 => RenderGBufferAttachmentFormat.Rg32Float,
                    _ => throw new RenderContractException("GBUFFER_FORMAT")
                };
                var channels = item.GetProperty("channels"); var clear = item.GetProperty("clear");
                if (channels.ValueKind != JsonValueKind.Array || channels.GetArrayLength() != 4 || clear.ValueKind != JsonValueKind.Array || clear.GetArrayLength() != 4 || clear.EnumerateArray().Any(v => v.GetSingle() != 0)) throw new RenderContractException("GBUFFER_JSON_SCHEMA");
                var parsed = new List<RenderGBufferChannel>();
                foreach (var c in channels.EnumerateArray())
                { string name = c.GetString() ?? ""; if (!Enum.TryParse<RenderGBufferChannel>(name, false, out var field) || !Enum.IsDefined(field) || name != field.ToString()) throw new RenderContractException("GBUFFER_CHANNEL_TYPE"); parsed.Add(field); }
                if (version < 3 && parsed.Any(c => c is RenderGBufferChannel.SurfaceUvX or RenderGBufferChannel.SurfaceUvY)) throw new RenderContractException("GBUFFER_JSON_VERSION");
                if(version<4&&parsed.Any(c=>c is RenderGBufferChannel.PreviousWorldX or RenderGBufferChannel.PreviousWorldY
                    or RenderGBufferChannel.PreviousWorldZ or RenderGBufferChannel.DeformationValid))throw new RenderContractException("GBUFFER_JSON_VERSION");
                list.Add(new(item.GetProperty("id").GetString() ?? "", format, parsed.ToArray()));
            }
            var result = new RenderGBufferLayout(root.GetProperty("id").GetString() ?? "", list);
            if (result.Version != version) throw new RenderContractException("GBUFFER_JSON_VERSION");
            if (root.GetProperty("objectIdLocation").GetInt32() != result.ObjectIdLocation || root.GetProperty("objectIdFormat").GetString() != result.ObjectIdFormat || root.GetProperty("objectIdClear").GetUInt32() != 0 || root.GetProperty("depthMeaning").GetString() != result.DepthMeaning || root.GetProperty("depthClear").GetSingle() != 1) throw new RenderContractException("GBUFFER_JSON_SCHEMA");
            return result;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("GBUFFER_JSON_SCHEMA"); }
    }
    private static void Fields(JsonElement value, params string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new RenderContractException("GBUFFER_JSON_SCHEMA");
        var names = value.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Length != expected.Length || names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Any(n => !expected.Contains(n, StringComparer.Ordinal))) throw new RenderContractException("GBUFFER_JSON_SCHEMA");
    }
}
