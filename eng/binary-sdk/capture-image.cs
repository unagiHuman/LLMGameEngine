#nullable enable
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Engine.Gameplay.Scene;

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
        {
            CaptureReview review = CaptureReview.ReadPpm(stream);
            return new(review.Width, review.Height, review.Pixels);
        }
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

    public CaptureReview ForReview() => new(Width, Height, rgb);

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

    /// <summary>Area-average reduction to width x height. Each output pixel is the rounded mean of the
    /// source pixels whose integer column and row ranges map to it, so one capture always gives the same tile.</summary>
    public CaptureImage Downscale(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > Width || height > Height)
            throw new ArgumentException("CAPTURE_IMAGE_TILE: choose a tile no larger than the capture.");
        var pixels = new byte[ByteCount(width, height)];
        var sums = new long[width * 3];
        var counts = new int[width];
        var columnStart = new int[width + 1];
        for (int x = 0; x <= width; x++) columnStart[x] = (int)((long)x * Width / width);
        for (int y = 0; y < height; y++)
        {
            Array.Clear(sums);
            Array.Clear(counts);
            int rowStart = (int)((long)y * Height / height), rowEnd = (int)((long)(y + 1) * Height / height);
            for (int row = rowStart; row < rowEnd; row++)
            {
                int source = row * Width * 3;
                for (int x = 0; x < width; x++)
                    for (int col = columnStart[x]; col < columnStart[x + 1]; col++)
                    {
                        int s = source + col * 3;
                        sums[x * 3] += rgb[s]; sums[x * 3 + 1] += rgb[s + 1]; sums[x * 3 + 2] += rgb[s + 2];
                        counts[x]++;
                    }
            }
            int target = y * width * 3;
            for (int i = 0; i < width * 3; i++)
            {
                int count = counts[i / 3];
                pixels[target + i] = (byte)((sums[i] + count / 2) / count);
            }
        }
        return new CaptureImage(width, height, pixels);
    }

    /// <summary>True when this image equals <paramref name="tile"/> placed at (x, y).</summary>
    public bool ContainsAt(CaptureImage tile, int x, int y)
    {
        if (x < 0 || y < 0 || tile.Width > Width - x || tile.Height > Height - y) return false;
        int rowBytes = tile.Width * 3;
        for (int row = 0; row < tile.Height; row++)
            if (!rgb.AsSpan(((y + row) * Width + x) * 3, rowBytes).SequenceEqual(tile.rgb.AsSpan(row * rowBytes, rowBytes)))
                return false;
        return true;
    }

    public const int SheetLabelHeight = 16;
    public const int SheetGap = 2;

    /// <summary>Tiles in row-major order. Each cell has a dark label band above the tile; tile pixels are copied unchanged.</summary>
    public static CaptureImage Sheet(CaptureImage[] tiles, int columns, out int[] cellX, out int[] cellY)
    {
        if (tiles.Length == 0 || columns <= 0) throw new ArgumentException("CAPTURE_IMAGE_SHEET: supply tiles and a positive column count.");
        int tileWidth = tiles[0].Width, tileHeight = tiles[0].Height;
        foreach (var tile in tiles)
            if (tile.Width != tileWidth || tile.Height != tileHeight)
                throw new ArgumentException("CAPTURE_IMAGE_SHEET: tiles must have the same size; capture the views at one resolution.");
        columns = Math.Min(columns, tiles.Length);
        int rows = (tiles.Length + columns - 1) / columns;
        int cellWidth = tileWidth + SheetGap, cellHeight = tileHeight + SheetLabelHeight + SheetGap;
        int width = checked(columns * cellWidth - SheetGap), height = checked(rows * cellHeight - SheetGap);
        var pixels = new byte[ByteCount(width, height)];
        Array.Fill(pixels, (byte)24);
        cellX = new int[tiles.Length]; cellY = new int[tiles.Length];
        int rowBytes = tileWidth * 3;
        for (int i = 0; i < tiles.Length; i++)
        {
            int x = i % columns * cellWidth, y = i / columns * cellHeight + SheetLabelHeight;
            cellX[i] = x; cellY[i] = y;
            for (int row = 0; row < tileHeight; row++)
                Buffer.BlockCopy(tiles[i].rgb, row * rowBytes, pixels, ((y + row) * width + x) * 3, rowBytes);
        }
        return new CaptureImage(width, height, pixels);
    }

    /// <summary>Save with text drawn into the label bands only (one label per cell, above its tile).</summary>
    public void SaveLabeled(string path, string[] labels, int[] cellX, int[] cellY)
    {
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("CAPTURE_IMAGE_OUTPUT: choose a new .png path.");
        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        CopyRows(bitmap, rgb, write: true);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var font = new Font(FontFamily.GenericSansSerif, 9f, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            for (int i = 0; i < labels.Length; i++)
            {
                var band = new RectangleF(cellX[i] + 2, cellY[i] - SheetLabelHeight + 2, Width - cellX[i] - 2, SheetLabelHeight - 3);
                graphics.SetClip(band);
                graphics.DrawString(labels[i], font, Brushes.White, band.Location);
                graphics.ResetClip();
            }
        }
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                bitmap.Save(stream, ImageFormat.Png);
            File.Move(staging, path);
        }
        finally { File.Delete(staging); }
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
