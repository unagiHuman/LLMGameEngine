using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    private static readonly Vector2 Pixels = new(1920, 1080);
    private struct PlateDrag
    {
        internal Serving? Seat;
        internal bool Turning, Moved;
        internal Vector2 Start, Origin, Pivot, Last;
        internal float Height, Angle, Applied, Heading, Clearance;
        internal Vector2? Pending;
        internal string? Guide;
        internal Vector2 A, B;
    }
    internal bool ThumbPlate { get; set; }
    private PlateDrag drag;
    /// <summary>For the checks: what the last move of a piece on the plate cost, in milliseconds.</summary>
    internal double PlateTime { get; private set; }
    internal bool Placing => drag.Seat != null;
    internal string PlateHint(bool selected) => drag.Guide ??
        (drag.Turning ? "輪を引いて回す" : drag.Moved ? "離すとここに置く" :
         selected ? "肉を引いて移動　輪を引いて回す" : "肉を引いて移動　押すと回せる");

    private static float Polar(Vector2 origin, Vector2 at)
    {
        var d = (at - origin) * Pixels;
        return MathF.Atan2(d.Y, d.X);
    }

    private static Vector2 Plane(MeatScene scene, Vector2 at, float height)
    {
        var (eye, ray) = scene.Ray(at);
        var p = eye + ray * ((height - eye.Y) / Math.Min(-.02f, ray.Y));
        return new(p.X, p.Z);
    }

    // The ring is drawn and picked in the very same pixel coordinates.
    internal (Vector2 Pivot, Vector2 Ring) PlateHandle(int piece, Func<Vector3, Vector2> screen)
    {
        var s = served[piece];
        var pivot = screen(s.Centre);
        var p = pivot * Pixels;
        var edge = screen(s.Centre with { Z = s.Low.Z, Y = s.High.Y }) * Pixels;
        float reach = Math.Clamp(p.Y - edge.Y + 66, 130, 320);
        var ring = p + new Vector2(0, p.Y - reach > 185 ? -reach : reach);
        // Include the full radius and gap to the menu and status area.
        ring = ThumbPlate ? Vector2.Clamp(ring, new(468, 248), new(1452, 880)) :
            Vector2.Clamp(ring, new(420, 190), new(1500, 880));
        if (Vector2.Distance(p, ring) < 110) ring.X += p.X > 960 ? -140 : 140;
        return (pivot, ring / Pixels);
    }

    internal int BeginPlate(MeatScene scene, int selected, Vector2 at, bool finger, Func<Vector3, Vector2> screen)
    {
        int id = PieceOf(selected);
        if (served.TryGetValue(id, out var seat))
        {
            var (pivot, ring) = PlateHandle(id, screen);
            if (((ring - at) * Pixels).Length() <= (ThumbPlate || finger ? MeatThumb.Grip : 47))
            {
                drag = new() { Seat = seat, Pivot = pivot, Turning = true, Last = at,
                    Angle = Polar(pivot, at), Heading = seat.Heading };
                if (Dish!.LongPlate)
                {
                    // During a turn the starting rectangle stays in pickup space.
                    var (lo, hi) = Footprint(seat);
                    drag.Start = (lo + hi) * .5f - seat.Middle;
                    drag.Origin = (hi - lo) * .5f;
                }
                return selected;
            }
        }
        var hit = scene.Pick(at) ?? PickPlateEnd(scene, at, finger);
        if (hit == null)
        {
            float reach = finger ? .038f : .016f;
            foreach (var (piece, near) in scene.Beside(at, 16f / 9))
                if (near.Far < reach && served.ContainsKey(piece))
                {
                    reach = near.Far; hit = (near.Grain, near.Point);
                }
        }
        if (hit is not { } meat || !served.TryGetValue(PieceOf(meat.Grain), out seat)) return -1;
        drag = new() { Seat = seat, Start = Plane(scene, at, meat.Point.Y), Origin = seat.Middle,
            Height = meat.Point.Y, Last = at };
        return meat.Grain;
    }

    // The shank, hoof and antlers have separate meshes outside the cuttable
    // skin. Use their current bone pose when the ray missed the flesh.
    private (int Grain, Vector3 Point)? PickPlateEnd(MeatScene scene, Vector2 at, bool finger)
    {
        var (eye, ray) = scene.Ray(at);
        float best = float.MaxValue;
        (int, Vector3)? hit = null;
        void Test(int grain, Vector3 p, float radius)
        {
            float distance = Vector3.Dot(p - eye, ray);
            if (distance <= 0 || distance >= best) return;
            var d = p - eye - ray * distance;
            float reach = radius + distance * (finger ? .017f : .008f);
            if (d.LengthSquared() > reach * reach) return;
            best = distance;
            hit = (grain, p);
        }
        for (int leg = 0; leg < scene.Kitchen!.LegCount; leg++)
        {
            if (!FootOff(leg) || !IsServed(PieceOf(FootGrain(leg)))) continue;
            var pose = scene.FootPose(leg);
            for (int j = 0; j <= 24; j++)
            {
                var (p, r) = scene.Kitchen.LegAt(leg, j / 24f);
                Test(FootGrain(leg), Vector3.Transform(p, pose), r);
            }
        }
        if (FacePoints is { } face)
            for (int i = 0; i < face.Length; i++)
            {
                int grain = FaceGrain(i);
                if (!IsServed(PieceOf(grain)) || BoneOf(grain) is not { } bone) continue;
                foreach (var v in face[i]) Test(grain, bone.ToWorld(v), .003f);
            }
        return hit;
    }

    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // In the core of the pull the edges coincide. Outside it the attraction
    // fades to zero, always relative to the finger, never to the snapped pose.
    private const float Catch = .0075f;
    private static float EdgeShift(Serving a, Serving b, Vector2 offset, bool across, int sign)
    {
        // Compare the facing edges in strips of overlapping depth. A bounding
        // rectangle alone leaves a visible gap between two round or oblique cuts.
        float along = across ? offset.X : offset.Y, side = across ? offset.Y : offset.X;
        int rows = across ? a.Depth : a.Width, cols = across ? a.Width : a.Depth;
        int rowsB = across ? b.Depth : b.Width, colsB = across ? b.Width : b.Depth;
        float start = ((across ? a.Z0 - b.Z0 : a.X0 - b.X0) * Pitch) + side;
        float front = ((across ? a.X0 - b.X0 : a.Z0 - b.Z0) * Pitch) + along;
        float tight = float.MaxValue;
        for (int row = 0; row < rows; row++)
        {
            float near = start + row * Pitch;
            int j0 = (int)MathF.Floor(near / Pitch);
            if (j0 >= rowsB || j0 + 1 < 0) continue;
            int i = sign > 0 ? cols - 1 : 0;
            for (; i >= 0 && i < cols; i -= sign)
                if (a.Map[across ? row * cols + i : i * rows + row].High != 0) break;
            if (i < 0 || i >= cols) continue;
            ref readonly var p = ref a.Map[across ? row * cols + i : i * rows + row];
            for (int j = Math.Max(0, j0); j <= Math.Min(rowsB - 1, j0 + 1); j++)
            {
                int k = sign > 0 ? 0 : colsB - 1;
                for (; k >= 0 && k < colsB; k += sign)
                    if (b.Map[across ? j * colsB + k : k * rowsB + j].High != 0) break;
                if (k < 0 || k >= colsB) continue;
                ref readonly var q = ref b.Map[across ? j * colsB + k : k * rowsB + j];
                float d = near - j * Pitch;
                if (d + (across ? p.Back - q.Front : p.Left - q.Right) * Unit > .00045f ||
                    d + (across ? p.Front - q.Back : p.Right - q.Left) * Unit < -.00045f) continue;
                int left = across ? p.Left - q.Right : p.Back - q.Front;
                int right = across ? p.Right - q.Left : p.Front - q.Back;
                float gap = sign * ((k - i) * Pitch - front - (sign > 0 ? right : left) * Unit);
                tight = Math.Min(tight, gap);
                if (tight < -Catch) return float.MaxValue;
            }
        }
        return sign * (tight - .0008f);
    }

    private Vector2 Attract(Serving seat, Vector2 raw, float travel)
    {
        Vector2 goal = raw, from = default, to = default;
        string? guide = null;
        float closest = Catch;
        float rank = Catch;
        // Held right over another piece it is meant to lie on it, even where a place in the fan is a little nearer.
        void Offer(Vector2 point, Vector2 a, Vector2 b, string label, float weight = 1)
        {
            float distance = Vector2.Distance(raw, point);
            if (distance >= Catch || distance * weight >= rank) return;
            (goal, from, to, guide, closest, rank) = (point, a, b, label, distance, distance * weight);
        }
        var dish = Dish!.Middle;
        var centred = Dish.LongPlate ? dish + seat.Middle - Plan((seat.Low + seat.High) * .5f) : dish;
        Offer(centred, dish - new Vector2(.028f, 0), dish + new Vector2(.028f, 0), "皿の中心");
        foreach (var other in served.Values)
        {
            if (seat.With(other)) continue;
            var m = other.Middle;
            Offer(m, m - new Vector2(0, .026f), m + new Vector2(0, .026f), "真上に重ねる", .5f);
            foreach (var previous in served.Values)
            {
                if (seat.With(previous) || previous == other || Vector2.Distance(m, previous.Middle) < .012f) continue;
                var row = 2 * m - previous.Middle;
                Offer(row, previous.Middle, row, "同じ間隔");
                // Continue a fan about the centre of the dish at the same angle.
                Vector2 a = previous.Middle - dish, b = m - dish;
                if (a.Length() < .02f || Math.Abs(a.Length() - b.Length()) > .008f) continue;
                float heading = 2 * MathF.Atan2(b.Y, b.X) - MathF.Atan2(a.Y, a.X);
                var fan = dish + new Vector2(MathF.Cos(heading), MathF.Sin(heading)) * b.Length();
                Offer(fan, dish, fan, "扇形に並べる");
            }
            var shift = raw - seat.Middle;
            foreach (var member in served.Values)
            {
                if (!seat.With(member)) continue;
                var p = member.Middle + shift;
                var lo = new Vector2(member.Low.X, member.Low.Z) + shift;
                var hi = new Vector2(member.High.X, member.High.Z) + shift;
                if (lo.X > other.High.X + Catch || lo.Y > other.High.Z + Catch ||
                    hi.X < other.Low.X - Catch || hi.Y < other.Low.Z - Catch) continue;
                for (int axis = 0; axis < 2; axis++)
                {
                    bool across = axis == 0;
                    int sign = (across ? m.X - p.X : m.Y - p.Y) > 0 ? 1 : -1;
                    // The footprint stays at the pickup position until release.
                    float step = EdgeShift(member, other, raw - drag.Origin, across, sign);
                    if (Math.Abs(step) >= rank) continue;
                    Vector2 delta = across ? new(step, 0) : new(0, step);
                    Offer(raw + delta, m, p + delta, "縁をそろえる");
                }
            }
        }
        if (guide == null) return raw;
        float strength = Ease((Catch - closest) / .005f) * Ease((travel - .006f) / .004f);
        drag.Guide = guide; drag.A = from; drag.B = to;
        return Vector2.Lerp(raw, goal, strength);
    }

    private float AttractAngle(Serving seat, float raw)
    {
        if (Math.Abs(raw) < .045f) return raw;
        float best = MathF.IEEERemainder(raw, MathF.PI / 2);
        string guide = "直角にそろえる";
        foreach (var other in served.Values)
        {
            if (seat.With(other)) continue;
            float d = MathF.IEEERemainder(raw + drag.Heading - other.Heading, MathF.PI);
            if (Math.Abs(d) < Math.Abs(best)) { best = d; guide = "向きをそろえる"; }
        }
        if (Math.Abs(best) >= .12f) return raw;
        var heading = drag.Heading + raw - best;
        var arm = new Vector2(MathF.Cos(heading), MathF.Sin(heading)) * .058f;
        drag.Guide = guide; drag.A = seat.Middle - arm; drag.B = seat.Middle + arm;
        return raw - best * Ease((.12f - Math.Abs(best)) / .086f);
    }

    // Coalesce high-rate mouse samples. A release always consumes its final
    // position even if no frame was drawn between the press and release.
    internal void ContinuePlate(MeatScene scene, Vector2 at, bool done, bool cancelled)
    {
        if (drag.Seat is not { } seat) return;
        if (!done) { drag.Pending = at; return; }
        if (!cancelled) UpdatePlate(scene, at);
        bool turned = drag.Moved && drag.Turning;
        if (drag.Moved) FinishArrangement(seat);
        drag = default;
        if (turned) FitTurnedPlate(seat);
        FindNeighbour(seat);
        plateOutline = null;
    }
    internal void PlateStep(MeatScene scene)
    {
        if (drag.Pending is not { } at) return;
        drag.Pending = null;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdatePlate(scene, at);
        PlateTime = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }
    private (Vector2 Low, Vector2 High) Footprint(Serving seat)
    {
        var lo = Plan(seat.Low); var hi = Plan(seat.High);
        if (seat.Group != 0)
            foreach (var other in served.Values)
                if (seat.With(other))
                {
                    lo = Vector2.Min(lo, Plan(other.Low));
                    hi = Vector2.Max(hi, Plan(other.High));
                }
        return (lo, hi);
    }

    // A roast turned across the stone must not reach into the fire.
    // Bound the sweep using the pickup rectangle, without rescanning the shell.
    private float LimitTurn(Serving seat, float angle)
    {
        if (!Dish!.LongPlate) return angle;
        var half = drag.Origin;
        var offset = drag.Start;
        float pivot = seat.Middle.Y;
        float depth = Math.Max(BoardHalf.Y, Math.Abs(pivot + offset.Y) + half.Y);
        bool Fits(float a)
        {
            var (sin, cos) = MathF.SinCos(a);
            return Math.Abs(pivot + sin * offset.X + cos * offset.Y) +
                Math.Abs(sin) * half.X + Math.Abs(cos) * half.Y <= depth;
        }
        if (Fits(drag.Applied + angle)) return angle;
        float lo = 0, hi = angle;
        for (int n = 0; n < 8; n++)
        {
            float mid = (lo + hi) * .5f;
            if (Fits(drag.Applied + mid)) lo = mid; else hi = mid;
        }
        drag.Guide = null;
        return lo;
    }

    private Vector2 LimitDrag(Serving seat, Vector2 goal)
    {
        var d = Dish!;
        if (!d.LongPlate)
        {
            var offset = goal - d.Middle;
            float radius = Math.Max(MeatDish.Edge - .002f, Vector2.Distance(drag.Origin, d.Middle));
            return offset.Length() > radius ? d.Middle + Vector2.Normalize(offset) * radius : goal;
        }

        return LimitTrayDrag(d, seat, goal);
    }

    private Vector2 LimitTrayDrag(MeatDish d, Serving seat, Vector2 goal)
    {
        // Respect the entire footprint and the rounded corners. If a manual
        // turn already left one end outside, let it slide back without snapping.
        var (lo, hi) = Footprint(seat);
        var room = d.Half - new Vector2(.029f);
        var a = d.Middle - room + (seat.Middle - lo);
        var b = d.Middle + room + (seat.Middle - hi);
        var low = Vector2.Max(d.Middle - room, Vector2.Min(a, b));
        var high = Vector2.Min(d.Middle + room, Vector2.Max(a, b));
        var bounded = Vector2.Clamp(goal, Vector2.Min(low, drag.Origin), Vector2.Max(high, drag.Origin));
        // The sides now taper. Only constrain the last part of a drag into
        // a curved corner, using the furthest X and Z of the entire pile.
        float Margin(Vector2 at)
        {
            var by = at - seat.Middle - d.Middle;
            return d.WoodInset(d.Middle + Vector2.Max(Vector2.Abs(lo + by), Vector2.Abs(hi + by)));
        }
        const float reserve = .007f;
        if (Margin(bounded) >= reserve) return bounded;
        float keep = Math.Min(reserve, Margin(drag.Origin));
        var inside = drag.Origin;
        for (int i = 0; i < 8; i++)
        {
            var mid = (inside + bounded) * .5f;
            if (Margin(mid) >= keep) inside = mid; else bounded = mid;
        }
        return inside;
    }
    private void UpdatePlate(MeatScene scene, Vector2 at)
    {
        if (drag.Seat is not { } seat) return;
        if (at != drag.Last)
        {
            drag.Guide = null;
            if (drag.Turning)
            {
                if (((at - drag.Pivot) * Pixels).Length() > 38)
                {
                    float raw = MathF.IEEERemainder(Polar(drag.Pivot, at) - drag.Angle, MathF.Tau);
                    float goal = AttractAngle(seat, raw);
                    float angle = LimitTurn(seat, MathF.IEEERemainder(goal - drag.Applied, MathF.Tau));
                    if (Math.Abs(angle) > .0001f)
                    {
                        if (!drag.Moved) LiftArrangement(seat);
                        PlaceArrangement(seat, default, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -angle), angle, false);
                        drag.Moved = true; drag.Applied = MathF.IEEERemainder(drag.Applied + angle, MathF.Tau);
                    }
                }
            }
            else
            {
                var raw = drag.Origin + (Plane(scene, at, drag.Height) - drag.Start);
                // Keep the first few millimetres free. Don't pay for compiling
                // the alignment and tray routines on the first small-plate move.
                float travel = Vector2.Distance(raw, drag.Origin);
                var snap = travel <= .006f ? raw : Attract(seat, raw, travel);
                var goal = LimitDrag(seat, snap);
                if (goal != snap) drag.Guide = null;
                var delta = goal - seat.Middle;
                if (delta.LengthSquared() > (drag.Moved ? 1e-12f : 1.6e-7f))
                {
                    if (!drag.Moved) LiftArrangement(seat);
                    PlaceArrangement(seat, delta, Quaternion.Identity, 0, false);
                    drag.Moved = true;
                }
            }
            drag.Last = at;
        }
    }

    internal void PlateButtons(int piece, float menuX, List<(string, UiBounds, Action)> list)
    {
        var s = served[piece];
        float x = menuX < 640 ? 1640 : 40;
        list.Add((s.Upright ? "倒す" : "立てる", new(x, 440, 250, 92), () => TipPlate(s)));
        if (s.Group != 0 || neighbour != null)
            list.Add((s.Group != 0 ? "はずす" : "くっつける", new(x, 550, 250, 92), () => JoinPlate(s)));
    }

    private (int Piece, int Group, Matrix4x4 View, UiLayer Layer)? plateOutline;

    internal void DrawPlate(int piece, MeatScene scene, MeatWords words, List<UiLayer> all, Func<Vector3, Vector2> screen)
    {
        var s = served[piece];
        if (drag.Guide != null)
        {
            var a = screen(new(drag.A.X, s.Centre.Y, drag.A.Y));
            var b = screen(new(drag.B.X, s.Centre.Y, drag.B.Y));
            all.Add(words.Shine([a, b], false, 1, 2));
            all.Add(words.Shine([a - new Vector2(.005f, 0), a + new Vector2(.005f, 0)], false, 1, 6));
        }
        if (drag.Moved && !drag.Turning) return;
        if (!drag.Moved)
        {
            var view = scene.Camera().ViewProjection;
            if (plateOutline is not { } prior || prior.Piece != piece || prior.Group != s.Group || prior.View != view)
            {
                var edges = new List<UiLayer>();
                foreach (var (id, other) in served)
                    if (s.With(other) && scene.Outline(id, view).Outline is { Length: > 4 } edge)
                        edges.Add(words.Shine(edge, true, .9f, 3));
                var (pivot, ring) = PlateHandle(piece, screen);
                DrawHandle(pivot, ring, words, edges);
                plateOutline = (piece, s.Group, view, UiLayer.Compose([.. edges]));
            }
            if (plateOutline is { } outline) all.Add(outline.Layer);
            return;
        }
        DrawHandle(drag.Pivot, drag.Last, words, all);
    }

    private static void DrawHandle(Vector2 pivot, Vector2 ring, MeatWords words, List<UiLayer> all)
    {
        all.Add(words.Shine([pivot, ring], false, .7f, 2));
        Vector2[] arc = new Vector2[29];
        for (int i = 0; i <= 26; i++)
        {
            float angle = .68f + i * (MathF.Tau - .68f) / 26;
            arc[i] = ring + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (words.Thumb ? MeatThumb.Grip - 3 : 34) / Pixels;
        }
        arc[27] = arc[26] + new Vector2(-14, -13) / Pixels;
        arc[28] = arc[26] + new Vector2(13, -15) / Pixels;
        all.Add(words.Shine(arc, false, 1, 5));
    }
}
