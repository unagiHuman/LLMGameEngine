#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using Engine.Gameplay.Scene;

public sealed partial class CaptureImage
{
    private record ImageRegion(int X, int Y, int Width, int Height);

    private record RegionChoice(string Reason, ImageRegion Region);
    private record ColorStats(double P05, double P50, double P95, double Saturation, double R, double G, double B);
    private record ColorFlag(string Region, string Metric, string Direction, double Current, double Reference, double Difference);

    public object Review(CaptureImage? previous, CaptureImage? reference, string directory, string? regions,
        int threshold, int gain, CaptureImage? patternFrame)
    {
        bool comparable = previous is not null && previous.Width == Width && previous.Height == Height;
        RegionChoice[] choices = string.IsNullOrEmpty(regions)
            ? SelectRegions(comparable ? previous : null, reference)
            : ParseRegions(regions);
        var flags = new List<ColorFlag>();
        var full = new ImageRegion(0, 0, Width, Height);
        var color = ReviewColor("full", full, reference, flags);
        var crops = choices.Select((choice, index) =>
        {
            string id = "crop-" + (index + 1).ToString(CultureInfo.InvariantCulture);
            return new { id, reason = choice.Reason, color = ReviewColor(id, choice.Region, reference, flags) };
        }).ToArray();

        using var currentBitmap = ToBitmap();
        var detail = ForReview().Write(directory, (patternFrame ?? previous)?.ForReview(), choices.Select(choice =>
            new CaptureReview.Rectangle(choice.Region.X, choice.Region.Y, choice.Region.Width, choice.Region.Height)).ToArray(),
            writeOverview: false);
        SaveContactSheet(currentBitmap, choices, detail.Patterns, Path.Combine(directory, "overview.png"));
        object? difference = null;
        if (previous is not null)
        {
            if (comparable)
                difference = Compare(previous, Path.Combine(directory, "diff.png"), threshold, gain, includeBounds: true);
            else
                difference = new { reason = "extent-mismatch", width = previous.Width, height = previous.Height };
        }
        if (reference is not null)
            SaveReference(currentBitmap, reference, Path.Combine(directory, "reference.png"));

        return new
        {
            width = Width, height = Height, color, crops, flags,
            difference, patterns = detail.Patterns,
            files = new
            {
                overview = "overview.png", difference = comparable ? "diff.png" : null,
                reference = reference is null ? null : "reference.png", summary = "review.json", crops = detail.Crops
            }
        };
    }

    private RegionChoice[] ParseRegions(string text)
    {
        string[] values = text.Split(';');
        if (values.Length > 16)
            throw new ArgumentException("CAPTURE_REVIEW_REGIONS: supply up to 16 rectangles as x,y,w,h.");
        var selected = new List<RegionChoice>();
        foreach (string value in values)
        {
            string[] fields = value.Split(',');
            var coordinates = new int[4];
            if (fields.Length != coordinates.Length)
                throw new ArgumentException("CAPTURE_REVIEW_REGIONS: supply each rectangle as x,y,w,h.");
            for (int i = 0; i < coordinates.Length; i++)
                if (!int.TryParse(fields[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out coordinates[i]))
                    throw new ArgumentException("CAPTURE_REVIEW_REGIONS: use nonnegative integer coordinates and sizes.");
            int x = coordinates[0], y = coordinates[1], w = coordinates[2], h = coordinates[3];
            if (w == 0 || h == 0 || w > Width - x || h > Height - y)
                throw new ArgumentException("CAPTURE_REVIEW_REGIONS: each rectangle must lie inside the image.");
            selected.Add(new("requested", new(x, y, w, h)));
        }
        return selected.ToArray();
    }

    private RegionChoice[] SelectRegions(CaptureImage? previous, CaptureImage? reference)
    {
        int columns = Math.Min(Width, 3), rows = Math.Min(Height, 3);
        var tiles = new List<ImageRegion>();
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < columns; col++)
        {
            int x = col * Width / columns, y = row * Height / rows;
            tiles.Add(new(x, y, (col + 1) * Width / columns - x, (row + 1) * Height / rows - y));
        }
        int center = rows / 2 * columns + columns / 2;
        var selected = new List<RegionChoice> { new("center", tiles[center]) };
        tiles.RemoveAt(center);

        void AddBest(string reason, Func<ImageRegion, double> score)
        {
            // LINQ's stable sort breaks ties in reading order.
            if (tiles.Count == 0) return;
            ImageRegion best = tiles.OrderByDescending(score).First();
            selected.Add(new(reason, best));
            tiles.Remove(best);
        }

        AddBest("detail", region => RegionActivity(region, null));
        if (previous is not null)
            AddBest("previous-difference", region => RegionActivity(region, previous));
        if (reference is not null)
            AddBest("reference-saturation", region => Math.Abs(
                MeasureColor(region).Saturation - reference.MeasureColor(MapRegion(region, reference)).Saturation));
        return selected.ToArray();
    }

