using System.Globalization;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Loads a linear latitude-longitude radiance image from Radiance RGBE, PNG or JPEG.</summary>
public static class EnvironmentImageCooker
{
    public const int MaximumEncodedBytes = 64 * 1024 * 1024;

    public static EnvironmentImage Load(string path, RenderBudgetPolicy? budget = null)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".exr")
            throw new AssetImportException("ENVIRONMENT_EXR_UNSUPPORTED", path, "Use Radiance RGBE (.hdr), PNG or JPEG.");
        if (extension is not (".hdr" or ".png" or ".jpg" or ".jpeg"))
            throw new AssetImportException("ENVIRONMENT_IMAGE_FORMAT", path);
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumEncodedBytes)
            throw new AssetImportException("ENVIRONMENT_IMAGE_SIZE", path);
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (extension == ".hdr") return ReadRadiance(bytes, budget);
        var image = ImageAssetCooker.Cook(bytes);
        EnvironmentImage.ValidateSize(image.Width, image.Height, budget);
        byte[] rgba = image.Rgba;
        var linear = new float[checked(image.Width * image.Height * 3)];
        for (int i = 0, j = 0; j < linear.Length; i += 4, j += 3)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                float value = rgba[i + channel] / 255f;
                linear[j + channel] = value <= .04045f ? value / 12.92f : MathF.Pow((value + .055f) / 1.055f, 2.4f);
            }
        }
        return EnvironmentImage.FromLinearRgb(image.Width, image.Height, linear, budget);
    }

    /// <summary>Read modern per-channel scanline RLE and the original interleaved RGBE encoding.</summary>
    public static EnvironmentImage ReadRadiance(ReadOnlySpan<byte> source, RenderBudgetPolicy? budget = null)
    {
        if (source.Length > MaximumEncodedBytes) throw Error("ENVIRONMENT_IMAGE_SIZE", "encoded RGBE byte budget");
        int cursor = 0;
        if (HeaderLine(source, ref cursor) is not ("#?RADIANCE" or "#?RGBE"))
            throw Error("ENVIRONMENT_HDR_HEADER", "missing Radiance signature");

        bool rgbE = false;
        for (string line = HeaderLine(source, ref cursor); line.Length != 0; line = HeaderLine(source, ref cursor))
        {
            if (line.StartsWith("EXPOSURE=", StringComparison.Ordinal)
                && (!float.TryParse(line.AsSpan(9), NumberStyles.Float, CultureInfo.InvariantCulture, out float exposure)
                    || !float.IsFinite(exposure) || exposure <= 0))
                throw Error("ENVIRONMENT_HDR_NONFINITE", "EXPOSURE must be finite and positive");
            if (!line.StartsWith("FORMAT=", StringComparison.Ordinal)) continue;
            if (rgbE || line != "FORMAT=32-bit_rle_rgbe")
                throw Error("ENVIRONMENT_HDR_HEADER", "expected one FORMAT=32-bit_rle_rgbe field");
            rgbE = true;
        }
        var dimensions = HeaderLine(source, ref cursor).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!rgbE || dimensions.Length != 4 || !Axis(dimensions[0], out bool yMajor)
            || !Axis(dimensions[2], out bool yMinor) || yMajor == yMinor
            || !int.TryParse(dimensions[1], NumberStyles.None, CultureInfo.InvariantCulture, out int rows)
            || !int.TryParse(dimensions[3], NumberStyles.None, CultureInfo.InvariantCulture, out int columns))
            throw Error("ENVIRONMENT_HDR_HEADER", "missing format or invalid signed resolution axes");
        int width = yMajor ? columns : rows;
        int height = yMajor ? rows : columns;
        EnvironmentImage.ValidateSize(width, height, budget);

        var pixels = new float[width * height * 3];
        var scanline = new byte[columns * 4];
        for (int row = 0; row < rows; row++)
        {
            if (source.Length - cursor < 4) throw Error("ENVIRONMENT_HDR_RLE_TRUNCATED", $"scanline {row}");
            var marker = source.Slice(cursor, 4);
            if (columns is >= 8 and <= 32767 && marker[0] == 2 && marker[1] == 2 && (marker[2] & 128) == 0)
            {
                if ((marker[2] << 8 | marker[3]) != columns)
                    throw Error("ENVIRONMENT_HDR_RLE", $"scanline {row} has an incorrect width");
                cursor += 4;
                DecodePlanes(source, ref cursor, scanline, columns, row);
            }
            else DecodeInterleaved(source, ref cursor, scanline, columns, row);

            int a = Coordinate(dimensions[0], row, rows);
            for (int column = 0; column < columns; column++)
            {
                int b = Coordinate(dimensions[2], column, columns);
                int index = (yMajor ? a * width + b : b * width + a) * 3;
                byte exponent = scanline[3 * columns + column];
                if (exponent == 0) continue;
                float scale = MathF.ScaleB(1f, exponent - 136);
                for (int channel = 0; channel < 3; channel++)
                    pixels[index + channel] = scanline[channel * columns + column] * scale;
            }
        }
        return EnvironmentImage.FromLinearRgb(width, height, pixels, budget);
    }

    private static bool Axis(string token, out bool vertical)
    {
        vertical = token is "+Y" or "-Y";
        return vertical || token is "+X" or "-X";
    }

    private static int Coordinate(string axis, int offset, int extent)
        => axis is "-Y" or "+X" ? offset : extent - 1 - offset;

    private static string HeaderLine(ReadOnlySpan<byte> source, ref int cursor)
    {
        const int maximumHeader = 8192;
        int length = source.Slice(cursor, Math.Min(source.Length - cursor, maximumHeader - cursor)).IndexOf((byte)'\n');
        if (length < 0 || cursor + length >= maximumHeader)
            throw Error("ENVIRONMENT_HDR_HEADER", "missing line ending or header exceeds 8192 bytes");
        string line = System.Text.Encoding.ASCII.GetString(source.Slice(cursor, length)).TrimEnd('\r');
        cursor += length + 1;
        return line;
    }

    private static void DecodePlanes(ReadOnlySpan<byte> source, ref int cursor, Span<byte> scanline, int width, int row)
    {
        for (int channel = 0; channel < 4; channel++)
        {
            int written = 0;
            while (written < width)
            {
                if (cursor == source.Length) throw Error("ENVIRONMENT_HDR_RLE_TRUNCATED", $"scanline {row}, channel {channel}");
                int code = source[cursor++];
                int count = code > 128 ? code - 128 : code;
                if (count == 0 || count > width - written)
                    throw Error("ENVIRONMENT_HDR_RLE", $"scanline {row}, channel {channel}, invalid packet length");
                int needed = code > 128 ? 1 : count;
                if (source.Length - cursor < needed)
                    throw Error("ENVIRONMENT_HDR_RLE_TRUNCATED", $"scanline {row}, channel {channel}");
                var target = scanline.Slice(channel * width + written, count);
                if (code > 128) target.Fill(source[cursor]);
                else source.Slice(cursor, count).CopyTo(target);
                cursor += needed;
                written += count;
            }
        }
    }

    private static void DecodeInterleaved(ReadOnlySpan<byte> source, ref int cursor, Span<byte> scanline, int width, int row)
    {
        int x = 0, shift = 0;
        while (x < width)
        {
            if (source.Length - cursor < 4) throw Error("ENVIRONMENT_HDR_RLE_TRUNCATED", $"scanline {row}");
            var pixel = source.Slice(cursor, 4);
            cursor += 4;
            if (pixel[0] == 1 && pixel[1] == 1 && pixel[2] == 1)
            {
                long count = (long)pixel[3] << shift;
                if (x == 0 || shift >= 32 || count > width - x)
                    throw Error("ENVIRONMENT_HDR_RLE", $"scanline {row}, invalid legacy run");
                for (int channel = 0; channel < 4; channel++)
                {
                    int start = channel * width + x;
                    scanline.Slice(start, (int)count).Fill(scanline[start - 1]);
                }
                x += (int)count;
                shift += 8;
                continue;
            }
            for (int channel = 0; channel < 4; channel++) scanline[channel * width + x] = pixel[channel];
            x++;
            shift = 0;
        }
    }

    private static AssetImportException Error(string code, string detail) => new(code, "$", detail);
}
