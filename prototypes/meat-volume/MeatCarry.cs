using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // A large cut stays asleep. Only the corners of its cells have to move.
    private readonly HashSet<int> solid = [], moved = [];
    private bool wholeCuts;
    internal bool Solid(int piece) => solid.Contains(piece);
    internal bool Moved(int[]? ids)
    {
        if (moved.Count != 0 && ids is not null)
            foreach (int id in ids) if (id >= 0 && moved.Contains(cells[id].Piece)) return true;
        return false;
    }
    internal void Drew() => moved.Clear();
    internal bool ReleasedBody => UsedSaw && !Nailed;
    internal bool Carrying => carry is not null;
    internal bool Dropping => falling.Count > 0;
    internal int FallTick { get; private set; }
    internal Vector3[][]? FacePoints;
    private RigidLoad? carry;
    private RigidLoad? bedDrag;
    private readonly List<RigidLoad> falling = [];

    private bool HasFace(int piece)
    {
        if (piece < 0 || faceRoots is null) return false;
        foreach (int grain in faceRoots) if (PieceOf(grain) == piece) return true;
        return false;
    }

    // Piece numbers change on every cut. Follow the children of a sleeping block.
    private void Refit(int[] weights, int previous, bool board)
    {
        if (!wholeCuts && Pole?.Occupied != true && served.Count == 0 && leafAnchor < 0) return;
        RefitServings(weights);
        var old = solid.ToArray();
        solid.Clear();
        int hanging = NailedPiece;
        foreach (var (piece, was) in cameFrom)
        {
            if (leafAnchor >= 0 && piece == PieceOf(leafAnchor) || IsServed(piece) || Pole?.On(piece) != null) { solid.Add(piece); continue; }
            if (!wholeCuts || piece == hanging || weights[piece] < Crumb) continue;
            if (was != previous && Array.IndexOf(old, was) < 0) continue;
            if (weights[piece] >= 120000 || HasFace(piece)) solid.Add(piece);
        }
        for (int n = 0; n < cellCount; n++)
        {
            ref var cell = ref cells[n];
            if (!cell.Alive) continue;
            if (solid.Contains(cell.Piece)) cell.Asleep = true;
            else if (board && Array.IndexOf(old, cameFrom[cell.Piece]) >= 0) cell.Asleep = false;
        }
    }

    private sealed class RigidLoad(int piece, Vector3 centre, int[] nodes)
    {
        internal readonly int Piece = piece;
        internal readonly Vector3 Start = centre;
        internal readonly int[] Nodes = nodes;
        internal Vector3 At = centre, End;
        internal Quaternion Turn = Quaternion.Identity, Target = Quaternion.Identity;
        internal Vector3 Low, High;
        internal bool Measured;
        internal Serving? Plate;
        internal Serving? FromDish;
        internal readonly List<(int Id, Vector3 Low, Vector3 High)> Resting = [];
    }

    private RigidLoad Take(int piece, Vector3 centre)
    {
        var seen = new bool[nodeCount];
        int count = 0;
        for (int n = 0; n < cellCount; n++)
        {
            if (!cells[n].Alive || cells[n].Piece != piece) continue;
            for (int k = 0; k < 8; k++)
            {
                int id = corners[n * 8 + k];
                if (!seen[id]) { seen[id] = true; count++; }
            }
        }
        int[] nodes = new int[count];
        for (int n = 0, j = 0; n < nodeCount; n++) if (seen[n]) nodes[j++] = n;
        return new(piece, centre, nodes);
    }

    // A piece sleeps or wakes as a whole. Reverse its flag temporarily to visit
    // shared nodes only once, including when a fresh cut is moved off the rim.
    private void Slide(int piece, Vector3 by)
    {
        // The hand can nudge a neighbouring piece or shrink the plate.
        // Reverse these translations too if the gesture is interrupted.
        if (origin is { } start && !start.Includes(piece))
            start.Nudges[piece] = start.Nudges.GetValueOrDefault(piece) + by;
        bool asleep = cells[piece].Asleep;
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece)
            for (int k = 0; k < 8; k++)
            {
                int c = corners[n * 8 + k];
                if (still[c] != asleep) continue;
                still[c] = !asleep; x[c] += by;
            }
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece)
            for (int k = 0; k < 8; k++) still[corners[n * 8 + k]] = asleep;
        foreach (var bone in Bones) if (cells[bone.Cell].Piece == piece) bone.Carry(Quaternion.Identity, default, by);
        for (int n = 0; n < sampleCount; n++) if (cells[samples[n].Cell].Piece == piece) samples[n].At += by;
        moved.Add(piece); metIn = -1;
    }

    private void Move(RigidLoad block, Quaternion turn, Vector3 to)
    {
        var by = Quaternion.Normalize(turn * Quaternion.Conjugate(block.Turn));
        var from = block.At;
        if (to == from && turn == block.Turn) return;
        var matrix = Matrix4x4.CreateFromQuaternion(by);
        matrix.Translation = to - Vector3.TransformNormal(from, matrix);
        foreach (int i in block.Nodes) x[i] = Vector3.Transform(x[i], matrix);
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive && cells[n].Piece == block.Piece) cells[n].Turn = Quaternion.Normalize(by * cells[n].Turn);
        foreach (var b in Bones) if (cells[b.Cell].Piece == block.Piece) b.Carry(by, from, to);
        for (int n = 0; n < sampleCount; n++)
        {
            ref var sample = ref samples[n];
            if (cells[sample.Cell].Piece != block.Piece || !sample.Placed) continue;
            sample.At = Vector3.Transform(sample.At, matrix);
            sample.Facing = Vector3.TransformNormal(sample.Facing, matrix);
        }
        block.At = to; block.Turn = turn;
        moved.Add(block.Piece); metIn = -1;
    }

    // Include the actual antler tips, ears and muzzle, plus the existing foot balls.
    internal (Vector3 Low, Vector3 High) BoundsOf(int piece, Quaternion turn, Vector3 about, bool drawn = true)
    {
        Vector3 low = new(9), high = new(-9);
        void Include(Vector3 point, float radius)
        {
            var p = Vector3.Transform(point - about, turn);
            low = Vector3.Min(low, p - new Vector3(radius));
            high = Vector3.Max(high, p + new Vector3(radius));
        }
        for (int n = 0; n < sampleCount; n++)
        {
            ref readonly var s = ref samples[n];
            if (cells[s.Cell].Piece == piece) Include(Blend(x, s.Cell, s.Lo, s.Hi), .0015f);
        }
        if (drawn && FacePoints is { } points)
            for (int i = 0; i < points.Length; i++)
                if (PieceOf(FaceGrain(i)) == piece && BoneOf(FaceGrain(i)) is { } b)
                    foreach (var at in points[i]) Include(b.ToWorld(at), .001f);
        if (drawn && tips is not null) for (int leg = 0; leg < tips.Length; leg++)
            if (PieceOf(tips[leg]) == piece && BoneOf(tips[leg]) is { } foot)
                foreach (var (ball, radius) in leg < 2 ? Foot : FrontFoot)
                    Include(foot.ToWorld(OnSide(ball, MeatKitchen.SideOfLeg(leg))), radius);
        return (low, high);
    }

    internal float FaceDeep()
    {
        float deep = 0;
        if (FacePoints is { } points)
            for (int i = 0; i < points.Length; i++)
                if (PieceOf(FaceGrain(i)) != NailedPiece && BoneOf(FaceGrain(i)) is { } b)
                    foreach (var at in points[i]) deep = Math.Max(deep, Under(b.ToWorld(at)).Deep);
        return deep;
    }

    // Remember the other resting pieces once per grip. Use the samples on the
    // stone, so a projecting antler or a hoof does not sweep the whole table.
    private void WatchRock(RigidLoad block)
    {
        block.Resting.Clear();
        var (mid, half) = MeatKitchen.HuntLay;
        var boxes = new Dictionary<int, (Vector3 Low, Vector3 High)>();
        int hung = NailedPiece;
        for (int i = 0; i < sampleCount; i++)
        {
            ref readonly var s = ref samples[i];
            ref readonly var cell = ref cells[s.Cell];
            if (cell.Piece == hung || cell.Piece == block.Piece || !cell.Asleep || IsServed(cell.Piece)) continue;
            var p = Blend(x, s.Cell, s.Lo, s.Hi);
            if (p.Y < BoardTop - .006f || p.Y > BoardTop + .16f) continue;
            var (lo, hi) = boxes.GetValueOrDefault(cell.Piece, (new(9), new(-9)));
            boxes[cell.Piece] = (Vector3.Min(lo, p), Vector3.Max(hi, p));
        }
        foreach (var (piece, box) in boxes)
        {
            var c = (box.Low + box.High) * .5f;
            if (Math.Abs(c.X - mid.X) < half.X && Math.Abs(c.Z - mid.Y) < half.Y)
                block.Resting.Add((piece, box.Low, box.High));
        }
    }

    private void Nudge(RigidLoad block, Vector3 to)
    {
        if (block.Resting.Count == 0 || to.Y + block.Low.Y > BoardTop + .022f) return;
        var (mid, half) = MeatKitchen.HuntLay;
        var d = to - block.At;
        for (int i = 0; i < block.Resting.Count; i++)
        {
            var (id, lo, hi) = block.Resting[i];
            if (!cells[id].Asleep || Vector3.Min(to + block.High, hi) - Vector3.Max(to + block.Low, lo)
                is not { X: > 0, Y: > 0, Z: > 0 }) continue;
            var delta = (lo + hi) - (2 * to + block.Low + block.High);
            float dx = d.X * delta.X > 0 ? d.X : 0, dz = d.Z * delta.Z > 0 ? d.Z : 0;
            dx = Math.Clamp(dx, Math.Min(0, mid.X - half.X - lo.X), Math.Max(0, mid.X + half.X - hi.X));
            dz = Math.Clamp(dz, Math.Min(0, mid.Y - half.Y - lo.Z), Math.Max(0, mid.Y + half.Y - hi.Z));
            var by = new Vector3(dx, 0, dz);
            if (by.LengthSquared() < 1e-9f) continue;
            if (Dish is { LongPlate: true } dish && AcrossRim(dish, lo + by, hi + by)) continue;
            Slide(id, by);
            block.Resting[i] = (id, lo + by, hi + by);
        }
    }

    private Vector3 FreePlace(RigidLoad block, Vector3 lo, Vector3 hi)
    {
        var want = OnRock(lo, hi, block.At, BoardTop);
        // A long plate frees the space formerly reserved for the small bowl.
        if (Dish is { LongPlate: true })
        {
            var centre = block.At + (lo + hi) * .5f;
            var edge = BoardHalf - new Vector2(.035f);
            if (Math.Abs(centre.X) <= edge.X + .005f && Math.Abs(centre.Z) <= edge.Y + .005f)
                want = block.At with { Y = BoardTop - lo.Y };
        }
        var best = want;
        float least = Cost(want);
        if (least > 0)
            for (int x = -8; x <= 8; x++) for (int z = -6; z <= 6; z++)
            {
                var at = OnRock(lo, hi, want + new Vector3(x * .056f, 0, z * .042f), BoardTop);
                float cost = Cost(at);
                if (cost < least) (best, least) = (at, cost);
            }
        return best;
        float Cost(Vector3 at)
        {
            float cost = Vector3.Distance(want, at);
            foreach (var (_, low, high) in block.Resting)
            {
                var over = Vector3.Min(at + hi - low, high - at - lo);
                cost += 6 * Math.Max(0, Math.Min(over.X, over.Z) + .005f);
            }
            return cost;
        }
    }

    private static Vector3 OnRock(Vector3 low, Vector3 high, Vector3 at, float top)
    {
        var (mid, half) = MeatKitchen.HuntLay;
        var offset = new Vector2(low.X + high.X, low.Z + high.Z) * .5f;
        var room = Vector2.Max(Vector2.Zero, half - new Vector2(high.X - low.X, high.Z - low.Z) * .5f - new Vector2(.004f));
        var centre = Vector2.Clamp(new Vector2(at.X, at.Z) + offset, mid - room, mid + room) - offset;
        return new(centre.X, top - low.Y, centre.Y);
    }

    private void Land(RigidLoad block)
    {
        var (low, high) = BoundsOf(block.Piece, Quaternion.Identity, block.At);
        Move(block, block.Turn, OnRock(low, high, block.At, BoardTop));
        ClearRockByDish(block.Piece);
    }

    // Keep the workshop layout intact until the finger is lifted. Move the same
    // nodes and bones as a normal carry, without the rock's minimum hand height.
    internal void MoveFromBed(int piece, Vector3 centre, Vector3 target)
    {
        bedDrag ??= Take(piece, centre);
        Move(bedDrag, Quaternion.Identity, target);
    }

    internal void EndBedDrag(bool rock)
    {
        if (bedDrag is not { } block) return;
        bedDrag = null;
        if (rock) RestOnRock(block);
        else Move(block, Quaternion.Identity, block.Start);
    }

    // A head stays rigid. Find a nearby stable resting plane rather than
    // balancing it on the lowest antler or the tip of the muzzle.
    private Quaternion HeadRest(int piece)
    {
        if (HuntScene?.Make is not { Wild:true } || !UsedSaw || SkullGrain < 0 ||
            PieceOf(SkullGrain) != piece || piece == NailedPiece) return Quaternion.Identity;
        Vector3 centre = default;
        int grains = 0;
        for (int i = 0; i < cellCount; i++)
        {
            ref readonly var c = ref cells[i];
            if (!c.Alive || c.Piece != piece) continue;
            // A cut including the chest is a whole forequarter.
            if (Uncut(c.First).X >= -.34f) return Quaternion.Identity;
            centre += At(c.First) * c.Grains;
            grains += c.Grains;
        }
        if (grains == 0) return Quaternion.Identity;
        centre /= grains;
        var points = ServingPoints(piece, out _);
        // With a horizontal rock the height of the centre of mass is the
        // largest downward projection relative to it. Minimise that height.
        var down = -Vector3.UnitY;
        float height = float.MaxValue;
        void Try(Vector3 d)
        {
            float h = 0;
            foreach (var p in points)
            {
                h = Math.Max(h, Vector3.Dot(p - centre, d));
                if (h >= height) return;
            }
            down = d;
            height = h;
        }
        Try(down);
        for (float step = .32f; step > .002f; step *= .5f)
        {
            var axis = down;
            for (int j = 0; j < 8; j++)
            {
                var (s, c) = MathF.SinCos(j * MathF.PI / 4);
                Try(Vector3.Normalize(axis + new Vector3(s * step, 0, c * step)));
            }
        }
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(down, -Vector3.UnitY), 1 - down.Y));
    }

    private void RestOnRock(RigidLoad block, (Vector3 Low, Vector3 High)? bounds = null)
    {
        var turn = HeadRest(block.Piece);
        var (lo, hi) = turn == Quaternion.Identity && bounds.HasValue ? bounds.Value :
            BoundsOf(block.Piece, turn, block.At);
        WatchRock(block);
        var place = FreePlace(block, lo, hi);
        if (block.FromDish != null && Dish is { LongPlate: false } bowl)
            place = LeftOfBowl(bowl, place, lo, hi);
        Move(block, Quaternion.Normalize(turn * block.Turn), place);
        ClearRockByDish(block.Piece);
    }

    private void SetDown()
    {
        if (carry is not { } block) return;
        if (block.Plate is { } serving)
        {
            Move(block, block.Target, block.End);
            served[block.Piece] = serving;
            PlateShadeDirty = true;
            carry = null;
            if (spansRim) SpaceForDish(-1);
            return;
        }
        if (block.FromDish is { } old && Vector2.DistanceSquared(new(block.Start.X, block.Start.Z), new(block.At.X, block.At.Z)) < .00001f)
        {
            // Turning a plated cut keeps it on the plate, even on its overhanging side.
            var back = Quaternion.Normalize(block.Turn * old.Unplate * Quaternion.Conjugate(block.Turn));
            served[block.Piece] = new Serving(++nextLayer, old.WasSolid, back);
            carry = null;
            Restack(nextLayer);
            FitTurnedPlate(served[block.Piece]);
            return;
        }
        var (lo, hi) = BoundsOf(block.Piece, Quaternion.Identity, block.At);
        var size = new Vector2(hi.X - lo.X, hi.Z - lo.Z);
        var at = new Vector2(block.At.X, block.At.Z);
        if (Net is { } net && Vector2.DistanceSquared(net.Middle, at) < .14f * .14f &&
            size.X <= 2 * net.Half.X && size.Y <= 2 * net.Half.Y)
        {
            var centre = net.Middle - new Vector2(lo.X + hi.X, lo.Z + hi.Z) * .5f;
            Move(block, block.Turn, new(centre.X, PlateTop - lo.Y, centre.Y));
        }
        else if (Dish is { } dish && HuntScene == null && dish.Over(block.At) && size.Length() <= 2 * MeatDish.Edge)
        {
            var centre = dish.Middle - new Vector2(lo.X + hi.X, lo.Z + hi.Z) * .5f;
            Move(block, block.Turn, new(centre.X, dish.Floor - lo.Y, centre.Y));
        }
        else
        {
            RestOnRock(block, (lo, hi));
        }
        carry = null;
        if (block.FromDish != null) FreeSmall(block.Piece);
    }

    // At the final stroke the two banks fall separately. Neither waits for a pull.
    internal void LetFall(int body, int tip, Quaternion hung)
    {
        nailed = -1;
        FallTick = 0;
        Start(body, false);
        Start(tip, true);
        void Start(int grain, bool end)
        {
            int piece = PieceOf(grain);
            if (piece < 0 || falling.Any(q => q.Piece == piece)) return;
            var box = BoundsOf(piece, Quaternion.Identity, default, false);
            var block = Take(piece, (box.Low + box.High) * .5f);
            block.Target = Quaternion.Normalize(Quaternion.Conjugate(hung));
            var (lo, hi) = BoundsOf(piece, block.Target, block.At);
            var aim = end ? new Vector3(.16f, 0, .235f) : new Vector3(-.14f, 0, -.065f);
            aim -= (lo + hi) * .5f;
            block.End = OnRock(lo, hi, aim, BoardTop);
            falling.Add(block);
        }
    }

    internal bool DropStep()
    {
        if (!Dropping) return false;
        float t = Math.Min(1, ++FallTick / (HuntScene == null ? 40f : 32f));
        foreach (var block in falling)
        {
            float u = t * t * (3 - 2 * t);
            var turn = Quaternion.Slerp(Quaternion.Identity, block.Target, u);
            var at = Vector3.Lerp(block.Start, block.End, u);
            at.Y = float.Lerp(block.Start.Y, block.End.Y, t * t);
            var (low, _) = BoundsOf(block.Piece, turn * Quaternion.Conjugate(block.Turn), block.At);
            at.Y = Math.Max(at.Y, BoardTop - low.Y);
            Move(block, turn, at);
            if (t >= 1) Land(block);
        }
        if (t < 1) return false;
        falling.Clear();
        return true;
    }
}