    private double RegionActivity(ImageRegion region, CaptureImage? previous)
    {
        long total = 0;
        int comparisons = 0;
        // Sample every fourth pixel per axis. Adjacent comparisons remain one pixel apart.
        for (int y = region.Y; y < region.Y + region.Height; y += 4)
        for (int x = region.X; x < region.X + region.Width; x += 4)
        {
            int index = (y * Width + x) * 3;
            if (previous is not null)
            {
                total += PixelDistance(rgb, index, previous.rgb, index);
                comparisons++;
                continue;
            }
            if (x + 1 < region.X + region.Width)
            {
                total += PixelDistance(rgb, index, rgb, index + 3);
                comparisons++;
            }
            if (y + 1 < region.Y + region.Height)
            {
                total += PixelDistance(rgb, index, rgb, index + Width * 3);
                comparisons++;
            }
        }
        return comparisons == 0 ? 0 : (double)total / comparisons;
    }

    private static int PixelDistance(byte[] a, int i, byte[] b, int j) =>
        Math.Abs(a[i] - b[j]) + Math.Abs(a[i + 1] - b[j + 1]) + Math.Abs(a[i + 2] - b[j + 2]);

    // Compare native pixels before any reduction. A one-level change can disappear in a sheet tile.
    public long AbsoluteDifference(CaptureImage previous, out int changedPixels)
    {
        if (Width != previous.Width || Height != previous.Height)
            throw new ArgumentException("CAPTURE_IMAGE_EXTENT_MISMATCH: compare captures of the same size.");
        long total = 0;
        changedPixels = 0;
        for (int row = 0; row < rgb.Length; row += Width * 3)
        {
            if (rgb.AsSpan(row, Width * 3).SequenceEqual(previous.rgb.AsSpan(row, Width * 3))) continue;
            for (int i = row; i < row + Width * 3; i += 3)
            {
                int delta = PixelDistance(rgb, i, previous.rgb, i);
                total += delta;
                if (delta != 0) changedPixels++;
            }
        }
        return total;
    }

    public object SaveChangePair(CaptureImage previous, string path)
    {
        if (Width != previous.Width || Height != previous.Height)
            throw new ArgumentException("CAPTURE_IMAGE_EXTENT_MISMATCH: compare captures of the same size.");
        int width = Math.Min(384, Width), height = Math.Min(384, Height);
        // Slide a window by one pixel in both directions with just one row of column sums.
        var columns = new int[Width];
        int best = -1, left = 0, top = 0;
        for (int y = 0; y < Height; y++)
        {
            int sum = 0;
            for (int x = 0; x < Width; x++)
            {
                int i = (y * Width + x) * 3;
                columns[x] += PixelDistance(rgb, i, previous.rgb, i);
                if (y >= height)
                {
                    int old = i - height * Width * 3;
                    columns[x] -= PixelDistance(rgb, old, previous.rgb, old);
                }
                sum += columns[x];
                if (x >= width) sum -= columns[x - width];
                if (y + 1 < height || x + 1 < width || sum <= best) continue;
                best = sum;
                left = x + 1 - width;
                top = y + 1 - height;
            }
        }
        // A small edit may fit many equally good windows. Keep every changed pixel of
        // the winning window, but center the edit instead of leaving it in a corner.
        int minX = left + width, maxX = left, minY = top + height, maxY = top;
        for (int y = top; y < top + height; y++)
        for (int x = left; x < left + width; x++)
        {
            int i = (y * Width + x) * 3;
            if (PixelDistance(rgb, i, previous.rgb, i) == 0) continue;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        left = Math.Clamp((minX + maxX + 1 - width) / 2, 0, Width - width);
        top = Math.Clamp((minY + maxY + 1 - height) / 2, 0, Height - height);
        int stride = width * 3;
        var pair = new byte[stride * 2 * height];
        for (int row = 0; row < height; row++)
        {
            int offset = ((top + row) * Width + left) * 3;
            Buffer.BlockCopy(previous.rgb, offset, pair, row * stride * 2, stride);
            Buffer.BlockCopy(rgb, offset, pair, (row * 2 + 1) * stride, stride);
        }
        new CaptureImage(width * 2, height, pair).Save(path);
        return new { path, x = left, y = top, width, height };
    }

