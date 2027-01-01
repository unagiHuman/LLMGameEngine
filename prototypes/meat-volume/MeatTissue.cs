using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>What each grain is made of: depth below the uncut skin in metres (x), closeness to the outer membrane (y), and how unevenly it lies. Fixed for a lump's whole life.</summary>
public sealed partial class MeatTissue
{
    private static readonly Dictionary<(int, int, int, bool, bool), MeatTissue> made = [];
    private MeatVolume volume; private readonly Small[]?[] pages; /* Kept as whole numbers in 10 bytes: a hundredth of a millimetre of depth, a ten-thousandth of shift. */ internal readonly record struct Small(short A, short B, short X, short Y, short Z) { public Vector2 Value => new Vector2(A, B) * new Vector2(.32f / 32767, 1f / 32767); public Vector3 Shift => new Vector3(X, Y, Z) * (.004f / 32767); } internal const int Bits = 5, Many = 1 << Bits;

    /// <summary>The pattern depends only on the lattice, so equal lattices share it.</summary>
    public static MeatTissue For(MeatVolume v) { var t = Made(v); t.volume = v; return t; } // not the first one: that would keep a second whole deer
    private static MeatTissue Made(MeatVolume v) => made.TryGetValue((v.Nx, v.Ny, v.Nz, v.Kind is not null, v.Ribs), out var t) ? t : made[(v.Nx, v.Ny, v.Nz, v.Kind is not null, v.Ribs)] = new(v);

    /// <summary>The volume whose lattice the pattern was made for.</summary>
    internal MeatVolume Volume => volume;
    private MeatTissue(MeatVolume v)
    {
        // Made ahead where there is meat; the rest of the block around it only if it is ever asked for.
        volume = v; pages = new Small[]?[(v.Inside.Length + Many - 1) >> Bits]; var wanted = new bool[pages.Length]; int sy = v.Nx, sz = v.Nx * v.Ny;
        for (int i = 0; i < v.Inside.Length; i++) if (v.Inside[i]) wanted[i >> Bits] = wanted[i + 1 >> Bits] = wanted[i - 1 >> Bits] = wanted[i + sy >> Bits] = wanted[i - sy >> Bits] = wanted[i + sz >> Bits] = wanted[i - sz >> Bits] = true;
#if WEB
        if (v.Kind is not null && MeatFlank.On) MeatAhead.Pages(pages);
        ahead = wanted; // a page has one thread: what the first picture shows is made when asked for, the rest between the pictures
#else
        Parallel.For(0, pages.Length, n => { if (wanted[n]) pages[n] = Page(v, n); });
#endif
    }
#if WEB
    private bool[]? ahead; private int next;
    /// <summary>Makes some more of what a cut may lay bare, for so many milliseconds.</summary>
    internal static void Ahead(double most)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var t in made.Values) while (t.ahead is { } wanted)
        {
            for (int many = 0; many < 16; many++)
            {
                while (t.next < wanted.Length && (!wanted[t.next] || t.pages[t.next] is not null)) t.next++;
                if (t.next == wanted.Length) { t.ahead = null; break; }
                t.pages[t.next] = Page(t.volume, t.next);
            }
            if (System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds >= most) return;
        }
    }
