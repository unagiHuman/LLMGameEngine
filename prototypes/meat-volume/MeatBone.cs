using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// The bone inside the meat. Every cell that holds some of it moves as one stiff body, so meat hangs on bone and not on jelly.
/// The body keeps the momentum the cells gave it. It can also be held still by the other hand, or led by both.
/// </summary>
internal sealed class MeatBone
{
    private int[] node = []; private Vector3[] rest = []; private float[] mass = []; private float all; private Vector3 middle; private Matrix4x4 slack; // the inverse of the turning inertia, in the uncut shape
    private Vector3 centre; private Quaternion turn = Quaternion.Identity; private bool placed;
    public bool Any => node.Length > 0;
    /// <summary>Where the bone is held, if a hand holds it.</summary>
    public (Vector3 Centre, Quaternion Turn)? Held; public (Vector3 Centre, Quaternion Turn) Pose => (centre, turn);

    public void Set(IReadOnlyDictionary<int, Vector3> nodes, float[] w)
    {
        node = [.. nodes.Keys.Order()]; rest = [.. node.Select(n => nodes[n])]; mass = [.. node.Select(n => 1 / w[n])]; all = 0; var was = middle; middle = default; if (node.Length == 0) return;
        for (int k = 0; k < node.Length; k++) { all += mass[k]; middle += rest[k] * mass[k]; } middle /= all; if (placed) centre += Vector3.Transform(middle - was, turn); if (Held is { } h) Held = (h.Centre + Vector3.Transform(middle - was, h.Turn), h.Turn);
        float xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0; for (int k = 0; k < node.Length; k++) { var r = rest[k] - middle; float m = mass[k]; xx += m * (r.Y * r.Y + r.Z * r.Z); yy += m * (r.X * r.X + r.Z * r.Z); zz += m * (r.X * r.X + r.Y * r.Y); xy -= m * r.X * r.Y; xz -= m * r.X * r.Z; yz -= m * r.Y * r.Z; }
        Matrix4x4.Invert(new(xx, xy, xz, 0, xy, yy, yz, 0, xz, yz, zz, 0, 0, 0, 0, 1), out slack);
    }

    public Vector3 ToWorld(Vector3 uncut) => centre + Vector3.Transform(uncut - middle, turn);
    public Vector3 ToUncut(Vector3 world) => middle + Vector3.Transform(world - centre, Quaternion.Conjugate(turn));

    /// <summary>Finds the stiff placing nearest to where the cells brought the corners.</summary>
    public void Match(Vector3[] x)
    {
        if (Held is { } h) { (centre, turn) = h; placed = true; return; } centre = default; for (int k = 0; k < node.Length; k++) centre += x[node[k]] * mass[k]; centre /= all;
        for (int round = 0; round < (placed ? 2 : 12); round++)
        {
            var back = Quaternion.Conjugate(turn); Vector3 torque = default; for (int k = 0; k < node.Length; k++) torque += mass[k] * Vector3.Cross(rest[k] - middle, Vector3.Transform(x[node[k]] - centre, back));
            Spin(Vector3.Transform(torque, slack));
        }
        placed = true;
    }
    private void Spin(Vector3 own) { float a = own.Length(); if (a > 1e-9f) turn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(own / a, a)); }
    /// <summary>Moves a point of the bone, the whole bone following as a stiff body of its weight would.</summary>
    public void Push(Vector3 world, Vector3 move)
    {
        if (Held is not null) return; float far = move.Length(); if (far < 1e-9f) return; var back = Quaternion.Conjugate(turn); Vector3 n = move / far, arm = Vector3.Transform(world - centre, back), lever = Vector3.Cross(arm, Vector3.Transform(n, back)), spin = Vector3.Transform(lever, slack);
        float push = far / (1 / all + Vector3.Dot(lever, spin)); centre += n * (push / all); Spin(spin * push);
    }
    public void Write(Vector3[] x) { for (int k = 0; k < node.Length; k++) x[node[k]] = ToWorld(rest[k]); }
    /// <summary>As <see cref="Write"/>, but what changed since the given placing gives no speed.</summary>
    public void WriteCalmly(Vector3[] x, Vector3[] before, (Vector3 Centre, Quaternion Turn) from)
    {
        for (int k = 0; k < node.Length; k++) { var r = rest[k] - middle; var now = centre + Vector3.Transform(r, turn); x[node[k]] = now; before[node[k]] += now - from.Centre - Vector3.Transform(r, from.Turn); }
    }
}
