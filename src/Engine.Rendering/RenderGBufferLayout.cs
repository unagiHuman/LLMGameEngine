using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Scalar Surface fields. Zero is padding; all other fields occur exactly once in a complete layout.</summary>
public enum RenderGBufferChannel
{
    Zero, BaseColorR, BaseColorG, BaseColorB, Metallic, NormalX, NormalY, NormalZ,
    Roughness, EmissionR, EmissionG, EmissionB, Coverage
}

/// <summary>One owned RGBA32F attachment. RGB color and scalar data retain their individual meanings.</summary>
public sealed class RenderGBufferAttachment
{
    private readonly RenderGBufferChannel[] channels;
    public string Id { get; }
    public string Format => "RGBA32_SFLOAT";
    public Vector4 Clear => Vector4.Zero;
    public RenderGBufferChannel[] Channels => channels.ToArray();
    public RenderGBufferAttachment(string id, params RenderGBufferChannel[] channels)
    {
        RenderGBufferLayout.ValidateId(id);
        if (channels is not { Length: 4 } || channels.Any(c => !Enum.IsDefined(c)))
            throw new RenderContractException("GBUFFER_CHANNEL_TYPE");
        Id = id; this.channels = channels.ToArray();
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
    public int Version => 1;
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
        if (Enum.GetValues<RenderGBufferChannel>().Where(c => c != RenderGBufferChannel.Zero).Any(c => !fields.Contains(c)))
            throw new RenderContractException("GBUFFER_FIELD_MISSING");
        Id = id; ContentSha256 = ShaderTypes.Hash("gbuffer-layout-v1\n" + ToJson());
    }
    internal static void ValidateId(string id)
    {
        if (id is not { Length: > 0 and <= 48 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || id is "depth" or "objectId")
            throw new RenderContractException("GBUFFER_ID");
    }
    public static RenderGBufferLayout Standard => new("surface-standard", [
        new("base-metal", RenderGBufferChannel.BaseColorR, RenderGBufferChannel.BaseColorG, RenderGBufferChannel.BaseColorB, RenderGBufferChannel.Metallic),
        new("normal-rough", RenderGBufferChannel.NormalX, RenderGBufferChannel.NormalY, RenderGBufferChannel.NormalZ, RenderGBufferChannel.Roughness),
        new("emission-coverage", RenderGBufferChannel.EmissionR, RenderGBufferChannel.EmissionG, RenderGBufferChannel.EmissionB, RenderGBufferChannel.Coverage)]);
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
        _ => throw new RenderContractException("GBUFFER_CHANNEL_TYPE")
    };
    public long LogicalBytes(int width, int height, int depthBytes = 4)
    {
        if (width < 1 || height < 1 || depthBytes is not (2 or 4)) throw new RenderContractException("GBUFFER_EXTENT");
        try { return checked((long)width * height * (attachments.Length * 16 + 4 + depthBytes)); }
        catch (OverflowException) { throw new RenderContractException("GBUFFER_MEMORY_BUDGET"); }
    }
    public string ToJson()
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) WriteTo(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer); writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("id", Id);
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
            if (root.GetProperty("schemaVersion").GetInt32() != 1) throw new RenderContractException("GBUFFER_JSON_VERSION");
            var values = root.GetProperty("attachments"); if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() is < 1 or > MaximumAttachments) throw new RenderContractException("GBUFFER_ATTACHMENTS");
            var list = new List<RenderGBufferAttachment>();
            foreach (var item in values.EnumerateArray())
            {
                Fields(item, "id", "format", "channels", "clear");
                if (item.GetProperty("format").GetString() != "RGBA32_SFLOAT") throw new RenderContractException("GBUFFER_FORMAT");
                var channels = item.GetProperty("channels"); var clear = item.GetProperty("clear");
                if (channels.ValueKind != JsonValueKind.Array || channels.GetArrayLength() != 4 || clear.ValueKind != JsonValueKind.Array || clear.GetArrayLength() != 4 || clear.EnumerateArray().Any(v => v.GetSingle() != 0)) throw new RenderContractException("GBUFFER_JSON_SCHEMA");
                var parsed = new List<RenderGBufferChannel>();
                foreach (var c in channels.EnumerateArray())
                { string name = c.GetString() ?? ""; if (!Enum.TryParse<RenderGBufferChannel>(name, false, out var field) || !Enum.IsDefined(field) || name != field.ToString()) throw new RenderContractException("GBUFFER_CHANNEL_TYPE"); parsed.Add(field); }
                list.Add(new(item.GetProperty("id").GetString() ?? "", parsed.ToArray()));
            }
            var result = new RenderGBufferLayout(root.GetProperty("id").GetString() ?? "", list);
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
