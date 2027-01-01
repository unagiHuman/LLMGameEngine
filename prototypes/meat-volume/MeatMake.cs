using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatScene
{
    internal MeatMake? Make { get; set; }
}

internal enum MakeKind { Stone, Slab, Branch, Leaf, Coal, Soil, Food }

// At is world space. Half follows quarter turns, before fine yaw. A loose item still has
// a position in the world. The only absent entries are unused soil and food.
internal sealed partial class MakePart
{
    internal int Id, Angle, Tilt, Order;
    internal int Suspension;
    internal bool Lashed, Twigs, Upright, Rack;
    internal float Draft = 1;
    internal bool InRow;
    internal float Output => Kind == MakeKind.Coal ? Math.Min(1, Heat * (InRow ? 2.5f : 1)) * Draft : Heat;
    internal void OnEdge(bool edge)
    {
        if (Kind != MakeKind.Slab || edge == Upright) return;
        Upright = edge;
        Tilt = 0;
        float across = edge ? .016f : .09f;
        Half = (Angle & 1) == 0 ? new(.16f, edge ? .09f : .016f, across) :
            new(across, edge ? .09f : .016f, .16f);
    }
    internal bool Dry => Twigs && Heat <= 0;
    internal MakeKind Kind;
    internal Vector3 At, Half, Home, Original;
    internal bool Placed, InFire, OnPlate, Wrap;
    internal float Heat, Soot;
    internal float Thickness => Tilt == 0 ? Half.Y : .016f;
    internal float Slope => Tilt == 0 ? 0 : Tilt*(Half.Y-.016f)/((Angle&1)==0 ? Half.X : Half.Z);
    internal float Bottom => At.Y - Extent.Y;
    internal float Top => At.Y + Extent.Y;
    internal MakePart Copy() => (MakePart)MemberwiseClone();
    internal string Name => Kind switch
    {
        MakeKind.Coal => Dry ? "枯れ枝" : "炭火", MakeKind.Stone => Heat > .42f ? "焼け石" : "石",
        MakeKind.Slab => Upright ? "石壁" : "平たい石", MakeKind.Leaf => Wrap ? "葉包み" : "葉",
        MakeKind.Soil => "土", MakeKind.Branch => "枝", _ => "鹿肉"
    };
    internal void HomeAgain()
    {
        Placed = InFire = OnPlate = Wrap = Upright = Rack = InRow = false;
        Draft = 1;
        Suspension = 0; Lashed = false;
        Orient(0); At = Home; Half = Original; Tilt = 0;
        Angle = Kind is MakeKind.Branch or MakeKind.Slab && Half.X < Half.Z ? 1 : 0;
        if (Kind == MakeKind.Coal) Heat = Twigs ? 0 : 1;
    }
}

internal sealed partial class MeatMake
{
    internal MeatScene Scene { get; }
    internal MeatWildSite Site { get; }
    internal float Ground => Scene.Fire!.Ground;
    internal bool Wild => Scene.Fire!.Wild;
    internal static readonly Vector2 Clearing = new(1.16f, -.28f);
    private const float WildStep = .032f;
    internal static readonly Vector2 ClearingHalf = new(12 * WildStep, 10 * WildStep);
    internal Vector3 Center => Wild ? new(Clearing.X, Ground, Clearing.Y) : new(1.062f, Ground + .08f, -.220f);
    private Vector3 SoilHome => Wild ? new(.87f, Ground, -.69f) : new(.862f, Ground, -.583f);
    internal Vector3 Fire => new(Scene.Fire!.Middle.X, Ground + .08f, Scene.Fire.Middle.Y + .09f);
    internal List<MakePart> Parts { get; } = [];
    internal int Revision { get; private set; }
    internal int SoilRevision { get; private set; }
    internal int Grain { get; private set; } = -1;
    internal int Piece => Grain < 0 ? -1 : Scene.Soft.PieceOf(Grain);
    internal MakePart? Meat => Grain < 0 ? null : Parts[^1];
    private MakePart Soil => Parts[^2];
#if !WEB
    internal int Selected { get; private set; } = -1;
    internal bool Digging { get; private set; }
#endif
    private const int NX = 25, NZ = 21;
    internal float Step => Wild ? WildStep : .025f;
    internal float RadiusX => 12 * Step;
    internal float RadiusZ => 10 * Step;
    private float[] depth = new float[NX * NZ];
    internal float GridY(int x, int z) => Center.Y - depth[z * NX + x];
    internal float Floor(float x, float z)
    {
        float u = (x - Center.X) / Step + 12, v = (z - Center.Z) / Step + 10;
        if (u < 0 || v < 0 || u > 24 || v > 20) return Ground;
        int i = Math.Min(23, (int)u), j = Math.Min(19, (int)v);
        u -= i; v -= j;
        return (GridY(i,j) * (1-u) + GridY(i+1,j) * u) * (1-v) +
               (GridY(i,j+1) * (1-u) + GridY(i+1,j+1) * u) * v;
    }

