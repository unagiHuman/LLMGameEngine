using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

// Cells rest at angle zero. Meat, hide, feet, rope and the fire all use the same rotation.
internal sealed partial class MeatPole(MeatScene scene)
{
    internal const int FixFrames = 64;
    internal const float Post = .805f, End = .91f, Radius = .0105f, Height = .385f;
    private const float Limit = Post - .044f, Gap = .022f;
    // Only the original fixed fire sits on the lower terrace behind the grate.
    internal const float Drop = .39f, NearEdge = -.90f, FarEdge = -1.84f;
    internal static float Lower(float z) { float t = Math.Clamp((NearEdge - z) / (NearEdge - FarEdge), 0, 1); return Drop * t * t * (3 - 2 * t); }
    internal Vector3 Centre { get; } = scene.Fire!.Wild ? scene.Make!.RoastCentre :
        new(.29f, scene.Fire.Ground + Height - Drop, -2.115f);
    internal Vector3 Handle => Centre + Vector3.UnitX * .879f;
    internal Vector3 Coal => Centre - Vector3.UnitY * (Height - .042f);
    internal MeatScene Scene => scene;
    private readonly MeatSoft soft = scene.Soft;
    internal sealed class Load(int grain)
    {
        internal readonly int Grain = grain;
        internal bool Tied, Body, Whole, Ready, Prepared, Hair;
        internal float Left, Right, Low, High, Reach, Mass;
        internal int Ticks;
        internal Vector3 From, To;
        internal Quaternion Turn;
        internal float Progress => Ticks * (108f / FixFrames);
        internal readonly List<Binding> Ties = [];
        internal readonly Dictionary<int, Matrix4x4> Ankles = [];
        internal readonly MeatGauge.Lump Card = new() { Anchor = grain };
        internal MeatHeat.Roast Heat = null!;
    }
    internal readonly List<Load> Loads = [];
    internal int Revision { get; private set; }
    internal int BeltRevision { get; private set; }
    internal Load? Fitting { get; private set; }
    internal bool Busy => Fitting != null;
    internal bool Auto;
    internal float SpinRate { get; private set; }
    internal float Angle { get; private set; }
    internal Matrix4x4 Rotation { get; private set; } = Matrix4x4.Identity;
    internal bool Occupied => Loads.Count != 0;
    internal float Press(Vector3 p)
    {
        if (MathF.Abs(p.Z - Centre.Z) > Height) return 0;
        float distance = 1;
        foreach (var l in Loads)
        {
            if (!l.Hair || !l.Tied || p.X < Centre.X + l.Left || p.X > Centre.X + l.Right) continue;
            foreach (var tie in l.Ties)
                distance = Math.Min(distance, MathF.Abs(p.X - Centre.X - tie.Path[tie.Path.Length / 2].X));
        }
        return 1 - Ease((distance - .009f) / .012f);
    }
    internal float Sizzle
    {
        get { float amount = 0; foreach (var item in Loads) amount += item.Heat?.Sizzle ?? 0; return amount; }
    }
    internal Load? On(int piece)
    {
        if (piece >= 0) foreach (var item in Loads) if (soft.PieceOf(item.Grain) == piece) return item;
        return null;
    }
    internal Vector3 Middle(Load item) => Centre + Vector3.UnitX * ((item.Low + item.High) * .5f);
    internal void Roll(float by)
    {
        Angle = MathF.IEEERemainder(Angle + by, MathF.Tau);
        Rotation = Matrix4x4.CreateRotationX(Angle, Centre);
    }
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    internal Matrix4x4 Pose(Load item)
    {
        if (Fitting != item) return Rotation;
        if (item.Progress >= 54)
        {
            if (item.Tied || Loads.Count == 1) return Rotation;
            return Matrix4x4.CreateTranslation(Vector3.UnitX * ((item.High - item.Low + .014f) * (1 - Ease((item.Progress - 54) / 48f)))) * Rotation;
        }
        float t = Ease(item.Progress / 54f);
        var spin = Quaternion.CreateFromAxisAngle(Vector3.UnitX, Angle);
        var to = Centre + Vector3.Transform(item.To - Centre, spin);
        if (!item.Tied && Loads.Count > 1) to.X += item.High - item.Low + .014f;
        var at = Vector3.Lerp(item.From, to, t);
        at.Y += (item.Whole ? .095f : .19f) * 4 * t * (1 - t);
        return Matrix4x4.CreateTranslation(-item.To) *
            Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(Quaternion.Conjugate(item.Turn), spin, t)) *
            Matrix4x4.CreateTranslation(at);
    }
    internal Matrix4x4 PoseFor(int grain) => On(soft.PieceOf(grain)) is { } item ? Pose(item) : Matrix4x4.Identity;
    internal Matrix4x4 Leg(int leg, Matrix4x4 foot)
    {
        if (On(soft.PieceOf(soft.FootGrain(leg))) is not { } item) return foot;
        if (!item.Ankles.TryGetValue(leg, out var folded)) return foot * Pose(item);
        if (item.Progress < 54)
        {
            var root = scene.Kitchen!.LegAt(leg, 0).At;
            var a = Quaternion.CreateFromRotationMatrix(foot);
            var b = Quaternion.CreateFromRotationMatrix(folded);
            folded = Matrix4x4.CreateTranslation(-root) *
                Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(a, b, Ease((item.Progress - 7) / 47f))) *
                Matrix4x4.CreateTranslation(Vector3.Transform(root, foot));
        }
        return folded * Pose(item);
    }

    internal bool CanPierce(int grain) => Piercing(grain) != null;

    private (Quaternion Turn, Vector3 Mid)? Piercing(int grain)
    {
        int piece = soft.PieceOf(grain);
        if (piece < 0 || soft.HasBone(piece) || soft.ThermalCells(piece).Any(q => q.Bone > 0)) return null;
        var p = soft.At(grain);
        var along = soft.LongAxis(piece, soft.LevelTurn(piece), p, true);
        return scene.FindBore(piece, p, along);
    }
    private float? Space(float width, float want)
    {
        float left = -Limit, best = float.PositiveInfinity;
        float? centre = null;
        void Between(float right)
        {
            if (right - left < width) return;
            float at = Math.Max(left + width / 2, Math.Min(want, right - width / 2));
            float distance = Math.Abs(at - want);
            if (distance < best) (centre, best) = (at, distance);
        }
        foreach (var item in Loads.OrderBy(l => l.Left)) { Between(item.Left - Gap); left = item.Right + Gap; }
        Between(Limit);
        return centre;
    }
    internal bool Mount(int grain, bool tie, bool fromTree, float want, bool checkOnly = false)
    {
        int piece = soft.PieceOf(grain);
        if (piece < 0 || Busy || On(piece) != null) return false;
        var kitchen = scene.Kitchen!;
        if (fromTree && !checkOnly)
        {
            soft.FindEnds();
            scene.PrepareFace();
            scene.PrepareForefoot();
        }
        var bore = tie || fromTree ? null : Piercing(grain);
        tie = bore == null;
        var turn = fromTree ? Quaternion.Conjugate(kitchen.LoinSet.Turn) : bore?.Turn ?? soft.LevelTurn(piece);
        var p = soft.At(grain);
        var (lo, hi) = soft.BoundsOf(piece, turn, p, false);
        if (hi.X < lo.X) return false;
        bool body = tie && hi.X - lo.X > .35f;
        if (!body && tie)
        {
            turn = soft.LongAxis(piece, turn, p, tie);
            (lo, hi) = soft.BoundsOf(piece, turn, p, false);
        }
        var (outerLo, outerHi) = soft.BoundsOf(piece, turn, p);
        float width = Math.Max(.05f, outerHi.X - outerLo.X + (body ? .056f : .024f));
        if (Space(width, want) is not { } at) return false;
        if (checkOnly) return true;
        var mid = (lo + hi) * .5f;
        mid.X = (outerLo.X + outerHi.X) * .5f;
        if (body)
        {
            // Axis through the rib cage, just below the spine.
            var spine = Vector3.Transform(soft.ReferencePoint(grain, new(0, 0, -.018f)) - p, turn);
            mid.Y = Math.Clamp(spine.Y, lo.Y, hi.Y);
            mid.Z = Math.Clamp(spine.Z, lo.Z, hi.Z);
        }
        else if (tie)
        {
            // Seat the rod in the shallow groove left by the tightened cords.
            mid.Y = hi.Y + Radius - Math.Min(.008f, .23f * (hi.Y - lo.Y));
        }
        else mid = bore!.Value.Mid with { X = mid.X };
        var item = new Load(grain)
        {
            From = p, Turn = turn, To = Centre + new Vector3(at, 0, 0) - mid,
            // Initial framing uses the measured bounds until Prepare scans the shell.
            Reach = new Vector2(Math.Max(mid.Y - outerLo.Y, outerHi.Y - mid.Y),
                Math.Max(mid.Z - outerLo.Z, outerHi.Z - mid.Z)).Length(),
            Low = at + lo.X - mid.X, High = at + hi.X - mid.X,
            Left = at - width / 2, Right = at + width / 2, Body = body, Whole = fromTree || scene.Fire!.Wild, Tied = tie,
            Hair = scene.Hidden7(piece) || fromTree && scene.Hides.Any(h => !h.Stripped)
        };
        scene.CookOn(true);
        soft.LiftServing(piece);
        soft.PinAt(piece, turn, p, item.To, fromTree);
        if (fromTree) scene.TransferCoat(piece);
        Loads.Add(item); Revision++;
        Fitting = item;
        preparation = Prepare(item, piece).GetEnumerator();
        return true;
    }
    private IEnumerator<int>? preparation;
    private IEnumerable<int> Prepare(Load item, int piece)
    {
        yield return 0; // do not scan the shell in the input frame
        var shell = soft.PoleShell(piece, Centre);
        item.Reach = MathF.Sqrt(shell.Max(q => q.Y * q.Y + q.Z * q.Z));
        yield return 0;
        if (item.Tied) foreach (var stage in Bind(item, shell)) yield return stage;
        if (item.Ankles.Count != 0)
        {
            item.Left = Math.Min(item.Left, shell.Min(q => q.X) - .002f);
            item.Right = Math.Max(item.Right, shell.Max(q => q.X) + .002f);
        }
        if (item.Hair && item.Tied) BeltRevision++;
        Revision++;
        shell.Clear();
        item.Heat = scene.Heat.PutOnPole(item, Centre);
        foreach (var stage in item.Heat.Prepare()) yield return stage;
        item.Card.Piece = piece;
        item.Card.Top = Middle(item) + new Vector3(0, item.Reach, 0);
        item.Card.Core = item.Card.Mean = scene.Heat.Room;
        item.Card.Grams = item.Mass;
        ropes = null;
        item.Prepared = true;
    }
    internal void Remove(Load item, bool plate)
    {
        if (Busy || !Loads.Remove(item)) return;
        if (item.Hair && item.Tied) BeltRevision++;
        Revision++; ropes = null;
        scene.CookOn(true);
        if (!plate) soft.DownFromPole(soft.PieceOf(item.Grain), item.Body);
        if (!Occupied) { Auto = false; Roll(-Angle); }
    }
    internal bool Step(int ticks, out float heatAngle)
    {
        heatAngle = Angle;
        SpinRate = 0;
        if (Fitting is { } item)
        {
            if (preparation != null && !preparation.MoveNext())
            {
                preparation.Dispose();
                preparation = null;
            }
            // Binding precedes heat preparation. The latter may continue while the rope winds.
            if (item.Ticks == FixFrames - 1 && !item.Prepared) return false;
            if (++item.Ticks < FixFrames) return false;
            Fitting = null; ropes = null; Revision++;
            return true;
        }
        // Heat samples the orientation at the start of each slice. Only
        // advance this inexpensive crank, not the load meshes or physics.
        for (int i = 0; Auto && i < ticks; i++)
        {
            float pull = 0, weight = 0;
            Vector2 bias = default;
            foreach (var l in Loads)
            {
                pull += Math.Min(1, l.Mass / 1600) * MathF.Sin(Angle + l.Left * 6);
                bias += l.Heat.TurnWeight * l.Heat.HotSide;
                weight += l.Heat.TurnWeight;
            }
            // Linger with the palest side of a small cut facing the fire.
            float dwell = 0;
            if (bias != default)
            {
                var (sin, cos) = MathF.SinCos(Angle);
                dwell = .46f * Vector2.Dot(bias, new(cos, -sin)) / Math.Max(.10f * weight, bias.Length());
            }
            float step = MathF.Tau / 480 * (1 + .075f * Math.Clamp(pull, -1, 1) - dwell);
            SpinRate = step / MeatSoft.StepTime;
            Roll(step);
            if (i == 0) heatAngle = Angle;
        }
        return false;
    }

    internal bool Near(Vector2 at, Func<Vector3, Vector2> screen, bool finger, out bool handle, out Load? food, bool carrying = false)
    {
        Vector2 wide = new(16f / 9, 1);
        float GapTo(Vector3 a, Vector3 b)
        {
            var x = screen(a) * wide; var e = screen(b) * wide - x;
            var d = at * wide - x;
            return (d - e * Math.Clamp(Vector2.Dot(d, e) / MathF.Max(1e-9f, e.LengthSquared()), 0, 1)).Length();
        }
        var arm = Vector3.TransformNormal(Vector3.UnitY * .095f, Rotation);
        food = null;
        handle = GapTo(Handle - arm, Handle + arm) < (finger ? .031f : .019f);
        if (handle) return true;
        float best = float.MaxValue;
        foreach (var l in Loads)
        {
            float d = GapTo(Centre + Vector3.UnitX * l.Low, Centre + Vector3.UnitX * l.High);
            float r = (screen(Middle(l) + Vector3.UnitY * l.Reach) - screen(Middle(l))).Length();
            float edge = finger ? .032f : .016f;
            if (d >= best || d >= r + edge) continue;
            if (!carrying && d > edge && l.Prepared)
            {
                var (eye, way) = scene.Ray(at);
                var back = Matrix4x4.CreateRotationX(-Angle);
                float radius = .009f + Vector3.Distance(eye, Middle(l)) * 2 * MathF.Tan(MeatScene.Fov / 2) * edge;
                if (!l.Heat.NearSurface(Vector3.TransformNormal(eye - Centre, back), Vector3.TransformNormal(way, back), radius)) continue;
            }
            (best, food) = (d, l);
        }
        if (food != null) return true;
        if (GapTo(Centre - Vector3.UnitX * End, Centre + Vector3.UnitX * End) <
            (carrying ? .052f : finger ? .022f : .013f)) return true;
        // In the clearing the player can still grab the fuel below the shaft.
        if (scene.Fire!.Wild) return false;
        if (GapTo(Coal - Vector3.UnitX * .70f, Coal + Vector3.UnitX * .70f) <
            (carrying ? .060f : finger ? .039f : .030f)) return true;
        if (carrying)
        {
            for (int i = 1; i < 5; i++)
            {
                var p = Vector3.Lerp(Centre, Coal, i / 5f);
                if (GapTo(p - Vector3.UnitX * Post, p + Vector3.UnitX * Post) < .049f) return true;
            }
        }
        else foreach (var flame in scene.Fire!.PoleFlames(this))
        {
            var p = flame.At;
            float width = Vector2.Distance(screen(p) * wide, screen(p + Vector3.UnitX * flame.Wide * .36f) * wide);
            if (GapTo(p, p + Vector3.UnitY * (flame.Tall * .82f)) < width + (finger ? .012f : .006f)) return true;
        }
        return false;
    }
}

