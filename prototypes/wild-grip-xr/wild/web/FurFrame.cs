using System.Numerics;

namespace Engine.Rendering;

// One moving frame per hide triangle, four immutable texels per guard hair.
// Only sampled visibility queries and CPU mesh operations need the expanded
// vertices. The regular XR path submits Poses and Guides directly.
internal sealed class FurFrame(Vector4[] poses, Vector4[] guides, int density, uint[] indices)
{
    internal readonly Vector4[] Poses = poses, Guides = guides;
    internal readonly int Density = density;
    internal readonly uint[] Indices = indices;
    internal int Count => Guides.Length / 4 * 3;
    private ForwardVertex[]? expanded;
    internal ForwardVertex[] Expanded
    {
        get
        {
            if (expanded != null) return expanded;
            var vertices = new ForwardVertex[Count];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = Sample(i);
            return expanded = vertices;
        }
    }

    // Densities 5/7/9 use uncompressed clearance. In the 14-hair mode the
    // final ten values share five exact 24-bit integer floats (two UNORM12).
    internal static void SetClearance(Span<Vector4> pose, int count, int index, float length)
    {
        var values = System.Runtime.InteropServices.MemoryMarshal.Cast<Vector4, float>(pose)[23..];
        if (count <= 9 || index < 4) { values[index] = length; return; }
        ref float pair = ref values[4 + (index - 4) / 2];
        int shift = (index & 1) * 12;
        pair = ((int)pair & ~(4095 << shift)) | ((int)MathF.Round(length * 4095) << shift);
    }

    private static Vector3 Xyz(Vector4 v) => new(v.X, v.Y, v.Z);
    internal ForwardVertex Sample(int index)
    {
        int strand = index / 3, slot = strand % Density;
        var frame = Poses.AsSpan(strand / Density * 8, 8);
        var guide = Guides.AsSpan(strand * 4, 4);
        var g = guide[0]; var d = Xyz(guide[1]); var w = Xyz(guide[2]);
        var along = Xyz(frame[3]); var normal = Xyz(frame[4]); var across = Vector3.Cross(normal, along);
        float length = guide[1].W != 0 ? frame[0].W : frame[1].W, tone = g.Z, deer = frame[4].W;
        float burnt = MathF.Abs(frame[3].W);
        if (frame[3].W < -.02f)
        {
            float curl = g.W * 3.1f + g.Y - .5f;
            length *= 1 - burnt * (.63f + .24f * g.X);
            d.Y += d.X * curl * burnt; d.Z += .0024f * burnt * g.X;
            float soot = Math.Min(1, (1.05f + .28f * g.Y) * burnt);
            tone = deer > 0 ? tone + 2 * MathF.Round(16 * soot) : -2 - soot;
        }
        else if (burnt > .02f) { length *= 1 - .78f * burnt * (.7f + .3f * tone); tone = -Math.Min(1, burnt * 1.3f); }
        length *= frame[2].W;
        var root = Xyz(frame[0]) + Xyz(frame[1]) * g.X + Xyz(frame[2]) * g.Y;
        var wide = along * w.X + across * w.Y + normal * w.Z;
        bool tip = index % 3 == 1;
        var p = tip ? root + (along * d.X + across * d.Y + normal * d.Z) * length :
            index % 3 == 0 ? root - wide : root + wide;
        var values = System.Runtime.InteropServices.MemoryMarshal.Cast<Vector4, float>(frame)[23..];
        float left = Density <= 9 || slot < 4 ? values[slot] :
            (((int)values[4 + (slot - 4) / 2] >> (12 * (slot & 1))) & 4095) / 4095f;
        if (left < 1) p = Vector3.Lerp((root - wide + (root + wide)) * .5f, p, left);
        return new(p, Xyz(frame[5]) + across * g.W, new(tip ? 11 : 10, tone >= 0 ? tone + deer : tone));
    }
}
