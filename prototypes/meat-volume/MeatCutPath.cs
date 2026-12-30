using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>The blade samples in the original picture. First and Last delimit the hand's
/// part, in fractional sample indices. After Once the knife retraces the closed seam.</summary>
internal readonly record struct MeatCutPath(Vector2[] Way, bool Through, float First = 0,
    float Last = float.PositiveInfinity, float Once = float.PositiveInfinity)
{
    internal readonly record struct Segment(Vector2 A, Vector2 B, bool Added);
    internal bool Added => First > 0 || Last < Math.Min(Once, Way.Length - 1);
    internal IEnumerable<Segment> Segments(Vector2[] picture)
    {
        for (int i = 0; i + 1 < picture.Length && i < Once; i++)
        {
            var a = picture[i]; var b = picture[i + 1];
            float end = Math.Min(1, Once - i), from = Math.Clamp(First - i, 0, end), to = Math.Clamp(Last - i, from, end);
            Vector2 At(float t) => t == 0 ? a : t == 1 ? b : Vector2.Lerp(a, b, t);
            if (from > 0) yield return new(a, At(from), true);
            if (to > from) yield return new(At(from), At(to), false);
            if (end > to) yield return new(At(to), At(end), true);
        }
    }

    // The board stroke may miss one piece, skim another and cross a third.
    // Show just the spans of links that BoardPlan actually recorded, in the original cutting plane.
    internal readonly record struct Span(float From, float To)
    {
        internal IEnumerable<Segment> Segments(MeatLine l, Func<Vector2, Vector2> screen)
        {
            Vector2 At(float s) => screen(l.At(s));
            if (From < 0) yield return new(At(From), At(Math.Min(0, To)), true);
            if (To > 0 && From < l.Length) yield return new(At(Math.Max(0, From)), At(Math.Min(l.Length, To)), false);
            if (To > l.Length) yield return new(At(Math.Max(l.Length, From)), At(To), true);
        }
    }

    internal static IEnumerable<int> Board(MeatLine l, MeatSoft.Forecast plan, MeatSoft soft, MeatVolume volume, List<Span> spans)
    {
        // Bin by lattice spacing. A U-shaped piece can cross the blade
        // twice, with open air in between. Never draw across that gap.
        var cuts = new Dictionary<(int Part, int Bin), Span>();
        int count = 0;
        foreach (var (low, axis, face) in plan.Stroke.Edges)
        {
            if (!face.IsCut) continue;
            int part = soft.PieceOf(low);
            var p = Vector3.Lerp(soft.At(low), soft.At(low + volume.Step(axis)), face.T);
            float s = Vector2.Dot(new Vector2(p.X, p.Z) - l.Start, l.Way);
            var key = (part, (int)MathF.Floor(s / (float)volume.H));
            cuts[key] = cuts.TryGetValue(key, out var c) ? new(Math.Min(c.From, s), Math.Max(c.To, s)) : new(s, s);
            if ((++count & 1023) == 0) yield return count;
        }
        int? previous = null;
        foreach (var (key, range) in cuts.OrderBy(q => q.Key.Part).ThenBy(q => q.Key.Bin))
        {
            if (previous == key.Part && range.From - spans[^1].To <= 2 * volume.H)
                spans[^1] = spans[^1] with { To = range.To };
            else spans.Add(range);
            previous = key.Part;
        }
    }

    /// <summary>Keep the dash phase across samples, including curves made of short segments.</summary>
    internal static UiLayer Draw(IEnumerable<Segment> spans)
    {
        var canvas = new UiCanvas(1920, 1080);
        var size = new Vector2(1920, 1080);
        float phase = 0;
        foreach (var (from, to, added) in spans)
        {
            var a = from * size; var b = to * size;
            float length = Vector2.Distance(a, b);
            if (!(length > .01f) || !float.IsFinite(length)) continue;
            // A point behind the eye can project extremely far away during a close orbit.
            if (length > 10000 || (a.X < 0 && b.X < 0) || (a.Y < 0 && b.Y < 0) ||
                (a.X > 1920 && b.X > 1920) || (a.Y > 1080 && b.Y > 1080)) continue;
            var d = (b - a) / length;
            void Bar(Vector2 p, Vector2 q, float width, Vector4 colour)
            {
                var n = new Vector2(-d.Y, d.X) * (width * .5f);
                canvas.AddImageQuad(MeatWords.White, new(p - n, q - n, q + n, p + n), colour);
            }
            Bar(a, b, 13, new(.055f, .022f, .006f, .55f));
            if (!added)
            {
                phase = 0;
                Bar(a - d * .5f, b + d * .5f, 6, new(1, .80f, .42f, 1));
                continue;
            }
            const float dash = 13, step = 23;
            for (float at = -phase; at < length; at += step)
                if (at + dash > 0) Bar(a + d * Math.Max(at, 0), a + d * Math.Min(at + dash, length), 7, new(1, .97f, .87f, 1));
            phase = (phase + length) % step;
        }
        return canvas.Build();
    }
}