public sealed partial class MeatSoft
{
    internal MeatPole? Pole;
    internal Vector3 HemRoot(int grain) => Uncut(grain).ToVector3();
    internal Vector3 HemVector(int cell, Vector3 v) => Vector3.Transform(v, cells[cell].Turn);
    private HashSet<int>? trimmings;
    internal int ChipsDropped { get; private set; }
    internal bool Trimming(int piece) => trimmings != null && trimmings.Any(i => PieceOf(i) == piece);

    // A closed pull may leave more than one island. Only the one in the
    // hand and the deliberately tabbed portions may stay up in the air.
    internal void DropTrimmings(int heldGrain, List<Portion> raised)
    {
        if (!Nailed) return;
        var keep = new HashSet<int> { NailedPiece, PieceOf(heldGrain) };
        foreach (var part in raised) if (part.Tab != null) keep.Add(PieceOf(part.Grain));
        bool changed = false;
        for (int n = 0; n < cellCount; n++)
        {
            var cell = cells[n];
            int piece = cell.Piece;
            if (!cell.Alive || !keep.Add(piece) || Solid(piece)) continue;
            var (lo, hi) = BoundsOf(piece, Quaternion.Identity, default, false);
            var centre = (lo + hi) * .5f;
            if (lo.Y < BoardTop + .035f || centre.X < -1 || centre.Z > -BoardHalf.Y + .04f || centre.Z < -.9f) continue;
            if (Trimming(piece) && !cell.Asleep) continue;
            // The offcut comes forwards with the pull, then drops onto the stone.
            var block = Take(piece, centre);
            float time = MathF.Sqrt(2 * (lo.Y - BoardTop) / Math.Max(.1f, -Gravity.Y));
            var end = new Vector3(Math.Clamp(centre.X, -.59f, .27f), centre.Y, -.154f);
            var speed = (end - centre) / Math.Max(.13f, time);
            foreach (int id in block.Nodes) v[id] = speed;
            (trimmings ??= []).Add(cell.First);
            Wake(piece);
            ChipsDropped++;
            changed = true;
        }
        if (changed) Schedule();
    }

