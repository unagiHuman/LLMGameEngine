using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // In the hanging pose every screen segment defines a plane through the eye.
    private sealed class SawOutline
    {
        private readonly Matrix4x4 clip;
        private readonly record struct Edge(Vector2 A, Vector2 B, Vector3 Normal, int Extension);
        private readonly List<Edge>?[] rows = new List<Edge>?[256];
        private readonly Vector2 min, max;
        private static int Row(float y) => Math.Clamp((int)(y * 256), 0, 255);

        internal SawOutline(Matrix4x4 clip, Vector2[] line, bool closed, bool fore)
        {
            this.clip = clip;
            var path = new List<Vector2>(line);
            if (!closed)
            {
                if (path[0].X > path[^1].X) path.Reverse();
                // Continue the end slopes beyond the sides of the limb.
                int k = Math.Min(4, path.Count - 1);
                Vector2 End(Vector2 at, Vector2 other, float x)
                {
                    var d = at - other;
                    float slope = Math.Abs(d.X) > .002f ? Math.Clamp(d.Y / d.X, -1, 1) : 0;
                    return new(x, at.Y + slope * (x - at.X));
                }
                var left = End(path[0], path[k], -2);
                path.Add(End(path[^1], path[^(k + 1)], 3));
                path.Add(new(3, fore ? 5 : -4));
                path.Add(new(-2, fore ? 5 : -4));
                path.Add(left);
            }
            min = max = path[0];
            Vector3 x = new(clip.M11, clip.M21, clip.M31), y = new(clip.M12, clip.M22, clip.M32), w = new(clip.M14, clip.M24, clip.M34);
            var a = path[^1];
            foreach (var b in path)
            {
                min = Vector2.Min(min, b); max = Vector2.Max(max, b);
                var d = b - a;
                if (d.LengthSquared() < 1e-14f) continue;
                var n = d.X * (y + (1 - 2 * a.Y) * w) - d.Y * (x + (1 - 2 * a.X) * w);
                // The two rays continuing the stroke are part of the cut too.
                int extension = closed ? 0 : a == path[^1] && b == path[0] ? -1 :
                    a == path[^5] && b == path[^4] ? 1 : 0;
                var edge = new Edge(a, b, Vector3.Normalize(n), extension);
                for (int r = Row(Math.Min(a.Y, b.Y)); r <= Row(Math.Max(a.Y, b.Y)); r++) (rows[r] ??= []).Add(edge);
                a = b;
            }
        }
        internal Vector2 Project(Vector3 p, out float depth)
        {
            var q = Vector4.Transform(new Vector4(p, 1), clip);
            depth = q.W;
            return new(.5f + .5f * q.X / q.W, .5f + .5f * q.Y / q.W);
        }
        internal bool Contains(Vector2 q)
        {
            if (q.X < min.X || q.X > max.X || q.Y < min.Y || q.Y > max.Y || rows[Row(q.Y)] is not { } list) return false;
            bool inside = false;
            foreach (var (a, b, _, _) in list)
                if ((a.Y > q.Y) != (b.Y > q.Y) && q.X < a.X + (q.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
            return inside;
        }
        internal (float T, Vector3 Normal, int Extension)? Cross(Vector3 p, Vector3 q)
        {
            var a = Project(p, out float wa); var b = Project(q, out float wb);
            static float Area(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
            for (int r = Row(Math.Min(a.Y, b.Y)); r <= Row(Math.Max(a.Y, b.Y)); r++)
            {
                if (rows[r] is not { } list) continue;
                foreach (var (c, d, n, extension) in list)
                {
                    float det = Area(b - a, d - c);
                    if (Math.Abs(det) < 1e-13f) continue;
                    float t = Area(c - a, d - c) / det, u = Area(c - a, b - a) / det;
                    if (t is < -.0001f or > 1.0001f || u is < -.0001f or > 1.0001f) continue;
                    return (Math.Clamp(t * wa / ((1 - t) * wb + t * wa), .002f, .998f), n, extension);
                }
            }
            return null;
        }
    }

    // Two bits per grain, only during a forecast. 1 = inside, 2 = picked, 3 = supported.
    private sealed class SawMarks(int count)
    {
        private readonly Paged<uint> words = new((count + 15) / 16);
        internal int this[int i]
        {
            get => (int)(words[i >> 4] >> ((i & 15) * 2) & 3);
            set { int shift = (i & 15) * 2; words[i >> 4] = (words[i >> 4] & ~(3u << shift)) | ((uint)value << shift); }
        }
    }

    // Keep the existing small knife sets. A saw can lift most of the volume.
    internal sealed class Grains : IReadOnlyCollection<int>
    {
        private readonly HashSet<int>? small;
        private readonly Paged<ulong>? words;
        private int count;
        private Grains(HashSet<int> set) => small = set;
        public static implicit operator Grains(HashSet<int> set) => new(set);
        internal Grains(int length) => words = new((length + 63) >> 6);
        public int Count => small?.Count ?? count;
        internal bool Packed => words is not null;
        internal HashSet<int>? KnifeSelection => small;
        internal bool Contains(int i) => i >= 0 && (small?.Contains(i) ?? (words![i >> 6] & (1ul << (i & 63))) != 0);
        internal void Add(int i) { words![i >> 6] |= 1ul << (i & 63); count++; } // once, on leaving the flood queue
        internal bool Overlaps(Grains other)
        {
            if (small is not null && other.small is not null) return small.Overlaps(other.small);
            return Count < other.Count ? this.Any(other.Contains) : other.Any(Contains);
        }
        private IEnumerable<int> SetBits()
        {
            for (int k = 0; k < words!.Length; k++)
            {
                int skip = words.Skip(k);
                if (skip >= k) { k = skip; continue; }
                for (ulong bits = words[k]; bits != 0; bits &= bits - 1)
                    yield return (k << 6) + BitOperations.TrailingZeroCount(bits);
            }
        }
        public IEnumerator<int> GetEnumerator() => small is not null ? small.GetEnumerator() : SetBits().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private int[]? tips;
    internal bool UsedSaw { get; private set; }
    internal bool Supported => tips is not null && NailedPiece >= 0 &&
        (tips[0] >= 0 && PieceOf(tips[0]) == NailedPiece || tips[1] >= 0 && PieceOf(tips[1]) == NailedPiece);
    internal int FootGrain(int leg) => UsedSaw && tips is not null ? tips[leg] : leg < 2 ? ShinOf(MeatKitchen.SideOfLeg(leg)) : -1;
    internal bool FootGone(int leg) => UsedSaw && FootGrain(leg) is >= 0 and var i && PieceOf(i) < 0;
    internal bool FootOff(int leg) => UsedSaw ? FootGrain(leg) is >= 0 and var i && PieceOf(i) >= 0 && PieceOf(i) != NailedPiece
        : leg < 2 && OffOf(MeatKitchen.SideOfLeg(leg));
    internal bool LastSupport(int side)
    {
        if (!UsedSaw || tips is null || !Nailed) return false;
        int here = side > 0 ? 0 : 1;
        bool Attached(int n) => tips[n] >= 0 && PieceOf(tips[n]) == NailedPiece;
        return Attached(here) && !Attached(1 - here);
    }

    /// <summary>The body was sawn right across or fell: one can look into it.</summary>
    internal bool Opened { get; private set; }
    /// <summary>The bone of the back that lies nearest to the tail, which is only drawn.</summary>
    internal int RumpGrain
    {
        get
        {
            if (rump >= 0) return rump;
            double best = double.MaxValue;
            foreach (int i in volume.Some(7))
            {
                if (!volume.Inside[i] || !volume.IsBone(i)) continue;
                var p = Uncut(i); if (MeatFlank.LegBone(p) || p.Z > 0) continue;
                double score = Math.Abs(p.Y - MeatFlank.Core) - p.X; if (score < best) (rump, best) = (i, score);
            }
            return rump;
        }
    }
    private int rump = -1;
    private int[]? faceRoots;
    internal int FaceGrain(int part) => faceRoots?[part] ?? -1;
    internal int SkullGrain => FaceGrain(1);
    internal bool TakesFace(Grains own)
    {
        if (faceRoots is not null) foreach (int i in faceRoots) if (own.Contains(i)) return true;
        return false;
    }

    private int SkullRoot(Vector3 at)
    {
        var grid = (at - volume.Origin.ToVector3()) / (float)volume.H;
        float best = float.MaxValue;
        int root = -1;
        for (int r = 6; r <= 24; r *= 2)
        {
            for (int z = Math.Max(1, (int)grid.Z - r); z <= Math.Min(volume.Nz - 2, (int)grid.Z + r); z++)
            for (int y = Math.Max(1, (int)grid.Y - r); y <= Math.Min(volume.Ny - 2, (int)grid.Y + r); y++)
            for (int x = Math.Max(1, (int)grid.X - r); x <= Math.Min(volume.Nx - 2, (int)grid.X + r); x++)
            {
                int i = volume.Index(x, y, z);
                if (!volume.Inside[i] || !volume.IsBone(i)) continue;
                float d = Vector3.DistanceSquared(at, Uncut(i).ToVector3());
                if (d < best) (best, root) = (d, i);
            }
            if (root >= 0) break;
        }
        return root;
    }

    // Locate the last real section of each shaft, including the short upper foreleg.
    private int[] SawTips()
    {
        if (tips is not null) return tips;
        int[] ends = [-1, -1, -1, -1];
        var front = MeatKitchen.ShoulderBones()[^1].B;
        var hind = MeatKitchen.LegBones()[^1];
        for (int leg = 0; leg < (MeatFlank.Head ? 4 : 2); leg++)
        {
            if (!MeatFlank.Both && leg == 1) continue;
            double h = volume.H, x0 = MeatFlank.Tail - h * .5;
            var p = leg < 2 ? hind.A + (hind.B - hind.A) * ((x0 - hind.A.X) / (hind.B.X - hind.A.X)) : front;
            p = p with { Y = MeatFlank.Core + p.Y * MeatKitchen.SideOfLeg(leg) };
            var grid = (p - volume.Origin) * (1 / h);
            double nearest = 1;
            int reach = (int)Math.Ceiling(.014 / h);
            for (int z = Math.Max(1, (int)grid.Z - reach); z <= Math.Min(volume.Nz - 2, (int)grid.Z + reach); z++)
            for (int y = Math.Max(1, (int)grid.Y - reach); y <= Math.Min(volume.Ny - 2, (int)grid.Y + reach); y++)
            for (int x = Math.Max(1, (int)grid.X - reach); x <= Math.Min(volume.Nx - 2, (int)grid.X + reach); x++)
            {
                int i = volume.Index(x, y, z);
                if (!volume.Inside[i] || !volume.IsBone(i)) continue;
                var a = Uncut(i);
                if (leg < 2 ? !MeatFlank.LegBone(a) : MeatFlank.ToShoulder(a) > 0) continue;
                double d = (a - p).Length;
                if (d < nearest) (ends[leg], nearest) = (i, d);
            }
        }
        if (MeatFlank.Head)
        {
            const float nose = -.761f;
            faceRoots = [SkullRoot(new(nose, (float)MeatFlank.Core, (float)MeatFlank.Half(nose).Off)),
                SkullRoot(MeatKitchen.HornAt(1)), SkullRoot(MeatKitchen.HornAt(-1)),
                SkullRoot(MeatKitchen.EarAt(1)), SkullRoot(MeatKitchen.EarAt(-1)),
                SkullRoot(MeatKitchen.EyeAt(1)), SkullRoot(MeatKitchen.EyeAt(-1))];
            int skull = Array.FindIndex(faceRoots, i => i >= 0);
            if (skull >= 0)
                for (int i = 0; i < faceRoots.Length; i++) if (faceRoots[i] < 0) faceRoots[i] = faceRoots[skull];
        }
        return tips = ends;
    }

    // The outermost links actually crossed by the two end rays (in rest space).
    internal sealed class SawEnds
    {
        internal (Vector2 Screen, Vector3 At)? Left, Right;
        internal void Include(int end, Vector2 p, Vector3 at)
        {
            if (end < 0 && (Left is null || p.X < Left.Value.Screen.X)) Left = (p, at);
            if (end > 0 && (Right is null || p.X > Right.Value.Screen.X)) Right = (p, at);
        }
    }

    internal IEnumerable<int> SawPlan(Forecast plan, Vector2[] line, bool closed, int side,
        Matrix4x4 clip, Vector2 aim, float level, int seed, bool spans, SawEnds extensions)
    {
        plan.Bow = true;
        bool across = plan.Across = !closed && MeatFlank.Head && (level < -.413f || level is > -.216f and < .070f ||
            spans && level < .126f);
        bool fore = !closed && !across && level < -.20f;
        if (!closed && Math.Abs(line[^1].X - line[0].X) < Math.Max(.012f, Math.Abs(line[^1].Y - line[0].Y) * .45f))
        { plan.Reason = "骨を横切るように線を引く"; yield break; }
        var ends = SawTips();
        int body = NailedPiece;
        if (body < 0) yield break;
        var shape = new SawOutline(clip, line, closed, fore || across);
        var mark = new SawMarks(volume.Inside.Length);
        int first = -1, other = -1, total = 0;
        float best = float.MaxValue, otherBest = float.MaxValue;
        int leg = (fore ? 2 : 0) + (side > 0 ? 0 : 1);
        for (int i = 0; i < volume.Inside.Length; i++)
        {
            if ((i & 16383) == 16383) yield return i;
            if (!volume.Inside[i] || PieceOf(i) != body) continue;
            total++;
            var p = Uncut(i);
            bool eligible = across || MeatFlank.SideOf(p) == side && (closed ||
                (fore ? p.X is >= -.42 and <= -.185 && MeatFlank.ToShoulder(p) <= 0 : p.X >= .012));
            var q = shape.Project(p.ToVector3(), out float depth);
            if (!eligible || depth <= .02f || !shape.Contains(q))
            {
                // If both tips leave, follow the remaining skeleton until it lands.
                if (volume.IsBone(i))
                {
                    float score = (float)(Math.Abs(p.X) + Math.Abs(p.Y - MeatFlank.Core));
                    if (score < otherBest) (other, otherBest) = (i, score);
                }
                continue;
            }
            mark[i] = 1;
            var delta = (q - aim) * new Vector2(16f / 9, 1);
            float cost = delta.LengthSquared() + depth * .001f;
            if (!closed && !across && volume.IsBone(i) && (fore || Region(i) < 0)) cost -= 2;
            if (cost < best) (first, best) = (i, cost);
        }
        if (first < 0) { plan.Reason = closed || across ? "肉や骨を横切るように線を引く" : "足先は切れない　肉のある所に線を引く"; yield break; }
        if (closed && seed >= 0 && mark[seed] == 1) first = seed;
        if (across && SkullGrain >= 0 && mark[SkullGrain] == 1) first = SkullGrain;
        if (!closed && !across && ends[leg] >= 0 && PieceOf(ends[leg]) == body && mark[ends[leg]] == 0)
        { plan.Reason = "足先までつながるように横切る"; yield break; }
        if (!closed && !across && ends[leg] >= 0 && mark[ends[leg]] == 1) first = ends[leg];

        // Trace the part from the press, then verify the entire remainder from its anchor.
        var queue = new Queue<int>();
        var own = new Grains(volume.Inside.Length);
        int anchor = nailed, rest = 0, bones = 0, legBones = 0, spine = 0;
        var ribIds = new HashSet<int>(); P3 sum = default;
        int grip = first; best = float.MaxValue;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
            {
                anchor = -1;
                for (int k = 0; k < 2; k++)
                    if (ends[k] >= 0 && PieceOf(ends[k]) == body && mark[ends[k]] != 2) { anchor = ends[k]; break; }
                if (anchor < 0)
                {
                    plan.Last = true;
                    anchor = other;
                }
                if (anchor < 0) { plan.Reason = "骨を横切るように線を引く"; yield break; }
            }
            int start = pass == 0 ? first : anchor, tag = 2 + pass;
            mark[start] = tag; queue.Enqueue(start);
            int work = 0;
            while (queue.TryDequeue(out int i))
            {
                if ((++work & 2047) == 0) yield return i;
                if (pass == 0)
                {
                    own.Add(i);
                    var p = Uncut(i);
                    sum += p;
                    if (volume.IsBone(i))
                    {
                        bones++;
                        int region = Region(i);
                        if (region < 0) legBones++;
                        else if (region > 0) ribIds.Add(region);
                        else if (MeatFlank.TurnOf(p) < -.78) spine++;
                    }
                    var q = shape.Project(p.ToVector3(), out float depth);
                    float d = ((q - aim) * new Vector2(16f / 9, 1)).LengthSquared() + .012f * depth;
                    if (d < best) (best, grip) = (d, i);
                }
                else rest++;
                for (int a = 0; a < 3; a++)
                {
                    int s = volume.Step(a);
                    Visit(i, i + s, a); Visit(i - s, i - s, a);
                }
                void Visit(int low, int j, int axis)
                {
                    int state = mark[j];
                    if ((pass == 0 ? state != 1 : state >= 2) || !volume.Inside[j] || !volume.Linked(low, axis)) return;
                    mark[j] = tag; queue.Enqueue(j);
                }
            }
            if (pass == 0 && own.Count < Math.Max(Crumb, 351)) { plan.Reason = "小さすぎる　もう少し大きく切る"; yield break; }
        }
        // An island behind the chosen piece touches it, but cannot reach the support.
        // Leave its links intact so it travels with the cut, even on a second stroke.
        if (rest + own.Count < total)
        {
            for (int i = 0; i < volume.Inside.Length; i++)
            {
                if ((i & 16383) == 0) yield return i;
                if (mark[i] >= 2 || !volume.Inside[i] || PieceOf(i) != body) continue;
                mark[i] = 2; own.Add(i);
            }
        }
        if (rest < Crumb) { plan.Reason = "小さすぎる　線をずらす"; yield break; }

        // Record only links on the boundary. A mixed bone/flesh link uses the same plane.
        float left = line.Min(q => q.X), right = line.Max(q => q.X);
        int checkedLinks = 0, tab = -1, bridge = -1, boneCuts = 0, crossings = 0;
        foreach (int i in own)
        {
            if ((++checkedLinks & 1023) == 0) yield return i;
            for (int axis = 0; axis < 3; axis++)
            {
                int step = volume.Step(axis);
                Record(i, i + step, axis); Record(i - step, i - step, axis);
            }
            void Record(int low, int neighbour, int axis)
            {
                if (mark[neighbour] == 2 || !volume.Inside[neighbour]) return;
                if (!volume.Linked(low, axis))
                {
                    if (axis == volume.SeamAxis && volume.Shut(low, axis)) (plan.Stroke.OpenSeam ??= []).Add(low);
                    return;
                }
                int high = low + volume.Step(axis);
                Vector3 a = Uncut(low).ToVector3(), b = Uncut(high).ToVector3();
                var cut = shape.Cross(a, b);
                float t = .5f;
                Vector3 n = Vector3.UnitY;
                if (cut is { } face)
                {
                    (t, n) = (face.T, face.Normal); crossings++;
                    if (face.Extension != 0)
                    {
                        var at = Vector3.Lerp(a, b, t);
                        extensions.Include(face.Extension, shape.Project(at, out _), at);
                    }
                    if (volume.IsBone(low) && volume.IsBone(high) &&
                        (!across || shape.Project(Vector3.Lerp(a, b, t), out _).X is var px && px >= left && px <= right)) boneCuts++;
                }
                else if (fore)
                {
                    double u = MeatFlank.ToShoulder(P3.From(a)), v = MeatFlank.ToShoulder(P3.From(b));
                    if (u * v <= 0 && Math.Abs(u - v) > 1e-9)
                    {
                        t = (float)Math.Clamp(u / (u - v), .002, .998);
                        n = MeatLeg.Slope(MeatFlank.ToShoulder, P3.From(Vector3.Lerp(a, b, t))).ToVector3();
                    }
                }
                if (Math.Abs(n[axis]) < .0001f || !float.IsFinite(n[axis])) n = Vector3.Normalize(b - a);
                if (n[axis] < 0) n = -n;
                bridge = plan.Stroke.Edges.Count;
                if (!volume.IsBone(low) && !volume.IsBone(high) && mark[neighbour] == 3) tab = bridge;
                plan.Stroke.Add(low, axis, t, P3.From(n), true);
            }
        }
        if (tab < 0) tab = bridge;
        if (crossings < 6 || tab < 0 || !closed && boneCuts == 0)
        { plan.Reason = "骨を横切るように線を引く"; yield break; }
        // A last fibre keeps the piece hanging until the first pull.
        var part = Weigh(own, grip, countedRibs: ribIds.Count);
        plan.Stroke.Saw = (byte)(closed && spine > 0 ? 3 : closed && ribIds.Count > 0 ? 2 : 1);
        if (!plan.Last)
        {
            var last = plan.Stroke.Edges[tab];
            last.Face.Saw = plan.Stroke.Saw;
            part.Tab = last;
            plan.Stroke.Edges.RemoveAt(tab);
        }
        for (int k = 0; k < ends.Length; k++) if (own.Contains(ends[k])) part.Foot = k;
        if (!closed && !across && ends[leg] >= 0 && PieceOf(ends[leg]) == body && part.Foot != leg)
        { plan.Reason = "脚を横切る線を引く"; yield break; }
        if (across)
        {
            bool head = own.Contains(SkullGrain), legs = own.Contains(ends[2]) || own.Contains(ends[3]);
            part.Name = head && !legs && level < -.405f ? "頭（骨ごと）" :
                head ? "上半身（骨ごと）" : legs ? "前脚付きの胴（骨ごと）" : "胴（骨ごと）";
        }
        else if (!closed) part.Name = fore ? "前脚（骨ごと）" : level >= .239f ? "すね（骨ごと）" : "もも（骨ごと）";
        else if (spine > 0) part.Name = "背骨付きの肉";
        else if (part.Ribs > 0) part.Name = $"あばら（骨付き{part.Ribs}本）";
        else if (bones > 0) part.Name = legBones > 0 ? "後ろ脚（骨ごと）" : "骨付きの肉";
        else
        {
            var mid = sum * (1.0 / own.Count);
            part.Name = mid.X > .10 ? "後ろ脚の肉" : mid.X < -.26 ? "肩の肉" : MeatFlank.TurnOf(mid) < -.35 ? "背中の肉" : "わき腹の肉";
        }
        plan.Sawn = boneCuts > 0;
        plan.Parts.Add(part); plan.Anchor = anchor; plan.Joined = null;
        foreach (int n in plan.Stroke.TraceBanks(volume, plan.Banks)) yield return n;
    }

    internal void PullSaw((int Low, int Axis, MeatVolume.Crossing Face) tab)
    {
        var plan = new Forecast(volume.Inside.Length);
        plan.Stroke.Edges.Add(tab);
        Apply(plan);
    }
}
