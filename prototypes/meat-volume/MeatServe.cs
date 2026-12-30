using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // A serving belongs to the plate even when its centre lies beyond the rim.
    // Cache the top of each occupied column. No contact solver runs on a resting pile.
    private sealed partial class Serving(int layer, bool wasSolid, Quaternion unplate)
    {
        internal int Layer = layer;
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
    internal IEnumerable<(int Piece, int Grain)> LiveCells()
    {
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive) yield return (cells[n].Piece, cells[n].First);
    }
    internal bool ServingNow => carry?.Plate != null;
    internal (Vector3 Low, Vector3 High) DishBounds()
    {
        var d = Dish!;
        Vector3 lo = new(d.Middle.X - MeatDish.Edge, d.Base, d.Middle.Y - MeatDish.Edge);
        Vector3 hi = new(d.Middle.X + MeatDish.Edge, d.Base + MeatDish.Rim, d.Middle.Y + MeatDish.Edge);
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
        var scene = Pole!.Scene;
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
        else if (d.Over(p, .002f)) y = Math.Max(y, d.Base + MeatDish.Rim);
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

    // Use an actual meat grain near the middle of the cut. On a carcass
    // choose the chest, regardless of how far the antlers or hooves project.
    private Vector3 PlateAnchor(int piece, Vector3 centre, Matrix4x4 pose, out bool headOnly)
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
        headOnly = shoulders == 0 && HasFace(piece) && served.Count == 0;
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

    internal (Quaternion Turn, Vector3 At) Serve(int grain)
    {
        int piece = PieceOf(grain);
        LiftServing(piece);
        var points = ServingPoints(piece, out int flesh);
        Vector3 centre = default;
        for (int n = 0; n < flesh; n++) centre += points[n];
        centre /= flesh;
        var turn = FlatServing(piece, points, flesh, centre);
        var matrix = Matrix4x4.CreateFromQuaternion(turn);
        var lo = new Vector3(9); var hi = new Vector3(-9);
        // The support search owns this list. Rotate it in place rather than
        // allocating a second copy of the entire animal.
        for (int n = 0; n < points.Count; n++)
        {
            var p = points[n] = Vector3.TransformNormal(points[n] - centre, matrix);
            lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
        }
        var focus = PlateAnchor(piece, centre, matrix, out bool headOnly);
        // The longer end points towards the free side of the board.
        float pivot = headOnly ? 0 : focus.X;
        if (hi.X - pivot > pivot - lo.X && hi.X - pivot > .18f)
        {
            turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) * turn;
            for (int n = 0; n < points.Count; n++) points[n] *= new Vector3(-1, 1, -1);
            focus *= new Vector3(-1, 1, -1);
            (lo.X, hi.X, lo.Z, hi.Z) = (-hi.X, -lo.X, -hi.Z, -lo.Z);
        }
        var d = Dish!;
        int layer = ++nextLayer;
        // A head on its own keeps its original framing, including the antlers.
        float cx = headOnly ? Math.Min(d.Middle.X, BoardHalf.X - .006f - hi.X) : d.Middle.X - focus.X;
        float cz = d.Middle.Y - (headOnly ? (lo.Z + hi.Z) * .5f : focus.Z);
        Vector3 target = default;
        float tilt = 0, height = float.MaxValue;
        // Balance the overhang against the plate. Prefer a lower seat beside
        // a horn or a ridge of the preceding layer, keeping meat over the bowl.
        int tries = served.Count > 0 ? 9 : 1;
        int stride = Math.Max(1, flesh / (tries > 1 ? 900 : 2000));
        for (int i = 0; i < tries; i++)
        {
            var origin = new Vector3(cx, 0, cz);
            float left = -.34f, right = .34f;
            if (i > 0)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
                origin += new Vector3(.046f * cos, 0, .046f * sin);
            }
            int steps = origin.X + lo.X < d.Middle.X - MeatDish.Edge && origin.X + hi.X > d.Middle.X - MeatDish.Edge ? 8 : 1;
            for (int j = 0; j < steps; j++)
            {
                float a = (left + right) * .5f;
                var (s, c) = MathF.SinCos(a);
                var offset = origin;
                if (!headOnly) offset.X += focus.X * (1 - c) + focus.Y * s;
                float rock = -9, plate = -9, highest = -9, edge = -9;
                for (int n = 0; n < points.Count; n += n < flesh ? stride : 3)
                {
                    var v = points[n];
                    var p = offset + new Vector3(v.X * c - v.Y * s, v.X * s + v.Y * c, v.Z);
                    float lift = SupportHeight(p, layer) - p.Y;
                    highest = Math.Max(highest, lift);
                    // Tilt an overhanging muzzle or hoof clear of the stone's
                    // edge. Only real surfaces below the load can support it.
                    if (!headOnly && (Math.Abs(p.X) > BoardHalf.X || Math.Abs(p.Z) > BoardHalf.Y))
                    {
                        edge = Math.Max(edge, BoardTop - p.Y);
                        if (p.X > d.Middle.X) plate = Math.Max(plate, BoardTop - p.Y);
                        else rock = Math.Max(rock, BoardTop - p.Y);
                    }
                    if (d.Over(p, .002f)) plate = Math.Max(plate, lift);
                    else if (steps == 1 || p.X < d.Middle.X - MeatDish.Edge) rock = Math.Max(rock, lift);
                }
                float cost = headOnly ? Math.Max(rock, plate) : highest;
                if (edge > highest) cost += 4 * (edge - highest);
                if (steps > 1 && rock > -9 && plate > -9) cost += Math.Abs(rock - plate);
                if (i > 0) cost += .002f;
                if (cost < height) (height, tilt, target) = (cost, a, offset);
                if (rock > plate) right = a; else left = a;
            }
        }
        var incline = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, tilt);
        turn = Quaternion.Normalize(incline * turn);
        var seat = new Serving(layer, Solid(piece), Quaternion.Conjugate(turn));
        matrix = Matrix4x4.CreateFromQuaternion(incline);
        matrix.Translation = target;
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

    private float Clearance(int piece) => Pole!.Scene.Hidden7(piece) ? .003f : .0016f;
    internal void SettleCuts()
    {
        if (!plateCut) return;
        plateCut = false;
        Restack(0);
    }
    internal void LiftServing(int piece)
    {
        if (!served.TryGetValue(piece, out var old)) return;
        Separate(old);
        served.Remove(piece);
        if (served.Count > 0) Restack(old.Layer + 1, old);
    }
    private void Restack(int from, Serving? removed = null)
    {
        foreach (var (piece, seat) in served.OrderBy(q => q.Value.Layer))
        {
            if (seat.Layer < from) continue;
            if (seat.Manual)
            {
                // A missing support is the only reason to lower an arrangement.
                if (seat.Below is { } baseSeat && (baseSeat == removed || baseSeat.Changed))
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
    internal void ClearUnder(int grain) => beside = (grain, 0);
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