#endif
    private static Small[] Page(MeatVolume v, int n)
    {
        var page = new Small[Many]; static short Put(float v, float most) => (short)MathF.Round(Math.Clamp(v / most, -1, 1) * 32767); int from = n << Bits; for (int k = 0; k < Many && from + k < v.Places; k++)
        {
            int i = from + k, x = i % v.Nx, y = i / v.Nx % v.Ny, z = i / (v.Nx * v.Ny);
            Vector3 p = v.Position(x, y, z).ToVector3(), m = p * new Vector3(14, 22, 22) + new Vector3(21);
            // Bundles of fibres run along x: long that way, a few millimetres across.
            Vector3 wide = p * new Vector3(26, 62, 62), small = p * new Vector3(48, 170, 170);
            static float Wave(Vector3 at, float seed) => 2 * Noise(at + new Vector3(seed, seed * 1.7f, seed * 2.3f)) - 1;
            Vector2 value = new((float)-(v.Kind is null ? MeatShapes.Haunch(v.Position(x, y, z)) : v.Ribs && MeatRib.Outer(v.Position(x, y, z)) is < .004 and var rack ? rack : MeatLeg.Outer(v.Position(x, y, z))),
                    .55f * Noise(m) + .3f * Noise(m * 2.1f + new Vector3(7.3f)) + .15f * Noise(m * 4.3f + new Vector3(3.1f))); Vector3 shift = new(.0011f * Wave(wide, 31) + .0009f * Wave(small, 47), .0015f * Wave(wide, 59) + .0007f * Wave(small, 71), .0015f * Wave(wide, 83) + .0007f * Wave(small, 97)); page[k] = new(Put(value.X, .32f), Put(value.Y, 1), Put(shift.X, .004f), Put(shift.Y, .004f), Put(shift.Z, .004f));
        }
        return page;
    }
    private ref readonly Small Of(int i) => ref (pages[i >> Bits] ??= Page(volume, i >> Bits))[i & Many - 1];
    /// <summary>For checks: what every grain in the meat is made of.</summary>
    internal string Fingerprint() { using var all = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i]) all.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(in Of(i), 1))); return Convert.ToHexString(all.GetHashAndReset())[..16]; }
    internal double Made3 => pages.Count(p => p is not null) / (double)pages.Length;

    /// <summary>
    /// Moves a point by a field that depends only on its place. Both faces of a cut and the skin at its rim move alike,
    /// so no gap opens, while the rim of every slice waves and the bundles stand out. The meat itself is not changed.
    /// </summary>
    public SurfaceVertex Uneven(in SurfaceVertex c)
    {
        var o = volume.Origin; float h = (float)volume.H; var g = (c.Position - new Vector3((float)o.X, (float)o.Y, (float)o.Z)) / h;
        int x = Math.Clamp((int)g.X, 0, volume.Nx - 2), y = Math.Clamp((int)g.Y, 0, volume.Ny - 2), z = Math.Clamp((int)g.Z, 0, volume.Nz - 2);
        var f = g - new Vector3(x, y, z); int i = volume.Index(x, y, z), sy = volume.Nx, sz = volume.Nx * volume.Ny;
        Vector3 x00 = Of(i + 1).Shift - Of(i).Shift, x10 = Of(i + sy + 1).Shift - Of(i + sy).Shift, x01 = Of(i + sz + 1).Shift - Of(i + sz).Shift, x11 = Of(i + sz + sy + 1).Shift - Of(i + sz + sy).Shift;
        Vector3 a = Of(i).Shift + x00 * f.X, b = Of(i + sy).Shift + x10 * f.X, d = Of(i + sz).Shift + x01 * f.X, e = Of(i + sz + sy).Shift + x11 * f.X;
        Vector3 low = a + (b - a) * f.Y, high = d + (e - d) * f.Y, alongX = Vector3.Lerp(Vector3.Lerp(x00, x10, f.Y), Vector3.Lerp(x01, x11, f.Y), f.Z), alongY = Vector3.Lerp(b - a, e - d, f.Z), n = c.Normal;
        var slope = new Vector3(Vector3.Dot(alongX, n), Vector3.Dot(alongY, n), Vector3.Dot(high - low, n)) / h;
        return c with { Position = c.Position + low + (high - low) * f.Z, Normal = Vector3.Normalize(n - slope) };
    }

    public Vector2 At(Vector3 p)
    {
        var o = volume.Origin; float h = (float)volume.H, gx = (p.X - (float)o.X) / h, gy = (p.Y - (float)o.Y) / h, gz = (p.Z - (float)o.Z) / h;
        int x = Math.Clamp((int)gx, 0, volume.Nx - 2), y = Math.Clamp((int)gy, 0, volume.Ny - 2), z = Math.Clamp((int)gz, 0, volume.Nz - 2);
        float fx = gx - x, fy = gy - y, fz = gz - z; int i = volume.Index(x, y, z), sy = volume.Nx, sz = volume.Nx * volume.Ny;
        Vector2 Row(int k) => Of(k).Value + (Of(k + 1).Value - Of(k).Value) * fx;
        Vector2 a = Row(i), b = Row(i + sy), c = Row(i + sz), d = Row(i + sz + sy); a += (b - a) * fy; c += (d - c) * fy; return a + (c - a) * fz;
    }

    private static float Noise(Vector3 p)
    {
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z); float fx = Ease(p.X - x), fy = Ease(p.Y - y), fz = Ease(p.Z - z);
        float a = Mix(Mix(Hash(x, y, z), Hash(x + 1, y, z), fx), Mix(Hash(x, y + 1, z), Hash(x + 1, y + 1, z), fx), fy);
        float b = Mix(Mix(Hash(x, y, z + 1), Hash(x + 1, y, z + 1), fx), Mix(Hash(x, y + 1, z + 1), Hash(x + 1, y + 1, z + 1), fx), fy);
        return Mix(a, b, fz);
        static float Ease(float t) => t * t * t * (t * (t * 6 - 15) + 10);
        static float Mix(float a, float b, float t) => a + (b - a) * t;
        static float Hash(int x, int y, int z) { uint h = unchecked((uint)(x * 374761393 + y * 668265263 + z * 1274126177)); h = unchecked((h ^ h >> 13) * 1274126177u); h = unchecked((h ^ h >> 15) * 2246822519u); return ((h ^ h >> 16) & 0xffffff) / 16777215f; }
    }
}
