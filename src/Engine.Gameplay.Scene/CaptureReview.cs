#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Engine.Gameplay.Scene;

/// <summary>CPU-side inspection of exported RGB captures at their saved pixel resolution.</summary>
public sealed class CaptureReview
{
    private const int MaxPixels = 7680 * 4320;
    private readonly byte[] rgb;

    public CaptureReview(int width, int height, byte[] rgb)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels || rgb.Length != width * height * 3)
            throw new ArgumentException("CAPTURE_IMAGE_EXTENT: invalid RGB image dimensions.");
        Width = width;
        Height = height;
        this.rgb = rgb;
    }

    public int Width { get; }
    public int Height { get; }
    internal byte[] Pixels => rgb;
    public const string InspectionTip = "Inspect the original-size crops at 100%. The reduced overview can hide 1-2 pixel patterns.";

    public sealed record Rectangle(int X, int Y, int Width, int Height);
    public sealed record Pattern(Rectangle Region, Rectangle Patch, double Rms, double PeakShare,
        double Participation, double FrequencyX, double FrequencyY, double? Correlation, bool SpatialCandidate, bool Flagged)
    {
        public double PeakRms => Rms * Math.Sqrt(PeakShare);
        public string? CropFile { get; init; }
    }
    public sealed record Crop(Rectangle Rectangle, string File, string Reason);
    public sealed record Result(int Width, int Height, string Overview, Crop[] Crops, Pattern[] Patterns, double ElapsedMs);

    /// <summary>Read a saved P6 PPM without altering the source capture.</summary>
    public static CaptureReview ReadPpm(Stream stream)
    {
        using var input = new BufferedStream(stream);
        string Token(out int delimiter)
        {
            Span<byte> token = stackalloc byte[24];
            int next;
            while (true)
            {
                next = input.ReadByte();
                if (next == '#')
                {
                    do { next = input.ReadByte(); } while (next >= 0 && next != '\n');
                }
                if (!IsSpace(next)) break;
            }
            int length = 0;
            while (next >= 0 && !IsSpace(next) && length < token.Length)
            {
                token[length++] = (byte)next;
                next = input.ReadByte();
            }
            if (length == 0 || !IsSpace(next)) throw new ArgumentException("CAPTURE_IMAGE_FORMAT: invalid PPM header.");
            delimiter = next;
            return Encoding.ASCII.GetString(token[..length]);
        }

        if (Token(out _) != "P6" ||
            !int.TryParse(Token(out _), NumberStyles.None, CultureInfo.InvariantCulture, out int width) ||
            !int.TryParse(Token(out _), NumberStyles.None, CultureInfo.InvariantCulture, out int height) ||
            Token(out int delimiter) != "255")
            throw new ArgumentException("CAPTURE_IMAGE_FORMAT: expected 8-bit RGB P6 PPM.");
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
            throw new ArgumentException("CAPTURE_IMAGE_EXTENT: use an image of at most 33,177,600 pixels.");
        if (delimiter == '\r' && input.ReadByte() != '\n') input.Position--;
        var bytes = new byte[width * height * 3];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new ArgumentException("CAPTURE_IMAGE_SIZE: extra bytes after PPM pixels.");
        return new(width, height, bytes);
    }

    private static bool IsSpace(int value) => value is ' ' or '\t' or '\r' or '\n' or '\v' or '\f';

    public static CaptureReview OpenPpm(string path) => ReadPpm(File.OpenRead(path));

    /// <summary>Save the full-view locator, original-pixel crops and measurements to an existing staging folder.</summary>
    public Result Write(string directory, CaptureReview? earlier, IReadOnlyList<Rectangle>? requested = null, bool writeOverview = true)
    {
        var timer = Stopwatch.StartNew();
        Pattern[] patterns = FindPatterns(earlier);
        var choices = new List<(Rectangle Rectangle, string Reason)>();
        if (requested is not null)
            choices.AddRange(requested.Select(rect => (rect, "requested")));
        else
        {
            choices.Add((Around(Width / 2, Height / 2, 320, 192), "center"));
            Pattern? detail = patterns.MaxBy(pattern => pattern.Rms);
            if (detail is not null)
                AddCrop(Around(detail.Patch.X + Block / 2, detail.Patch.Y + Block / 2, 320, 192), "detail");
        }
        foreach (Pattern pattern in patterns)
            if (pattern.Flagged)
                AddCrop(Around(pattern.Patch.X + Block / 2, pattern.Patch.Y + Block / 2, 128, 96), "fine-pattern");

        void AddCrop(Rectangle rectangle, string reason)
        {
            if (!choices.Any(choice => Contains(choice.Rectangle, rectangle)))
                choices.Add((rectangle, reason));
        }

        var crops = new Crop[choices.Count];
        for (int index = 0; index < choices.Count; index++)
        {
            (Rectangle rect, string reason) = choices[index];
            string name = FormattableString.Invariant($"crop-{index + 1}.png");
            var pixels = new byte[rect.Width * rect.Height * 3];
            for (int y = 0; y < rect.Height; y++)
                rgb.AsSpan(((rect.Y + y) * Width + rect.X) * 3, rect.Width * 3)
                    .CopyTo(pixels.AsSpan(y * rect.Width * 3));
            SavePng(Path.Combine(directory, name), rect.Width, rect.Height, pixels);
            crops[index] = new(rect, name, reason);
        }

        const string overview = "overview.png";
        for (int i = 0; i < patterns.Length; i++)
        {
            if (patterns[i].Flagged)
                patterns[i] = patterns[i] with { CropFile = crops.First(crop => Contains(crop.Rectangle, patterns[i].Patch)).File };
        }
        if (writeOverview) WriteOverview(Path.Combine(directory, overview), crops, patterns);
        return new(Width, Height, overview, crops, patterns, timer.Elapsed.TotalMilliseconds);
    }

    private Rectangle Around(int x, int y, int width, int height)
    {
        width = Math.Min(Width, width);
        height = Math.Min(Height, height);
        return new(Math.Clamp(x - width / 2, 0, Width - width), Math.Clamp(y - height / 2, 0, Height - height), width, height);
    }

    private static bool Contains(Rectangle outer, Rectangle inner) => outer.X <= inner.X && outer.Y <= inner.Y &&
        outer.X + outer.Width >= inner.X + inner.Width && outer.Y + outer.Height >= inner.Y + inner.Height;

    // Mean downsampling is for orientation. Crops copy the original RGB bytes above.
    private void WriteOverview(string path, Crop[] crops, Pattern[] patterns)
    {
        double scale = Math.Min(1, Math.Min(640.0 / Width, 360.0 / Height));
        int w = Math.Max(1, (int)Math.Round(Width * scale)), h = Math.Max(1, (int)Math.Round(Height * scale));
        var pixels = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            int top = (int)((long)y * Height / h), bottom = (int)((long)(y + 1) * Height / h);
            for (int x = 0; x < w; x++)
            {
                int left = (int)((long)x * Width / w), right = (int)((long)(x + 1) * Width / w);
                long r = 0, g = 0, b = 0;
                for (int iy = top; iy < bottom; iy++)
                for (int ix = left; ix < right; ix++)
                {
                    int src = (iy * Width + ix) * 3;
                    r += rgb[src]; g += rgb[src + 1]; b += rgb[src + 2];
                }
                int count = (bottom - top) * (right - left), dst = (y * w + x) * 3;
                pixels[dst] = (byte)(r / count); pixels[dst + 1] = (byte)(g / count); pixels[dst + 2] = (byte)(b / count);
            }
        }
        foreach (Crop crop in crops) DrawBox(crop.Rectangle, 218);
        foreach (Pattern pattern in patterns)
            if (pattern.Flagged) DrawBox(pattern.Patch, 100);
        SavePng(path, w, h, pixels);

        void DrawBox(Rectangle rect, byte green)
        {
            int x0 = (int)((long)rect.X * w / Width), y0 = (int)((long)rect.Y * h / Height);
            int x1 = Math.Max(x0, (int)((long)(rect.X + rect.Width) * w / Width) - 1);
            int y1 = Math.Max(y0, (int)((long)(rect.Y + rect.Height) * h / Height) - 1);
            for (int x = x0; x <= x1; x++) { Plot(x, y0); Plot(x, y1); }
            for (int y = y0 + 1; y < y1; y++) { Plot(x0, y); Plot(x1, y); }

            void Plot(int x, int y)
            {
                int offset = (y * w + x) * 3;
                pixels[offset] = 255;
                pixels[offset + 1] = green;
                pixels[offset + 2] = 0;
            }
        }
    }

    /// <summary>Write the same quick-review receipt in a product or from the SDK tool without reflection.</summary>
    public static void WriteResult(string path, Result result, string input, string? earlier)
    {
        using var output = new FileStream(path, FileMode.CreateNew);
        using var json = new Utf8JsonWriter(output, new() { Indented = true });
        json.WriteStartObject();
        json.WriteNumber("schemaVersion", 2);
        json.WriteString("input", input);
        json.WriteString("earlier", earlier);
        json.WriteNumber("width", result.Width);
        json.WriteNumber("height", result.Height);
        json.WriteString("overview", result.Overview);
        json.WriteNumber("elapsedMs", result.ElapsedMs);
        json.WriteStartArray("crops");
        foreach (Crop crop in result.Crops)
        {
            json.WriteStartObject();
            json.WriteString("file", crop.File);
            json.WriteString("reason", crop.Reason);
            WriteRectangle(json, "rectangle", crop.Rectangle);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("patterns");
        foreach (Pattern pattern in result.Patterns)
        {
            json.WriteStartObject();
            WriteRectangle(json, "region", pattern.Region);
            WriteRectangle(json, "patch", pattern.Patch);
            json.WriteNumber("rms", pattern.Rms);
            json.WriteNumber("peakShare", pattern.PeakShare);
            json.WriteNumber("peakRms", pattern.PeakRms);
            json.WriteNumber("participation", pattern.Participation);
            json.WriteNumber("frequencyX", pattern.FrequencyX);
            json.WriteNumber("frequencyY", pattern.FrequencyY);
            if (pattern.Correlation is { } correlation) json.WriteNumber("correlation", correlation);
            else json.WriteNull("correlation");
            json.WriteBoolean("spatialCandidate", pattern.SpatialCandidate);
            json.WriteBoolean("flagged", pattern.Flagged);
            json.WriteString("cropFile", pattern.CropFile);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteRectangle(Utf8JsonWriter json, string name, Rectangle r)
    {
        json.WriteStartObject(name);
        json.WriteNumber("x", r.X); json.WriteNumber("y", r.Y);
        json.WriteNumber("width", r.Width); json.WriteNumber("height", r.Height);
        json.WriteEndObject();
    }

    // Review PNGs use filtered RGB and fast lossless compression. Capture encoding is independent.
    private static void SavePng(string path, int width, int height, byte[] pixels)
    {
        using var output = new FileStream(path, FileMode.CreateNew);
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; header[9] = 2;
        Chunk(output, "IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            int length = width * 3;
            var row = new byte[length + 1];
            row[0] = 1; // PNG Sub filter
            for (int y = 0; y < height; y++)
            {
                int start = y * length;
                pixels.AsSpan(start, 3).CopyTo(row.AsSpan(1));
                for (int x = 3; x < length; x++)
                    row[x + 1] = unchecked((byte)(pixels[start + x] - pixels[start + x - 3]));
                zip.Write(row);
            }
        }
        Chunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        Chunk(output, "IEND"u8, []);
    }

    private static readonly uint[] Crc = Enumerable.Range(0, 256).Select(value =>
    {
        uint crc = (uint)value;
        for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0u);
        return crc;
    }).ToArray();

    private static void Chunk(Stream output, ReadOnlySpan<byte> name, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word); output.Write(name); output.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in name) crc = Crc[(crc ^ value) & 255] ^ (crc >> 8);
        foreach (byte value in data) crc = Crc[(crc ^ value) & 255] ^ (crc >> 8);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        output.Write(word);
    }

    private const int Block = 32;
    private const double MinimumRms = 1.5, MinimumPeakShare = .20, MinimumParticipation = .25, MinimumCorrelation = .75;

    public Pattern[] FindPatterns(CaptureReview? earlier)
    {
        if (Width < Block + 2 || Height < Block + 2) return [];
        if (earlier is not null && (earlier.Width != Width || earlier.Height != Height)) earlier = null;
        var fft = new PatternSpectrum();
        var luma = Luma();
        var priorLuma = earlier?.Luma();
        var patterns = new List<Pattern>(9);
        int columns = Math.Min(3, (Width - 2) / Block), rows = Math.Min(3, (Height - 2) / Block);
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < columns; col++)
        {
            int x0 = 1 + col * (Width - 2) / columns, y0 = 1 + row * (Height - 2) / rows;
            int x1 = 1 + (col + 1) * (Width - 2) / columns, y1 = 1 + (row + 1) * (Height - 2) / rows;
            var region = new Rectangle(x0, y0, x1 - x0, y1 - y0);
            Pattern? best = null;
            // Include the last complete analysis patch at the right and bottom edges.
            for (int y = y0; ; y = Math.Min(y + Block, y1 - Block))
            {
                for (int x = x0; ; x = Math.Min(x + Block, x1 - Block))
                {
                    var (rms, share, participation, fx, fy) = fft.Measure(luma, Width, x, y);
                    bool spatial = rms >= MinimumRms && share >= MinimumPeakShare && participation >= MinimumParticipation;
                    double? correlation = spatial && priorLuma is not null ? Correlation(luma, priorLuma, Width, x, y) : null;
                    bool flagged = spatial && (priorLuma is null || correlation >= MinimumCorrelation);
                    if (best is null || (flagged, spatial, rms * Math.Sqrt(share)).CompareTo(
                            (best.Flagged, best.SpatialCandidate, best.PeakRms)) > 0)
                        best = new(region, new(x, y, Block, Block), rms, share, participation, fx, fy, correlation, spatial, flagged);
                    if (x == x1 - Block) break;
                }
                if (y == y1 - Block) break;
            }
            patterns.Add(best!);
        }
        return patterns.ToArray();
    }

    private float[] Luma()
    {
        var luma = new float[Width * Height];
        for (int i = 0, j = 0; i < luma.Length; i++, j += 3)
            luma[i] = (2126 * rgb[j] + 7152 * rgb[j + 1] + 722 * rgb[j + 2]) * .0001f;
        return luma;
    }

    private static float Residual(float[] luma, int width, int offset) => luma[offset] - .25f *
        (luma[offset - 1] + luma[offset + 1] + luma[offset - width] + luma[offset + width]);

    private static double? Correlation(float[] current, float[] earlier, int width, int x, int y)
    {
        double a = 0, b = 0, aa = 0, bb = 0, ab = 0;
        for (int dy = 0; dy < Block; dy++)
        for (int dx = 0; dx < Block; dx++)
        {
            int offset = (y + dy) * width + x + dx;
            float p = Residual(current, width, offset), q = Residual(earlier, width, offset);
            a += p; b += q; aa += p * p; bb += q * q; ab += p * q;
        }
        const int n = Block * Block;
        double va = aa - a * a / n, vb = bb - b * b / n;
        if (va <= 0 || vb < n * MinimumRms * MinimumRms) return null;
        return Math.Clamp((ab - a * b / n) / Math.Sqrt(va * vb), -1, 1);
    }

    private sealed class PatternSpectrum
    {
        private static readonly double[] Hann = Enumerable.Range(0, Block)
            .Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (Block - 1))).ToArray();
        private static readonly double[] Cos = Enumerable.Range(0, Block / 2).Select(i => Math.Cos(-2 * Math.PI * i / Block)).ToArray();
        private static readonly double[] Sin = Enumerable.Range(0, Block / 2).Select(i => Math.Sin(-2 * Math.PI * i / Block)).ToArray();
        private static readonly int[] Reversed = Enumerable.Range(0, Block).Select(i =>
        {
            int reversed = 0;
            for (int bit = 1; bit < Block; bit <<= 1) { reversed = (reversed << 1) | (i & 1); i >>= 1; }
            return reversed;
        }).ToArray();
        private readonly double[] real = new double[Block * Block], imaginary = new double[Block * Block], power = new double[Block * Block];

        internal (double Rms, double Share, double Participation, double Fx, double Fy) Measure(float[] luma, int width, int x, int y)
        {
            double square = 0, fourth = 0;
            for (int dy = 0; dy < Block; dy++)
            for (int dx = 0; dx < Block; dx++)
            {
                double high = Residual(luma, width, (y + dy) * width + x + dx);
                real[dy * Block + dx] = high * Hann[dx] * Hann[dy];
                double energyAtPixel = high * high;
                square += energyAtPixel;
                fourth += energyAtPixel * energyAtPixel;
            }
            double rms = Math.Sqrt(square / (Block * Block));
            // A sparse edge can make a sharp spectral peak. Require energy spread over the patch.
            double participation = fourth > 0 ? square * square / (Block * Block * fourth) : 0;
            if (rms < MinimumRms) return (rms, 0, participation, 0, 0);
            Array.Clear(imaginary);
            for (int i = 0; i < Block; i++) Transform(i * Block, 1);
            for (int i = 0; i < Block; i++) Transform(i, Block);
            double energy = 0;
            for (int i = 0; i < power.Length; i++)
            {
                power[i] = real[i] * real[i] + imaginary[i] * imaginary[i];
                energy += power[i];
            }
            double peak = 0;
            int peakX = 0, peakY = 0;
            for (int fy = 0; fy <= Block / 2; fy++)
            for (int fx = 0; fx < Block; fx++)
            {
                int signedX = fx > Block / 2 ? fx - Block : fx;
                if (signedX * signedX + fy * fy < Block * Block / 16) continue;
                double band = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int px = (fx + dx + Block) % Block, py = (fy + dy + Block) % Block;
                    // Include the conjugate band, counting shared bins only once at Nyquist.
                    int nx = (Block - px) % Block, ny = (Block - py) % Block;
                    band += power[py * Block + px];
                    if (Math.Min(Math.Abs(nx - fx), Block - Math.Abs(nx - fx)) > 1 ||
                        Math.Min(Math.Abs(ny - fy), Block - Math.Abs(ny - fy)) > 1)
                        band += power[ny * Block + nx];
                }
                if (band > peak) { peak = band; peakX = signedX; peakY = fy; }
            }
            return (rms, energy > 0 ? Math.Min(1, peak / energy) : 0, participation, (double)peakX / Block, (double)peakY / Block);
        }

        private void Transform(int offset, int stride)
        {
            for (int i = 0; i < Block; i++)
            {
                int j = Reversed[i];
                if (i >= j) continue;
                int a = offset + i * stride, b = offset + j * stride;
                (real[a], real[b]) = (real[b], real[a]);
                (imaginary[a], imaginary[b]) = (imaginary[b], imaginary[a]);
            }
            for (int size = 2; size <= Block; size *= 2)
            {
                int half = size / 2, step = Block / size;
                for (int group = 0; group < Block; group += size)
                for (int i = 0; i < half; i++)
                {
                    int a = offset + (group + i) * stride, b = a + half * stride;
                    int twiddle = i * step;
                    double re = real[b] * Cos[twiddle] - imaginary[b] * Sin[twiddle];
                    double im = real[b] * Sin[twiddle] + imaginary[b] * Cos[twiddle];
                    real[b] = real[a] - re; imaginary[b] = imaginary[a] - im;
                    real[a] += re; imaginary[a] += im;
                }
            }
        }
    }
}