    internal MeatMake(MeatScene scene, MeatWildSite site)
    {
        Scene = scene; Site = site;
#if WEB
        ResetYard();
        Edit(EditorEvent.Snapshot);
#endif
        void Add(MakeKind kind, float x, float z, Vector3 half)
        {
            Vector3 home = new(x, Ground + half.Y + (kind is MakeKind.Branch or MakeKind.Slab ? .009f : .003f), z);
            Parts.Add(new() { Id = Parts.Count, Kind = kind, At = home, Home = home, Half = half,
                Original = half, Heat = kind == MakeKind.Coal ? 1 : 0 });
        }
        // The clear earth is surrounded by usable materials, not a stock of hot coals.
        ReadOnlySpan<Vector2> stones = [new(.58f,-.53f), new(1.01f,-.69f), new(1.52f,-.70f),
            new(1.71f,-.52f), new(.83f,.22f), new(1.68f,.04f), new(1.31f,.19f)];
        ReadOnlySpan<Vector2> sticks = [new(.66f,-.66f), new(1.34f,-.72f), new(1.72f,-.34f), new(1.05f,.24f)];
        ReadOnlySpan<Vector2> leaves = [new(.88f,-.84f), new(1.73f,-.71f), new(.94f,.125f), new(1.53f,.22f)];
        ReadOnlySpan<Vector2> fuel = [new(.67f,-.43f), new(1.14f,-.73f), new(1.65f,-.10f)];
        for (int i = 0; i < 7; i++)
        {
            float radius = ((i + (site.SmallStones ? 1 : 0)) % 3) switch { 0 => .056f, 1 => .048f, _ => .062f };
            Add(MakeKind.Stone, Wild ? stones[i].X : 1.017f + .129f*i, Wild ? stones[i].Y : -.573f, new(radius, .04f, radius * .93f));
        }
        if (Wild)
        {
            Add(MakeKind.Slab, 1.87f, -.245f, new(.09f, .016f, .16f));
            Parts[^1].Angle = 1;
            Add(MakeKind.Slab, 1.31f, .34f, new(.16f, .016f, .09f));
        }
        else for (int i = 0; i < 2; i++) Add(MakeKind.Slab, 1.545f, -.380f + i*.201f, new(.16f, .016f, .09f));
        for (int i = 0; i < 4; i++)
        {
            Add(MakeKind.Branch, Wild ? sticks[i].X : 1.533f - .007f*i, Wild ? sticks[i].Y : -.062f + i*.045f,
                Wild && i == 2 ? new(.014f, .014f, .142f) : new(.142f, .014f, .014f));
            if (Wild && i == 2) Parts[^1].Angle = 1;
        }
        for (int i = 0; i < 4; i++) Add(MakeKind.Leaf, Wild ? leaves[i].X : .894f + i*.192f, Wild ? leaves[i].Y : .165f,
            site.LongLeaf ? new(.095f, .005f, .051f) : new(.09f, .005f, .065f));
        for (int i = 0; i < 3; i++)
        {
            Add(MakeKind.Coal, Wild ? fuel[i].X : .484f + .116f*i, Wild ? fuel[i].Y : -.558f, new(.044f, .017f, .044f));
            if (Wild) { Parts[^1].Twigs = true; Parts[^1].Heat = 0; }
        }
        Add(MakeKind.Soil, SoilHome.X, SoilHome.Z, default);
        Add(MakeKind.Food, 0, 0, default);
    }

    // Undo geometry only. A warm rock keeps its heat and a cut keeps its cooking history.
    private sealed record Layout(MakePart[] Items, float[] Depth, int Grain, int Version, Vector3 Base, int Leaf, bool Flipped);
    private Layout Snapshot() => new(Parts.ConvertAll(p => p.Copy()).ToArray(), (float[])depth.Clone(), Grain, Scene.Soft.Version, rockBase, OpenLeafId, turnedOver);
#if !WEB
    private readonly List<Layout> history = [];
    private void ResetHistory() => history.Clear();
    private void Remember(Layout? previous = null)
    {
        if (history.Count >= 32) history.RemoveAt(0);
        history.Add(previous ?? Snapshot());
    }
    internal bool CanUndo => history.Count != 0 && (history[^1].Grain < 0 || Grain >= 0 ||
        history[^1].Version == Scene.Soft.Version && !Scene.Soft.IsServed(Scene.Soft.PieceOf(history[^1].Grain)));
#endif
    internal void Deselect()
    {
#if WEB
        Edit(EditorEvent.Clear);
#else
        Selected = -1;
        Palette = null;
        Digging = false;
#endif
        MissedPlacement = false;
        StopRubbing();
    }
#if !WEB
    internal void Arm()
    {
        bool dig = !Digging;
        Deselect();
        Digging = dig;
    }
#endif
    internal void Undo()
    {
        if (!CanUndo) return;
        Scene.CookOn(true);
#if WEB
        RestoreLayout();
#else
        bool onBedBefore = Grain >= 0;
        var state = history[^1]; history.RemoveAt(history.Count-1);
        if (state.Grain < 0 && Grain >= 0) ReturnCut();
        for (int i = 0; i < Parts.Count; i++)
        {
            var p = state.Items[i];
            if (p.Kind != MakeKind.Coal || p.Placed == Parts[i].Placed && !p.Dry) p.Heat = Parts[i].Heat;
            p.Soot = Parts[i].Soot;
            Parts[i] = p;
        }
        depth = state.Depth; Grain = state.Grain; rockBase = state.Base;
        // Clearing the bench returns the cut to the rock without turning it.
        if (onBedBefore && turnedOver != state.Flipped && Grain >= 0) RollCut();
        turnedOver = state.Flipped;
        OpenLeafId = state.Leaf; Opened = 1;
#endif
        SoilRevision++; Changed();
    }