    private ImageRegion MapRegion(ImageRegion region, CaptureImage reference)
    {
        int left = (int)((long)region.X * reference.Width / Width);
        int top = (int)((long)region.Y * reference.Height / Height);
        int right = (int)(((long)(region.X + region.Width) * reference.Width + Width - 1) / Width);
        int bottom = (int)(((long)(region.Y + region.Height) * reference.Height + Height - 1) / Height);
        return new(left, top, right - left, bottom - top);
    }

    private object ReviewColor(string id, ImageRegion rectangle, CaptureImage? reference, List<ColorFlag> flags)
    {
        ColorStats current = MeasureColor(rectangle);
        if (reference is null)
            return new { rectangle, current, referenceRectangle = (ImageRegion?)null,
                reference = (ColorStats?)null, difference = (ColorStats?)null };

        ImageRegion referenceRectangle = MapRegion(rectangle, reference);
        ColorStats baseline = reference.MeasureColor(referenceRectangle);
        ColorStats difference = new(current.P05 - baseline.P05, current.P50 - baseline.P50,
            current.P95 - baseline.P95, current.Saturation - baseline.Saturation,
            current.R - baseline.R, current.G - baseline.G, current.B - baseline.B);

        void Flag(string metric, double a, double b) =>
            flags.Add(new(id, metric, a > b ? "higher" : "lower", a, b, a - b));
        void Check(string metric, double a, double b, double limit)
        {
            if (Math.Abs(a - b) >= limit) Flag(metric, a, b);
        }

        double larger = Math.Max(current.Saturation, baseline.Saturation);
        double smaller = Math.Min(current.Saturation, baseline.Saturation);
        if (larger - smaller >= 0.08 && larger > 1.5 * smaller)
            Flag("saturation", current.Saturation, baseline.Saturation);
        Check("lumaP05", current.P05, baseline.P05, 24);
        Check("lumaP50", current.P50, baseline.P50, 24);
        Check("lumaP95", current.P95, baseline.P95, 24);
        Check("meanR", current.R, baseline.R, 25);
        Check("meanG", current.G, baseline.G, 25);
        Check("meanB", current.B, baseline.B, 25);
        return new { rectangle, current, referenceRectangle, reference = baseline, difference };
    }

    private ColorStats MeasureColor(ImageRegion region)
    {
        var luminance = new int[256];
        long sumR = 0, sumG = 0, sumB = 0;
        double saturation = 0;
        for (int y = region.Y; y < region.Y + region.Height; y++)
        {
            int offset = (y * Width + region.X) * 3;
            for (int x = 0; x < region.Width; x++, offset += 3)
            {
                int r = rgb[offset], g = rgb[offset + 1], b = rgb[offset + 2];
                sumR += r;
                sumG += g;
                sumB += b;
                luminance[(2126 * r + 7152 * g + 722 * b + 5000) / 10000]++;
                int max = Math.Max(r, Math.Max(g, b));
                if (max != 0) saturation += (max - Math.Min(r, Math.Min(g, b))) / (double)max;
            }
        }
        int pixels = region.Width * region.Height;
        int Percentile(int percentile)
        {
            int target = (int)((pixels * (long)percentile + 99) / 100);
            int count = 0;
            for (int i = 0; i < luminance.Length; i++)
            {
                count += luminance[i];
                if (count >= target) return i;
            }
            return 255;
        }

        return new(Percentile(5), Percentile(50), Percentile(95), saturation / pixels,
            (double)sumR / pixels, (double)sumG / pixels, (double)sumB / pixels);
    }

    private Bitmap ToBitmap()
    {
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        try { CopyRows(bitmap, rgb, write: true); }
        catch { bitmap.Dispose(); throw; }
        return bitmap;
    }

    private static Rectangle Fit(int width, int height, Rectangle panel)
    {
        double scale = Math.Min((double)panel.Width / width, (double)panel.Height / height);
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        return new(panel.X + (panel.Width - w) / 2, panel.Y + (panel.Height - h) / 2, w, h);
    }

