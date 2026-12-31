using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatPole
{
    internal sealed record Binding(Vector3[] Path, Vector3[] Section, int Leg, float PinGap);
    private ForwardMesh? frame, shaft, ropes;
    private static readonly Vector4 Hemp = new(.39f, .229f, .105f, 1);
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
    private static Vector3 Around(float t) => Y * MathF.Cos(t) + Z * MathF.Sin(t);

    // A rigid swing of the drawn shin, keeping its root and its full length.
    private void FoldFeet(Load item, List<Vector3> shell)
    {
        var k = scene.Kitchen!;
        for (int leg = 0; leg < k.LegCount; leg++)
        {
            if (soft.PieceOf(soft.FootGrain(leg)) != soft.PieceOf(item.Grain)) continue;
            var foot = scene.FootPose(leg);
            Vector3 At(float s) => Vector3.Transform(k.LegAt(leg, s).At, foot) - Centre;
            var start = At(0); var joint = At(.87f); var line = joint - start;
            float wide = k.LegAt(leg, .87f).Wide * (k.Bared(leg) ? .76f : 1);
            var across = leg < 2 ? Y : Vector3.Normalize(Y + .38f * MeatKitchen.SideOfLeg(leg) * Z);
            var target = across * (MeatKitchen.SideOfLeg(leg) * (Radius + wide - .001f));
            var side = (target - start) with { X = 0 };
            float along = MathF.Sqrt(Math.Max(.001f, line.LengthSquared() - side.LengthSquared()));
            var to = Vector3.Normalize(side + MathF.CopySign(along, line.X) * X);
            var from = Vector3.Normalize(line);
            var swing = Quaternion.Normalize(new(Vector3.Cross(from, to), 1 + Vector3.Dot(from, to)));
            var pivot = Centre + start;
            foot *= Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromQuaternion(swing) * Matrix4x4.CreateTranslation(pivot);
            item.Ankles.Add(leg, foot);

            foreach (ref readonly var v in k.LegMesh(leg, MeatScene.Hash).Vertices.AsSpan())
                shell.Add(Vector3.Transform(v.Position, foot) - Centre);
        }
    }

    private IEnumerable<int> Bind(Load item, List<Vector3> shell)
    {
        float length = item.High - item.Low;
        FoldFeet(item, shell);
        yield return 0;
        foreach (var (leg, pose) in item.Ankles)
        {
            var (place, width) = scene.Kitchen!.LegAt(leg, .87f);
            var ankle = Vector3.Transform(place, pose) - Centre;
            float gap = Math.Max(0, (ankle with { X = 0 }).Length() - Radius - width);
            float x = ankle.X;
            if (item.Ties.Any(t => MathF.Abs(t.Path[0].X + .0046f - x) < .009f))
                x += MathF.CopySign(.010f, -ankle.X);
            Tie(x, leg, gap);
            yield return 0;
        }
        if (item.Body)
        {
            // Ignore missing anatomy. A section must actually contain flesh at the chosen height.
            float origin = soft.ReferencePoint(item.Grain, Vector3.Zero).X - Centre.X;
            foreach (float x in new[] { -.510f, -.285f, -.112f, .054f })
                if (origin + x > item.Low + .01f && origin + x < item.High - .01f)
                {
                    Tie(origin + x, -1, 0);
                    yield return 0;
                }
        }
        int count = item.Ties.Count(t => t.Leg < 0);
        if (count < 2)
        {
            int bands = length > .15f ? 3 : length < .028f ? 1 : 2;
            for (int i = 0; i < bands; i++)
            {
                Tie(item.Low + length * (i + .65f) / (bands + .30f), -1, 0);
                yield return 0;
            }
        }
        void Tie(float x, int leg, float gap)
        {
            int turns = leg >= 0 ? 2 : length < .05f ? 1 : 3;
            float lift = item.Hair ? .0054f : .0018f;
            int steps = leg >= 0 ? 1 : item.Body ? 21 : 11;
            var local = shell.Where(q => MathF.Abs(q.X - x) < .008f + steps / 2 * .005f).ToArray();
            Binding? choice = null;
            float best = float.PositiveInfinity;
            // A snug pin can still bridge the hollow behind a foreleg.
            // Look for a neighbouring section supporting the entire loop.
            for (int i = 0; i < steps; i++)
            {
                float at = x + (i + 1) / 2 * (i % 2 == 0 ? .005f : -.005f);
                if (leg < 0 && (at < item.Low || at > item.High ||
                    item.Ties.Any(t => t.Leg < 0 && Math.Abs(t.Path[t.Path.Length / 2].X - at) < Math.Min(.014f, length * .23f)))) continue;
                var band = local.Where(q => MathF.Abs(q.X - at) < .004f).ToArray();
                if (band.Length < 3) band = local.Where(q => MathF.Abs(q.X - at) < .007f).ToArray();
                if (band.Length == 0) continue;
                float distance = gap;
                if (leg < 0) for (int n = 0; n < 48; n++)
                {
                    var axis = Around(n * MathF.Tau / 48);
                    float near = float.PositiveInfinity;
                    foreach (var q in band) near = Math.Min(near, Vector3.Dot(q, axis));
                    distance = Math.Max(distance, near - Radius);
                }
                if (distance >= best) continue;
                var path = Wrap(band, at, lift, turns);
                float score = distance;
                foreach (var point in path)
                {
                    float near = Math.Abs((point with { X = 0 }).Length() - Radius);
                    float sq = near * near;
                    foreach (var q in band) sq = Math.Min(sq, Vector3.DistanceSquared(point, q));
                    score = Math.Max(score, MathF.Sqrt(sq));
                }
                if (score < best) { best = score; choice = new(path, band, leg, distance); }
                if (best <= .0086f) break;
            }
            if (choice != null) item.Ties.Add(choice);
        }
    }

    // Supporting lines of the cut section give a taut loop, including the pole.
    private static Vector3[] Wrap(Vector3[] section, float x, float lift, int turns)
    {
        const int count = 48;
        var outline = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            var normal = Around((i + .5f) * MathF.Tau / count);
            var point = normal * Radius;
            float high = Radius;
            foreach (var p in section)
            {
                float h = Vector3.Dot(normal, p);
                if (h > high) (point, high) = (p with { X = 0 }, h);
            }
            outline[i] = point + normal * lift;
        }
        var result = new Vector3[turns * count + 1];
        for (int i = 0; i < result.Length; i++)
        {
            int j = (i + count / 4) % count;
            result[i] = (outline[(j + count - 1) % count] + 2 * outline[j] + outline[(j + 1) % count]) * .25f
                + X * (x + (i / (float)count - .5f * turns) * .0046f);
            // Tension draws the unsupported middle of a short bridge into
            // the hollow. Leave clearance for the fibres at either contact.
            ref var p = ref result[i];
            var radial = p with { X = 0 };
            float r = radial.Length();
            if (r <= Radius + .008f) continue;
            float nearest = float.PositiveInfinity;
            Vector3 contact = default;
            foreach (var q in section)
            {
                float d = Vector3.DistanceSquared(p, q);
                if (d < nearest) (nearest, contact) = (d, q);
            }
            if (nearest <= .0085f * .0085f) continue;
            if (r - Radius < MathF.Sqrt(nearest))
                p -= radial * ((r - Radius - .008f) / r);
            else
            {
                var across = (contact - p) with { X = 0 };
                float room = MathF.Sqrt(Math.Max(.000004f, .0085f * .0085f - (p.X - contact.X) * (p.X - contact.X)));
                if (across.Length() > room) p += across * (1 - room / across.Length());
            }
        }
        return result;
    }

    private static void Cord(CampShape s, Vector3[] path, float radius, float length = 1, float slack = 0)
    {
        int last = (int)((path.Length - 1) * length);
        if (last < 1) return;
        const int sides = 6;
        int first = s.V.Count;
        for (int i = 0; i <= last; i++)
        {
            var p = path[i];
            var dir = Vector3.Normalize(path[Math.Min(path.Length - 1, i + 1)] - path[Math.Max(0, i - 1)]);
            var a = Vector3.Cross(dir, X);
            a = a.LengthSquared() < 1e-9f ? Y : Vector3.Normalize(a);
            var b = Vector3.Cross(dir, a);
            if (slack > 0) p += Vector3.Normalize(p with { X = 0 }) * slack;
            for (int k = 0; k < sides; k++)
            {
                var (sn, cs) = MathF.SinCos(k * MathF.Tau / sides + i * .24f);
                var normal = a * cs + b * sn;
                s.V.Add(new(p + radius * normal, normal, new(5, 0)));
                s.C.Add(Hemp * (.81f + .19f * MathF.Cos(i * 2.8f + k * 2.1f)));
                if (i == 0) continue;
                uint u = (uint)(first + (i - 1) * sides + k), v = (uint)(first + (i - 1) * sides + (k + 1) % sides);
                s.I.AddRange([u, v, v + sides, u, v + sides, u + sides]);
            }
        }
    }
    private static void Knot(CampShape s, Vector3 p)
    {
        s.Rod(p - .006f * X, p + .006f * X, .0042f, 7, 5, .45f, 5, 11, Z * .002f, colour: Hemp);
        for (int side = -1; side <= 1; side += 2)
            s.Rod(p, p + .014f * side * X + .01f * Z - (.011f + side * .004f) * Y,
                .0019f, 6, 5, .21f, 6, 2, Z * .004f, .32f, Hemp);
    }
    private ForwardMesh? Lash()
    {
        if (ropes != null && Fitting is not { Tied: true }) return ropes;
        var s = new CampShape();
        foreach (var l in Loads)
        {
            for (int n = 0; n < l.Ties.Count; n++)
            {
                float t = Fitting == l ? Math.Clamp((l.Progress - 54 - 12f * n / l.Ties.Count) / 40, 0, 1) : 1;
                var path = l.Ties[n].Path;
                Cord(s, path, .0024f, Math.Min(1, t * 1.23f), .006f * (1 - Ease(t)));
                if (t >= .95f) Knot(s, path[^1]);
            }
        }
        return ropes = s.I.Count == 0 ? null : s.Mesh("pole-rope", MeatScene.Hash);
    }
    private static ForwardMesh Shaft()
    {
        var s = new CampShape();
        s.Rod(-X * (End - .044f), End * X, Radius, 16, 8, .055f, 32, 10);
        s.Rod(-X * (End - .044f), -X * End, Radius, 16, 8, .02f, 2, 2, taper: .94f);
        var grip = X * .879f;
        // The crosspiece rotates with the spit. Round both grips and let the worn wood catch the light.
        MeatLarder.Turned(s, 13,
            [(.0001f, -.097f), (.009f, -.095f), (.013f, -.089f), (.012f, -.061f), (.010f, -.017f),
             (.010f, .017f), (.012f, .061f), (.013f, .089f), (.009f, .095f), (.0001f, .097f)],
            18.32f, (t, around, _) =>
            {
                float grain = .91f + .09f * MathF.Cos(around * MathF.Tau * 5 + t * 2);
                float wear = MathF.Abs(t - .5f) * 2;
                return new(Vector3.Lerp(new(.38f, .17f, .06f), new(.69f, .40f, .18f), wear) * grain, 1);
            }, at: grip);
        for (int j = -1; j <= 1; j += 2)
        {
            var c = grip + X * (.017f * j);
            Cord(s, [.. Enumerable.Range(0, 49).Select(i => c + X * ((i - 24) * .00018f) + Around(i * MathF.Tau / 16) * .012f)], .0017f);
        }
        Knot(s, grip + .012f * Z);
        return s.Mesh("pole-shaft", MeatScene.Hash);
    }
    private ForwardMesh Frame()
    {
        var s = new CampShape();
        foreach (int side in new[] { -1, 1 })
        {
            var top = X * (side * Post);
            var fork = top - Y * .052f;
            s.Rod(top - Y * (Height + .015f) + X * side * .022f, fork, .026f, 14, 1, .23f, 9, side, Z * .009f, .25f);
            for (int branch = -1; branch <= 1; branch += 2)
                s.Rod(fork - Y * .012f, top + Z * branch * .046f + Y * (.045f + branch * side * .012f),
                    .016f, 11, 1, .19f, 5, branch * 3, X * .004f, .48f);
            for (int j = 0; j < 4; j++)
                Cord(s, [.. Enumerable.Range(0, 19).Select(i => fork - (.019f + .005f * j) * Y + .021f * new Vector3(MathF.Sin(i * MathF.Tau / 18), 0, MathF.Cos(i * MathF.Tau / 18)))], .0026f);
            Knot(s, fork - .027f * Y + .021f * Z);
        }
        // The player supplies every stone and ember in the clearing.
        if (scene.Fire!.Wild) return s.Mesh("pole-frame", MeatScene.Hash);
        var r = new Random(571);
        float J() => r.NextSingle() - .5f;
        for (int j = 0; j < 28; j++)
        {
            var at = new Vector3((j / 2 - 6.5f) * .1f, -Height + .012f, (j % 2 == 0 ? 1 : -1) * (.126f + J() * .015f));
            s.Stone(at, new(.054f + J() * .013f, .032f + J() * .012f, .036f), 64 + j, 2.6f, 8);
        }
        for (int j = 0; j < 144; j++)
        {
            float x = J() * 1.36f, z = J() * .16f, power = Fuel(x);
            s.Chunk(new(x, -Height + .018f + .026f * power * r.NextSingle(), z),
                new(.022f, .012f, .018f), Quaternion.CreateFromYawPitchRoll(J() * 4, J(), J()), r, 0, new(Math.Min(1, power * (.80f + J() * .7f)), 1, 1, 1));
        }
        for (int j = 0; j < 20; j++)
        {
            float x = (j % 10 - 4.5f) * .131f, z = J() * .14f;
            s.Rod(new(x - .086f, -Height + .025f, z), new(x + .085f, -Height + Fuel(x) * .063f, z + J() * .11f),
                .017f + .008f * J(), 8, 1, .36f, 5, j, .009f * Y, .30f, new(.40f + .48f * Fuel(x), .98f, .08f, 1));
        }
        return s.Mesh("pole-frame", MeatScene.Hash);
    }
    internal static float Fuel(float x) => .50f + .48f * MathF.Exp(-MathF.Pow((MathF.Abs(x) - .26f) / .163f, 2));
    internal IEnumerable<(ForwardMesh Mesh, Matrix4x4 World)> Draw()
    {
        yield return (frame ??= Frame(), Matrix4x4.CreateTranslation(Centre));
        float slide = Loads.Count == 1 && Fitting is { Tied: false } on ? (End + on.High + .015f) * Ease(on.Progress / 37f) * (1 - Ease((on.Progress - 48) / 55f)) : 0;
        var world = Matrix4x4.CreateRotationX(Angle) * Matrix4x4.CreateTranslation(Centre);
        yield return (shaft ??= Shaft(), Matrix4x4.CreateTranslation(slide, 0, 0) * world);
        if (Loads.Any(l => l.Tied) && Lash() is { } cord) yield return (cord, world);
    }
}
