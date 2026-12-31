using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSkin
{
    private (Vector3 Tip, Vector3 Axis, int Knit, int Grip)? xrBlade;
    private bool[] xrTouched = [];
    private readonly Queue<int> xrFront = new();

    /// <summary>
    /// Pass a physical tip and a handle-to-tip direction, both in game space.
    /// Like Slide, sever attachments from the exposed seam, preserving the cloth.
    /// Returns the number of newly detached points. Never bridges a tracking jump.
    /// </summary>
    internal int XrSlice(Vector3 tip, Vector3 axis, bool down)
    {
        float size = axis.LengthSquared();
        if (!down || !Holding || Stripped || !float.IsFinite(tip.LengthSquared()) ||
            !float.IsFinite(size) || size < 1e-10f)
        {
            xrBlade = null;
            return 0;
        }
        axis /= MathF.Sqrt(size);
        int gripPoint = held[0].Point;
        var last = xrBlade;
        xrBlade = (tip, axis, knitted, gripPoint);
        if (last is not { } from || from.Knit != knitted || from.Grip != gripPoint ||
            Vector3.Dot(axis, from.Axis) < .707f) return 0;
        const float reach = .022f, radius = .005f;
        var base0 = from.Tip - reach * from.Axis;
        var base1 = tip - reach * axis;
        float length = MathF.Max(Vector3.Distance(from.Tip, tip), Vector3.Distance(base0, base1));
        if (length > .055f || length < .0004f) return 0;

        // Bound both ends of the edge. Sample the swept segment more densely
        // than the attachment spacing, without rescanning the mesh per sample.
        var lo = Vector3.Min(Vector3.Min(base0, from.Tip), Vector3.Min(base1, tip)) - new Vector3(radius);
        var hi = Vector3.Max(Vector3.Max(base0, from.Tip), Vector3.Max(base1, tip)) + new Vector3(radius);
        int steps = (int)MathF.Ceiling(length / .003f);
        Span<(Vector3 Tip, Vector3 Back, float Scale)> path = stackalloc (Vector3, Vector3, float)[steps + 1];
        for (int k = 0; k <= steps; k++)
        {
            float t = k / (float)steps;
            var end = Vector3.Lerp(from.Tip, tip, t);
            var back = Vector3.Lerp(base0, base1, t) - end;
            path[k] = (end, back, 1 / back.LengthSquared());
        }
        if (xrTouched.Length < x.Count) xrTouched = new bool[x.Count];
        else Array.Clear(xrTouched);
        int own = sheet[gripPoint];
        for (int n = 0; n < x.Count; n++)
        {
            if (!stuck[n] || !drawn[n] || sheet[n] != own) continue;
            var p = place[n];
            if (p.X < lo.X || p.X > hi.X || p.Y < lo.Y || p.Y > hi.Y || p.Z < lo.Z || p.Z > hi.Z) continue;
            foreach (var edge in path)
            {
                var d = p - edge.Tip;
                float along = Math.Clamp(Vector3.Dot(d, edge.Back) * edge.Scale, 0f, 1f);
                if ((d - edge.Back * along).LengthSquared() > radius * radius) continue;
                EnsureNeighbours();
                xrTouched[n] = true;
                foreach (int m in next[n]) if (!stuck[m] && drawn[m] && sheet[m] == own)
                {
                    xrFront.Enqueue(n);
                    xrTouched[n] = false;
                    break;
                }
                break;
            }
        }
        int count = 0;
        while (xrFront.TryDequeue(out int n))
        {
            stuck[n] = false;
            v[n] = default;
            count++;
            foreach (int m in next[n]) if (xrTouched[m])
            {
                xrTouched[m] = false;
                xrFront.Enqueue(m);
            }
        }
        if (count > 0) changed = true;
        return count;
    }

    /// <summary>Locate the real seam nearest the grip, for a guide or a replay.
    /// This does not move the blade or change any attachments.</summary>
    internal bool XrEdge(out Vector3 at, out Vector3 travel, out Vector3 axis)
    {
        at = travel = axis = default;
        if (!Holding || Stripped) return false;
        int own = sheet[held[0].Point];
        float best = float.PositiveInfinity;
        foreach (var l in links)
        {
            if (l.Firm != 1 || stuck[l.A] == stuck[l.B] || !drawn[l.A] || !drawn[l.B]) continue;
            int s = stuck[l.A] ? l.A : l.B, f = stuck[l.A] ? l.B : l.A;
            if (sheet[s] != own || sheet[f] != own) continue;
            float distance = Vector3.DistanceSquared(place[s], hand);
            if (distance >= best) continue;
            var side = Vector3.Cross(up[s], place[s] - place[f]);
            if (side.LengthSquared() < 1e-12f) continue;
            best = distance;
            at = place[s];
            axis = Vector3.Normalize(side);
            travel = Vector3.Normalize(Vector3.Cross(axis, up[s]));
        }
        return float.IsFinite(best);
    }
}
