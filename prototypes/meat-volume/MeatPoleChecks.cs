using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatPole
{
    // Sample the entire swept cylinder, including the antlers and the folded feet.
    internal void CheckGeometry(Action<string, bool> say)
    {
        float occupied = -Post;
        foreach (var l in Loads.OrderBy(t => t.Left))
        {
            int piece = soft.PieceOf(l.Grain);
            var points = soft.PoleShell(piece, Centre);
            var kitchen = scene.Kitchen!;
            int feet = 0;
            for (int i = 0; i < kitchen.LegCount; i++)
            {
                if (soft.PieceOf(soft.FootGrain(i)) != piece) continue;
                feet++;
                if (!l.Ankles.TryGetValue(i, out var pose)) continue;
                foreach (ref readonly var v in kitchen.LegMesh(i, MeatScene.Hash).Vertices.AsSpan())
                    points.Add(Vector3.Transform(v.Position, pose) - Centre);
            }
            if (soft.FacePoints != null)
                for (int i = 0; i < soft.FacePoints.Length; i++)
                    if (soft.PieceOf(soft.FaceGrain(i)) == piece && soft.BoneOf(soft.FaceGrain(i)) is { } b)
                        foreach (var q in soft.FacePoints[i]) points.Add(b.ToWorld(q) - Centre);
            float nearest = points.Min(q => q.X), far = points.Max(q => q.X);
            float radius = MathF.Sqrt(points.Max(q => q.Y * q.Y + q.Z * q.Z));
            float gap = Math.Min(Post - .026f - Math.Max(far, -nearest), Height - .088f - radius);
            say($"piece {piece}, swept radius {radius * 1000:F1} mm, post and fuel clearance {gap * 1000:F1} mm, feet {feet}",
                gap > 0 && nearest > occupied && feet == l.Ankles.Count && points.All(v => float.IsFinite(v.LengthSquared())));
            occupied = far;
            if (!l.Tied)
            {
                bool crosses = soft.ThermalSkin(piece).Any(q => Vector2.Distance(new(q.At.Y, q.At.Z), new(Centre.Y, Centre.Z)) <= Radius + .005f);
                say("shaft meets the cut surface", l.Ties.Count == 0 && crosses);
                continue;
            }
            say($"piece {piece}, {l.Ties.Count} bindings", l.Ties.Count(t => t.Leg >= 0) == feet &&
                l.Ties.Count(t => t.Leg < 0) >= (l.High - l.Low < .028f ? 1 : 2));
            foreach (var tie in l.Ties)
            {
                float furthest = 0, nearestSurface = float.MaxValue, farSkin = 0;
                int touching = 0;
                foreach (var point in tie.Path)
                {
                    float d = float.MaxValue;
                    foreach (var q in tie.Section) d = Math.Min(d, Vector3.DistanceSquared(point, q));
                    d = MathF.Sqrt(d);
                    nearestSurface = Math.Min(nearestSurface, d); farSkin = Math.Max(farSkin, d);
                    if (d <= .010f) touching++;
                    float shaftGap = Math.Abs((point with { X = 0 }).Length() - Radius);
                    furthest = Math.Max(furthest, Math.Min(d, shaftGap));
                }
                say($"tie {tie.Leg} at {tie.Path[0].X:F3} m, gap to rod {tie.PinGap * 1000:F1} mm, " +
                    $"surface min/max {nearestSurface * 1000:F1}/{farSkin * 1000:F1} mm, {touching}/{tie.Path.Length} near meat, " +
                    $"max to either support {furthest * 1000:F1} mm", tie.PinGap <= .010f && nearestSurface <= .010f && furthest <= .010f);
            }
        }
    }
}
