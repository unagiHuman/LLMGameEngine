using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // Plating needs the visible legs and hide even when there is no spit in the scene.
    internal MeatScene? HuntScene { get; set; }
    // A serving belongs to the plate even when its centre lies beyond the rim.
    // Cache the top of each occupied column. No contact solver runs on a resting pile.
    private sealed partial class Serving(int layer, bool wasSolid, Quaternion unplate)
    {
        internal int Layer = layer;
        // A serving is never heated in place. Lifting it, or cutting it into
        // new servings, discards this result along with the old seat.
        internal (int Grain, bool Pole)? Uncooked;
        internal readonly bool WasSolid = wasSolid;
        internal Quaternion Unplate = unplate;
        internal Vector3 Low = new(9), High = new(-9);
    }
    private Dictionary<int, Serving> served = [];
    private bool plateCut;
    private int nextLayer;
    internal bool IsServed(int piece) => served.ContainsKey(piece);
    // The plate freezes even a flexible joint. Measure and lift it in the
    // same pose it had in the hand before the plate turned it.
    internal (bool Rigid, Quaternion Turn) TravelPose(int piece) =>
        served.TryGetValue(piece, out var seat) ? (seat.WasSolid, seat.Unplate) : (Solid(piece), Quaternion.Identity);
    internal int ServedCount => served.Count;

    // Use the same coldest quarter as the grate, including heat retained
    // from the shaft. Keep a grain rather than a renumberable piece id.
    internal (int Grain, bool Pole) UncookedOnPlate(MeatHeat heat, int prefer = -1)
    {
        (int Grain, bool Pole) first = (-1, false);
        foreach (var (piece, seat) in served)
        {
            seat.Uncooked ??= NeedsHeat(piece, seat, heat);
            var choice = seat.Uncooked.Value;
            if (choice.Grain < 0) continue;
            if (piece == prefer) return choice;
            if (first.Grain < 0) first = choice;
            if (prefer < 0) break;
        }
        return first;
    }

    private (int Grain, bool Pole) NeedsHeat(int piece, Serving seat, MeatHeat heat)
    {
        var peaks = new List<float>();
        int anchor = -1;
        void Sample(int i)
        {
            if (PieceOf(i) != piece || volume.IsBone(i) || volume.Kind?[i] == MeatFlank.Gap) return;
            anchor = i;
            peaks.Add(heat.PeakAt(i));
        }
        foreach (int i in volume.Some(5)) if (volume.Inside[i]) Sample(i);
        if (anchor < 0) foreach (var (id, i) in LiveCells()) if (id == piece) Sample(i);
        if (anchor < 0) return (-1, false); // bone only
        if (MeatGauge.Read(MeatSteamHeat.Core(peaks)).Ready) return (-1, false);
        var (lo, hi) = BoundsOf(piece, seat.Unplate, At(anchor));
        return (anchor, hi.X - lo.X > 2 * MeatFire.NetHalf.X || hi.Z - lo.Z > 2 * MeatFire.NetHalf.Y);
    }
    internal IEnumerable<(int Piece, int Grain)> LiveCells()
    {
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive) yield return (cells[n].Piece, cells[n].First);
    }
    internal bool ServingNow => carry?.Plate != null;
    internal (Vector3 Low, Vector3 High) DishBounds()
    {
        var d = Dish!;
        Vector3 lo = new(d.Middle.X - d.Half.X, d.Base, d.Middle.Y - d.Half.Y);
        Vector3 hi = new(d.Middle.X + d.Half.X, d.Base + d.Lip, d.Middle.Y + d.Half.Y);
        foreach (var s in served.Values) { lo = Vector3.Min(lo, s.Low); hi = Vector3.Max(hi, s.High); }
        if (carry?.Plate is { } pending) { lo = Vector3.Min(lo, pending.Low); hi = Vector3.Max(hi, pending.High); }
        return (lo, hi);
    }

    // Use the unfolded, drawn legs. The hoof tips and the antlers can be well
    // outside both the simulated flesh and the balls used for flexible contact.
    internal List<Vector3> ServingPoints(int piece, out int flesh)
    {
        var points = PoleShell(piece, default);
        if (points.Count == 0)
            for (int n = 0; n < cellCount; n++)
                if (cells[n].Alive && cells[n].Piece == piece)
                    for (int j = 0; j < 8; j++) points.Add(x[corners[8 * n + j]]);
        flesh = points.Count;
        var scene = HuntScene!;
        if (HasFace(piece))
        {
            scene.PrepareFace();
            if (FacePoints is { } face)
                for (int i = 0; i < face.Length; i++)
                    if (PieceOf(FaceGrain(i)) == piece && BoneOf(FaceGrain(i)) is { } bone)
                        foreach (var v in face[i]) points.Add(bone.ToWorld(v));
        }
        for (int i = 0; i < scene.Kitchen!.LegCount; i++)
        {
            if (!FootOff(i) || PieceOf(FootGrain(i)) != piece) continue;
            var pose = scene.FootPose(i);
            foreach (ref readonly var v in scene.Kitchen.LegMesh(i, MeatScene.Hash).Vertices.AsSpan())
                points.Add(Vector3.Transform(v.Position, pose));
        }
        return points;
    }

    private static (int X, int Z) Column(Vector3 p) => ((int)MathF.Floor(p.X / .007f), (int)MathF.Floor(p.Z / .007f));
    private float SupportHeight(Vector3 p, int layer) => SupportHeight(p, layer, out _);
    private float SupportHeight(Vector3 p, int layer, out Serving? below)
    {
        below = null;
        float y = Math.Abs(p.X) <= BoardHalf.X && Math.Abs(p.Z) <= BoardHalf.Y ? BoardTop : TableTop;
        var d = Dish!;
        if (d.Over(p) && d.Top(p) is { } wood) y = Math.Max(y, wood.High);
        else if (d.Over(p, .002f)) y = Math.Max(y, d.Base + d.Lip);
        else if (d.OnStump(p)) y = Math.Max(y, d.Top0);
        if (Net is { } net && Math.Abs(p.X - net.Middle.X) < net.Half.X && Math.Abs(p.Z - net.Middle.Y) < net.Half.Y)
            y = Math.Max(y, PlateTop);
        if (served.Count > 0)
        {
            foreach (var other in served.Values)
                if (other.Layer < layer && other.Above(p) is var high && high > y)
                    (y, below) = (high, other);
        }
        return y;
    }

    private static void Cache(Serving s, List<Vector3> points, int flesh, Matrix4x4 pose)
    {
        s.Low = new(9); s.High = new(-9);
        Vector3 centre = default;
        double xx = 0, xz = 0, zz = 0;
        for (int i = 0; i < points.Count; i++)
        {
            var q = Vector3.Transform(points[i], pose);
            s.Low = Vector3.Min(s.Low, q); s.High = Vector3.Max(s.High, q);
            if (i >= flesh) continue;
            // The long axis of the meat is independent of the pose of the antlers.
            var d = q - centre;
            centre += d / (i + 1);
            xx += d.X * (q.X - centre.X); xz += d.X * (q.Z - centre.Z); zz += d.Z * (q.Z - centre.Z);
        }
        s.Centre = centre;
        s.Heading = .5f * MathF.Atan2((float)(2 * xz), (float)(xx - zz));
        s.ResetMap();
        foreach (var p in points) s.Include(Vector3.Transform(p, pose));
    }

    // Roll around the bone, favouring low, broad support under the flesh.
    private Quaternion FlatServing(int piece, List<Vector3> points, int flesh, Vector3 centre)
    {
        if (points.Count == flesh && (flesh < 1000 || !HasBone(piece))) return BroadSideDown(piece);
        // The skull's local +X runs from the muzzle towards the neck.
        // Roll its -Z (the crown) up and away, leaving both antlers visible.
        if (HasFace(piece) && PieceOf(SkullGrain) == piece && BoneOf(SkullGrain) is { } skull)
            return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6) *
                Quaternion.Conjugate(skull.Pose.Turn));
        var level = LevelTurn(piece);
        float least = float.MaxValue;
        var best = level;
        for (int i = -12; i < 12; i++)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, i * MathF.PI / 12) * level;
            var up = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(turn));
            float lo = 9, hi = -9;
            for (int n = 0; n < points.Count; n += n < flesh ? 5 : 2)
            {
                float y = Vector3.Dot(points[n] - centre, up);
                lo = Math.Min(lo, y); hi = Math.Max(hi, y);
            }
            float cost = .35f * hi - lo + .00015f * Math.Abs(i);
            if (cost < least) (least, best) = (cost, turn);
        }
        return Quaternion.Normalize(best);
    }

    // Keep the usual landing point for slices. When adding a long shank,
    // aim the meaty end at the pile so the bare hoof does not take its place.
    private Vector3 PlateAnchor(int piece, Vector3 centre, Matrix4x4 pose)
    {
        Vector3 sum = default, chest = default;
        int count = 0, shoulders = 0;
        bool InChest(int grain) => Uncut(grain).X is >= -.355 and <= -.275;
        bool Meat(int grain) => !volume.IsBone(grain) && volume.Kind![grain] != MeatFlank.Gap;
        for (int n = 0; n < cellCount; n++)
        {
            ref readonly var cell = ref cells[n];
            if (!cell.Alive || cell.Piece != piece || !Meat(cell.First)) continue;
            var p = At(cell.First);
            sum += p; count++;
            if (InChest(cell.First)) { chest += p; shoulders++; }
        }
        if (count == 0) return default; // Bone alone can still be served.
        var middle = shoulders > 0 ? chest / shoulders : sum / count;
        var anchor = middle;
        float best = float.MaxValue;
        for (int n = 0; n < cellCount; n++)
        {
            ref readonly var cell = ref cells[n];
            if (!cell.Alive || cell.Piece != piece || !Meat(cell.First) || shoulders > 0 && !InChest(cell.First)) continue;
            var p = At(cell.First);
            var delta = Vector3.TransformNormal(p - middle, pose);
            float cost = delta.X * delta.X + delta.Z * delta.Z + .01f * delta.Y * delta.Y;
            if (cost < best) (best, anchor) = (cost, p);
        }
        return Vector3.TransformNormal(anchor - centre, pose);
    }

    private static Vector2 Plan(Vector3 p) => new(p.X, p.Z);
    private static Vector2 ReachFrom(Serving s, Vector2 at) =>
        Vector2.Max(Vector2.Abs(Plan(s.Low) - at), Vector2.Abs(Plan(s.High) - at));

    private static bool FitsBowl(List<Vector3> points, Vector2 middle)
    {
        const float radius = MeatDish.Edge - .002f;
        foreach (var p in points)
            if (Vector2.DistanceSquared(Plan(p), middle) > radius * radius) return false;
        return true;
    }

    // Keep occupied wood in place. A platter replacing a small plate grows
    // towards the free side of the stone, then expands about its new centre.
    private void FitWood(int piece, Vector2 lo, Vector2 hi)
    {
        var d = Dish!;
        var border = new Vector2(.070f);
        lo -= border; hi += border;
        bool onRim = false;
        if (served.Count > 0)
        {
            lo = Vector2.Min(lo, d.Middle - d.Half);
            hi = Vector2.Max(hi, d.Middle + d.Half);
            foreach (var s in served.Values)
            {
                lo = Vector2.Min(lo, Plan(s.Low) - border);
                hi = Vector2.Max(hi, Plan(s.High) + border);
                var far = d.Middle + ReachFrom(s, d.Middle);
                onRim |= !d.OnFlat(far);
            }
        }
        // It grows only towards the new piece. What lies on it stays where it is.
        var middle = (lo + hi) * .5f;
        var half = Vector2.Max(Vector2.Max(middle - lo, hi - middle), new Vector2(MeatDish.Edge));
        if (d.LongPlate && half.X <= d.Half.X + .00001f && half.Y <= d.Half.Y + .00001f) return;
        d.SetPlatter(middle, half);
        // The former rim may have supported an edge. Re-seat only in Y.
        if (onRim) Restack(0, resized: true);
        SpaceForDish(piece);
    }

    // Bare wood next to what is already served, where a platter as small as possible still holds
    // everything. Nothing when the stone has no room for that: then it goes on top, as on the bowl.
    private Vector2? Beside(Vector2 lo, Vector2 hi, bool large)
    {
        const float gap = .012f, border = .070f;
        var d = Dish!; var size = hi - lo; Vector2? best = null; float least = float.MaxValue;
        foreach (var s in served.Values)
        {
            Vector2 a = Plan(s.Low), b = Plan(s.High), middle = (a + b - size) * .5f;
            foreach (var at in new Vector2[] { new(middle.X, a.Y - gap - size.Y), new(middle.X, b.Y + gap), new(a.X - gap - size.X, middle.Y), new(b.X + gap, middle.Y) })
            {
                var end = at + size;
                if (served.Values.Any(o => Plan(o.Low).X < end.X && Plan(o.High).X > at.X && Plan(o.Low).Y < end.Y && Plan(o.High).Y > at.Y)) continue;
                var room = new Vector2(large ? border : .058f); Vector2 from = Vector2.Min(d.Middle - d.Half, at - room), to = Vector2.Max(d.Middle + d.Half, end + room), half = (to - from) * .5f;
                // The slab is 1.51 by .72 m. The wood may stand out over its edges a little.
                if (!large && (half - d.Half).LengthSquared() > 1e-8f || from.X < -.91f || to.X > .91f || from.Y < -.41f || to.Y > .41f) continue;
                float cost = half.X * half.Y + .02f * Vector2.Distance((at + end) * .5f, d.Middle);
                if (cost < least) (least, best) = (cost, at - lo);
            }
        }
        return best;
    }

    internal (Quaternion Turn, Vector3 At) Serve(int grain, bool ready = false)
    {
        int piece = PieceOf(grain);
        LiftServing(piece);
        var points = ServingPoints(piece, out int flesh);
        Vector3 centre = default;
        for (int n = 0; n < flesh; n++) centre += points[n];
        centre /= flesh;
        var turn = FlatServing(piece, points, flesh, centre);
        var matrix = Matrix4x4.CreateFromQuaternion(turn);
        var lo = new Vector2(9); var hi = new Vector2(-9);
        // Rotate the contact list in place, including the posed feet and face.
        for (int n = 0; n < points.Count; n++)
        {
            var p = points[n] = Vector3.TransformNormal(points[n] - centre, matrix);
            lo = Vector2.Min(lo, Plan(p)); hi = Vector2.Max(hi, Plan(p));
        }
        bool large = !FitsBowl(points, (lo + hi) * .5f);
        if (large && !HasFace(piece))
        {
            // A loose leg or a long boneless cut may arrive at any heading.
            // Fit its horizontal principal axis to the grain of the platter.
            Vector2 mean = default;
            float xx = 0, zz = 0, xz = 0;
            for (int n = 0; n < points.Count; n++)
            {
                var p = Plan(points[n]);
                var d0 = p - mean;
                mean += d0 / (n + 1);
                var d1 = p - mean;
                xx += d0.X * d1.X; zz += d0.Y * d1.Y; xz += d0.X * d1.Y;
            }
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .5f * MathF.Atan2(2 * xz, xx - zz));
            turn = Quaternion.Normalize(yaw * turn);
            matrix = Matrix4x4.CreateFromQuaternion(turn);
            var align = Matrix4x4.CreateFromQuaternion(yaw);
            lo = new(9); hi = new(-9);
            for (int n = 0; n < points.Count; n++)
            {
                var p = points[n] = Vector3.TransformNormal(points[n], align);
                lo = Vector2.Min(lo, Plan(p)); hi = Vector2.Max(hi, Plan(p));
            }
        }
        var d = Dish!;
        int layer = ++nextLayer;
        bool first = served.Count == 0;
        var middle = (lo + hi) * .5f;
        Vector2 aim;
        if (large && first) aim = -middle;
        else if (large && !d.LongPlate)
            aim = new(Math.Max(-middle.X, d.Middle.X - d.Half.X - .018f - hi.X), -middle.Y);
        else
        {
            aim = d.Middle - Plan(PlateAnchor(piece, centre, matrix));
            if (!large && !FitsBowl(points, d.Middle - aim)) aim = d.Middle - middle;
        }

        // Try a few seats to either side of a ridge of the preceding layer.
        Vector3 target = new(aim.X, 0, aim.Y);
        if (!first && d.LongPlate && Beside(lo, hi, large) is { } free) target = new(free.X, 0, free.Y);
        else if (!first)
        {
            float height = float.MaxValue;
            int stride = Math.Max(1, flesh / 900);
            for (int i = 0; i < 9; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
                var offset = aim + new Vector2(cos, sin) * (i == 0 ? 0 : .046f);
                if (!large && i > 0 && !FitsBowl(points, d.Middle - offset)) continue;
                var origin = new Vector3(offset.X, 0, offset.Y);
                float highest = -9;
                for (int n = 0; n < points.Count; n += n < flesh ? stride : 3)
                {
                    var p = origin + points[n];
                    highest = Math.Max(highest, SupportHeight(p, layer) - p.Y);
                }
                if (i > 0) highest += .002f;
                if (highest < height) (height, target) = (highest, origin);
            }
        }
        if (large) FitWood(piece, lo + Plan(target), hi + Plan(target));
        var seat = new Serving(layer, Solid(piece), Quaternion.Conjugate(turn));
        // The spit uses mass-weighted cells. Retain the actual reading when
        // unloading a ready roast, even if a coarser grain sample differs.
        if (ready) seat.Uncooked = (-1, false);
        matrix = Matrix4x4.CreateTranslation(target);
        float rise = -9;
        foreach (var p in points)
        {
            var q = Vector3.Transform(p, matrix);
            float dy = SupportHeight(q, seat.Layer, out var below) - q.Y;
            if (dy > rise) (rise, seat.Below) = (dy, below);
        }
        target.Y = rise + Clearance(piece);
        matrix.Translation += Vector3.UnitY * target.Y;
        Cache(seat, points, flesh, matrix);

        carry = null; Release();
        solid.Add(piece);
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) cells[n].Asleep = true;
        Schedule();
        carry = Take(piece, centre);
        carry.Plate = seat; carry.End = target; carry.Target = turn;
        hand = centre; handTurn = Quaternion.Identity;
        return (turn, target);
    }

    private float Clearance(int piece) => HuntScene!.Hidden7(piece) ? .003f : .0016f;
    internal void SettleCuts()
    {
        if (!plateCut) return;
        plateCut = false;
        Restack(0);
        if (served.Count == 0) RestoreBowl(-1);
    }
    private void RestoreBowl(int except)
    {
        if (Dish is not { LongPlate: true } d) return;
        // A pre-existing arrangement can return to the bowl only if every
        // remaining piece still fits at its original world position.
        foreach (var s in served.Values)
            if (ReachFrom(s, d.Home).LengthSquared() > MeatDish.Edge * MeatDish.Edge) return;
        d.SmallPlate();
        if (served.Count > 0) Restack(0, resized: true);
        SpaceForDish(except);
    }
    internal void LiftServing(int piece, bool turning = false)
    {
        if (!served.TryGetValue(piece, out var old)) return;
        Separate(old);
        served.Remove(piece);
        PlateShadeDirty = true;
        if (served.Count > 0) Restack(old.Layer + 1, old);
        if (turning) return;
        RestoreBowl(piece);
        if (spansRim && Dish is { LongPlate: true }) SpaceForDish(piece);
    }
    private void Restack(int from, Serving? removed = null, bool resized = false)
    {
        PlateShadeDirty = true;
        foreach (var (piece, seat) in served.OrderBy(q => q.Value.Layer))
        {
            if (seat.Layer < from) continue;
            if (seat.Manual)
            {
                if (resized && !seat.Changed || seat.Below is { } baseSeat && (baseSeat == removed || baseSeat.Changed))
                    LowerArrangement(seat);
                continue;
            }
            var points = ServingPoints(piece, out int flesh);
            float rise = -9;
            foreach (var p in points)
            {
                float dy = SupportHeight(p, seat.Layer, out var below) - p.Y;
                if (dy > rise) (rise, seat.Below) = (dy, below);
            }
            var shift = Vector3.UnitY * (rise + Clearance(piece));
            if (Math.Abs(shift.Y) > .00001f) { Slide(piece, shift); seat.Changed = true; }
            Cache(seat, points, flesh, Matrix4x4.CreateTranslation(shift));
        }
        foreach (var seat in served.Values) seat.Changed = false;
    }

    // Keep cut siblings in the same layer: their cut faces touch one another.
    private void RefitServings(int[] weights)
    {
        if (served.Count == 0) return;
        var next = new Dictionary<int, Serving>();
        foreach (var (old, s) in served)
        {
            int count = 0, one = -1;
            foreach (var (id, parent) in cameFrom)
                if (parent == old && weights[id] >= Crumb) { one = id; count++; }
            if (count == 1)
            {
                next.Add(one, s); // Renumbering a different cut preserves the whole arrangement.
                continue;
            }
            Separate(s, false);
            s.Changed = plateCut = true;
            foreach (var (id, parent) in cameFrom)
                if (parent == old && weights[id] >= Crumb) next.Add(id, new Serving(s.Layer, s.WasSolid, s.Unplate));
        }
        served = next;
    }

    // A small cut may end up inside a leg that was dragged across it. Once
    // the leg is let go, the small one slides out to the nearest free place.
    private (int Grain, int Tick)? beside;
    private readonly List<(int Grain, Vector3 By, int Left)> slipping = [];
    internal void ClearUnder(int grain)
    {
        int piece = PieceOf(grain);
        if (piece >= 0 && !Solid(piece)) ClearRockByDish(piece);
        beside = (grain, 0);
    }
    internal void SlipOut()
    {
        for (int i = slipping.Count - 1; i >= 0; i--)
        {
            var (grain, by, left) = slipping[i];
            int id = PieceOf(grain);
            if (id >= 0 && !IsServed(id) && id != NailedPiece) Shift(id, by);
            if (left <= 1 || id < 0) slipping.RemoveAt(i); else slipping[i] = (grain, by, left - 1);
        }
        if (beside is not { } look) return;
        beside = look.Tick >= 60 ? null : (look.Grain, look.Tick + 1);
        if (look.Tick is not (6 or 30 or 60) || slipping.Count > 0) return;
        int piece = PieceOf(look.Grain);
        if (piece < 0 || piece == NailedPiece || IsServed(piece)) return;
        var columns = new Dictionary<int, Dictionary<(int, int), (float Low, float High)>>();
        for (int n = 0; n < sampleCount; n++)
        {
            ref readonly var s = ref samples[n];
            int id = cells[s.Cell].Piece;
            if (id == NailedPiece || Pole?.On(id) != null) continue;
            var p = Blend(x, s.Cell, s.Lo, s.Hi);
            if (p.Y < BoardTop - .01f || p.Y > BoardTop + .25f || Math.Abs(p.X) > BoardHalf.X || Math.Abs(p.Z) > BoardHalf.Y) continue;
            if (!columns.TryGetValue(id, out var map)) columns[id] = map = [];
            var key = Column(p);
            var (lo, hi) = map.GetValueOrDefault(key, (9, -9));
            map[key] = (Math.Min(lo, p.Y), Math.Max(hi, p.Y));
        }
        if (!columns.TryGetValue(piece, out var large)) return;
        foreach (var (id, small) in columns)
        {
            if (id == piece || IsServed(id) || Solid(id) || small.Count * 2 > large.Count) continue;
            int inside = 0;
            foreach (var (key, own) in small)
                if (large.TryGetValue(key, out var other) && other.High > own.High + .004f) inside++;
            if (inside * 5 < small.Count * 2) continue; // it can still be seen and pressed
            // The nearest place where nothing else stands.
            Vector3? way = null;
            for (int ring = 1; ring <= 40 && way == null; ring++)
                for (int a = 0; a < 24 && way == null; a++)
                {
                    var (sin, cos) = MathF.SinCos(a * MathF.Tau / 24);
                    int dx = (int)MathF.Round(ring * cos), dz = (int)MathF.Round(ring * sin);
                    bool free = true;
                    foreach (var key in small.Keys)
                    {
                        var to = (key.Item1 + dx, key.Item2 + dz);
                        var at = new Vector3((to.Item1 + .5f) * .007f, BoardTop, (to.Item2 + .5f) * .007f);
                        if (Math.Abs(at.X) > BoardHalf.X - .03f || Math.Abs(at.Z) > BoardHalf.Y - .03f || Dish!.Over(at, .012f)) { free = false; break; }
                        foreach (var (o, map) in columns) if (o != id && map.ContainsKey(to)) { free = false; break; }
                        if (!free) break;
                    }
                    if (free) way = new(dx * .007f, 0, dz * .007f);
                }
            if (way is { } go)
                for (int n = 0; n < cellCount; n++)
                    if (cells[n].Alive && cells[n].Piece == id) { slipping.Add((cells[n].First, go / 10, 10)); break; }
            // What lay on top comes down onto the rock.
            if (way != null && Wake(piece)) Schedule();
        }
    }
}
