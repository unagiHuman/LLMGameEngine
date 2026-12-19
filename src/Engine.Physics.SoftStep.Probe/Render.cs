using System.IO.Compression;
using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>
/// Small CPU rasteriser for checking the result by eye without a GPU: perspective
/// camera, z-buffer, flat Lambert shading, a floor grid. Writes an 8-bit RGB PNG.
/// </summary>
internal static class Render
{
    private const int W = 1280, H = 720;

    internal static void Boxes(string path, ReadOnlySpan<SoftVector3> pos, ReadOnlySpan<SoftQuaternion> rot, float half, float floorY, bool wide, bool extraWide = false)
    {
        var halves = new SoftVector3[pos.Length];
        Array.Fill(halves, new SoftVector3(half, half, half));
        Boxes(path, pos, rot, halves, floorY, wide, extraWide);
    }

    /// <summary>Boxes with their own half extents (S3: the E2 ramp).</summary>
    internal static void Boxes(string path, ReadOnlySpan<SoftVector3> pos, ReadOnlySpan<SoftQuaternion> rot, ReadOnlySpan<SoftVector3> halves, float floorY, bool wide, bool extraWide = false)
    {
        var color = new byte[W * H * 3];
        var depth = new float[W * H];
        Array.Fill(depth, float.MaxValue);
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                color[o] = 150; color[o + 1] = 175; color[o + 2] = 205;
            }
        // Camera looking at the pile from above and in front.
        var target = new V(0, floorY + (wide ? 0.0 : 0.6), wide ? 0.0 : 0.0);
        var eye = extraWide ? new V(0, floorY + 30, 40) : wide ? new V(0, floorY + 19, 23) : new V(0, floorY + 9, 12);
        var fwd = (target - eye).N();
        var right = V.Cross(fwd, new V(0, 1, 0)).N();
        var up = V.Cross(right, fwd);
        double focal = 0.5 * H / Math.Tan(35.0 * Math.PI / 180.0);

        bool Project(V p, out double sx, out double sy, out double z)
        {
            var d = p - eye;
            z = V.Dot(d, fwd);
            sx = W * 0.5 + focal * V.Dot(d, right) / z;
            sy = H * 0.5 - focal * V.Dot(d, up) / z;
            return z > 0.05;
        }

        var light = new V(0.35, 0.85, 0.4).N();
        void Tri(V a, V b, V c, V n, (double R, double G, double B) baseColor)
        {
            if (!Project(a, out var ax, out var ay, out var az) || !Project(b, out var bx, out var by, out var bz) || !Project(c, out var cx, out var cy, out var cz)) return;
            double area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (Math.Abs(area) < 1e-9) return;
            double shade = 0.35 + 0.65 * Math.Max(0, V.Dot(n, light));
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), maxX = Math.Min(W - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)))), maxY = Math.Min(H - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    double w0 = ((bx - px) * (cy - py) - (by - py) * (cx - px)) / area;
                    double w1 = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) / area;
                    double w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    double z = 1 / (w0 / az + w1 / bz + w2 / cz);
                    int i = y * W + x;
                    if (z >= depth[i]) continue;
                    depth[i] = (float)z;
                    color[i * 3] = (byte)Math.Clamp(baseColor.R * shade, 0, 255);
                    color[i * 3 + 1] = (byte)Math.Clamp(baseColor.G * shade, 0, 255);
                    color[i * 3 + 2] = (byte)Math.Clamp(baseColor.B * shade, 0, 255);
                }
        }

        // Floor: checker tiles of 1 m.
        int extent = extraWide ? 30 : wide ? 20 : 10;
        for (int gx = -extent; gx < extent; gx++)
            for (int gz = -extent; gz < extent; gz++)
            {
                var c = ((gx + gz) & 1) == 0 ? (R: 120.0, G: 120.0, B: 112.0) : (R: 100.0, G: 100.0, B: 94.0);
                var p00 = new V(gx, floorY, gz); var p10 = new V(gx + 1, floorY, gz); var p11 = new V(gx + 1, floorY, gz + 1); var p01 = new V(gx, floorY, gz + 1);
                Tri(p00, p11, p10, new V(0, 1, 0), c);
                Tri(p00, p01, p11, new V(0, 1, 0), c);
            }

        for (int b = 0; b < pos.Length; b++)
        {
            var r = SoftMatrix3.FromRotation(rot[b]);
            var center = new V(pos[b].X, pos[b].Y, pos[b].Z);
            var axes = new[] { new V(r.M00, r.M10, r.M20), new V(r.M01, r.M11, r.M21), new V(r.M02, r.M12, r.M22) };
            double hue = (b * 0.61803398875) % 1.0;
            var col = (R: 160 + 80 * Math.Sin(6.283 * hue), G: 140 + 70 * Math.Sin(6.283 * (hue + 0.33)), B: 140 + 70 * Math.Sin(6.283 * (hue + 0.66)));
            var h = new[] { (double)halves[b].X, halves[b].Y, halves[b].Z };
            for (int axis = 0; axis < 3; axis++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var n = axes[axis] * sign;
                    var u = axes[(axis + 1) % 3] * h[(axis + 1) % 3];
                    var v = axes[(axis + 2) % 3] * h[(axis + 2) % 3];
                    var fc = center + n * h[axis];
                    var p0 = fc - u - v; var p1 = fc + u - v; var p2 = fc + u + v; var p3 = fc - u + v;
                    Tri(p0, p1, p2, n, col);
                    Tri(p0, p2, p3, n, col);
                }
        }
        WritePng(path, color);
    }

    private readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public static double Dot(V a, V b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V Cross(V a, V b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public V N() { double l = Math.Sqrt(Dot(this, this)); return new(X / l, Y / l, Z / l); }
    }

    private static void WritePng(string path, byte[] rgb)
    {
        using var file = File.Create(path);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var ihdr = new byte[13];
        BigEndian(ihdr, 0, W); BigEndian(ihdr, 4, H);
        ihdr[8] = 8; ihdr[9] = 2;
        Chunk(file, "IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < H; y++)
            {
                z.WriteByte(0);
                z.Write(rgb, y * W * 3, W * 3);
            }
        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void BigEndian(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BigEndian(len, 0, data.Length);
        s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        data.CopyTo(td, 4);
        s.Write(td);
        uint crc = 0xFFFFFFFF;
        foreach (byte x in td)
        {
            crc ^= x;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        crc ^= 0xFFFFFFFF;
        var c = new byte[4]; BigEndian(c, 0, (int)crc);
        s.Write(c);
    }
}