    internal bool RoastFoot(int piece)
    {
        if (piece < 0 || PoleHeat == null || !UsedSaw || tips == null) return false;
        foreach (int i in tips) if (PieceOf(i) == piece && PoleHeat.Roasted(i)) return true;
        return false;
    }
    internal float HoofOverlap(int piece)
    {
        if (!RoastFoot(piece)) return 0;
        float depth = 0;
        for (int l = 0; l < tips!.Length; l++)
        {
            if (PieceOf(tips[l]) != piece || BoneOf(tips[l]) is not { } bone) continue;
            foreach (var (ball, radius) in l < 2 ? Foot : FrontFoot)
            {
                var p = bone.ToWorld(OnSide(ball, MeatKitchen.SideOfLeg(l))) - Vector3.UnitY * radius;
                if (Math.Abs(p.X) <= BoardHalf.X && Math.Abs(p.Z) <= BoardHalf.Y)
                    depth = Math.Max(depth, BoardTop - p.Y);
                if (Dish?.Rest(p, piece) is { } wood) depth = Math.Max(depth, wood.High - p.Y);
            }
        }
        return depth;
    }
    internal void SupportFeet()
    {
        if (PoleHeat == null || !UsedSaw || tips == null || Holding || Dropping || Knife != null || Braced) return;
        foreach (int i in tips)
        {
            int piece = PieceOf(i);
            if (piece < 0 || piece == NailedPiece || Solid(piece) || !PoleHeat.Roasted(i)) continue;
            float depth = HoofOverlap(piece);
            if (depth < .002f) continue;
            // Correct residual penetration after the bone solver, without
            // turning positional correction into an upward impulse.
            var block = Take(piece, At(i));
            Move(block, Quaternion.Identity, block.At + Vector3.UnitY * depth);
            foreach (int id in block.Nodes) v[id].Y = Math.Max(0, v[id].Y);
        }
    }
    internal void FindEnds()
    {
        SawTips();
        foreach (var b in Bones) if (cells[b.Cell].Piece == NailedPiece) { b.Begin(cells[b.Cell].Turn); b.Match(x); }
    }
    internal Quaternion LevelTurn(int piece)
    {
        foreach (var b in Bones) if (cells[b.Cell].Piece == piece) return Quaternion.Conjugate(b.Pose.Turn);
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) return Quaternion.Conjugate(cells[n].Turn);
        return Quaternion.Identity;
    }
    // The bone already defines the length of a shank. For boneless cuts
    // use the principal direction of the flesh, then rest the broad side flat.
    internal Quaternion LongAxis(int piece, Quaternion level, Vector3 about, bool tie)
    {
        var points = new List<Vector3>();
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive && cells[n].Piece == piece)
                points.Add(Vector3.Transform(Middle(x, n) - about, level));
        if (points.Count < 2) return level;
        var centre = points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Count;
        if (!HasBone(piece))
        {
            var axis = points.MaxBy(p => Vector3.DistanceSquared(p, centre)) - centre;
            for (int k = 0; k < 6; k++)
            {
                Vector3 v0 = default;
                foreach (var p in points) v0 += (p - centre) * Vector3.Dot(p - centre, axis);
                if (v0.LengthSquared() < 1e-20f) break;
                axis = Vector3.Normalize(v0);
            }
            if (axis.X < 0) axis = -axis;
            var turn = Quaternion.Normalize(new(Vector3.Cross(axis, Vector3.UnitX), 1 + axis.X));
            level = Quaternion.Normalize(turn * level);
            for (int n = 0; n < points.Count; n++) points[n] = Vector3.Transform(points[n] - centre, turn);
        }
        if (!tie) return level;
        float least = float.PositiveInfinity, angle = 0;
        for (int k = -8; k < 8; k++)
        {
            float roll = k * MathF.PI / 16;
            var (sin, cos) = MathF.SinCos(roll);
            float low = 9, high = -9;
            foreach (var q in points)
            {
                float y = q.Y * cos - q.Z * sin;
                low = Math.Min(low, y); high = Math.Max(high, y);
            }
            float cost = high - low + .002f * Math.Abs(roll);
            if (cost < least) (least, angle) = (cost, roll);
        }
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle) * level);
    }
    internal Vector3 ReferencePoint(int grain, Vector3 rest)
    {
        var c = cells[grainCell[grain]];
        return At(grain) + Vector3.Transform(rest - Uncut(grain).ToVector3(), c.Turn);
    }
    internal Vector3 CurrentPoint(in SurfaceVertex vertex)
    {
        var hook = Attach(vertex);
        return Blend(x, hook.Cell, hook.Lo, hook.Hi);
    }
    internal List<Vector3> PoleShell(int piece, Vector3 centre)
    {
        var shell = new List<Vector3>();
        for (int n = 0; n < sampleCount; n++)
        {
            ref readonly var s = ref samples[n];
            if (cells[s.Cell].Piece == piece) shell.Add(Blend(x, s.Cell, s.Lo, s.Hi) - centre);
        }
        return shell;
    }
    internal void PinAt(int piece, Quaternion turn, Vector3 from, Vector3 at, bool tree)
    {
        carry = null;
        Release();
        if (tree) { nailed = -1; UsedSaw = true; Opened = true; }
        solid.Add(piece);
        for (int i = 0; i < cellCount; i++) if (cells[i].Alive && cells[i].Piece == piece) cells[i].Asleep = true;
        Schedule();
        Move(Take(piece, from), turn, at);
    }
    // Find the narrow dimension of the slice, then choose the end with
    // the larger contact patch. A bone axis need not follow a knife cut.
    internal Quaternion BroadSideDown(int piece)
    {
        var shell = PoleShell(piece, default);
        if (shell.Count < 4) return Quaternion.Identity;
        var normal = Vector3.UnitY;
        float least = float.MaxValue;
        void Try(Vector3 axis)
        {
            float lo = 9, hi = -9;
            foreach (var p in shell)
            {
                float d = Vector3.Dot(p, axis);
                lo = Math.Min(lo, d); hi = Math.Max(hi, d);
                if (hi - lo >= least) return;
            }
            least = hi - lo; normal = axis;
        }
        Try(Vector3.UnitY);
        float standing = least;
        Try(Vector3.UnitX); Try(Vector3.UnitZ);
        for (int i = 0; i < 48; i++)
        {
            float y = i / 48f, r = MathF.Sqrt(1 - y * y);
            var (s, c) = MathF.SinCos(i * 2.399963f);
            Try(new(r * c, y, r * s));
        }
        for (float step = .16f; step > .009f; step *= .5f)
        {
            var n = normal;
            var a = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.Y) < .8f ? Vector3.UnitY : Vector3.UnitX));
            var b = Vector3.Cross(n, a);
            for (int j = 0; j < 8; j++)
            {
                var (s, c) = MathF.SinCos(j * MathF.PI / 4);
                Try(Vector3.Normalize(n + step * (a * c + b * s)));
            }
        }
        if (least + .002f >= standing) return Quaternion.Identity;
        float low = shell.Min(p => Vector3.Dot(p, normal));
        int bottom = 0, top = 0;
        foreach (var p in shell)
        {
            float height = Vector3.Dot(p, normal) - low;
            if (height < .004f) bottom++;
            if (height > least - .004f) top++;
        }
        if (top > bottom) normal = -normal;
        if (normal.Y < -.99999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        return Quaternion.Normalize(new(Vector3.Cross(normal, Vector3.UnitY), 1 + normal.Y));
    }
    internal void DownFromPole(int piece, bool body)
    {
        // Unfold the legs and put the muzzle towards the far edge.
        var turn = !body && HasBone(piece) ? LevelTurn(piece) : Quaternion.Identity;
        var (lo, hi) = BoundsOf(piece, turn, default);
        bool longBody = body && hi.X - lo.X > 1.22f;
        if (longBody)
        {
            turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -.46f);
            (lo, hi) = BoundsOf(piece, turn, default);
        }
        var centre = (lo + hi) * .5f;
        var block = Take(piece, Vector3.Transform(centre, Quaternion.Conjugate(turn)));
        WatchRock(block);
        var a = lo - centre; var b = hi - centre;
        var want = new Vector3(-.135f, 0, 0);
        // Search around the middle of the usable stone, not around the distant fire.
        block.At = want;
        want = FreePlace(block, a, b);
        if (longBody)
        {
            want.Z = Math.Min(-.042f, BoardHalf.Y - .033f - b.Z);
            want.X = -.135f;
        }
        // The ends of a whole deer may overhang the stone. Protect the
        // entire bowl even when OnRock has no room left to slide the roast.
        if (Dish is { LongPlate: false } dish && want.Z + b.Z > dish.Middle.Y - MeatDish.Edge &&
            want.Z + a.Z < dish.Middle.Y + MeatDish.Edge)
            want.X = Math.Min(want.X, dish.Middle.X - MeatDish.Edge - (longBody ? .007f : .017f) - b.X);
        block.At = block.Start;
        Move(block, turn, want);
        FreeSmall(piece);
        ClearRockByDish(piece);
    }
    private void FreeSmall(int piece)
    {
        int grains = 0;
        for (int i = 0; i < cellCount; i++) if (cells[i].Alive && cells[i].Piece == piece) grains += cells[i].Grains;
        if (grains >= 120000 || HasFace(piece)) wholeCuts = true;
        else { solid.Remove(piece); if (Wake(piece)) Schedule(); }
    }
}