    private void SaveContactSheet(Bitmap source, RegionChoice[] choices, CaptureReview.Pattern[] patterns, string path)
    {
        const int gap = 12, caption = 24, maxOverviewWidth = 900;
        int previewWidth = Math.Min(Width, maxOverviewWidth);
        int previewHeight = Math.Max(1, (int)Math.Round((double)Height * previewWidth / Width));
        int cropWidth = choices.Max(choice => choice.Region.Width);
        int columns = Math.Min(2, choices.Length);
        int width = Math.Max(previewWidth, columns * cropWidth + (columns - 1) * gap) + 2 * gap;
        int height = gap + caption + previewHeight + gap;
        for (int i = 0; i < choices.Length; i += columns)
            height += choices.Skip(i).Take(columns).Max(choice => choice.Region.Height) + caption + gap;
        CheckReviewCanvas(width, height);

        using var canvas = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(canvas);
        using var font = new Font(FontFamily.GenericSansSerif, 13, GraphicsUnit.Pixel);
        graphics.Clear(Color.FromArgb(26, 29, 33));
        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawString($"Current  ·  {Width} × {Height}", font, Brushes.White, gap, gap);
        var preview = new Rectangle(gap, gap + caption, previewWidth, previewHeight);
        graphics.DrawImage(source, preview);
        double scaleX = (double)previewWidth / Width, scaleY = (double)previewHeight / Height;
        using var pen = new Pen(Color.Gold, 1);
        for (int i = 0; i < choices.Length; i++)
        {
            ImageRegion region = choices[i].Region;
            float x = preview.X + (float)(region.X * scaleX), y = preview.Y + (float)(region.Y * scaleY);
            graphics.DrawRectangle(pen, x, y, Math.Max(0, (float)(region.Width * scaleX) - 1), Math.Max(0, (float)(region.Height * scaleY) - 1));
            graphics.DrawString((i + 1).ToString(CultureInfo.InvariantCulture), font, Brushes.Black, x + 2, y + 2);
            graphics.DrawString((i + 1).ToString(CultureInfo.InvariantCulture), font, Brushes.Gold, x + 1, y + 1);
        }
        using var patternPen = new Pen(Color.OrangeRed, 1);
        foreach (var pattern in patterns)
        {
            if (!pattern.Flagged) continue;
            var patch = pattern.Patch;
            graphics.DrawRectangle(patternPen, preview.X + (float)(patch.X * scaleX), preview.Y + (float)(patch.Y * scaleY),
                (float)(patch.Width * scaleX), (float)(patch.Height * scaleY));
        }

        int rowY = preview.Bottom + gap;
        for (int i = 0; i < choices.Length; i += columns)
        {
            int rowHeight = 0;
            for (int col = 0; col < columns && i + col < choices.Length; col++)
            {
                RegionChoice choice = choices[i + col];
                ImageRegion region = choice.Region;
                int x = gap + col * (cropWidth + gap);
                graphics.DrawString($"{i + col + 1}  {choice.Reason}  ({region.X},{region.Y})  {region.Width} × {region.Height}",
                    font, Brushes.White, x, rowY);
                using var crop = source.Clone(new Rectangle(region.X, region.Y, region.Width, region.Height), PixelFormat.Format24bppRgb);
                graphics.DrawImageUnscaled(crop, x, rowY + caption);
                rowHeight = Math.Max(rowHeight, region.Height);
            }
            rowY += caption + rowHeight + gap;
        }

        canvas.Save(path, ImageFormat.Png);
    }

    private void SaveReference(Bitmap source, CaptureImage reference, string path)
    {
        const int gap = 8, caption = 24;
        int panelWidth = Width, panelHeight = Height;
        // Keep both panels at equal scale. Constrain oversized captures to the image budget.
        while ((2L * panelWidth + gap) * (panelHeight + caption) > MaxPixels || 2 * panelWidth + gap > 32767 || panelHeight + caption > 32767)
        {
            panelWidth = Math.Max(1, panelWidth / 2);
            panelHeight = Math.Max(1, panelHeight / 2);
        }
        using var canvas = new Bitmap(2 * panelWidth + gap, panelHeight + caption, PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(canvas);
        using var font = new Font(FontFamily.GenericSansSerif, 13, GraphicsUnit.Pixel);
        using var other = reference.ToBitmap();
        graphics.Clear(Color.FromArgb(26, 29, 33));
        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawString("Current", font, Brushes.White, 2, 3);
        graphics.DrawString("Reference", font, Brushes.White, panelWidth + gap + 2, 3);
        graphics.DrawImage(source, Fit(Width, Height, new(0, caption, panelWidth, panelHeight)));
        graphics.DrawImage(other, Fit(reference.Width, reference.Height, new(panelWidth + gap, caption, panelWidth, panelHeight)));
        canvas.Save(path, ImageFormat.Png);
    }

    private static void CheckReviewCanvas(int width, int height)
    {
        if (width > 32767 || height > 32767 || (long)width * height > MaxPixels)
            throw new ArgumentException("CAPTURE_REVIEW_SHEET: choose fewer or smaller rectangles to fit the original-size crops.");
    }
}
