#nullable enable
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public sealed partial class CaptureImage
{
    private const int MaxPixels = 7680 * 4320;
    private readonly byte[] rgb;
    public int Width { get; }
    public int Height { get; }

    private CaptureImage(int width, int height, byte[] rgb)
    {
        Width = width;
        Height = height;
        this.rgb = rgb;
    }

    private static int ByteCount(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
            throw new ArgumentException("CAPTURE_IMAGE_EXTENT: use an image of at most 33,177,600 pixels.");
        return width * height * 3;
    }

    public static CaptureImage Open(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxPixels * 4L)
            throw new ArgumentException("CAPTURE_IMAGE_SIZE: image file exceeds the capture limit.");
        if (Path.GetExtension(path).Equals(".ppm", StringComparison.OrdinalIgnoreCase))
            return ReadPpm(stream);
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("CAPTURE_IMAGE_FORMAT: supply a P6 PPM or PNG.");

        Span<byte> header = stackalloc byte[24];
        stream.ReadExactly(header);
        ReadOnlySpan<byte> pngHeader = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        for (int i = 0; i < pngHeader.Length; i++)
            if (header[i] != pngHeader[i]) throw new ArgumentException("CAPTURE_IMAGE_FORMAT: invalid PNG header.");
        int width = ReadBigEndian(header[16..]);
        int height = ReadBigEndian(header[20..]);
        var bytes = new byte[ByteCount(width, height)];
        stream.Position = 0;
        using var bitmap = new Bitmap(stream, useIcm: false);
        CopyRows(bitmap, bytes, write: false);
        return new CaptureImage(width, height, bytes);
    }

    private static int ReadBigEndian(ReadOnlySpan<byte> bytes)
        => bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3];

    private static CaptureImage ReadPpm(Stream stream)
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
        if (delimiter == '\r' && input.ReadByte() != '\n') input.Position--;
        var bytes = new byte[ByteCount(width, height)];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new ArgumentException("CAPTURE_IMAGE_SIZE: extra bytes after PPM pixels.");
        return new CaptureImage(width, height, bytes);
    }

    private static bool IsSpace(int value) => value is ' ' or '\t' or '\r' or '\n' or '\v' or '\f';

    private static void CopyRows(Bitmap bitmap, byte[] bytes, bool write)
    {
        int rowBytes = bitmap.Width * 3;
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            write ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            // GDI+ uses BGR rows with padding, while a PPM stores tightly packed RGB.
            var row = new byte[rowBytes];
            for (int y = 0; y < bitmap.Height; y++)
            {
                int offset = y * rowBytes;
                IntPtr address = IntPtr.Add(data.Scan0, y * data.Stride);
                if (write) Buffer.BlockCopy(bytes, offset, row, 0, rowBytes);
                else Marshal.Copy(address, row, 0, rowBytes);
                for (int x = 0; x < row.Length; x += 3)
                    (row[x], row[x + 2]) = (row[x + 2], row[x]);
                if (write) Marshal.Copy(row, 0, address, rowBytes);
                else Buffer.BlockCopy(row, 0, bytes, offset, rowBytes);
            }
        }
        finally { bitmap.UnlockBits(data); }
    }

    public void Save(string path)
    {
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("CAPTURE_IMAGE_OUTPUT: choose a new .png path.");
        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        CopyRows(bitmap, rgb, write: true);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                bitmap.Save(stream, ImageFormat.Png);
            File.Move(staging, path);
        }
        finally { File.Delete(staging); }
    }

    public CaptureImage Crop(int x, int y, int width, int height, int scale)
    {
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || width > Width - x || height > Height - y)
            throw new ArgumentException("CAPTURE_IMAGE_RECTANGLE: choose a nonempty rectangle inside the image.");
        int outputWidth = checked(width * scale), outputHeight = checked(height * scale);
        var pixels = new byte[ByteCount(outputWidth, outputHeight)];
        int outputRow = outputWidth * 3;
        for (int row = 0; row < height; row++)
        {
            int source = ((y + row) * Width + x) * 3;
            int target = row * scale * outputRow;
            for (int col = 0; col < width; col++)
                for (int copy = 0; copy < scale; copy++)
                    Buffer.BlockCopy(rgb, source + col * 3, pixels, target + (col * scale + copy) * 3, 3);
            for (int copy = 1; copy < scale; copy++)
                Buffer.BlockCopy(pixels, target, pixels, target + copy * outputRow, outputRow);
        }
        return new CaptureImage(outputWidth, outputHeight, pixels);
    }

    public object Compare(CaptureImage other, string path, int threshold, int gain)
        => Compare(other, path, threshold, gain, includeBounds: false);

    private object Compare(CaptureImage other, string path, int threshold, int gain, bool includeBounds)
    {
        if (Width != other.Width || Height != other.Height)
            throw new ArgumentException("CAPTURE_IMAGE_EXTENT_MISMATCH: use captures of the same width and height.");
        int pixelCount = Width * Height;
        var sums = new long[3];
        var peaks = new int[3];
        var over = new int[3];
        int changed = 0;
        int left = Width, top = Height, right = -1, bottom = -1;
        var pixels = new byte[rgb.Length];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            bool any = false;
            for (int c = 0; c < 3; c++)
            {
                int delta = Math.Abs(rgb[i + c] - other.rgb[i + c]);
                sums[c] += delta;
                peaks[c] = Math.Max(peaks[c], delta);
                if (delta <= threshold) continue;
                over[c]++;
                pixels[i + c] = (byte)Math.Min(255, delta * gain);
                any = true;
            }
            if (!any) continue;
            changed++;
            if (includeBounds)
            {
                int pixel = i / 3;
                int x = pixel % Width, y = pixel / Width;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }
        new CaptureImage(Width, Height, pixels).Save(path);
        object Report(int c) => new { MeanAbsolute = (double)sums[c] / pixelCount, Maximum = peaks[c], AboveThreshold = over[c] };
        var stats = new { Width, Height, Threshold = threshold, Gain = gain, PixelsAboveThreshold = changed,
            R = Report(0), G = Report(1), B = Report(2) };
        if (!includeBounds) return stats;
        ImageRegion? bounds = changed == 0 ? null : new(left, top, right - left + 1, bottom - top + 1);
        return new { bounds, stats, meanAbsolute = (sums[0] + sums[1] + sums[2]) / (3.0 * pixelCount) };
    }
}
