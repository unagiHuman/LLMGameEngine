using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Assets;

public sealed partial class TextAsset
{
    public const int MaximumPayloadBytes = 2 * 1024 * 1024;
    public const int MaximumBudgetedPayloadBytes = MaximumPayloadBytes +
        TextCookOptions.MaximumBudgetedCanvasDimension * TextCookOptions.MaximumBudgetedCanvasDimension;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    public byte[] ToBytes()
    {
        bool large = Options.Width > TextCookOptions.MaximumCanvasDimension || Options.Height > TextCookOptions.MaximumCanvasDimension;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, strictUtf8, leaveOpen: true))
        {
            writer.Write(large ? "TEXTA002"u8 : "TEXTA001"u8); String(writer, Text); String(writer, Provider);
            var o = Options; String(writer, o.FontFamily); String(writer, o.Locale);
            writer.Write(o.FontSize); writer.Write(o.Width); writer.Write(o.Height); writer.Write(o.Padding); writer.Write(o.Wrap ? (byte)1 : (byte)0);
            writer.Write((int)o.Alignment); writer.Write((int)o.Direction); writer.Write(o.Weight); writer.Write((int)o.Style); writer.Write(o.AllowClipping ? (byte)1 : (byte)0);
            var m = Metrics; writer.Write(m.Width); writer.Write(m.WidthIncludingTrailingWhitespace); writer.Write(m.Height);
            writer.Write(m.LineCount); writer.Write(m.GlyphRuns); writer.Write(m.Glyphs); writer.Write(m.Clipped ? (byte)1 : (byte)0);
            writer.Write(Lines.Count);
            foreach (var line in Lines) { writer.Write(line.Utf16Length); writer.Write(line.TrailingWhitespaceLength); writer.Write(line.NewlineLength); writer.Write(line.Height); writer.Write(line.Baseline); }
            byte[] rgba = Texture.Rgba; writer.Write(rgba.Length / 4);
            for (int pixel = 0; pixel < rgba.Length / 4; pixel++) writer.Write(rgba[4 * pixel + 3]);
        }
        byte[] body = stream.ToArray();
        if (body.Length + 32 > (large ? MaximumBudgetedPayloadBytes : MaximumPayloadBytes)) throw new TextAssetException("TEXT_PAYLOAD_BOUNDS");
        stream.Write(SHA256.HashData(body)); return stream.ToArray();
    }
    public static TextAsset FromBytes(byte[] bytes) => FromBytes(bytes, null);
    public static TextAsset FromBytes(byte[] bytes, RenderBudgetPolicy? deviceBudget)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 40 || bytes.Length > (deviceBudget is null ? MaximumPayloadBytes : MaximumBudgetedPayloadBytes))
            throw new TextAssetException("TEXT_PAYLOAD_BOUNDS");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)), bytes.AsSpan(bytes.Length - 32))) throw new TextAssetException("TEXT_PAYLOAD_HASH");
        try
        {
            using var stream = new MemoryStream(bytes, 0, bytes.Length - 32, writable: false);
            using var reader = new BinaryReader(stream, strictUtf8);
            var magic = reader.ReadBytes(8).AsSpan();
            bool large = magic.SequenceEqual("TEXTA002"u8);
            if (!large && !magic.SequenceEqual("TEXTA001"u8)) throw new TextAssetException("TEXT_PAYLOAD_VERSION");
            if ((!large && bytes.Length > MaximumPayloadBytes) || (large && deviceBudget is null))
                throw new TextAssetException(large ? "TEXT_DEVICE_BUDGET_REQUIRED" : "TEXT_PAYLOAD_BOUNDS");
            string text = String(reader, 65_536), provider = String(reader, 512), family = String(reader, 512), locale = String(reader, 340);
            if (!ValidString(text, 16_384, true) || !ValidString(provider, 128, false)) throw new TextAssetException("TEXT_STRING");
            var options = new TextCookOptions(family, reader.ReadSingle(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), Boolean(reader),
                (TextAlignment)reader.ReadInt32(), (TextDirection)reader.ReadInt32(), reader.ReadInt32(), (TextFontStyle)reader.ReadInt32(), locale, Boolean(reader))
                { DeviceBudget = deviceBudget };
            if (large != (options.Width > TextCookOptions.MaximumCanvasDimension || options.Height > TextCookOptions.MaximumCanvasDimension))
                throw new TextAssetException("TEXT_PAYLOAD_SHAPE");
            options.Validate();
            var metrics = new TextLayoutMetrics(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), Boolean(reader));
            int count = reader.ReadInt32();
            if (count is < 1 or > 16_385 || metrics.LineCount != count || metrics.GlyphRuns is < 0 or > 65_536 || metrics.Glyphs is < 0 or > 1_048_576
                || !FiniteMetric(metrics.Width) || !FiniteMetric(metrics.WidthIncludingTrailingWhitespace) || !FiniteMetric(metrics.Height)
                || metrics.Clipped && !options.AllowClipping) throw new TextAssetException("TEXT_METRICS");
            var lines = new TextLineMetrics[count]; long utf16Length = 0;
            for (int i = 0; i < count; i++)
            {
                var line = new TextLineMetrics(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle());
                if (line.Utf16Length < 0 || line.TrailingWhitespaceLength < 0 || line.TrailingWhitespaceLength > line.Utf16Length || line.NewlineLength is < 0 or > 2
                    || line.NewlineLength > line.TrailingWhitespaceLength || !FiniteMetric(line.Height) || !FiniteMetric(line.Baseline) || line.Baseline > line.Height)
                    throw new TextAssetException("TEXT_METRICS");
                lines[i] = line; utf16Length += line.Utf16Length;
            }
            int pixels = reader.ReadInt32();
            if (utf16Length != text.Length || pixels != options.Width * options.Height || stream.Length - stream.Position != pixels) throw new TextAssetException("TEXT_PAYLOAD_SHAPE");
            byte[] alpha = reader.ReadBytes(pixels);
            return new(text, options, metrics, lines, alpha, provider);
        }
        catch (Exception error) when (error is IOException or ArgumentException or OverflowException) { throw new TextAssetException("TEXT_PAYLOAD_INVALID"); }
    }
    public void Save(string path) => File.WriteAllBytes(path, ToBytes());
    public static TextAsset Load(string path) => Load(path, null);
    public static TextAsset Load(string path, RenderBudgetPolicy? deviceBudget)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > (deviceBudget is null ? MaximumPayloadBytes : MaximumBudgetedPayloadBytes)) throw new TextAssetException("TEXT_PAYLOAD_BOUNDS");
        byte[] bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes); return FromBytes(bytes, deviceBudget);
    }
    private static bool FiniteMetric(float value) => float.IsFinite(value) && value is >= 0 and <= 10_000_000;
    private static bool Boolean(BinaryReader reader) => reader.ReadByte() switch { 0 => false, 1 => true, _ => throw new TextAssetException("TEXT_PAYLOAD_BOOLEAN") };
    private static void String(BinaryWriter writer, string value) { byte[] bytes = strictUtf8.GetBytes(value); writer.Write(bytes.Length); writer.Write(bytes); }
    private static string String(BinaryReader reader, int maximum)
    {
        int length = reader.ReadInt32();
        if (length < 0 || length > maximum || length > reader.BaseStream.Length - reader.BaseStream.Position) throw new TextAssetException("TEXT_PAYLOAD_BOUNDS");
        return strictUtf8.GetString(reader.ReadBytes(length));
    }
}
