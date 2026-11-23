using System.Numerics;
using System.Text;

static class StudioHdr
{
    public const int Width = 512, Height = 256;

    public static void Write(string path, bool changed = false)
    {
        using var file = File.Create(path);
        file.Write(Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {Height} +X {Width}\n"));
        var row = new byte[4 * Width];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                float u = (x + .5f) / Width, v = (y + .5f) / Height;
                var color = new Vector3(.035f, .04f, .055f) * (.6f + .4f * (1 - v));
                if (u is > .64f and < .74f && v is > .24f and < .54f)
                    color = changed ? new(2, 8, 2) : new(8, 5, 2.5f);
                if (u is > .15f and < .30f && v is > .37f and < .49f)
                    color = new(2, 4.5f, 8);
                if (u is > .27f and < .37f && v is > .58f and < .73f)
                    color = new(1.4f, 1.8f, 2.2f);
                if (MathF.Abs(u - .76f) < .004f && MathF.Abs(v - .30f) < .006f)
                    color += new Vector3(150, 120, 90);
                int exponent = MathF.ILogB(MathF.Max(color.X, MathF.Max(color.Y, color.Z))) + 1;
                float scale = MathF.ScaleB(256f, -exponent);
                row[x] = (byte)(color.X * scale);
                row[Width + x] = (byte)(color.Y * scale);
                row[2 * Width + x] = (byte)(color.Z * scale);
                row[3 * Width + x] = (byte)(exponent + 128);
            }
            file.Write([2, 2, Width >> 8, Width & 255]);
            for (int channel = 0; channel < 4; channel++)
            for (int x = 0; x < Width; x += 128)
            {
                file.WriteByte(128);
                file.Write(row.AsSpan(channel * Width + x, 128));
            }
        }
    }
}