    private Vector3 rockBase;
    private Vector3? lastBase;
    private int appliedAngle;
    private void ReturnCut()
    {
        Scene.Soft.LayOnBed(Grain, rockBase, -appliedAngle, Wild);
        Scene.Soft.LiftFromLeaf();
        Grain = -1; turnedOver = false;
    }
    internal void Clear()
    {
        Scene.CookOn(true);
        Remember();
        if (Grain >= 0) ReturnCut();
        foreach (var p in Parts) p.HomeAgain();
        Soil.Original = Soil.Half = default;
        Array.Clear(depth); SoilRevision++; Changed();
    }

    internal void RemoveFood()
    {
        Scene.CookOn(true);
        Scene.Soft.LiftFromLeaf();
        Grain = -1; lastBase = null; turnedOver = false;
        Parts[^1].HomeAgain();
        // After handing a piece back to the game it can be divided, joined or served.
        ResetHistory(); Changed();
    }

    private (int Piece, int Version, int Motion, Vector3 Half, Vector3 Base)? cut;
    internal Vector3 SizeFor(int grain)
    {
        var soft = Scene.Soft;
        int id = soft.PieceOf(grain);
        if (id < 0 || Meat != null) return default;
        if (cut is { } c && c.Piece == id && c.Version == soft.Version && c.Motion == Revision) return c.Half;
        var (lo, hi) = soft.BedBounds(id, Quaternion.Identity, Wild);
        var bottom = ((lo + hi) * .5f) with { Y = lo.Y };
        var size = hi - lo;
        var half = size * .5f;
        if (Wild)
        {
            // A cut may fit only after a quarter turn. Seat checks its actual support height.
            if (size.Y > .36f || Math.Max(half.X, half.Z) > RadiusX ||
                Math.Min(half.X, half.Z) > RadiusZ) half = default;
        }
        else if (size.X > .24f || size.Z > .16f || size.Y > .18f) half = default;
        cut = (id, soft.Version, Revision, half, bottom);
        return half;
    }
    internal void ForgetSize() => cut = null;
    internal bool Put(int grain, MakePart? target = null)
    {
        Scene.CookOn(true);
        if (RackBuilt) return false;
        var half = SizeFor(grain);
        if (half.X == 0) return false;
        var food = Parts[^1].Copy();
        food.Half = half;
        var place = TripodPlan ? TripodSeat(target ?? food) : target ?? Seat(food, Wild ? Hottest?.At ?? Center : Center, true);
        if (place == null) return false;
        Remember();
#if WEB
        if (place.Suspension > 0) LashTripod(place.Half);
#else
        if (place.Suspension > 0) LashTripod();
#endif
        rockBase = cut!.Value.Base; Grain = grain;
        turnedOver = false; progress = new();
        Install(place); Changed();
        return true;
    }
    internal void FrameDish()
    {
        var dish = Scene.Dish!;
        var middle = new Vector3(dish.Middle.X,dish.Floor,dish.Middle.Y);
        Scene.Target = Vector3.Lerp(middle,Center,.49f) + new Vector3(0,.057f,0);
        Scene.Yaw = -.23f; Scene.Pitch = .53f;
        Scene.Distance = Math.Max(1.03f, Vector3.Distance(middle,Center)+dish.Half.X+.33f);
    }

    private void Changed()
    {
        Deselect(); Revision++;
        if (OpenLeafId >= 0 && (!OnBed(Parts[OpenLeafId]) || Parts[OpenLeafId].Wrap)) OpenLeafId = -1;
#if WEB
        ReleaseLegs();
#else
        if (Meat is not { Suspension: > 0 })
            foreach (var leg in Parts)
                if (leg.Lashed && !leg.Rack)
                {
                    leg.Lashed = false;
                    leg.Placed = Wild;
                }
#endif
        RefreshFrame();
        Settle();
        if (Meat is not { } food) { lastBase = null; appliedAngle = 0; return; }
        var at = food.At with { Y = food.Bottom };
        if (at == lastBase && appliedAngle == food.Angle) return;
        Scene.Soft.LayOnBed(Grain, at, food.Angle - appliedAngle, Wild);
        appliedAngle = food.Angle;
        lastBase = at;
    }
}
