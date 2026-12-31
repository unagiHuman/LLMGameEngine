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
    /// <summary>The ribs it is made of; none for the bones of the leg. One of its cells, and whether that sleeps.</summary>
    public int[] Ribs = []; /* of the side of the deer: which regions of bone, if ribs can come off it */ public HashSet<int>? Of; public int Side; /* -1 the leg alone, -2 the trunk alone, 0 all there is */ public int Cell; public bool Idle; public (Vector3 Centre, Quaternion Turn) From;
    /// <summary>How far an uncut place lies from this bone.</summary>
    public double To(P3 p) { if (Of is not null) return MeatFlank.ToSome(p, Of); if (Side != 0) return MeatFlank.ToSide(p, Side == -1); if (Ribs.Length == 0) return MeatLeg.ToBone(p); double d = 1; foreach (int n in Ribs) d = Math.Min(d, MeatRib.ToRib(n, p)); return d; }
    /// <summary>About how it lies, to begin looking from.</summary>
    public void Begin(Quaternion about) => turn = about;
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
    internal void Carry(Quaternion by, Vector3 from, Vector3 to)
    {
        centre = to + Vector3.Transform(centre - from, by);
        turn = Quaternion.Normalize(by * turn);
        Held = null;
    }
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
    private (Vector3 Centre, Quaternion Turn)? lies;
    /// <summary>What lies still stays where it lies: slow creep along the ground is taken back, sinking and tilting are not. A real push breaks it loose.</summary>
    public void Stay(bool may, float most)
    {
        if (!may || lies is not { } a) { lies = may ? (centre, turn) : null; return; } var off = centre - a.Centre; off.Y = 0; var d = turn * Quaternion.Conjugate(a.Turn); float yaw = 2 * MathF.Atan2(d.Y, d.W); if (yaw > MathF.PI) yaw -= MathF.Tau; else if (yaw < -MathF.PI) yaw += MathF.Tau;
        if (off.Length() > most || MathF.Abs(yaw) > most * 20) { lies = null; return; } centre -= off; turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw) * turn);
    }
    public void Write(Vector3[] x) { for (int k = 0; k < node.Length; k++) x[node[k]] = ToWorld(rest[k]); }
    /// <summary>As <see cref="Write"/>, but what changed since the given placing gives no speed.</summary>
    public void WriteCalmly(Vector3[] x, Vector3[] before, (Vector3 Centre, Quaternion Turn) from)
    {
        for (int k = 0; k < node.Length; k++) { var r = rest[k] - middle; var now = centre + Vector3.Transform(r, turn); x[node[k]] = now; before[node[k]] += now - from.Centre - Vector3.Transform(r, from.Turn); }
    }
}
