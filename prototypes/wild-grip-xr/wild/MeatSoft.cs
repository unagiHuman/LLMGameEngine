using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

/// <summary>A blade in the world: its edge, the way it travels, and how it is wedge shaped above the edge.</summary>
public readonly record struct Blade(Vector3 A, Vector3 B, Vector3 Travel);

/// <summary>
/// Moves the meat. The grains are wrapped in 12 mm cells whose corners carry the mass. Where a cut separates the grains
/// inside a cell, the cell is doubled and each copy carries only its own grains, so both sides move freely.
/// Cells resist stretching and squeezing; the surface follows the cells. Units are metres, kilograms and seconds.
/// </summary>
public sealed partial class MeatSoft
{
    public const int Side = 6; // grains per cell edge
    public const float StepTime = 1 / 60f;
    public int Substeps { get; init; } = 8;
    public float Density { get; init; } = 1060;
    /// <summary>Resistance to changing shape, pascals. Raw beef: 11 400 give or take 2 900 across the fibres, 24 400 along them, at 10 Hz.</summary>
    public float Shear { get; init; } = 9000;
    /// <summary>Resistance to changing volume, pascals.</summary>
    public float Bulk { get; init; } = 150000;
    /// <summary>How long the inner friction remembers a movement, seconds.</summary>
    public float Damping { get; init; } = .012f;
    /// <summary>How fast a lump as a whole stops quivering, per second. The friction inside the cells hardly reaches slow, wide swings; flesh loses about a third of the energy it stores in each radian (loss tangent 0.34), at 4 Hz that is 2 pi 4 0.34 = 8.5.</summary>
    public float Quiet { get; init; } = 8.5f;
    /// <summary>How fast raw meat that lies flat stops rocking and sliding, per second: it is wet and sticks to what it lies on. Less, the smaller the part that touches.</summary>
    public float Tack { get; init; } = 8;
    /// <summary>The share of its surface with which a lump must touch before it sticks at all, and before it sticks fully.</summary>
    public Vector2 Sticks { get; init; } = new(.05f, .15f);
    /// <summary>Share of the stiffness left to cells that hold a sheet of about half their size.</summary>
    public float ThinStiff { get; init; } = .45f;
    /// <summary>How fast meat that hangs from the hand stops swinging, per second.</summary>
    public float Hangs { get; init; } = 3;
    public Vector3 Gravity { get; init; } = new(0, -9.81f, 0);
    public float BoardFriction { get; init; } = .6f;
    public float MeatFriction { get; init; } = .4f;
    public float BoardTop = float.NegativeInfinity, TableTop = float.NegativeInfinity; public Vector2 BoardHalf = new(.27f, .18f);
    /// <summary>A second raised slab: the hot plate. Middle and half size along x and z, and its top.</summary>
    /// <summary>There is no plate or grate: what is let go there falls through.</summary>
    /// <summary>The stump beside the board with the wooden plate on it; it lies lower than the board.</summary>
    public MeatDish? Dish;
    // The places that touch lie a little apart, and what is between them hangs through: the wood is felt this much above itself.
    private static float OnWood => MeatFlank.Both ? .0012f : 0;
    /// <summary>A pot that may stand anywhere and hold meat.</summary>
    public MeatLarder? Larder;
    public bool PlateOpen;
    /// <summary>A small grate at the height of the plate: middle and half size.</summary>
    public (Vector2 Middle, Vector2 Half)? Net;
    /// <summary>What lies in the fire place: the height of embers and logs at a point, and the way out of them.</summary>
    public Func<Vector3, (float High, Vector3 Way)?>? Bed;
    /// <summary>Lays a whole lump somewhere else, turned, before anything moved: its lowest point comes to a height.</summary>
    public void Put(int piece, Quaternion turn, Vector2 to, float low)
    {
        Vector3 mean = default; int many = 0; float down = float.MaxValue; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && PieceOf(i) == piece) { mean += At(i); many++; } if (many == 0) return; mean /= many; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && PieceOf(i) == piece) down = Math.Min(down, Vector3.Transform(At(i) - mean, turn).Y);
        var done = new HashSet<int>(); var there = new Vector3(to.X, low - down, to.Y); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) { cells[n].Turn = Quaternion.Normalize(turn * cells[n].Turn); cells[n].Asleep = false; for (int k = 0; k < 8; k++) if (done.Add(corners[n * 8 + k])) { ref var p = ref x[corners[n * 8 + k]]; p = there + Vector3.Transform(p - mean, turn); v[corners[n * 8 + k]] = default; } } Schedule();
    }
    /// <summary>For one step a lump turns as one body around a line at its foot.</summary>
    public void Tip(int piece, Vector3 about, Vector3 spin)
    {
        if (piece < 0) return; if (Wake(piece)) Schedule(); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) for (int k = 0; k < 8; k++) { int c = corners[n * 8 + k]; v[c] = Vector3.Cross(spin, x[c] - about); }
    }
    /// <summary>Moves a whole lump a little aside.</summary>
    public void Shift(int piece, Vector3 by)
    {
        if (Solid(piece)) { Slide(piece, by); plateCut |= IsServed(piece); return; }
        if (piece < 0) return; if (Wake(piece)) Schedule(); var done = new HashSet<int>(); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) for (int k = 0; k < 8; k++) if (done.Add(corners[n * 8 + k])) x[corners[n * 8 + k]] += by;
    }
    /// <summary>When set, the blade cuts only these grains.</summary>
    public bool[]? Chosen;
    public Vector2 PlateMiddle, PlateHalf; public float PlateTop = float.NegativeInfinity;
    /// <summary>No cell counts as emptier than this, so no corner becomes too light to stay calm.</summary>
    public float LeastFill { get; init; } = .2f;
    /// <summary>Share of a sideways slip that one contact point takes back at a time. Many points share the same corners, so taking all of it makes them fight.</summary>
    public float Grip { get; init; } = .5f;
    /// <summary>Lumps with fewer grains than this (64 grains = 0.5 cubic centimetres) disappear.</summary>
    public int Crumb { get; init; } = 64;
    /// <summary>For checks: grains that went with such crumbs so far.</summary>
    public int Swept { get; private set; }
    /// <summary>Lumps that came to rest stop being computed until something disturbs them.</summary>
    public bool Sleeps { get; init; } = true;
    public Blade? Knife; public bool SelfContact { get; init; } = true;

    private struct Cell { public int Lattice, Grains, Piece, First; public float Fill, Bone; public Vector3 Seam; public Quaternion Turn; public bool Alive, Asleep, Clings; public ulong Regions; }
    private struct Sample { public int Cell, Anchor; public Vector3 Rest, Normal, At, Facing; public bool Cut, Placed; public float Thick, Yield; public Vector4 Lo, Hi; }

    private MeatVolume volume; private MeatSurface surface;
    private readonly int cx, cy, cz; private readonly float size; private readonly Vector3 corner;
    private Thin<int> grainCell; private List<int>[] copies; private List<(int Low, int High)>?[] joins;
    /// <summary>What cooking did to a cell: its rest size, how that size changes from side to side, and how much stiffer it is.</summary>
    private struct Form { public Vector3 Size, Across, Along; public float Stiff, Told; public bool Bent; public static readonly Form Raw = new() { Size = Vector3.One, Stiff = 1 }; }
    private Form[] forms = new Form[4096];
    private Cell[] cells = new Cell[4096]; private int[] corners = new int[4096 * 8]; private int cellCount; private Stack<int> free = [];
    private Vector3[] x = [], v = [], before = []; private float[] w = []; private int nodeCount;
    private Vector3[] shown = []; // the nodes as they were at PrepareDrawing: a picture can be made from them while the next step moves the meat
    private int shownVersion = -1;
    internal int DrawingRevision { get; private set; }
    private Vector3[] tilt = []; // per node: three columns that turn uncut normals into world normals
    private int[] order = []; private List<(int Start, int End)>[] batches = [.. Enumerable.Range(0, 8).Select(_ => new List<(int, int)>())];
    private Dictionary<int, Sample[]> blockSamples = []; private Sample[] samples = []; private int sampleCount;
    private readonly List<(int A, int B)> pairs = []; private readonly List<int> onBoard = [], onBlade = [];
    // Drawing a muscle off the leg: how fast the grip fades along it, how loose it gets, how far the fingers lead (m); how far a seam is drawn before it opens at its open edge, inside, askew, and off the bone;
    // how many cells open at once, 20 times a second; and the pull at which the fingers wait. Chosen so that a muscle comes off in one to three seconds and is not drawn thin.
    private const float Fade = .08f, Loosest = .15f, Lead = .010f, SeamEdge = 1.07f, SeamInside = 1.25f, SeamAskew = 1.20f, SeamBeside = 1.30f, Rips = 1.6f, OffBone = 1.20f, Enough = 1.1f; private const int AtOnce = 6;
    private List<(int Sample, Vector3 Offset, float Weight)> held = []; private bool fist; private Vector3 hand;
    /// <summary>For the pace test: ticks spent so far. Steps: contacts, cells, touching. Cuts: finding the edge, severing, regrouping, faces, contact points.</summary>
    public readonly long[] Spent = new long[8]; private long lap; private void Lap(int part) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); if (part >= 0) Spent[part] += now - lap; if (part >= 3) Lag.Add(part switch { 3 => "cut: locate", 4 => "cut: sever", 5 => "cut: regroup", _ => "cut: more" }, (now - lap) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); lap = now; }
    /// <summary>For checks: everything that moves, as one number.</summary>
    public string Fingerprint() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([.. System.Runtime.InteropServices.MemoryMarshal.AsBytes(x.AsSpan(0, nodeCount)), .. System.Runtime.InteropServices.MemoryMarshal.AsBytes(v.AsSpan(0, nodeCount))]))[..16];
    public long SearchTime { get; private set; } public long CellTime { get; private set; }
    /// <summary>Changes whenever a cut rebuilt the cells.</summary>
    public int Version { get; private set; }
    public int CellCount { get; private set; }
    public int NodeCount => nodeCount;
    public int SampleCount => sampleCount;
    public int PairCount => pairs.Count;
    /// <summary>Grains in each separate lump, largest first.</summary>
    public IReadOnlyList<int> Pieces { get; private set; } = [];
    public bool Holding => held.Count > 0 || Carrying;
    /// <summary>Outside forces on places of the meat for the next steps, newtons: what a sheet that is being pulled off does to it. They count only while the lumps are the ones they were made for.</summary>
    internal readonly List<(Hook At, Vector3 Newton)> Tugs = []; internal int TugVersion = -1;

    public MeatSoft(MeatVolume volume, MeatSurface surface)
    {
        (this.volume, this.surface) = (volume, surface); size = (float)(volume.H * Side); corner = (volume.Origin - new P3(.5, .5, .5) * volume.H).ToVector3();
        (cx, cy, cz) = ((volume.Nx + Side - 1) / Side, (volume.Ny + Side - 1) / Side, (volume.Nz + Side - 1) / Side);
        grainCell = new(volume.Nx * volume.Ny * volume.Nz, -1); copies = new List<int>[cx * cy * cz]; joins = new List<(int, int)>?[copies.Length * 3];
        // The initial Regroup fills every lattice slot.
        var all = new HashSet<int>(Enumerable.Range(0, copies.Length)); Regroup(all); Rewire(all); Resample([.. Enumerable.Range(0, volume.DirtyBlocks.Length)]);
    }

    private int LatticeOf(int grain) => grain % volume.Nx / Side + cx * (grain / volume.Nx % volume.Ny / Side + cy * (grain / (volume.Nx * volume.Ny) / Side));
    private Vector3 CellCorner(int lattice) => corner + size * new Vector3(lattice % cx, lattice / cx % cy, lattice / (cx * cy));
    private static (Vector4, Vector4) Weights(Vector3 u)
    {
        float a = 1 - u.X, b = u.X; var row = new Vector4(a, b, a, b) * new Vector4(1 - u.Y, 1 - u.Y, u.Y, u.Y); return (row * (1 - u.Z), row * u.Z);
    }
    private Vector3 Blend(Vector3[] of, int cell, in Vector4 lo, in Vector4 hi)
    {
        ref int c = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(corners), cell * 8); ref var p = ref MemoryMarshal.GetArrayDataReference(of);
        return Unsafe.Add(ref p, c) * lo.X + Unsafe.Add(ref p, Unsafe.Add(ref c, 1)) * lo.Y + Unsafe.Add(ref p, Unsafe.Add(ref c, 2)) * lo.Z + Unsafe.Add(ref p, Unsafe.Add(ref c, 3)) * lo.W + Unsafe.Add(ref p, Unsafe.Add(ref c, 4)) * hi.X + Unsafe.Add(ref p, Unsafe.Add(ref c, 5)) * hi.Y + Unsafe.Add(ref p, Unsafe.Add(ref c, 6)) * hi.Z + Unsafe.Add(ref p, Unsafe.Add(ref c, 7)) * hi.W;
    }
    /// <summary>The height alone, summed in the same order as <see cref="Blend"/>, so both agree to the last bit.</summary>
    private float Height(int cell, in Vector4 lo, in Vector4 hi)
    {
        ref int c = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(corners), cell * 8); ref var p = ref MemoryMarshal.GetArrayDataReference(x);
        return Unsafe.Add(ref p, c).Y * lo.X + Unsafe.Add(ref p, Unsafe.Add(ref c, 1)).Y * lo.Y + Unsafe.Add(ref p, Unsafe.Add(ref c, 2)).Y * lo.Z + Unsafe.Add(ref p, Unsafe.Add(ref c, 3)).Y * lo.W + Unsafe.Add(ref p, Unsafe.Add(ref c, 4)).Y * hi.X + Unsafe.Add(ref p, Unsafe.Add(ref c, 5)).Y * hi.Y + Unsafe.Add(ref p, Unsafe.Add(ref c, 6)).Y * hi.Z + Unsafe.Add(ref p, Unsafe.Add(ref c, 7)).Y * hi.W;
    }

    // ---- structure ------------------------------------------------------------------------------------------------

    private int NewCell()
    {
        if (free.TryPop(out int id)) return id; if (cellCount == cells.Length) { Array.Resize(ref cells, cellCount * 2); Array.Resize(ref corners, cellCount * 16); Array.Resize(ref forms, cellCount * 2); }
        return cellCount++;
    }

    private int[] born = [];
    /// <summary>Whether a cell is still the one it was at an earlier version. What hangs on it needs no new place then, whatever was cut elsewhere.</summary>
    internal bool Lasts(int cell, int since) => cell < 0 || cells[cell].Alive && born[cell] <= since;
    /// <summary>The cells that these places hang on, each once.</summary>
    internal int[] CellsOf(Hook[] hooks)
    {
        if (told.Length < cells.Length) told = new int[cells.Length]; telling++; var list = new List<int>(); foreach (ref readonly var h in hooks.AsSpan()) if (h.Cell >= 0 && told[h.Cell] != telling) { told[h.Cell] = telling; list.Add(h.Cell); } return [.. list];
    }
    private int[] told = []; private int telling;

    /// <summary>Splits the grains of each given cell into the groups that still hold together.</summary>
    private void Regroup(HashSet<int> lattices)
    {
        var queue = new int[Side * Side * Side]; var retired = new List<int>(); int sy = volume.Nx, sz = volume.Nx * volume.Ny; var inherit = new List<(int New, int Old)>();
        foreach (int lattice in lattices)
        {
            // Unchanged lattice lists can be shared by both hip candidates.
            // Replace affected lists instead of clearing the source in place.
            var old = copies[lattice];
            copies[lattice] = [];
            int x0 = lattice % cx * Side, y0 = lattice / cx % cy * Side, z0 = lattice / (cx * cy) * Side;
            int x1 = Math.Min(x0 + Side, volume.Nx), y1 = Math.Min(y0 + Side, volume.Ny), z1 = Math.Min(z0 + Side, volume.Nz);
            var fresh = new List<int>();
            for (int z = z0; z < z1; z++) for (int y = y0; y < y1; y++) for (int px = x0; px < x1; px++)
            {
                int start = volume.Index(px, y, z); if (!volume.Inside[start]) { grainCell[start] = -1; continue; }
                if (fresh.Contains(grainCell[start])) continue;
                int from = grainCell[start], id = NewCell(), head = 0, tail = 0; fresh.Add(id); if (born.Length < cells.Length) Array.Resize(ref born, cells.Length); born[id] = Version + 1; copies[lattice].Add(id); grainCell[start] = id; queue[tail++] = start;
                while (head < tail)
                {
                    int i = queue[head++], gx = i % volume.Nx, gy = i / volume.Nx % volume.Ny, gz = i / sz;
                    if (gx + 1 < x1) Visit(i + 1, i, 0); if (gx > x0) Visit(i - 1, i - 1, 0); if (gy + 1 < y1) Visit(i + sy, i, 1); if (gy > y0) Visit(i - sy, i - sy, 1); if (gz + 1 < z1) Visit(i + sz, i, 2); if (gz > z0) Visit(i - sz, i - sz, 2);
                }
                cells[id] = new() { Lattice = lattice, Grains = tail, First = start, Fill = (float)tail / queue.Length, Turn = from >= 0 ? cells[from].Turn : Quaternion.Identity, Alive = true, Asleep = from >= 0 && cells[from].Asleep, Piece = from >= 0 ? cells[from].Piece : 0 }; if (volume.Kind is not null) Fabric(id, queue.AsSpan(0, tail));
                PoleHeat?.Inherit(id, from);
                forms[id] = from >= 0 ? forms[from] : Form.Raw;
                if (from >= 0) Array.Copy(corners, from * 8, corners, id * 8, 8); else for (int k = 0; k < 8; k++) corners[id * 8 + k] = -1;
                void Visit(int to, int low, int axis) { if (grainCell[to] != id && volume.Inside[to] && volume.Linked(low, axis)) { grainCell[to] = id; queue[tail++] = to; } }
            }
            if (old != null) retired.AddRange(old);
        }
        foreach (int id in retired) { cells[id].Alive = false; free.Push(id); } // only now, so no number is reused while old grains still refer to it
    }

    /// <summary>How much of a cell is bone, and which way the seam between its two main muscles looks.</summary>
    private void Fabric(int id, ReadOnlySpan<int> grains)
    {
        Span<int> of = stackalloc int[MeatLeg.Bone + 1]; of.Clear(); Vector3 mean = default; foreach (int i in grains) { of[volume.Kind![i]]++; mean += new Vector3(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny)); }
        cells[id].Bone = of[MeatLeg.Bone] / (float)grains.Length; if (racks && of[MeatLeg.Bone] > 0) { ulong m = 0; foreach (int i in grains) if (volume.IsBone(i)) { int r = Region(i); m |= 1ul << (r <= 0 ? r + 2 : r - RibBase); } cells[id].Regions = m; } int a = 1, b = 0; for (int n = 2; n <= MeatLeg.Muscles; n++) if (of[n] > of[a]) a = n; for (int n = 1; n <= MeatLeg.Muscles; n++) if (n != a && of[n] > (b == 0 ? 0 : of[b])) b = n;
        // The seam may also run just between this cell and the next.
        foreach (int i in grains) for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (volume.Inside[i + s] && volume.Linked(i, axis)) Beside(volume.Kind![i], volume.Kind[i + s]); if (volume.Inside[i - s] && volume.Linked(i - s, axis)) Beside(volume.Kind![i], volume.Kind[i - s]); }
        void Beside(int own, int other) { if (own == other) return; if (own == MeatLeg.Bone || other == MeatLeg.Bone) cells[id].Clings = true; else if (b == 0) b = other == a ? own : other; }
        if (b == 0 || b == a) return;
        mean /= grains.Length; cells[id].Seam = MeatLeg.Slope(q => volume.Between(a, b, q), volume.Origin + new P3(mean.X, mean.Y, mean.Z) * volume.H).ToVector3();
    }

    /// <summary>Joins the corners of neighbouring cells that hold together, counts the lumps and prepares the order of work.</summary>
    private void Rewire(HashSet<int> lattices, int previous = -1, bool board = false)
    {
        int[] step = [1, cx, cx * cy];
        foreach (int lattice in lattices) for (int axis = 0; axis < 3; axis++) { JoinFace(lattice, axis); if (lattice - step[axis] is var low && Along(lattice, axis) > 0 && !lattices.Contains(low)) JoinFace(low, axis); }
        // Lumps, and grains too few to matter.
        var parent = new int[cellCount]; for (int n = 0; n < cellCount; n++) parent[n] = n;
        foreach (var list in joins) if (list is not null) foreach (var (a, b) in list) Union(parent, a, b);
        var weight = new int[cellCount]; for (int n = 0; n < cellCount; n++) if (cells[n].Alive) weight[Find(parent, n)] += cells[n].Grains;
        cameFrom.Clear();
        for (int n = 0; n < cellCount; n++)
        {
            if (!cells[n].Alive) continue; int root = Find(parent, n); cameFrom.TryAdd(root, cells[n].Piece); cells[n].Piece = root; if (weight[cells[n].Piece] >= Crumb) continue;
            int l = cells[n].Lattice, x0 = l % cx * Side, y0 = l / cx % cy * Side, z0 = l / (cx * cy) * Side;
            for (int z = z0; z < Math.Min(z0 + Side, volume.Nz); z++) for (int y = y0; y < Math.Min(y0 + Side, volume.Ny); y++) for (int px = x0; px < Math.Min(x0 + Side, volume.Nx); px++)
            { int i = volume.Index(px, y, z); if (grainCell[i] == n) { volume.Remove(i); Swept++; grainCell[i] = -1; } }
            cells[n].Alive = false;
            copies[l] = copies[l].FindAll(id => id != n);
            free.Push(n);
            for (int axis = 0; axis < 3; axis++)
            {
                int low = l * 3 + axis;
                if (joins[low] is { } a) joins[low] = a.FindAll(j => j.Low != n);
                if (Along(l, axis) == 0) continue;
                int high = (l - step[axis]) * 3 + axis;
                if (joins[high] is { } b) joins[high] = b.FindAll(j => j.High != n);
            }
        }
        if (wholeCuts || Pole?.Occupied == true || served.Count > 0) Refit(weight, previous, board);
        // A lump sleeps or wakes as a whole. Its number may have changed; what it rests on has not.
        var awake = new HashSet<int>(); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && !cells[n].Asleep) awake.Add(cells[n].Piece); for (int n = 0; n < cellCount; n++) if (awake.Contains(cells[n].Piece)) cells[n].Asleep = false;
        var kept = props.ToArray(); props.Clear(); foreach (var (now, was) in cameFrom) if (!awake.Contains(now)) foreach (var (piece, list) in kept) if (piece == was) props[now] = list; calm.Clear(); tired.Clear(); sinceLook = 0;
        Pieces = [.. weight.Where(g => g >= Crumb).OrderDescending()];

        var slot = new int[cellCount * 8]; for (int n = 0; n < slot.Length; n++) slot[n] = n;
        for (int f = 0; f < joins.Length; f++) if (joins[f] is { } list) { int axis = f % 3; foreach (var (a, b) in list) for (int k = 0; k < 8; k++) if ((k >> axis & 1) == 1) Union(slot, a * 8 + k, b * 8 + (k ^ 1 << axis)); }
        var number = new int[slot.Length]; Array.Fill(number, -1); var nx = new List<Vector3>(nodeCount + 256); var nv = new List<Vector3>(nodeCount + 256); int alive = 0;
        for (int n = 0; n < cellCount; n++)
        {
            if (!cells[n].Alive) continue; alive++; var low = CellCorner(cells[n].Lattice);
            for (int k = 0; k < 8; k++)
            {
                int root = Find(slot, n * 8 + k), was = corners[n * 8 + k];
                if (number[root] < 0) { number[root] = nx.Count; nx.Add(was >= 0 ? x[was] : low + size * new Vector3(k & 1, k >> 1 & 1, k >> 2)); nv.Add(was >= 0 ? v[was] : default); }
                corners[n * 8 + k] = number[root];
            }
        }
        Version++; CellCount = alive; nodeCount = nx.Count; x = [.. nx]; v = [.. nv]; before = new Vector3[nodeCount]; w = new float[nodeCount]; tilt = new Vector3[nodeCount * 3];
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive) for (int k = 0; k < 8; k++) w[corners[n * 8 + k]] += Density * size * size * size * Math.Max(cells[n].Fill, LeastFill) * (1 + .7f * cells[n].Bone) / 8;
        for (int n = 0; n < nodeCount; n++) w[n] = 1 / w[n];
        if (Several) Skeleton(); else if (volume.Kind is not null) { var stiff = new Dictionary<int, Vector3>(); if (boneOf.Length < cellCount) boneOf = new int[cells.Length]; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Bone > 0) { if (stiff.Count == 0) legBone.Cell = n; for (int k = 0; k < 8; k++) stiff[corners[n * 8 + k]] = CellCorner(cells[n].Lattice) + size * new Vector3(k & 1, k >> 1 & 1, k >> 2); } legBone.Set(stiff, w); Bones.Clear(); if (legBone.Any) { legBone.Match(x); Bones.Add(legBone); } }

        Schedule();
    }

    /// <summary>Lists the awake cells. Cells of one colour share no corner; copies in one place may, so they stay together in one batch.</summary>
    private void Schedule()
    {
        metIn = -1;
        // AllAsleep and Advance use the length of the work list, including when nothing moves.
        still = new bool[nodeCount];
        int awake = CellCount;
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Asleep)
        {
            awake--;
            for (int k = 0; k < 8; k++) { int c = corners[n * 8 + k]; still[c] = true; v[c] = default; }
        }
        order = new int[awake]; int at = 0;
        for (int colour = 0; colour < 8; colour++)
        {
            batches[colour].Clear(); int start = at;
            for (int z = colour >> 2; z < cz; z += 2) for (int y = colour >> 1 & 1; y < cy; y += 2) for (int px = colour & 1; px < cx; px += 2)
            { foreach (int id in copies[px + cx * (y + cy * z)]) if (!cells[id].Asleep) order[at++] = id; if (at - start >= 48) { batches[colour].Add((start, at)); start = at; } }
            if (at > start) batches[colour].Add((start, at));
        }
    }

    // ---- rest ------------------------------------------------------------------------------------------------------

    private const int Watch = 10; private const float Calm = .0005f, Shove = .25f, Slip = .002f;
    private bool[] still = []; private int sinceLook; private Vector3[] seen = []; private int seenVersion = -1;
    private Dictionary<int, int> calm = [], tired = []; private Dictionary<int, (int Grain, Vector3 At)[]> props = [];
    public bool AllAsleep => order.Length == 0;
    public int AsleepCells { get { int count = 0; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Asleep) count++; return count; } }
    public bool Asleep(int cell) => cell < 0 || cells[cell].Asleep;
    private Vector3 Middle(Vector3[] of, int cell) { Vector3 m = default; for (int k = 0; k < 8; k++) m += of[corners[cell * 8 + k]]; return m / 8; }

    /// <summary>A lump that is still part of something larger, by one of its grains: it lies there turned and shifted as one body, costs nothing, and nothing moves it until it is let loose.</summary>
    private int nailed = -1; public bool Nailed => nailed >= 0; public int NailedPiece => nailed < 0 ? -1 : PieceOf(nailed);
    public void Nail(int grain, Quaternion turn, Vector3 from, Vector3 to)
    {
        int piece = PieceOf(grain); var done = new HashSet<int>(); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) { cells[n].Turn = Quaternion.Normalize(turn * cells[n].Turn); cells[n].Asleep = true; for (int k = 0; k < 8; k++) if (done.Add(corners[n * 8 + k])) { ref var p = ref x[corners[n * 8 + k]]; p = to + Vector3.Transform(p - from, turn); v[corners[n * 8 + k]] = default; } }
        for (int n = 0; n < sampleCount; n++) if (cells[samples[n].Cell].Piece == piece) samples[n].Placed = false; nailed = grain; Schedule();
    }
    public void Unnail() { if (nailed < 0) return; int piece = PieceOf(nailed); nailed = -1; if (Wake(piece)) Schedule(); }
    private Thin<byte> flesh = new(0), near = new(0); private Thin<float> low6 = new(0); /* how deep each grain lies; NaN where neither it nor a neighbour is meat */
    /// <summary>The flesh that belongs to a place, as far as no knife went round it. Bridges thinner than some 8 mm, which a stroke that missed its beginning leaves, do not count. Empty when it goes on into the rest of the body.</summary>
    public List<int> Bounded(int grain, int bridge = 2)
    {
        // Behind the thigh bone, which stops the knife, the flesh holds on: then the piece ends above it. A ring left open at its side stays open at any depth.
        var own = Bounded(grain, bridge, MeatFlank.Slab); if (MeatFlank.On && MeatFlank.Hip) foreach (float slab in new[] { .024f, .016f }) if (own.Count == 0) own = Bounded(grain, bridge, slab); if (Twice) { var o = BoundedOnce(grain, bridge, MeatFlank.Slab); if (MeatFlank.On && MeatFlank.Hip) foreach (float slab in new[] { .024f, .016f }) if (o.Count == 0) o = BoundedOnce(grain, bridge, slab); Console.WriteLine($"{(o.SequenceEqual(own) ? "SAME" : "OTHER")} bounded {own.Count} {o.Count}"); } return own;
    }
    // The preview shares scratch arrays with the normal flood fill. A new
    // search, a cut or any motion invalidates even a partially completed job.
    private int searchSerial;
    internal Func<bool> WatchPreview()
    {
        var positions = x.AsSpan(0, nodeCount).ToArray();
        var poses = Bones.Select(b => b.Pose).ToArray();
        var key = (Version, volume.CutLinks, volume.GrainCount, nailed, MeatFlank.Near);
        return () =>
        {
            if (key != (Version, volume.CutLinks, volume.GrainCount, nailed, MeatFlank.Near) ||
                !positions.AsSpan().SequenceEqual(x.AsSpan(0, nodeCount)) || poses.Length != Bones.Count) return false;
            for (int i = 0; i < poses.Length; i++) if (poses[i] != Bones[i].Pose) return false;
            return true;
        };
    }
    internal int SearchSerial => searchSerial;

    private sealed class Search(MeatVolume.Stroke? stroke)
    {
        internal readonly MeatVolume.Stroke? Stroke = stroke;
        internal List<int> Found = [];
        internal int Bridge = -1;
    }
    // Trace the surviving path back to the grip. Mark its closest pass by the blade.
    private int BridgeAt(Search search, int grain)
    {
        if (search.Stroke is not { Edges.Count: > 0 } stroke) return grain;
        var edges = stroke.Edges;
        int best = grain, stride = Math.Max(1, edges.Count / 160);
        double shortest = double.PositiveInfinity;
        while (flesh[grain] >= 2)
        {
            int back = flesh[grain] - 2;
            int next = grain + ((back & 1) == 0 ? -1 : 1) * volume.Step(back / 2);
            if (!volume.IsBone(grain) && !volume.IsBone(next))
            {
                var p = Uncut(grain);
                for (int n = 0; n < edges.Count; n += stride)
                {
                    var d = p - Uncut(edges[n].Low);
                    double r = P3.Dot(d, d);
                    if (r < shortest) (shortest, best) = (r, grain);
                }
            }
            grain = next;
        }
        return best;
    }
    private List<int> Bounded(int grain, int bridge, float slab)
    {
        var search = new Search(null);
        foreach (int _ in Bounded(search, grain, bridge, slab)) { }
        return search.Found;
    }

    // Yield between layers on the single-threaded browser.
    private IEnumerable<int> Layers6(Search search, Action<int> work)
    {
#if WEB
        if (search.Stroke is not null)
        {
            for (int z = 0; z < volume.Nz; z++) { work(z); if ((z & 1) == 1) yield return z; }
            yield break;
        }
#endif
        Parallel.For(0, volume.Nz, work);
        yield break;
    }
    private IEnumerable<int> Depths(Search search)
    {
        // Only where there is meat, and one grain around it: nothing else is ever asked for.
        int count = volume.Inside.Length, layer = volume.Nx * volume.Ny; var depths = new Thin<float>(count, float.NaN); var wanted = new ulong[(count + 63) >> 6];
        void Mark(int i) { if ((uint)i < (uint)count) wanted[i >> 6] |= 1UL << (i & 63); }
        for (int i = 0; i < count; i++) if (volume.Inside[i]) { Mark(i); Mark(i + 1); Mark(i - 1); Mark(i + volume.Nx); Mark(i - volume.Nx); Mark(i + layer); Mark(i - layer); }
        // Skip empty grains inside a partially occupied page too. A z slice
        // can start or finish in the middle of the same 64-bit word.
        foreach (int step in Layers6(search, z =>
        {
            int start = z * layer, end = start + layer;
            for (int page = start & ~63; page < end; page += 64)
            {
                ulong mask = wanted[page >> 6];
                if (page < start) mask &= ulong.MaxValue << (start - page);
                if (end - page < 64) mask &= (1UL << (end - page)) - 1;
                while (mask != 0)
                {
                    int i = page + BitOperations.TrailingZeroCount(mask);
                    depths[i] = MeatFlank.Depth(Uncut(i)); mask &= mask - 1;
                }
            }
        })) yield return step;
        low6 = depths;
    }
    // A preview with a two-grain bridge only needs the cut/bone mask in
    // the connected component, plus a two-grain halo. Cache classifications
    // for this stroke and slab only. Open cuts can still reach the whole deer.
    private sealed class PreviewRegion(MeatSoft soft, MeatVolume.Stroke stroke, float floor)
    {
        private const byte Flesh = 1, Floor = 2, Air = 3;
        private const byte Edge = 0, Border = 1, Core = 2, Interior = 3;

        private byte Kind(int i)
        {
            byte kind = soft.sort6[i];
            if (kind != 0) return kind;
            var v = soft.volume;
            kind = v.IsBone(i) || v.Kind![i] == MeatFlank.Gap && soft.racks ||
                floor < 9 && MeatFlank.Depth(soft.Uncut(i)) > floor ? Floor : v.Inside[i] ? Flesh : Air;
            soft.sort6[i] = kind;
            return kind;
        }
        internal bool IsMeat(int i) => Kind(i) == Flesh;

        private bool AtEdge(int i)
        {
            if (soft.near[i] != byte.MaxValue) return soft.near[i] == Edge;
            var v = soft.volume;
            for (int axis = 0; axis < 3; axis++)
            {
                int step = v.Step(axis);
                byte plus = Kind(i + step), minus = Kind(i - step);
                if (plus == Floor || minus == Floor ||
                    plus == Flesh && (!v.Linked(i, axis) || stroke.Cuts(i, axis)) ||
                    minus == Flesh && (!v.Linked(i - step, axis) || stroke.Cuts(i - step, axis)))
                {
                    soft.near[i] = Edge;
                    return true;
                }
            }
            soft.near[i] = Interior; // its own edges checked, neighbours still unknown
            return false;
        }
        internal bool IsBorder(int i)
        {
            if (soft.near[i] <= Core) return soft.near[i] < Core;
            if (AtEdge(i)) return true;
            for (int axis = 0; axis < 3; axis++)
            {
                int s = soft.volume.Step(axis);
                if (IsMeat(i + s) && AtEdge(i + s) || IsMeat(i - s) && AtEdge(i - s))
                {
                    soft.near[i] = Border;
                    return true;
                }
            }
            soft.near[i] = Core;
            return false;
        }
    }

    // GrainAt is a convex combination of the eight deformed corners. Reject
    // distant cells conservatively, then apply the original exact distance test.
    private IEnumerable<int> PreviewStarts(int grain, PreviewRegion region, List<(float Far, int Grain)> starts)
    {
        int own = PieceOf(grain);
        var from = At(grain);
        for (int cell = 0; cell < cellCount; cell++)
        {
            if ((cell & 511) == 511) yield return cell;
            if (!cells[cell].Alive || cells[cell].Piece != own) continue;
            var lo = x[corners[cell * 8]];
            var hi = lo;
            for (int c = 1; c < 8; c++)
            {
                var pos = x[corners[cell * 8 + c]];
                lo = Vector3.Min(lo, pos);
                hi = Vector3.Max(hi, pos);
            }
            if (Vector3.Distance(Vector3.Clamp(from, lo, hi), from) > .0181f) continue;
            int l = cells[cell].Lattice;
            int x0 = l % cx * Side, y0 = l / cx % cy * Side, z0 = l / (cx * cy) * Side;
            for (int iz = z0; iz < Math.Min(z0 + Side, volume.Nz); iz++)
            for (int iy = y0; iy < Math.Min(y0 + Side, volume.Ny); iy++)
            for (int ix = x0; ix < Math.Min(x0 + Side, volume.Nx); ix++)
            {
                int i = volume.Index(ix, iy, iz);
                if (grainCell[i] == cell && Vector3.Distance(At(i), from) is < .018f and var d &&
                    region.IsMeat(i) && !region.IsBorder(i)) starts.Add((d, i));
            }
        }
    }

    private IEnumerable<int> Bounded(Search search, int grain, int bridge, float slab)
    {
        searchSerial++;
        bool Linked(int i, int axis) => volume.Linked(i, axis) && search.Stroke?.Cuts(i, axis) != true;
        int count = volume.Inside.Length, layer = volume.Nx * volume.Ny; if (flesh.Length != count) (flesh, near) = (new(count), new(count, byte.MaxValue)); if (sort6.Length != count) sort6 = new(count); flesh.Clear(); near.Clear();
        int own = PieceOf(grain);
        PreviewRegion? region = null;
        List<(float Far, int Grain)> starts;
        if (search.Stroke is { } stroke && bridge == 2 && MeatFlank.Hip && !Map)
        {
            if (grainCell[grain] < 0) yield break;
            sort6.Clear();
            float depth = low6.Length == count ? low6[grain] : MeatFlank.Depth(Uncut(grain));
            region = new(this, stroke, Math.Max(0, depth) + slab);
            starts = [];
            foreach (int step in PreviewStarts(grain, region, starts)) yield return step;
        }
        else
        {
            if (MeatFlank.Hip && low6.Length != count) foreach (int step in Depths(search)) yield return step;
            if (grainCell[grain] < 0) yield break; // the picture is one step behind, and the crumb is swept
            float floor = low6.Length == count ? Math.Max(0, low6[grain]) + slab : 9; const byte Flesh = 1, Floor = 2;
            foreach (int step in Layers6(search, z => { for (int i = z * layer; i < (z + 1) * layer; i++) if (floor < 9 && low6.Blank(i)) i = Thin<float>.Last(i); else sort6[i] = volume.IsBone(i) || volume.Kind![i] == MeatFlank.Gap && racks || floor < 9 && low6[i] > floor ? Floor : volume.Inside[i] ? Flesh : (byte)0; })) yield return step;
            // How far each grain lies from the next cut, up to the width that counts as a bridge. It comes off the bone anyway; the blade leaves a thin layer there. Every grain writes only its own number.
            foreach (int step in Layers6(search, z => { for (int i = z * layer; i < (z + 1) * layer; i++) if (sort6.Blank(i)) i = Thin<byte>.Last(i); else if (sort6[i] == Flesh) for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis), j = i + s, o = i - s; if (j < count && (sort6[j] == Floor || sort6[j] == Flesh && !Linked(i, axis)) || o >= 0 && (sort6[o] == Floor || sort6[o] == Flesh && !Linked(o, axis))) { near[i] = 0; break; } } })) yield return step;
            for (int far = 1; far < bridge; far++) { int one = far - 1; foreach (int step in Layers6(search, z => { for (int i = z * layer; i < (z + 1) * layer; i++) if (sort6.Blank(i)) i = Thin<byte>.Last(i); else if (sort6[i] == Flesh && near[i] == byte.MaxValue) for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (i + s < count && sort6[i + s] == Flesh && near[i + s] == one || i >= s && sort6[i - s] == Flesh && near[i - s] == one) { near[i] = (byte)far; break; } } })) yield return step; }
            // Between two cuts that run beside each other lie small pockets; a press on one of those means the meat next to it.
            var from = At(grain); var parts = new List<(float Far, int Grain)>[volume.Nz]; foreach (int step in Layers6(search, z => { var some = parts[z] = []; for (int i = z * layer; i < (z + 1) * layer; i++) if (sort6.Blank(i)) i = Thin<byte>.Last(i); else if (sort6[i] == Flesh && near[i] >= bridge && PieceOf(i) == own && Vector3.Distance(At(i), from) is < .018f and var d) some.Add((d, i)); })) yield return step; starts = new List<(float Far, int Grain)>(); foreach (var some in parts) starts.AddRange(some);
        }
        starts.Sort();
        bool Meat(int i) => region?.IsMeat(i) ?? (sort6[i] == 1);
        bool Border(int i) => region?.IsBorder(i) ?? (near[i] < bridge);
        var found = new List<int>(); bool open = false; foreach (var (_, start) in starts)
        {
            if (flesh[start] != 0) continue; found = [start]; flesh[start] = 1; open = false;
            for (int k = 0; k < found.Count && !(open && !Map); k++) { if ((k & 255) == 255 && search.Stroke is not null) yield return k;
                int i = found[k];
                if (!open && MeatFlank.Goes(Uncut(i)))
                {
                    open = true;
                    if (search.Stroke is not null && search.Bridge < 0) search.Bridge = BridgeAt(search, i);
                }
                for (int axis = 0; axis < 3; axis++)
                {
                    int s = volume.Step(axis);
                    if (Linked(i, axis)) Go(i + s, 2 + 2 * axis);
                    if (Linked(i - s, axis)) Go(i - s, 3 + 2 * axis);
                }
                void Go(int j, int back)
                {
                    if (flesh[j] != 0 || !Meat(j) || Border(j)) return;
                    flesh[j] = search.Stroke is null ? (byte)1 : (byte)back; found.Add(j);
                }
            }
            if (open || found.Count >= 150) break; found = [];
        }
        Why = $"starts {starts.Count}, found {found.Count}, open {open}"; if (Map) { int xg = grain % volume.Nx, yg = grain / volume.Nx % volume.Ny; for (int down = 2; down < 12; down += 4) { Why += $"\n below {down * 2} mm\n"; for (int z = 0; z < volume.Nz; z += 2) { for (int x = 0; x < volume.Nx; x += 1) { int top = -1; for (int y = volume.Ny - 1; y >= 0; y--) if (volume.Inside[volume.Index(x, y, z)]) { top = y; break; } int i = top - down < 0 ? -1 : volume.Index(x, top - down, z); Why += i < 0 || !volume.Inside[i] ? ' ' : volume.IsBone(i) ? 'B' : i == grain ? '@' : PieceOf(i) != own ? 'o' : flesh[i] == 1 ? '#' : near[i] == 0 ? '.' : near[i] == 1 ? ':' : '-'; } Why += "\n"; } } }
        if (open || found.Count == 0) yield break; flesh.Clear(); foreach (int i in found) flesh[i] = 1;
        // The grains beside the cuts, which were left out, go with the side they are nearer to.
        int first = 0; for (int round = 0; round < bridge + 1; round++) { int last = found.Count; for (int k = first; k < last; k++) { int i = found[k]; for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (Linked(i, axis)) Take(i + s); if (Linked(i - s, axis)) Take(i - s); } void Take(int j) { if (flesh[j] == 0 && Meat(j) && Border(j)) { flesh[j] = 1; found.Add(j); } } } first = last; }
        Rack(found, search.Stroke); search.Found = found;
    }
    private List<int> BoundedOnce(int grain, int bridge, float slab)
    {
        searchSerial++;
        int count = volume.Inside.Length; if (flesh.Length != count) (flesh, near) = (new(count), new(count, byte.MaxValue)); flesh.Clear(); near.Clear();
        if (MeatFlank.Hip && low6.Length != count) foreach (int _ in Depths(new Search(null))) { }
        if (grainCell[grain] < 0) return []; // the picture is one step behind, and the crumb is swept
        float floor = low6.Length == count ? Math.Max(0, low6[grain]) + slab : 9; bool Floor(int i) => volume.IsBone(i) || floor < 9 && low6[i] > floor; bool Meat(int i) => volume.Inside[i] && !Floor(i); var queue = new Queue<int>();
        // How far each grain lies from the next cut, up to the width that counts as a bridge.
        for (int i = 0; i < count; i++) if (Meat(i)) for (int axis = 0; axis < 3; axis++) { int j = i + volume.Step(axis); if (j < count && Floor(j)) { if (near[i] != 0) { near[i] = 0; queue.Enqueue(i); } } int o = i - volume.Step(axis); if (o >= 0 && Floor(o)) { if (near[i] != 0) { near[i] = 0; queue.Enqueue(i); } } /* it comes off the bone anyway; the blade leaves a thin layer there */ if (j < count && Meat(j) && !volume.Linked(i, axis)) { if (near[i] != 0) { near[i] = 0; queue.Enqueue(i); } if (near[j] != 0) { near[j] = 0; queue.Enqueue(j); } } }
        while (queue.TryDequeue(out int i)) { if (near[i] + 1 >= bridge) continue; for (int axis = 0; axis < 3; axis++) foreach (int j in new[] { i + volume.Step(axis), i - volume.Step(axis) }) if (Meat(j) && near[j] > near[i] + 1) { near[j] = (byte)(near[i] + 1); queue.Enqueue(j); } }
        // Between two cuts that run beside each other lie small pockets; a press on one of those means the meat next to it.
        int own = PieceOf(grain); var from = At(grain); var starts = new List<(float Far, int Grain)>(); for (int i = 0; i < count; i++) if (Meat(i) && near[i] >= bridge && PieceOf(i) == own && Vector3.Distance(At(i), from) is < .018f and var d) starts.Add((d, i)); starts.Sort();
        var found = new List<int>(); bool open = false; foreach (var (_, start) in starts)
        {
            if (flesh[start] != 0) continue; found = [start]; flesh[start] = 1; open = false;
            for (int k = 0; k < found.Count; k++) { int i = found[k]; if (!open && MeatFlank.Goes(Uncut(i))) open = true; for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (volume.Linked(i, axis)) Go(i + s); if (volume.Linked(i - s, axis)) Go(i - s); } void Go(int j) { if (flesh[j] == 0 && Meat(j) && near[j] >= bridge) { flesh[j] = 1; found.Add(j); } } }
            if (open || found.Count >= 150) break; found = [];
        }
        Why = $"starts {starts.Count}, found {found.Count}, open {open}"; if (Map) { int xg = grain % volume.Nx, yg = grain / volume.Nx % volume.Ny; for (int down = 2; down < 12; down += 4) { Why += $"\n below {down * 2} mm\n"; for (int z = 0; z < volume.Nz; z += 2) { for (int x = 0; x < volume.Nx; x += 1) { int top = -1; for (int y = volume.Ny - 1; y >= 0; y--) if (volume.Inside[volume.Index(x, y, z)]) { top = y; break; } int i = top - down < 0 ? -1 : volume.Index(x, top - down, z); Why += i < 0 || !volume.Inside[i] ? ' ' : volume.IsBone(i) ? 'B' : i == grain ? '@' : PieceOf(i) != own ? 'o' : flesh[i] == 1 ? '#' : near[i] == 0 ? '.' : near[i] == 1 ? ':' : '-'; } Why += "\n"; } } }
        if (open || found.Count == 0) return []; flesh.Clear(); foreach (int i in found) flesh[i] = 1;
        // The grains beside the cuts, which were left out, go with the side they are nearer to.
        int first = 0; for (int round = 0; round < bridge + 1; round++) { int last = found.Count; for (int k = first; k < last; k++) { int i = found[k]; for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (volume.Linked(i, axis)) Take(i + s); if (volume.Linked(i - s, axis)) Take(i - s); } void Take(int j) { if (flesh[j] == 0 && Meat(j) && near[j] < bridge) { flesh[j] = 1; found.Add(j); } } } first = last; }
        return found;
    }
    /// <summary>The whole leg with its bones, when knives went through all the flesh that holds it to the trunk: the joint alone does not hold it. Empty as long as flesh does.</summary>
    public List<int> Limb(int bridge = 3)
    {
        var search = new Search(null);
        foreach (int _ in Limb(search, bridge)) { }
        return search.Found;
    }
    // Classify only the uncut lattice here. Current stroke edges are added
    // separately at query time, so abandoning a gesture cannot alter this map.
    private sealed class LegIndex
    {
        internal readonly Thin<sbyte> Kind;
        internal readonly List<int> Boundary = [];
        internal int Start = -1;
        internal IEnumerator<int>? Work;
        private readonly (int, int, int, int) key;

        internal LegIndex(MeatSoft owner)
        {
            key = owner.LegKey;
            Kind = new(owner.volume.Inside.Length);
            Work = Build(owner, MeatFlank.Near).GetEnumerator();
        }
        internal bool Matches(MeatSoft owner) => key == owner.LegKey;
        internal bool Advance()
        {
            if (Work is null) return false;
            if (Work.MoveNext()) return true;
            Work.Dispose();
            Work = null;
            return false;
        }
        private IEnumerable<int> Build(MeatSoft owner, int side)
        {
            var v = owner.volume;
            var middle = MeatFlank.ThighAt;
            double best = 9;
            // Each negative neighbour is already classified. Visit each pair
            // once and retain only the edges that can seed the bridge search.
            for (int i = 0; i < v.Inside.Length; i++)
            {
                if ((i & 4095) == 4095) yield return i;
                if (!v.Inside[i]) continue;
                var point = owner.Uncut(i);
                sbyte kind = (sbyte)(MeatFlank.SideOf(point) != side ? 2 :
                    !v.IsBone(i) ? 0 : MeatFlank.LegBone(point) ? 1 : 2);
                Kind[i] = kind;
                if (kind == 1 && (point - middle).Length is var d && d < best)
                    (best, Start) = (d, i);
                for (int axis = 0; axis < 3; axis++)
                {
                    int j = i - v.Step(axis);
                    if (j < 0 || !v.Inside[j]) continue;
                    sbyte other = Kind[j];
                    if ((kind < 2) != (other < 2)) Boundary.Add(kind < 2 ? i : j);
                    else if (kind == 0 && other == 0 && !v.Linked(j, axis))
                    {
                        Boundary.Add(i);
                        Boundary.Add(j);
                    }
                }
            }
        }
    }
    private (int, int, int, int) LegKey => (Version, volume.GrainCount, volume.CutLinks, MeatFlank.Near);
    private LegIndex? legIndex;
    private LegIndex CurrentLeg()
    {
        if (legIndex is null || !legIndex.Matches(this)) legIndex = new(this);
        return legIndex;
    }
    internal void PrepareLeg()
    {
        var map = CurrentLeg();
        if (map.Work is null) return;
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < 32 && map.Advance(); i++)
            if (System.Diagnostics.Stopwatch.GetElapsedTime(begin).TotalMilliseconds >= 1.2) break;
    }
    private IEnumerable<int> Limb(Search search, int bridge)
    {
        searchSerial++;
        bool Linked(int i, int axis) => volume.Linked(i, axis) && search.Stroke?.Cuts(i, axis) != true;
        if (!MeatFlank.On || !MeatFlank.Hip || nailed < 0) yield break;
        int count = volume.Inside.Length, body = PieceOf(nailed);
        var map = CurrentLeg();
        while (map.Advance()) yield return 0;
        var legs = map.Kind;
        bool Own(int i) => volume.Inside[i] && legs[i] < 2;
        if (flesh.Length != count) (flesh, near) = (new(count), new(count, byte.MaxValue));
        flesh.Clear(); near.Clear();
        var queue = new Queue<int>();
        void Edge(int i) { if (near[i] != 0) { near[i] = 0; queue.Enqueue(i); } }
        int visits = 0;
        foreach (int i in map.Boundary)
        {
            Edge(i);
            if ((++visits & 4095) == 0 && search.Stroke is not null) yield return i;
        }
        if (search.Stroke is { } pending)
            foreach (var (low, axis, _) in pending.Edges)
            {
                int high = low + volume.Step(axis);
                if (Own(low) && Own(high) && legs[low] == 0 && legs[high] == 0)
                {
                    Edge(low);
                    Edge(high);
                }
            }
        while (queue.TryDequeue(out int i)) {
            if ((++visits & 2047) == 0 && search.Stroke is not null) yield return i;
            if (near[i] + 1 >= bridge) continue; for (int axis = 0; axis < 3; axis++) { Visit(i + volume.Step(axis)); Visit(i - volume.Step(axis)); }
            void Visit(int j) { if (Own(j) && legs[j] == 0 && near[j] > near[i] + 1) { near[j] = (byte)(near[i] + 1); queue.Enqueue(j); } } }
        // From the middle of the thigh bone through bone and flesh, as far as it goes.
        int start = map.Start; if (start < 0 || PieceOf(start) != body) yield break;
        bool Go(int j) => flesh[j] == 0 && Own(j) && (legs[j] == 1 || near[j] >= bridge); var found = new List<int> { start }; flesh[start] = 1; int trunk = 0;
        for (int k = 0; k < found.Count; k++) { if ((k & 1023) == 1023 && search.Stroke is not null) yield return k;
            int i = found[k]; if (legs[i] == 0 && MeatFlank.Trunk(Uncut(i))) { search.Bridge = BridgeAt(search, i); trunk++; break; } for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (Linked(i, axis) && Go(i + s)) { flesh[i + s] = (byte)(2 + axis * 2); found.Add(i + s); } if (Linked(i - s, axis) && Go(i - s)) { flesh[i - s] = (byte)(3 + axis * 2); found.Add(i - s); } } }
        Why = $"leg {found.Count}, of it trunk {trunk}"; if (trunk > 0 || found.Count < 20000) yield break;
        int first = 0; for (int round = 0; round < bridge + 1; round++) { int last = found.Count; for (int k = first; k < last; k++) { if ((k & 1023) == 1023 && search.Stroke is not null) yield return k; int i = found[k]; for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (Linked(i, axis)) Take(i + s); if (Linked(i - s, axis)) Take(i - s); } void Take(int j) { if (flesh[j] == 0 && Own(j) && legs[j] == 0 && near[j] < bridge) { flesh[j] = 1; found.Add(j); } } } first = last; }
        search.Found = found;
    }
    /// <summary>For checks: the body cut across, seen along it: x the flesh is cut somewhere between two places, # it is not, B bone.</summary>
    public string Across(double from, double to)
    {
        var t = new System.Text.StringBuilder(); int a = (int)((from - volume.Origin.X) / volume.H), b = (int)((to - volume.Origin.X) / volume.H); for (int y = volume.Ny - 1; y >= 0; y -= 2) { for (int z = 0; z < volume.Nz; z++) { int inside = 0, bone = 0, cut = 0; for (int px = a; px < b; px++) { int i = volume.Index(px, y, z); if (volume.Inside[i]) { inside++; if (volume.IsBone(i)) bone++; if (!volume.Linked(i, 0) || !volume.Inside[i + 1]) cut++; } } t.Append(inside == 0 ? ' ' : cut > 0 ? 'x' : bone > 0 ? 'B' : '#'); } t.Append('\n'); } return t.ToString();
    }
    private readonly Dictionary<int, int[][]> pegs = [];
    /// <summary>A grain in the middle of the thigh bone, and whether the leg is off the body.</summary>
    public int Thigh => ThighOf(MeatFlank.Near); internal int ThighOf(int side) { var p = Pegs(side); return p[0].Length == 0 ? -1 : p[0][0]; }
    public bool LegOff => OffOf(MeatFlank.Near); internal bool OffOf(int side) => MeatFlank.On && MeatFlank.Hip && nailed >= 0 && ThighOf(side) is >= 0 and var t && PieceOf(t) != PieceOf(nailed);
    internal static int[] Sides => MeatFlank.Both ? [1, -1] : [1]; private readonly Dictionary<int, int> shins = [];
    /// <summary>The end of the shin bone, where the drawn foot goes on: with it goes the foot, wherever the leg was parted.</summary>
    public int Shin => ShinOf(MeatFlank.Near);
    internal int ShinOf(int side)
    {
        if (shins.TryGetValue(side, out int shin)) return shin;
        if (!MeatFlank.Hip || volume.Kind is null) return -1;
        // X increases monotonically. As soon as a leg bone is found only
        // the last six millimetres can affect the foot attachment. Avoid
        // evaluating the expensive leg field over the entire skeleton.
        float far = -9;
        var end = new List<int>();
        for (int column = volume.Nx - 1; column >= 0; --column)
        {
            if (volume.Position(column, 0, 0).X <= far - .006) break;
            for (int i = column; i < volume.Inside.Length; i += volume.Nx)
            {
                if (!volume.IsBone(i) || !volume.Inside[i]) continue;
                var p = Uncut(i);
                if (MeatFlank.SideOf(p) != side || !MeatFlank.LegBone(p)) continue;
                far = Math.Max(far, (float)p.X); end.Add(i);
            }
        }
        if (end.Count == 0) return -1;
        end.Sort(); // original summation and tie-breaking order
        var mean = end.Aggregate(Vector3.Zero, (s, i) => s + Uncut(i).ToVector3()) / end.Count;
        return shins[side] = end.MinBy(i => Vector3.Distance(Uncut(i).ToVector3(), mean));
    }
    /// <summary>The stiff lump of bone a grain of bone belongs to.</summary>
    internal MeatBone? BoneOf(int grain) => grain >= 0 && grainCell[grain] is >= 0 and var c && c < boneOf.Length && boneOf[c] is >= 0 and var b && b < Bones.Count ? Bones[b] : null;
    private int[][] Pegs(int side) { if (pegs.TryGetValue(side, out var had)) return had; var all = new[] { new List<int>(), new List<int>(), new List<int>() }; var at = MeatFlank.MarksOf(side); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && volume.IsBone(i)) for (int k = 0; k < 3; k++) if ((Uncut(i) - at[k]).Length < .008) all[k].Add(i); return pegs[side] = [.. all.Select(l => l.ToArray())]; }
    /// <summary>Three places of the leg bones, as they were and as they are now. What is only drawn of the leg goes with them.</summary>
    public (Vector3[] Was, Vector3[] Is)? LegBones(int side = 0) { var pegs = Pegs(side == 0 ? MeatFlank.Near : side); var was = new Vector3[3]; var now = new Vector3[3]; for (int k = 0; k < 3; k++) { int many = 0; foreach (int i in pegs[k]) if (grainCell[i] >= 0) { was[k] += Uncut(i).ToVector3(); now[k] += At(i); many++; } if (many == 0) return null; was[k] /= many; now[k] /= many; } return (was, now); }
    /// <summary>For checks: what the last question came to, and a map of the flesh below the skin.</summary>
    public string Why { get; private set; } = ""; public bool Map; public static bool Twice; private Thin<byte> sort6 = new(0);
    private P3 Uncut(int i) => volume.Position(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny));
    internal sealed class Portion
    {
        internal int Grain = -1, Ribs;
        internal bool Leg;
        internal (int Low, int Axis, MeatVolume.Crossing Face)? Tab;
        internal int Foot = -1;
        internal Vector3 Shift;
        internal Grains Own = null!;
        internal List<int>? Banks;
        internal double Grams;
        internal string Name = ""; internal Vector3[] Rim = []; internal bool Round;
        internal string Label => $"{Name}　約{Math.Max(1, Math.Round(Grams))}g";
    }

    internal sealed class Forecast(int count)
    {
        internal readonly MeatVolume.Stroke Stroke = new(count);
        internal readonly List<Portion> Parts = [];
        internal readonly List<int> Banks = [];
        internal Vector3? Joined;
        internal string Reason = "この線では取れない　ぐるっと囲む";
        internal string Label = "";
        /// <summary>The cut goes through a bone of the leg as well.</summary>
        internal bool Sawn, Bow, Blocked, Shaft, Unsafe;
        internal int Anchor = -1;
        internal bool Last, Across;
    }

    internal Portion Weigh(Grains own, int grain, bool leg = false, int? countedRibs = null)
    {
        int ribs = countedRibs ?? (leg ? 0 : RibsIn(own));
        P3 sum = default; if (countedRibs is null && !leg && ribs == 0) foreach (int i in own) sum += Uncut(i);
        var mid = sum * (1.0 / own.Count);
        string name = leg ? "後ろ脚（骨ごと）" : ribs > 0 ? $"あばら（骨ごと{ribs}本）"
            : mid.X > .13 ? "後ろ脚の肉" : mid.X > .035 ? "腰の肉"
            : MeatFlank.TurnOf(mid) > .35 ? "お腹の肉" : MeatFlank.TurnOf(mid) < -.35 ? "背中の肉" : "わき腹の肉";
        if (countedRibs is null && !leg && ribs == 0 && MeatFlank.Hip)
        {
            int bones = 0; foreach (int i in own) if (volume.IsBone(i) && MeatFlank.LegBone(Uncut(i)) && ++bones > 200) break;
            if (bones > 200) name = Sides.Any(s => own.Contains(ShinOf(s))) ? "すね（骨ごと）" : "もも（骨ごと）";
        }
        return new() { Grain = grain, Leg = leg, Ribs = ribs, Own = own, Name = name, Grams = own.Count * volume.H * volume.H * volume.H * 1.06e6 };
    }

    // The nailed side is rigid. Store exactly the swept links, including the ones scraped off bone.
    /// <summary>The sides of the deer whose hide is off: 1 the near one, 2 the far one.</summary>
    internal int Skinned = 3;
    internal void DrawEdge(Forecast plan, Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1,
        (Quaternion Turn, Vector3 From, Vector3 To) set, bool through, bool behind = false)
    {
        int body = NailedPiece;
        var turn = Quaternion.Conjugate(set.Turn);
        P3 Local(Vector3 p) => P3.From(Vector3.Transform(p - set.To, turn) + set.From);
        float first = ToBone(a0, b0), last = ToBone(a1, b1);
        if (!behind && (first < 1 || last < 1)) plan.Blocked = true;
        Vector3 Stop(Vector3 a, Vector3 b, float t) => through || behind ? b : Vector3.Lerp(a, b, Math.Min(1, t + .024f));
        volume.Recording = plan.Stroke; int side = MeatFlank.Near; volume.Allow = MeatFlank.Both ? i => PieceOf(i) == body && MeatFlank.SideOf(Uncut(i)) is var on && (through ? on == side : (Skinned & (on > 0 ? 1 : 2)) != 0) : i => PieceOf(i) == body; // what goes right through one leg leaves the other alone, and below the hide nothing is cut
        try
        {
            volume.CutSweep(Local(a0), Local(Stop(a0, b0, first)), Local(a1), Local(Stop(a1, b1, last)));
            Scrape(a1, b1, last);
        }
        finally { volume.Allow = null; volume.Recording = null; }
    }

    internal IEnumerable<int> Foretell(Forecast plan, int grain, bool across)
    {
        if (plan.Stroke.Edges.Count == 0) { plan.Reason = "ここには切れる肉がありません"; yield break; }
        var search = new Search(plan.Stroke);
        if (across && !LegOff)
        {
            foreach (int n in Limb(search, 3)) yield return n;
            if (search.Found.Count > 0 && search.Found.Contains(Thigh))
            {
                // Retain the ordered knife selection used when the leg is pulled free.
                var selection = new HashSet<int>(search.Found.Count);
                foreach (int i in search.Found)
                {
                    selection.Add(i);
                    if ((selection.Count & 4095) == 0) yield return i;
                }
                plan.Parts.Add(Weigh(selection, Thigh, true));
                yield break;
            }
            plan.Reason = "付け根に肉が残っています";
        }
        if (search.Bridge >= 0) plan.Joined = At(search.Bridge);
        if (grain < 0 || PieceOf(grain) != NailedPiece || volume.IsBone(grain) || volume.Kind![grain] == MeatFlank.Gap)
        {
            if (grain >= 0 && volume.IsBone(grain)) { plan.Blocked = true; plan.Joined = At(grain); plan.Reason = "骨で刃が止まります"; }
            yield break;
        }
        foreach (float slab in new[] { MeatFlank.Slab, .024f, .016f })
        {
            search.Found.Clear();
            foreach (int n in Bounded(search, grain, 2, slab)) yield return n;
            if (search.Found.Count > 60) break;
        }
        if (search.Found.Count <= 60) { if (search.Bridge >= 0) plan.Joined = At(search.Bridge); yield break; }
        // Only the connected part in the hand can follow it. Rack may have trimmed a tip.
        int start = search.Found.Contains(grain) ? grain : search.Found[0];
        var connected = new HashSet<int>(search.Found.Count) { start };
        int visits = 0;
        var queue = new Queue<int>(); queue.Enqueue(start);
        while (queue.TryDequeue(out int i))
        {
            if ((++visits & 1023) == 0) yield return i;
            for (int a = 0; a < 3; a++)
            {
                int s = volume.Step(a);
                if (flesh[i + s] == 1 && volume.Linked(i, a) && !plan.Stroke.Cuts(i, a) && connected.Add(i + s)) queue.Enqueue(i + s);
                if (flesh[i - s] == 1 && volume.Linked(i - s, a) && !plan.Stroke.Cuts(i - s, a) && connected.Add(i - s)) queue.Enqueue(i - s);
            }
        }
        if (connected.Count >= Crumb && plan.Stroke.Edges.Any(e => connected.Contains(e.Low) || connected.Contains(e.Low + volume.Step(e.Axis))))
            plan.Parts.Add(Weigh(connected, start));
        else plan.Reason = "この線では取れない　ぐるっと囲む";
    }

    internal int Apply(Forecast plan, bool board = false, Grains? pull = null)
    {
        int count = 0;
        Team.During(() =>
        {
            int previous = NailedPiece;
            if (plan.Anchor >= 0)
            {
                UsedSaw = true;
                wholeCuts |= plan.Last || plan.Across || plan.Parts.Any(p => p.Own.Count >= 180000 || TakesFace(p.Own));
                nailed = plan.Last ? -1 : plan.Anchor;
                if (plan.Last || plan.Across) Opened = true;
            }
            volume.Apply(plan.Stroke);
            if (pull is not null && volume.Severed.Count != 0)
            {
                Outward(pull);
                // Same final radius and bone rules as the last manual pull.
                SeverOutward(MeatFlank.JointAt.ToVector3(), .70f, pull.KnifeSelection);
            }
            count = volume.Severed.Count;
            if (count == 0) return;
            Release(); trails = []; left = [];
            var touched = new HashSet<int>();
            foreach (var (low, axis) in volume.Severed)
            {
                touched.Add(LatticeOf(low)); touched.Add(LatticeOf(low + volume.Step(axis)));
                if (board && grainCell[low] >= 0 && cells[grainCell[low]].Asleep && !Solid(PieceOf(low))) Wake(PieceOf(low));
            }
            Regroup(touched); Rewire(touched, previous, board); RefreshSurface();
            if (board && solid.Count > 0)
            {
                var cut = new HashSet<int>();
                foreach (var (low, axis) in volume.Severed)
                {
                    cut.Add(PieceOf(low)); cut.Add(PieceOf(low + volume.Step(axis)));
                }
                foreach (int piece in cut) if (Solid(piece) && !IsServed(piece)) Land(Take(piece, default));
            }
        });
        return count;
    }
    internal void EndPull() { outOf = null; outward = []; }
    private object? outOf; private List<(int Low, int Axis, bool Before, Vector3 At)> outward = [];
    /// <summary>Looks up which links lead out of a piece. Done a picture before it is parted, or the first time it is asked for.</summary>
    internal void Outward(IReadOnlyCollection<int> grains)
    {
        // While a piece is drawn off, it is asked for again every few millimetres: which links lead out of it stays the same.
        if (ReferenceEquals(outOf, grains)) return;
        outOf = grains; var all = new List<(int, int, bool, Vector3)>();
        // One bit per grain. Membership is probed six times per grain,
        // in the selection's original order, including the boundary.
        var own = new uint[(volume.Inside.Length + 31) >> 5];
        foreach (int i in grains) own[i >> 5] |= 1u << (i & 31);
        bool Has(int i) => (own[i >> 5] & (1u << (i & 31))) != 0;
        Span<int> steps = [volume.Step(0), volume.Step(1), volume.Step(2)];
        foreach (int i in grains)
        {
            if (Has(i + steps[0]) && Has(i - steps[0]) && Has(i + steps[1]) && Has(i - steps[1]) && Has(i + steps[2]) && Has(i - steps[2])) continue;
            var at = Uncut(i).ToVector3();
            for (int axis = 0; axis < 3; axis++)
            {
                int s = steps[axis];
                if (!Has(i + s)) all.Add((i, axis, false, at));
                if (!Has(i - s)) all.Add((i - s, axis, true, at));
            }
        }
        outward = all;
    }
    private void SeverOutward(Vector3 from, float within, HashSet<int>? hipSide)
    {
        float squared = within * within;
        foreach (var (low, axis, before, at) in outward)
            if (Vector3.DistanceSquared(at, from) <= squared && (!before || volume.Inside[low]) &&
                volume.Sever(low, axis, hipSide))
                volume.Severed.Add((low, axis));
    }
    /// <summary>How far the links that <see cref="Outward"/> found lie from a place, at most.</summary>
    internal float Outmost(Vector3 from) { float far = 0; foreach (var link in outward) far = Math.Max(far, Vector3.DistanceSquared(link.At, from)); return MathF.Sqrt(far); }
    /// <summary>Parts these grains from all others that are nearer than a distance to a place in the uncut shape. Returns the links that gave way.</summary>
    public int Free(IReadOnlyCollection<int> grains, Vector3 from, float within, bool hip = false)
    {
        int count = 0; Team.During(() =>
        {
            Outward(grains);
            var hipSide = !hip ? null : grains is Grains group ? group.KnifeSelection : grains as HashSet<int>;
            volume.Severed.Clear();
            SeverOutward(from, within, hipSide);
            count = volume.Severed.Count;
            if (count == 0) return; Release(); trails = []; left = []; var touched = new HashSet<int>(); foreach (var (low, axis) in volume.Severed) { touched.Add(LatticeOf(low)); touched.Add(LatticeOf(low + volume.Step(axis))); }
            Regroup(touched); Rewire(touched); RefreshSurface();
        });
        return count;
    }
    /// <summary>A knife that went down to the board leaves no thread behind: parts what still holds across the upright sheet through an edge. Bone stays whole.</summary>
    public int Through(Vector3 a, Vector3 b, bool[] chosen)
    {
        int count = 0;
        Team.During(() =>
        {
            foreach (int n in Through(a, b, chosen, null, null)) count = n;
            if (count == 0) return;
            Release(); trails = []; left = [];
            var touched = new HashSet<int>();
            foreach (var (low, axis) in volume.Severed)
            {
                touched.Add(LatticeOf(low)); touched.Add(LatticeOf(low + volume.Step(axis)));
            }
            Regroup(touched); Rewire(touched); RefreshSurface();
        });
        return count;
    }

    // On the board the plane is fixed when the finger lifts. Only the cut pieces move.
    /// <summary>Whether a line meets bone in what it parts. The knife goes through it on the rock, across it as well as along it.</summary>
    private bool Crosses(Vector3 a, Vector3 way, Vector3 side, float length, int i)
    {
        var d = At(i) - a;
        return MathF.Abs(Vector3.Dot(d, side)) < .002f && Vector3.Dot(d, way) is var along && along > 0 && along < length;
    }
    private IEnumerable<int> Through(Vector3 a, Vector3 b, bool[] chosen, Grains? selected, float? stop, bool saw = false)
    {
        var way = Vector3.Normalize((b - a) with { Y = 0 });
        var side = new Vector3(-way.Z, 0, way.X);
        float length = Vector3.Distance(a with { Y = 0 }, b with { Y = 0 });
        int total = volume.Inside.Length, count = 0;
        var off = new Paged<float>(total, float.NaN);
        IEnumerable<int> indices = selected is null ? Enumerable.Range(0, total) : selected;
        int work = 0;
        void Project(int i)
        {
            if (!chosen[i] || !volume.Inside[i] || grainCell[i] < 0 || volume.IsBone(i) && !saw) return;
            var d = At(i) - a;
            float along = Vector3.Dot(d, way), o = Vector3.Dot(d, side);
            if ((stop is null || d.Y + a.Y >= stop.Value) && along > 0 && along < length && MathF.Abs(o) < .015f) off[i] = o;
        }
        if (selected is null)
        {
            int layer = volume.Nx * volume.Ny;
            Parallel.For(0, volume.Nz, z => { for (int i = z * layer; i < (z + 1) * layer; i++) Project(i); });
            volume.Severed.Clear();
        }
        else foreach (int i in indices)
        {
            Project(i);
            if ((++work & 8191) == 0) yield return 0;
        }
        foreach (int i in indices)
        {
            if (selected is not null && (++work & 16383) == 0) yield return 0;
            if (float.IsNaN(off[i])) continue;
            for (int axis = 0; axis < 3; axis++)
            {
                int j = i + volume.Step(axis);
                if (j >= total || float.IsNaN(off[j]) || off[i] > 0 == off[j] > 0) continue;
                if (selected is null)
                {
                    if (volume.Sever(i, axis)) { volume.Severed.Add((i, axis)); count++; }
                }
                else
                {
                    Vector3 normal = Vector3.Transform(side, Quaternion.Conjugate(cells[grainCell[i]].Turn));
                    if (volume.Across(i, axis, off[i] / (off[i] - off[j]), normal)) count++;
                }
            }
        }
        if (racks && !saw)
        {
            // The meat on the other side of a grazed rib lets go of it.
            Regions();
            var lies = new Dictionary<int, (double Sum, int Many)>();
            foreach (int i in indices)
            {
                if (selected is not null && (++work & 16383) == 0) yield return 0;
                if (regions![i] <= 0 || !chosen[i] || !volume.Inside[i] || grainCell[i] < 0 || !volume.IsBone(i)) continue;
                var q = lies.GetValueOrDefault(regions[i]);
                lies[regions[i]] = (q.Sum + Vector3.Dot(At(i) - a, side), q.Many + 1);
            }
            if (lies.Count > 0) foreach (int i in indices)
            {
                if (selected is not null && (++work & 8191) == 0) yield return 0;
                for (int axis = 0; axis < 3; axis++)
                {
                    int j = i + volume.Step(axis);
                    if (j >= total || !volume.Inside[i] || !volume.Inside[j] || volume.IsBone(i) == volume.IsBone(j)) continue;
                    var (bone, meat) = volume.IsBone(i) ? (i, j) : (j, i);
                    if (regions![bone] <= 0 || float.IsNaN(off[meat]) || !lies.TryGetValue(regions[bone], out var q)
                        || Math.Abs(q.Sum / q.Many) < .003 || off[meat] > 0 == q.Sum > 0) continue;
                    if (volume.Sever(i, axis)) { if (selected is null) volume.Severed.Add((i, axis)); count++; }
                }
            }
        }
        yield return count;
    }
    internal IEnumerable<int> BoardPlan(Forecast plan, Vector3 a, Vector3 b, bool[] chosen, HashSet<int> pieces, float? stop)
    {
        var selected = new Grains(chosen.Length);
        Vector3 direction = Vector3.Normalize((b - a) with { Y = 0 });
        Vector3 across = new(-direction.Z, 0, direction.X);
        float length = Vector3.Distance(a with { Y = 0 }, b with { Y = 0 });
        int hits = 0, firstBone = -1;
        for (int i = 0; i < chosen.Length; i++)
        {
            if (volume.Inside[i] && pieces.Contains(PieceOf(i)))
            {
                selected.Add(i); chosen[i] = true;
                if (hits <= 8 && volume.IsBone(i) && grainCell[i] >= 0)
                {
                    if (firstBone < 0) firstBone = i;
                    if (Crosses(a, direction, across, length, i)) hits++;
                }
            }
            if ((i & 16383) == 16383) yield return i;
        }
        // No scratch recorder may survive a pause or cancellation.
        bool saw = plan.Sawn = hits > 8;
        if (saw && UsedSaw)
        {
            int bone = firstBone;
            if (bone >= 0) plan.Stroke.Saw = (byte)(Region(bone) > 0 ? 2 :
                Region(bone) == 0 && MeatFlank.TurnOf(Uncut(bone)) < -.78 ? 3 : 1);
        }
        using (var cut = Through(a, b, chosen, selected, stop, saw).GetEnumerator())
        {
            while (true)
            {
                volume.Recording = plan.Stroke; volume.Sawing = saw;
                try { if (!cut.MoveNext()) break; }
                finally { volume.Recording = null; volume.Sawing = false; }
                yield return cut.Current;
            }
        }
        // Flood from either bank of the recorded plane. A bone can still bridge both.
        var seen = new Grains(chosen.Length);
        var parts = new Dictionary<int, List<(IReadOnlyCollection<int> Set, int Start, int? Ribs)>>();
        var queue = new Queue<int>();
        foreach (var edge in plan.Stroke.Edges)
        {
            for (int end = 0; end < 2; end++)
            {
                int start = edge.Low + end * volume.Step(edge.Axis);
                if (seen.Contains(start) || !chosen[start]) continue;
                int piece = PieceOf(start);
                var found = new List<int>();
                Grains? large = null;
                HashSet<int>? ribs = null;
                seen.Add(start); queue.Enqueue(start);
                int work = 0;
                while (queue.TryDequeue(out int i))
                {
                    if (wholeCuts && found.Count == 4096)
                    {
                        large = new Grains(chosen.Length);
                        ribs = [];
                        foreach (int g in found) Include(g);
                        found.Clear();
                    }
                    if (large is null) found.Add(i); else Include(i);
                    if ((++work & 4095) == 0) yield return i;
                    void Include(int g)
                    {
                        large!.Add(g);
                        if (racks && volume.IsBone(g) && Region(g) is > 0 and var r) ribs!.Add(r);
                    }
                    for (int axis = 0; axis < 3; axis++)
                    {
                        int step = volume.Step(axis);
                        Visit(i, i + step, axis); Visit(i - step, i - step, axis);
                    }
                    void Visit(int low, int j, int axis)
                    {
                        if (!seen.Contains(j) && chosen[j] && volume.Linked(low, axis) && !plan.Stroke.Cuts(low, axis))
                        { seen.Add(j); queue.Enqueue(j); }
                    }
                }
                if (work < Crumb) continue;
                if (!parts.TryGetValue(piece, out var some)) parts[piece] = some = [];
                some.Add((large is null ? found : large, start, ribs?.Count));
            }
        }
        foreach (var some in parts.Values) if (some.Count > 1)
        {
            some.Sort((p, q) => p.Set.Count.CompareTo(q.Set.Count));
            for (int i = 0; i + 1 < some.Count; i++)
                plan.Parts.Add(Weigh(some[i].Set is Grains bits ? bits : some[i].Set.ToHashSet(), some[i].Start, countedRibs: some[i].Ribs));
        }
        if (plan.Parts.Count == 0)
        {
            var d = b - a;
            var side = Vector3.Normalize(new Vector3(-d.Z, 0, d.X));
            float best = float.MaxValue;
            bool bone = stop is not null;
            int tried = 0;
            foreach (int i in selected)
            {
                if ((++tried & 8191) == 0) yield return tried;
                var q = At(i);
                float along = Vector3.Dot(q - a, d) / Math.Max(d.LengthSquared(), 1e-10f);
                float offset = Vector3.Dot(q - a, side);
                bool hard = volume.IsBone(i) && Math.Abs(offset) < .003f && along is >= 0 and <= 1;
                float far = Vector3.DistanceSquared(q, a + d * Math.Clamp(along, 0, 1));
                if (hard) { bone = true; far *= .1f; }
                if (far >= best) continue;
                for (int axis = 0; axis < 3; axis++)
                {
                    int j = i + volume.Step(axis);
                    if (!chosen[j] || !volume.Linked(i, axis) || plan.Stroke.Cuts(i, axis)) continue;
                    if (hard || offset > 0 != Vector3.Dot(At(j) - a, side) > 0) { (best, plan.Joined) = (far, q); break; }
                }
            }
            plan.Reason = bone ? MeatFlank.On && MeatFlank.Hip ? "骨で刃が止まります　骨を横切る線なら切れる" : "骨で刃が止まります" : "まだ肉がつながっています";
            plan.Joined ??= (a + b) * .5f;
        }
    }
    /// <summary>Wakes the lumps that are no longer part of the body, up to a number of grains. A larger one that was sliced off clings where it is until a hand takes it.</summary>
    public int Loosened(int most = int.MaxValue)
    {
        if (nailed < 0) return 0;
        int body = PieceOf(nailed), many = 0;
        // Rewire assigns each grain to exactly one live cell, including
        // split cells. Sum their populations instead of rescanning the grid.
        var counts = new Dictionary<int, int>();
        if (most < int.MaxValue)
            for (int n = 0; n < cellCount; n++)
            {
                ref readonly var cell = ref cells[n];
                if (cell.Alive && cell.Piece != body)
                    counts[cell.Piece] = counts.GetValueOrDefault(cell.Piece) + cell.Grains;
            }
        for (int n = 0; n < cellCount; n++)
        {
            ref readonly var cell = ref cells[n];
            if (cell.Alive && cell.Asleep && cell.Piece != body &&
                counts.GetValueOrDefault(cell.Piece) <= most && Wake(cell.Piece)) many++;
        }
        if (many > 0) Schedule();
        return many;
    }
    private bool Wake(int piece)
    {
        if (nailed >= 0 && PieceOf(nailed) == piece || Solid(piece)) return false;
        bool any = false; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece && cells[n].Asleep) { cells[n].Asleep = false; any = true; }
        if (any) { props.Remove(piece); calm.Remove(piece); } return any;
    }

    /// <summary>Wakes lumps that are pushed or whose support moved, and lets lumps sleep whose cells all stayed in place for half a second.</summary>
    private bool Settle()
    {
        if (!Sleeps) return false; bool changed = false;
        foreach (var (a, b) in pairs)
        {
            int one = samples[a].Cell, two = samples[b].Cell; if (cells[one].Asleep == cells[two].Asleep || Vector3.Dot(samples[a].At - samples[b].At, samples[b].Facing) > .001f) continue;
            if (Vector3.Dot(Middle(v, one) - Middle(v, two), samples[b].Facing) < -Shove) changed |= Wake(cells[cells[one].Asleep ? one : two].Piece);
        }
        // One trembling edge is not a lost support: a third of the remembered points must have moved.
        foreach (var (piece, list) in props.ToArray())
        {
            int gone = 0; foreach (var (grain, at) in list) if (grainCell[grain] < 0 || Vector3.DistanceSquared(At(grain), at) > Slip * Slip) gone++;
            if (gone * 3 > list.Length) changed |= Wake(piece);
        }
        if (++sinceLook >= Watch)
        {
            sinceLook = 0; bool same = seenVersion == Version; seenVersion = Version; if (seen.Length < cellCount) Array.Resize(ref seen, cells.Length);
            var moved = new Dictionary<int, (double Sum, int Count)>(); int holding = held.Count > 0 ? cells[samples[held[0].Sample].Cell].Piece : -1;
            for (int n = 0; n < cellCount; n++) if (cells[n].Alive && !cells[n].Asleep) { var m = Middle(x, n); moved.TryGetValue(cells[n].Piece, out var was); moved[cells[n].Piece] = (was.Sum + Vector3.DistanceSquared(m, seen[n]), was.Count + 1); seen[n] = m; }
            if (same) foreach (var (piece, (sum, count)) in moved)
            {
                double step = Math.Sqrt(sum / count); int shaking = tired[piece] = piece != holding && step < 3 * Calm ? tired.GetValueOrDefault(piece) + 1 : 0; // what only trembles for seconds may stop sooner
                int quiet = piece != holding && step < Calm * Math.Min(3, 1 + shaking / (Patient ? 5f : 12f)) ? calm.GetValueOrDefault(piece) + 1 : 0; calm[piece] = quiet; if (quiet < 30 / Watch) continue;
                var near = new List<(int, Vector3)>(); float deepest = 0;
                foreach (var (a, b) in pairs)
                {
                    bool first = cells[samples[a].Cell].Piece == piece, second = cells[samples[b].Cell].Piece == piece; if (first == second || Vector3.Dot(samples[a].At - samples[b].At, samples[b].Facing) > .0015f) continue;
                    deepest = Math.Max(deepest, -Vector3.Dot(samples[a].At - samples[b].At, samples[b].Facing)); int grain = samples[first ? b : a].Anchor; near.Add((grain, At(grain)));
                }
                if (deepest > .0022f && quiet < 150 / Watch) continue; // do not freeze an edge while it is stuck in its neighbour, but wait 2 s at most
                props[piece] = [.. near.Where((_, n) => n % (near.Count / 48 + 1) == 0)]; calm.Remove(piece); changed = true; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) cells[n].Asleep = true;
            }
        }
        if (changed) Schedule(); return changed; // the contacts were listed without the sleepers, so they must be listed again
    }

    private int Along(int lattice, int axis) => axis == 0 ? lattice % cx : axis == 1 ? lattice / cx % cy : lattice / (cx * cy);
    private void JoinFace(int lattice, int axis)
    {
        var list = joins[lattice * 3 + axis] = null;
        int count = axis == 0 ? cx : axis == 1 ? cy : cz; if (Along(lattice, axis) + 1 >= count || copies[lattice].Count == 0) return;
        Span<int> g = stackalloc int[3]; Span<int> lo = [lattice % cx * Side, lattice / cx % cy * Side, lattice / (cx * cy) * Side], n = [volume.Nx, volume.Ny, volume.Nz]; int p = (axis + 1) % 3, q = (axis + 2) % 3;
        g[axis] = lo[axis] + Side - 1; if (g[axis] + 1 >= n[axis]) return;
        for (g[p] = lo[p]; g[p] < Math.Min(lo[p] + Side, n[p]); g[p]++) for (g[q] = lo[q]; g[q] < Math.Min(lo[q] + Side, n[q]); g[q]++)
        {
            int i = volume.Index(g[0], g[1], g[2]), j = i + volume.Step(axis); if (!volume.Linked(i, axis) || !volume.Inside[j]) continue;
            list ??= joins[lattice * 3 + axis] = []; var pair = (grainCell[i], grainCell[j]); if (!list.Contains(pair)) list.Add(pair);
        }
    }
    private static int Find(int[] parent, int n) { while (parent[n] != n) n = parent[n] = parent[parent[n]]; return n; }
    private static void Union(int[] parent, int a, int b) { a = Find(parent, a); b = Find(parent, b); if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b); }

    // ---- bone and seams --------------------------------------------------------------------------------------------

    /// <summary>All bones, each stiff in itself. Ribs whose cells touch are one until a knife was between them.</summary>
    internal List<MeatBone> Bones = [];
    // The side of the deer: the leg is -1, spine and cage 0, and each rib has its own number.
    private bool racks => MeatFlank.On && MeatFlank.Hip && MeatFlank.Racks && !volume.Ribs; private const int RibBase = 80; private Thin<sbyte>? regions; private Dictionary<int, List<int>[]>? over;
    private int Region(int i) { Regions(); return regions![i]; }
    private const int Parts = 12;
    private void Regions()
    {
        if (regions is not null) return; int layer = volume.Nx * volume.Ny; var r = new Thin<sbyte>(volume.Inside.Length); Parallel.For(0, volume.Nz, z => { for (int i = z * layer; i < (z + 1) * layer; i++) if (volume.Inside[i] && (volume.IsBone(i) || volume.Kind![i] == MeatFlank.Gap)) { var p = Uncut(i); r[i] = (sbyte)(volume.IsBone(i) && MeatFlank.LegBone(p) ? MeatFlank.LegOf(p) : MeatFlank.Region(p, !volume.IsBone(i))); } });
        // The meat that lies right on each rib, in steps from the spine to the belly.
        over = []; for (int i = 0; i < r.Length; i++) if (volume.Inside[i] && r[i] > 0 && volume.IsBone(i) && MeatFlank.Entire(r[i])) { int part = Math.Clamp((int)((MeatFlank.TurnOf(Uncut(i)) - MeatFlank.RibLow) / (MeatFlank.RibHigh - MeatFlank.RibLow) * Parts), 0, Parts - 1); if (!over.TryGetValue(r[i], out var all)) over[r[i]] = all = [.. Enumerable.Range(0, Parts).Select(_ => new List<int>())]; for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (volume.Inside[i + s] && volume.Kind![i + s] == 1) all[part].Add(i + s); if (volume.Inside[i - s] && volume.Kind![i - s] == 1) all[part].Add(i - s); } } regions = r;
    }
    /// <summary>Ribs that lie from one end to the other under meat which is taken go with it, and so does the flesh between two of them. At the spine and at the belly they come out of their joints. The meat must be marked in <see cref="flesh"/>.</summary>
    private void Rack(List<int> found, MeatVolume.Stroke? preview)
    {
        if (preview is not null) preview.Retained = null;
        if (!racks || nailed < 0) return; Regions(); int own = PieceOf(found[0]), body = PieceOf(nailed); if (own != body) return; var with = new HashSet<int>(); foreach (var (rib, parts) in over!)
        {
            if (Region(nailed) == rib) continue; int mine = 0; foreach (var part in parts) { int a = 0, b = 0; foreach (int i in part) if (flesh[i] == 1) a++; else if (volume.Inside[i] && PieceOf(i) == body) b++; if (a > 0 && a >= b) mine++; } if (mine >= Parts - 1) with.Add(rib);
        }
        if (with.Count == 0) return;
        // The last two centimetres at the belly slip out of their meat, which stays on the deer: so one sees the bones, and where to cut between them.
        bool Tip(int i) => MeatFlank.TurnOf(Uncut(i)) > MeatFlank.RibHigh - .21;
        var skirt = preview is null ? null : preview.Retained = [];
        found.RemoveAll(i => { if (!Tip(i)) return false; skirt?.Add(i); flesh[i] = 0; return true; });
        for (int i = 0; i < regions!.Length; i++) if (regions[i] > 0 && volume.Inside[i] && PieceOf(i) == body && with.Contains(regions[i]) && (volume.IsBone(i) || with.Contains(regions[i] + 1) && !Tip(i)) && flesh[i] == 0) { flesh[i] = 1; found.Add(i); }
    }
    /// <summary>How many whole ribs a set of grains holds.</summary>
    internal int RibsIn(IEnumerable<int> grains) { if (!racks) return 0; var all = new HashSet<int>(); foreach (int i in grains) if (volume.IsBone(i) && Region(i) is > 0 and var r) all.Add(r); return all.Count; }
 private MeatBone legBone = new(); private int[] boneOf = []; internal MeatBone Bone => legBone;
    /// <summary>Bones that can come apart: ribs, or the side of the deer from which the leg comes off. Each lump of bone is stiff by itself.</summary>
    private bool Several => volume.Ribs || MeatFlank.On && MeatFlank.Hip; internal MeatBone BoneIn(int piece) { foreach (var b in Bones) if (cells[b.Cell].Alive && cells[b.Cell].Piece == piece) return b; return legBone; }
    private void Skeleton()
    {
        if (boneOf.Length < cellCount) boneOf = new int[cells.Length]; Array.Fill(boneOf, -1); var root = new int[nodeCount]; for (int n = 0; n < nodeCount; n++) root[n] = n;
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Bone > 0) for (int k = 1; k < 8; k++) Union(root, corners[n * 8], corners[n * 8 + k]);
        var parts = new SortedDictionary<int, (int Cell, Dictionary<int, Vector3> At, HashSet<int> Ribs)>(); for (int n = 0; n < cellCount; n++)
        {
            if (!cells[n].Alive || cells[n].Bone <= 0) continue; int one = Find(root, corners[n * 8]); if (!parts.TryGetValue(one, out var part)) parts[one] = part = (n, [], []); var low = CellCorner(cells[n].Lattice); if (volume.Ribs) part.Ribs.Add(MeatRib.RibAt(low.X + size / 2)); else if (racks) { for (ulong m = cells[n].Regions; m != 0; m &= m - 1) part.Ribs.Add(BitOperations.TrailingZeroCount(m) is var bit && bit < 3 ? bit - 2 : bit + RibBase); } else part.Ribs.Add(MeatFlank.LegBone(P3.From(low + new Vector3(size / 2))) ? -1 : -2);
            for (int k = 0; k < 8; k++) part.At[corners[n * 8 + k]] = low + size * new Vector3(k & 1, k >> 1 & 1, k >> 2);
        }
        Bones.Clear(); foreach (var part in parts.Values) { var b = new MeatBone { Cell = part.Cell, Of = racks ? part.Ribs : null, Ribs = volume.Ribs ? [.. part.Ribs] : [], Side = volume.Ribs || part.Ribs.Count > 1 ? 0 : part.Ribs.Min() }; b.Begin(cells[part.Cell].Turn); b.Set(part.At, w); b.Match(x); Bones.Add(b); }
        for (int k = 0; k < Bones.Count; k++) parts[parts.Keys.ElementAt(k)] = parts.ElementAt(k).Value with { Cell = k }; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Bone > 0) boneOf[n] = parts[Find(root, corners[n * 8])].Cell;
    }
    /// <summary>The ribs in a lump, from the back to the tip, and which way their outer side looks.</summary>
    internal List<(int Rib, Vector3 A, Vector3 B, Vector3 Up)> RibsOf(int piece) { var list = new List<(int, Vector3, Vector3, Vector3)>(); if (volume.Ribs) foreach (var b in Bones) if (cells[b.Cell].Alive && cells[b.Cell].Piece == piece) foreach (int n in b.Ribs) { var (a, t) = MeatRib.Line(n); list.Add((n, b.ToWorld(a), b.ToWorld(t), Vector3.Transform(Vector3.UnitY, b.Pose.Turn))); } if (racks) foreach (var b in Bones) if (cells[b.Cell].Alive && cells[b.Cell].Piece == piece) foreach (int n in b.Of!) if (n > 0) { var (a, t) = MeatFlank.RibLine(n); list.Add((n, b.ToWorld(a), b.ToWorld(t), Vector3.Transform(Vector3.UnitY, b.Pose.Turn))); } return list; }
    /// <summary>Follows one rib all round with the point of the knife, so that it comes out clean.</summary>
    internal int Bare(int rib) { int count = 0; Team.During(() =>
    {
        volume.Severed.Clear(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && volume.IsBone(i) && MeatRib.RibAt(volume.Position(i % volume.Nx, 0, 0).X) == rib) for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (volume.Unseam(i, axis)) { volume.Severed.Add((i, axis)); count++; } if (volume.Unseam(i - s, axis)) { volume.Severed.Add((i - s, axis)); count++; } }
        if (count == 0) return; Release(); trails = []; left = []; var touched = new HashSet<int>(); foreach (var (low, axis) in volume.Severed) { touched.Add(LatticeOf(low)); touched.Add(LatticeOf(low + volume.Step(axis))); if (grainCell[low] >= 0 && cells[grainCell[low]].Asleep) Wake(cells[grainCell[low]].Piece); } Regroup(touched); Rewire(touched); RefreshSurface();
    }); return count; }
    private bool led, steady; /// <summary>The other hand keeps the bone where it is, as when hide is drawn off.</summary>
    public bool Braced; private (Vector3 Centre, Quaternion Turn) ledFrom; private Vector3 ledHand;
    internal bool HasBone(int piece) { foreach (var b in Bones) if (cells[b.Cell].Alive && cells[b.Cell].Piece == piece) return true; return false; }
    private bool BoneSleeps { get { foreach (var b in Bones) if (!cells[b.Cell].Asleep) return false; return true; } }

    /// <summary>How far along a blade edge, 0 to 1, the first bone lies; more than 1 when it meets none.</summary>
    public float ToBone(Vector3 a, Vector3 b)
    {
        float first = 2; foreach (var bone in Bones)
        {
            if (Remote(bone, a, b)) continue; P3 p = P3.From(bone.ToUncut(a)), way = P3.From(bone.ToUncut(b)) - p; double far = way.Length, at = 0; while (at < far) { double d = bone.To(p + way * (at / far)); if (d < .0002) { first = Math.Min(first, (float)(at / far)); break; } at += Math.Max(d * .8, .0004); }
        }
        return first;
    }

    private static bool Remote(MeatBone bone, Vector3 a, Vector3 b) { if (bone.Ribs.Length == 0) return false; var way = b - a; float t = Math.Clamp(Vector3.Dot(bone.Pose.Centre - a, way) / Math.Max(1e-9f, way.LengthSquared()), 0, 1); return Vector3.Distance(a + way * t, bone.Pose.Centre) > .12f; }
    /// <summary>The point and the sides of a blade loosen the meat from the bone they glide along.</summary>
    private int Scrape(Vector3 a, Vector3 b, float end)
    {
        // Ribs lie close together: only a blade that really scrapes along one bares it, and one that is stopped by it does not.
        int count = 0; foreach (var bone in Bones)
        {
            if (Remote(bone, a, b) || volume.Recording is not null && cells[bone.Cell].Piece != NailedPiece) continue; bool rib = volume.Ribs || bone.Of is { } of && !of.Contains(0) && !of.Contains(-1) && !of.Contains(-2); Vector3 p = bone.ToUncut(a), way = bone.ToUncut(b) - p; float far = way.Length();
            for (float at = 0; at <= Math.Min(end, 1) * far; at += .003f) { var q = p + way * (at / far); double d = bone.To(P3.From(q)); if (d < (rib ? .0012 : .007)) count += Loosen(q, rib ? .003f : .011f); else at += Math.Max(0, (float)d * .7f - .005f); }
            if (end <= 1 && !rib) count += Loosen(p + way * end, .014f);
        }
        return count;
    }
    private int Loosen(Vector3 uncut, float radius)
    {
        int count = 0, reach = (int)MathF.Ceiling(radius / (float)volume.H); var o = volume.Origin; int gx = (int)Math.Round((uncut.X - o.X) / volume.H), gy = (int)Math.Round((uncut.Y - o.Y) / volume.H), gz = (int)Math.Round((uncut.Z - o.Z) / volume.H);
        for (int z = Math.Max(1, gz - reach); z <= Math.Min(volume.Nz - 2, gz + reach); z++) for (int y = Math.Max(1, gy - reach); y <= Math.Min(volume.Ny - 2, gy + reach); y++) for (int px = Math.Max(1, gx - reach); px <= Math.Min(volume.Nx - 2, gx + reach); px++)
        {
            int i = volume.Index(px, y, z); if (!volume.Inside[i] || Vector3.DistanceSquared(volume.Position(px, y, z).ToVector3(), uncut) > radius * radius) continue;
            for (int axis = 0; axis < 3; axis++) { int j = i + volume.Step(axis); if (volume.IsBone(i) != volume.IsBone(j) && volume.Unseam(i, axis)) { if (volume.Recording is null) volume.Severed.Add((i, axis)); count++; } }
        }
        return count;
    }

    private List<(int Cell, bool Bone)> parting = []; private readonly List<(float Pull, int Cell, bool Bone)> opening = []; private float[] drawn = []; private int sincePart; private byte drawnOut; private float strain, ease; /* checks since a seam last gave way: then the hand draws harder, bit by bit */ private int idle;
    private readonly List<float> pulls = []; private List<(float Pull, int Cell)> ripping = [];
    /// <summary>Muscles hang together along their seams by loose tissue only. Where a hand draws two of them apart the seam opens, beginning where it is open already.</summary>
    private void WatchSeams()
    {
        if (volume.Kind is null || Several || held.Count == 0 || led || trails.Count > 0 || ++sincePart < 3) return; sincePart = 0; idle++; parting.Clear(); int mine = cells[samples[held[0].Sample].Cell].Piece;
        if (drawn.Length < cellCount) drawn = new float[cells.Length]; drawnOut = volume.Kind[samples[held[0].Sample].Anchor]; opening.Clear();
        for (int n = 0; n < cellCount; n++) { if (!cells[n].Alive || cells[n].Piece != mine) { drawn[n] = 0; continue; } Frame(n, out var f0, out var f1, out var f2, x); drawn[n] = MathF.Sqrt(Math.Max(f0.LengthSquared(), Math.Max(f1.LengthSquared(), f2.LengthSquared()))); }
        for (int n = 0; n < cellCount; n++)
        {
            ref var c = ref cells[n]; if (!c.Alive || c.Piece != mine || c.Seam == default && !c.Clings) continue; Frame(n, out var f0, out var f1, out var f2, x); var s = c.Seam; float open = (f0 * s.X + f1 * s.Y + f2 * s.Z).Length(), most = c.Clings || c.Bone > 0 ? Around(c.Lattice) : drawn[n]; // next to the bone nothing gives; the flesh beside it shows the pull
            bool front = AtFront(c.Lattice), off = (c.Clings || c.Bone > 0) && most > OffBone && front; if (off || s != default && (open > SeamInside || most > SeamAskew || open > SeamEdge && front || front && (most = Math.Max(most, Around(c.Lattice))) > SeamBeside)) opening.Add((Math.Max(open, most), n, off));
        }
        // Flesh itself holds, but where a knife has been in it, it rips on from the cut.
        ripping.Clear(); if (volume.Bladed) for (int n = 0; n < cellCount; n++) if (drawn[n] > Rips && cells[n].Bone == 0 && volume.Kind[cells[n].First] == drawnOut) ripping.Add((drawn[n], n)); ripping.Sort((a, b) => b.Pull.CompareTo(a.Pull));
        // It opens little by little, where it is drawn the most.
        opening.Sort((a, b) => b.Pull.CompareTo(a.Pull)); foreach (var (_, cell, bone) in opening) parting.Add((cell, bone)); strain = 0; pulls.Clear(); for (int n = 0; n < cellCount; n++) if (drawn[n] > 0 && cells[n].Bone == 0 && volume.Kind[cells[n].First] == drawnOut) pulls.Add(drawn[n]);
        if (pulls.Count > 0) { pulls.Sort(); int few = Math.Max(1, pulls.Count / 40); for (int n = pulls.Count - few; n < pulls.Count; n++) strain += pulls[n] / few; } // not the single worst cell: one thin shred must not hold the hand back
        float Around(int l) { float most = 0; int px = l % cx, y = l / cx % cy, z = l / (cx * cy); for (int k = Math.Max(0, z - 1); k <= Math.Min(cz - 1, z + 1); k++) for (int j = Math.Max(0, y - 1); j <= Math.Min(cy - 1, y + 1); j++) for (int i = Math.Max(0, px - 1); i <= Math.Min(cx - 1, px + 1); i++) foreach (int id in copies[i + cx * (j + cy * k)]) most = Math.Max(most, drawn[id]); return most; }
        bool AtFront(int l) { int px = l % cx, y = l / cx % cy, z = l / (cx * cy); for (int k = z - 1; k <= z + 1; k++) for (int j = y - 1; j <= y + 1; j++) for (int i = px - 1; i <= px + 1; i++) { if (i < 0 || j < 0 || k < 0 || i >= cx || j >= cy || k >= cz) return true; var c = copies[i + cx * (j + cy * k)]; if (c.Count != 1 || cells[c[0]].Fill < .9f) return true; } return false; }
    }
    /// <summary>Opens the seams that the last step found overdrawn. Like a cut, it runs between two steps. Returns the parted links.</summary>
    public int Part()
    {
        if (parting.Count == 0 && ripping.Count == 0) return 0; int count = 0; Team.During(() =>
        {
            volume.Severed.Clear(); int opened = 0; foreach (var (id, bone) in parting)
            {
                if (opened >= AtOnce) break; int had = count;
                if (!cells[id].Alive) continue; int l = cells[id].Lattice, x0 = l % cx * Side, y0 = l / cx % cy * Side, z0 = l / (cx * cy) * Side;
                for (int z = Math.Max(1, z0 - 1); z < Math.Min(z0 + Side, volume.Nz - 1); z++) for (int y = Math.Max(1, y0 - 1); y < Math.Min(y0 + Side, volume.Ny - 1); y++) for (int px = Math.Max(1, x0 - 1); px < Math.Min(x0 + Side, volume.Nx - 1); px++)
                {
                    int i = volume.Index(px, y, z); for (int axis = 0; axis < 3; axis++) { int j = i + volume.Step(axis); if (grainCell[i] != id && grainCell[j] != id || volume.Kind![i] != drawnOut && volume.Kind[j] != drawnOut || !bone && (volume.IsBone(i) || volume.IsBone(j)) || !volume.Unseam(i, axis)) continue; volume.Severed.Add((i, axis)); count++; }
                }
                if (count > had) { opened++; idle = 0; }
            }
            opened = 0; foreach (var (_, id) in ripping)
            {
                if (opened >= AtOnce) break; if (!cells[id].Alive) continue; int l = cells[id].Lattice, x0 = Math.Max(1, l % cx * Side - 1), y0 = Math.Max(1, l / cx % cy * Side - 1), z0 = Math.Max(1, l / (cx * cy) * Side - 1), x1 = Math.Min(x0 + Side + 1, volume.Nx - 2), y1 = Math.Min(y0 + Side + 1, volume.Ny - 2), z1 = Math.Min(z0 + Side + 1, volume.Nz - 2), had = count;
                if (!volume.Notch(x0, y0, z0, x1, y1, z1, drawnOut, out var at, out var normal)) continue;
                for (int z = z0; z < z1; z++) for (int y = y0; y < y1; y++) for (int px = x0; px < x1; px++) { int i = volume.Index(px, y, z); for (int axis = 0; axis < 3; axis++) if (volume.Kind![i] == drawnOut && (grainCell[i] == id || grainCell[i + volume.Step(axis)] == id) && volume.Tear(i, axis, at, normal)) { volume.Severed.Add((i, axis)); count++; } }
                if (count > had) { opened++; idle = 0; }
            }
            ripping.Clear(); parting.Clear(); if (count == 0) return; var grip = held.Select(h => (samples[h.Sample].Anchor, samples[h.Sample].Rest, h.Offset, h.Weight)).ToArray();
            var touched = new HashSet<int>(); foreach (var (low, axis) in volume.Severed) { touched.Add(LatticeOf(low)); touched.Add(LatticeOf(low + volume.Step(axis))); }
            Regroup(touched); Rewire(touched); RefreshSurface(); var find = new Dictionary<(int, Vector3), int>(); for (int n = 0; n < sampleCount; n++) find[(samples[n].Anchor, samples[n].Rest)] = n;
            held.Clear(); foreach (var (anchor, rest, offset, weight) in grip) if (find.TryGetValue((anchor, rest), out int n)) held.Add((n, offset, weight)); if (fist && held.Count > 0 && !HasBone(cells[samples[held[0].Sample].Cell].Piece)) { fist = false; ease = Lead; held.RemoveAll(h => h.Weight < 1); } /* off the leg it hangs from the fingers */ if (held.Count > 0) return;
            for (int n = 0; n < sampleCount; n++) foreach (var g in grip) if (samples[n].Anchor == g.Anchor) { held.Add((n, g.Offset, g.Weight)); break; }
        });
        return count;
    }

    // ---- cutting ---------------------------------------------------------------------------------------------------

    private readonly bool[] shade = new bool[EdgePoints];
    /// <summary>A blade that comes down on bone stops there and only there: to both sides of it the edge goes on down.</summary>
    private void Shade(Vector3 a, Vector3 b) { foreach (var bone in Bones) for (int k = 0; k < EdgePoints; k++) if (!shade[k] && bone.To(P3.From(bone.ToUncut(Vector3.Lerp(a, b, k / (EdgePoints - 1f))))) < .0002) shade[k] = true; }
    private const int EdgePoints = 65;
    /// <summary>For each lump, the last blade edge as places in the uncut shape. Consecutive patches meet there exactly, however the meat has moved meanwhile.</summary>
    private Dictionary<int, P3[]> trails = []; private Vector3 edgeA, edgeB; private Dictionary<int, int> cameFrom = [];
    public void LiftBlade() { if (trails.Count > 0) (left, leftCuts) = (trails, volume.CutLinks); trails = []; Knife = null; }
    private Dictionary<int, P3[]> left = []; private int leftCuts; private float endBefore = 2;
    /// <summary>Puts the blade back where it was lifted, in the shape of the uncut meat, so that a stroke goes on without leaving a thin bridge. Not after another cut.</summary>
    public bool ResumeBlade() { if (left.Count == 0 || leftCuts != volume.CutLinks) return false; trails = left; left = []; return true; }

    /// <summary>Continues a stroke to a new edge position, in the shape the meat has right now. Returns the severed links.</summary>
    public int Slice(Vector3 a, Vector3 b) { int severed = 0; Team.During(() => severed = Carve(a, b)); return severed; }
    private int Carve(Vector3 a, Vector3 b)
    {
        int severed = 0; if (trails.Count == 0) { (edgeA, edgeB) = (a, b); trails = Locate(a, b); endBefore = ToBone(a, b); Array.Clear(shade); return 0; }
        int steps = Math.Clamp((int)MathF.Ceiling(Math.Max(Vector3.Distance(a, edgeA), Vector3.Distance(b, edgeB)) / .005f), 1, 12); Vector3 a0 = edgeA, b0 = edgeB;
        for (int n = 1; n <= steps; n++)
        {
            Vector3 a1 = Vector3.Lerp(edgeA, a, (float)n / steps), b1 = Vector3.Lerp(edgeB, b, (float)n / steps); var normal = Vector3.Cross(b1 - a1, (a1 + b1 - a0 - b0) / 2); if (normal.LengthSquared() < 1e-16f) continue; normal = Vector3.Normalize(normal);
            Lap(-1); var next = Locate(a1, b1); Lap(3); float end = ToBone(a1, b1); bool chop = Chosen is not null && Several && !volume.Ribs; if (chop) Shade(a1, b1); volume.Severed.Clear();
            foreach (var (piece, to) in next)
            {
                if (!trails.TryGetValue(piece, out var from)) continue; Vector3 origin = a1; int only = piece, last = chop ? EdgePoints - 1 : Math.Min(EdgePoints - 1, (int)MathF.Ceiling(Math.Min(end, endBefore) * (EdgePoints - 1)));
                // One lump may be folded: the places must also lie near the blade in the world.
                volume.Allow = i => grainCell[i] >= 0 && (Chosen is null || Chosen[i]) && cells[grainCell[i]].Piece == only && MathF.Abs(Vector3.Dot(At(i) - origin, normal)) < .008f;
                for (int k = 0; k < last; k++) if (!chop || !shade[k] && !shade[k + 1]) severed += volume.CutSweep(from[k], from[k + 1], to[k], to[k + 1]);
            }
            Lap(4); volume.Allow = null; severed += Scrape(a1, b1, end); endBefore = end; trails = next; (a0, b0) = (a1, b1); if (volume.Severed.Count == 0) continue;
            var touched = new HashSet<int>(); foreach (var (low, axis) in volume.Severed) { touched.Add(LatticeOf(low)); touched.Add(LatticeOf(low + volume.Step(axis))); }
            Release(); foreach (var (low, _) in volume.Severed) if (grainCell[low] >= 0 && cells[grainCell[low]].Asleep) Wake(cells[grainCell[low]].Piece); Regroup(touched); Rewire(touched); var kept = trails; trails = []; foreach (var (now, was) in cameFrom) if (kept.TryGetValue(was, out var t)) trails[now] = t; Lap(5);
        }
        (edgeA, edgeB) = (a, b); long lag = Lag.Now; RefreshSurface(); Lag.Lap("cut: surface", ref lag); return severed;
    }

    /// <summary>Takes a mouthful out of one lump. Values below zero, one for each listed grain, are inside the mouth. Lets go of the lump.</summary>
    internal void Bite(IReadOnlyList<int> grains, float[] value) => Team.During(() =>
    {
        if (grains.Count == 0) return; Release(); trails = []; left = []; Knife = null; int piece = PieceOf(grains[0]); if (piece >= 0 && Wake(piece)) Schedule();
        var touched = new HashSet<int>(); foreach (int i in grains) if (value[i] < 0) { touched.Add(LatticeOf(i)); for (int axis = 0; axis < 3; axis++) { touched.Add(LatticeOf(i + volume.Step(axis))); touched.Add(LatticeOf(i - volume.Step(axis))); } }
        volume.TakeOut(grains, value); Regroup(touched); Rewire(touched); RefreshSurface();
    });

    /// <summary>Where each lump, uncut, would have the points of a straight edge. Points in the air follow the nearest cell.</summary>
    private Dictionary<int, P3[]> Locate(Vector3 a, Vector3 b)
    {
        var names = new List<int>(); var slot = new int[cellCount]; var middle = new Vector3[cellCount]; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == n) { slot[n] = names.Count; names.Add(n); }
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive) { Vector3 m = default; for (int k = 0; k < 8; k++) m += x[corners[n * 8 + k]]; middle[n] = m / 8; }
        var found = names.Select(_ => new P3[EdgePoints]).ToArray();
        Team.Each(EdgePoints, point =>
        {
            var p = Vector3.Lerp(a, b, point / (EdgePoints - 1f)); Span<int> near = stackalloc int[names.Count], best = stackalloc int[names.Count]; Span<float> far = stackalloc float[names.Count], over = stackalloc float[names.Count]; far.Fill(float.MaxValue); over.Fill(float.MaxValue);
            for (int n = 0; n < cellCount; n++)
            {
                if (!cells[n].Alive) continue; int s = slot[cells[n].Piece]; float d = Vector3.DistanceSquared(middle[n], p); if (d < far[s]) { far[s] = d; near[s] = n; }
                if (d > size * size * 1.7f) continue; var u = Vector3.Abs(Inside(n, middle[n], p)); float o = Math.Max(u.X, Math.Max(u.Y, u.Z)); if (o < over[s]) { over[s] = o; best[s] = n; }
            }
            // In the air every cell nearby has a say, more the closer it is, so the remembered edge has no jumps from cell to cell.
            Span<Vector3> sum = stackalloc Vector3[names.Count]; Span<float> weight = stackalloc float[names.Count]; sum.Clear(); weight.Clear();
            for (int n = 0; n < cellCount; n++)
            {
                if (!cells[n].Alive) continue; int s = slot[cells[n].Piece]; if (over[s] <= .5f) continue; float reach = MathF.Sqrt(far[s]) + 1.6f * size - Vector3.Distance(middle[n], p); if (reach <= 0) continue;
                reach *= reach * cells[n].Fill; sum[s] += Uncut(n) * reach; weight[s] += reach;
            }
            for (int s = 0; s < names.Count; s++) found[s][point] = P3.From(over[s] <= .5f ? Uncut(best[s]) : sum[s] / weight[s]);
            Vector3 Uncut(int n) => CellCorner(cells[n].Lattice) + (Inside(n, middle[n], p) + new Vector3(.5f)) * size;
        });
        var result = new Dictionary<int, P3[]>(); for (int s = 0; s < names.Count; s++) result[names[s]] = found[s]; return result;

        // Position inside a cell in uncut cell lengths, 0 = middle.
        Vector3 Inside(int n, Vector3 mean, Vector3 p)
        {
            Frame(n, out var f0, out var f1, out var f2, x); float det = Math.Max(.05f, Vector3.Dot(f0, Vector3.Cross(f1, f2))); var d = (p - mean) / (det * size); var u = new Vector3(Vector3.Dot(d, Vector3.Cross(f1, f2)), Vector3.Dot(d, Vector3.Cross(f2, f0)), Vector3.Dot(d, Vector3.Cross(f0, f1)));
            if (Vector3.Abs(u) is var far && Math.Max(far.X, Math.Max(far.Y, far.Z)) > .8f) return u;
            for (int round = 0; round < 2; round++) { var (lo, hi) = Weights(u + new Vector3(.5f)); d = (p - Blend(x, n, lo, hi)) / (det * size); u += new Vector3(Vector3.Dot(d, Vector3.Cross(f1, f2)), Vector3.Dot(d, Vector3.Cross(f2, f0)), Vector3.Dot(d, Vector3.Cross(f0, f1))); }
            return u;
        }
    }

    /// <summary>Rebuilds the drawn faces near the last cuts.</summary>
    private void RefreshSurface()
    {
        var dirty = new List<int>(); for (int n = 0; n < volume.DirtyBlocks.Length; n++) if (volume.DirtyBlocks[n]) dirty.Add(n);
        if (dirty.Count == 0) { surface.Changed.Clear(); return; }
        Lap(-1); surface.Update(); Lap(6); Resample(dirty); Lap(7);
        SettleCuts();
    }

    private Vector3 GrainAt(int cell, int gx, int gy, int gz) { var (lo, hi) = Weights(new Vector3(gx + .5f, gy + .5f, gz + .5f) / Side); return Blend(x, cell, lo, hi); }

    // ---- contact points --------------------------------------------------------------------------------------------

    /// <summary>Thins the drawn points of the given blocks to about one per 6 mm for each side.</summary>
    private void Resample(IReadOnlyList<int> blocks)
    {
        foreach (int block in blocks) blockSamples.Remove(block);
        var wanted = blocks.ToHashSet(); var built = new List<(int Block, SurfacePatch Patch)>(); foreach (var (key, patch) in surface.Patches) if (wanted.Contains(key.Block)) built.Add((key.Block, patch));
        foreach (var group in built.GroupBy(b => b.Block))
        {
            var list = new List<Sample>();
            foreach (var (_, patch) in group) foreach (var c in patch.Vertices)
            {
                if (!volume.Inside[c.Anchor]) continue; bool near = false; int cell = grainCell[c.Anchor];
                foreach (var o in list) if (Vector3.DistanceSquared(o.Rest, c.Position) < Spacing * Spacing && Vector3.Dot(o.Normal, c.Normal) > .6f && cells[grainCell[o.Cell]].Piece == cells[cell].Piece) { near = true; break; }
                if (!near) list.Add(new() { Cell = c.Anchor, Rest = c.Position, Normal = c.Normal, Cut = c.IsCut, Thick = Thickness(c.Anchor, c.Normal) }); // the anchor grain; its cell is looked up below
            }
            blockSamples[group.Key] = [.. list];
        }
        int count = blockSamples.Values.Sum(s => s.Length); if (samples.Length < count) samples = new Sample[count * 3 / 2]; sampleCount = 0;
        foreach (var list in blockSamples.Values) foreach (var s in list)
        {
            int cell = grainCell[s.Cell]; if (cell < 0) continue; var own = s; own.Anchor = s.Cell; own.Cell = cell; (own.Lo, own.Hi) = Weights((s.Rest - CellCorner(cells[cell].Lattice)) / size); samples[sampleCount++] = own;
        }
        // A sheet thinner than a cell reaches through one or two layers of cells, which then bend far less readily than the sheet would. It gets less stiffness, or a 5 mm slice would stand on its edge 9 cm tall.
        if (slack.Length < cells.Length) { slack = new float[cells.Length]; thick = new float[cells.Length]; } var points = new int[cellCount]; Array.Clear(slack); for (int n = 0; n < sampleCount; n++) { slack[samples[n].Cell] += samples[n].Thick; points[samples[n].Cell]++; }
        for (int n = 0; n < cellCount; n++) { thick[n] = points[n] == 0 ? 1 : Math.Clamp((slack[n] / points[n] - .0065f) / .0045f, 0, 1); slack[n] = ThinStiff + (1 - ThinStiff) * thick[n]; }
        // Muscles still on the leg give way more easily: how they part from it by hand was matched to that. Once off, a piece is as firm as any other.
        if (volume.Kind is not null) { var whole = new HashSet<int>(); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Bone > 0) whole.Add(cells[n].Piece); for (int n = 0; n < cellCount; n++) if (!volume.Ribs && whole.Contains(cells[n].Piece)) slack[n] = OnLeg; else slack[n] = Math.Max(slack[n], OnLeg); }
        Place();
    }

    private const float OnLeg = 5f / 9; private float[] slack = [], thick = [];
    private const float Spacing = .006f;
    /// <summary>How much meat lies behind a surface point, up to about 12 mm.</summary>
    private float Thickness(int grain, Vector3 normal)
    {
        var a = Vector3.Abs(normal); int axis = a.X > a.Y && a.X > a.Z ? 0 : a.Y > a.Z ? 1 : 2, step = normal[axis] > 0 ? -volume.Step(axis) : volume.Step(axis), count = 1;
        while (count < 6) { int next = grain + step; if (!volume.Inside[next] || !volume.Linked(Math.Min(grain, next), axis)) break; grain = next; count++; } return count * (float)volume.H * a[axis];
    }

    private void Place() => Team.Each((sampleCount + 511) / 512, part =>
    {
        for (int n = part * 512; n < Math.Min(sampleCount, part * 512 + 512); n++)
        {
            ref var s = ref samples[n]; if (s.Placed && cells[s.Cell].Asleep) continue; s.Placed = cells[s.Cell].Asleep; s.At = Blend(x, s.Cell, s.Lo, s.Hi); s.Yield = cells[s.Cell].Asleep ? 0 : Yield(s); Frame(s.Cell, out var f0, out var f1, out var f2, x);
            var facing = Vector3.Cross(f1, f2) * s.Normal.X + Vector3.Cross(f2, f0) * s.Normal.Y + Vector3.Cross(f0, f1) * s.Normal.Z; float l = facing.Length(); s.Facing = l > 1e-9f ? facing / l : s.Normal;
        }
    });

    private readonly bool[] stirring = new bool[1 << 15]; private int[] gridStart = new int[1 << 15], gridItem = []; private int[] partner = [], keys = []; private byte[] marks = []; private Spot[] spots = []; private readonly int[] gridNext = new int[1 << 15];
    /// <summary>What the search looks at first, kept together in the order of the grid.</summary>
    private readonly record struct Spot(Vector3 At, int Cell, Vector3 Facing, int Sample);
    // The own cube first, then sides, edges and corners: a near find rules out most of the rest.
    private static readonly (int X, int Y, int Z)[] Around = [.. from z in Enumerable.Range(-1, 3) from y in Enumerable.Range(-1, 3) from x in Enumerable.Range(-1, 3) orderby Math.Abs(x) + Math.Abs(y) + Math.Abs(z) select (x, y, z)];
    private const float Cube = .007f;
    private static int Hash(int x, int y, int z) => (x * 73856093 ^ y * 19349663 ^ z * 83492791) & (1 << 15) - 2;

    /// <summary>The meat skin nearest to a point, within about 9 mm, as the last search of the contacts left it.</summary>
    internal (Vector3 At, Vector3 Up, bool Any) SkinNear(Vector3 p)
    {
        int bx = (int)MathF.Floor(p.X / Cube), by = (int)MathF.Floor(p.Y / Cube), bz = (int)MathF.Floor(p.Z / Cube), best = -1; float near = .009f * .009f; if (gridItem.Length < sampleCount) return default;
        for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
        {
            int key = Hash(bx + dx, by + dy, bz + dz); for (int k = gridStart[key]; k < gridStart[key + 1]; k++) { int n = gridItem[k]; if (n >= sampleCount) continue; float d = Vector3.DistanceSquared(samples[n].At, p); if (d < near) { near = d; best = n; } }
        }
        return best < 0 ? default : (samples[best].At, samples[best].Facing, true);
    }

    /// <summary>Finds, once per step, which points may touch the board, the blade or other meat.</summary>
    private int metIn = -1, metOf; // the version and the number of points the last search was made for, if the next step may use it again
    private void FindContacts(bool all = false)
    {
        Place(); pairs.Clear(); onBoard.Clear(); onBlade.Clear(); if (partner.Length < sampleCount) { gridItem = new int[samples.Length]; partner = new int[samples.Length]; keys = new int[samples.Length]; marks = new byte[samples.Length]; spots = new Spot[samples.Length]; }
        float high = Math.Max(BoardTop, Math.Max(TableTop, PlateTop)) + .05f; if (Dish is { Held: true } plate) high = Math.Max(high, plate.Base + plate.Lip + .05f); /* carried high, the plate still holds what lies on it */ bool pulled = Holding; // a hand can speed meat up within the step
        Team.Each((sampleCount + 1023) / 1024, part =>
        {
            for (int n = part * 1024; n < Math.Min(sampleCount, part * 1024 + 1024); n++)
            {
                ref readonly var s = ref samples[n]; keys[n] = Key(s.At); if (cells[s.Cell].Asleep) { marks[n] = 0; continue; } byte mark = 1;
                if (s.At.Y < (pulled ? high : high - .038f + Math.Min(.038f, 1.5f * StepTime * MathF.Abs(Blend(v, s.Cell, s.Lo, s.Hi).Y)))) mark |= 2; // nothing higher comes down this far in one step
                else if (Dish is { } bowl && s.At.Y < bowl.Base + bowl.Lip + .012f + Math.Min(.038f, 1.5f * StepTime * MathF.Abs(Blend(v, s.Cell, s.Lo, s.Hi).Y)) && bowl.Over(s.At, .004f)) mark |= 2; // the rim of the plate stands higher than the board
                else if (Larder is { } larder && s.At.Y < larder.Rim + .02f && MathF.Abs(s.At.X - larder.Pot.X) < .11f && MathF.Abs(s.At.Z - larder.Pot.Z) < .11f) mark |= 2;
                if (Knife is { } k && s.Cut && Vector3.DistanceSquared(s.At, k.A) + Vector3.DistanceSquared(s.At, k.B) < 1.2f * Vector3.DistanceSquared(k.A, k.B) + .01f) mark |= 4; marks[n] = mark;
            }
        });
        Array.Clear(gridStart); Array.Clear(stirring); awakeFrom = new(float.MaxValue); awakeTill = new(float.MinValue); for (int n = 0; n < sampleCount; n++) { int key = keys[n], mark = marks[n]; gridStart[key + 1]++; if (mark == 0) continue; stirring[key] = true; awakeFrom = Vector3.Min(awakeFrom, samples[n].At); awakeTill = Vector3.Max(awakeTill, samples[n].At); if ((mark & 2) != 0) onBoard.Add(n); if ((mark & 4) != 0) onBlade.Add(n); }
        for (int n = 1; n < gridStart.Length; n++) gridStart[n] += gridStart[n - 1];
        Array.Copy(gridStart, gridNext, gridNext.Length); for (int n = 0; n < sampleCount; n++) { int k = gridNext[keys[n]]++; gridItem[k] = n; ref readonly var s = ref samples[n]; spots[k] = new(s.At, s.Cell, s.Facing, n); }
        // On the deer what lies nearest is looked up at every second step: in a sixtieth of a second nothing let go or carried passes another skin.
        if (Patient && !all && Knife is null && metIn == Version && metOf == sampleCount) metIn = -1; else { metIn = all ? -1 : Version; metOf = sampleCount; Team.Each((sampleCount + 255) / 256, part => { for (int n = part * 256; n < Math.Min(sampleCount, part * 256 + 256); n++) partner[n] = Partner(n, all); }); }
        if (SelfContact) for (int n = 0; n < sampleCount; n++) if (partner[n] >= 0) pairs.Add((n, partner[n]));
        static int Key(Vector3 p) => Hash((int)MathF.Floor(p.X / Cube), (int)MathF.Floor(p.Y / Cube), (int)MathF.Floor(p.Z / Cube));
    }

    // Deeper than half the thinner sheet means the point has the far side in view, not the near one.
    private static float Deepest(in Sample a, in Sample b) => Math.Min(.0045f, .5f * Math.Min(a.Thick, b.Thick));

    private Vector3 awakeFrom, awakeTill; // the box around all that moves
    private int Partner(int n, bool all)
    {
        ref readonly var s = ref samples[n]; bool idle = !all && cells[s.Cell].Asleep; if (idle && (s.At.X < awakeFrom.X - Cube || s.At.Y < awakeFrom.Y - Cube || s.At.Z < awakeFrom.Z - Cube || s.At.X > awakeTill.X + Cube || s.At.Y > awakeTill.Y + Cube || s.At.Z > awakeTill.Z + Cube)) return -1; /* a sleeper far from all that moves */ int gx = (int)MathF.Floor(s.At.X / Cube), gy = (int)MathF.Floor(s.At.Y / Cube), gz = (int)MathF.Floor(s.At.Z / Cube), best = -1; float near = Cube * Cube;
        Vector3 at = s.At, facing = s.Facing, low = at - new Vector3(gx, gy, gz) * Cube, high = new Vector3(Cube) - low; int own = s.Cell; low *= low; high *= high; ref var spot0 = ref MemoryMarshal.GetArrayDataReference(spots);
        foreach (var (dx, dy, dz) in Around)
        {
            float gap = (dx < 0 ? low.X : dx > 0 ? high.X : 0) + (dy < 0 ? low.Y : dy > 0 ? high.Y : 0) + (dz < 0 ? low.Z : dz > 0 ? high.Z : 0); if (gap > near * 1.001f) continue; // the whole cube is farther away
            int key = Hash(gx + dx, gy + dy, gz + dz); if (idle && !stirring[key]) continue; // two sleepers need no contact
            for (int k = gridStart[key], end = gridStart[key + 1]; k < end; k++)
            {
                ref readonly var spot = ref Unsafe.Add(ref spot0, k); float far = Vector3.DistanceSquared(at, spot.At); if (far >= near || Vector3.Dot(facing, spot.Facing) > -.3f || spot.Cell == own || idle && cells[spot.Cell].Asleep) continue; int m = spot.Sample; ref readonly var o = ref samples[m];
                // Front and back of one thin flap also face apart. They were never outside each other in the uncut shape.
                if (cells[o.Cell].Piece == cells[s.Cell].Piece && Vector3.Dot(s.Rest - o.Rest, o.Normal) < -.0004f) continue;
                if (Vector3.Dot(s.At - o.At, o.Facing) < -Deepest(s, o)) continue;
                near = far; best = m;
            }
        }
        return best;
    }

    // ---- motion ----------------------------------------------------------------------------------------------------

    /// <summary>Advances the meat by one sixtieth of a second.</summary>
    public void Step() { long t = System.Diagnostics.Stopwatch.GetTimestamp(); Team.During(Advance); WatchSeams(); StepTook = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
    /// <summary>What the last step took, milliseconds.</summary>
    public double StepTook { get; private set; }
    private void Advance()
    {
        if (Tugs.Count > 0 && TugVersion == Version) { float sum = 0; foreach (var t in Tugs) sum += t.Newton.Length(); if (sum > 2 && Tugs[0].At.Cell >= 0 && Wake(cells[Tugs[0].At.Cell].Piece)) Schedule(); }
        if (order.Length == 0 && held.Count == 0) { SearchTime = CellTime = 0; pairs.Clear(); return; } // everything sleeps, so nothing can disturb anything
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); FindContacts(); if (Settle()) FindContacts(); long t1 = System.Diagnostics.Stopwatch.GetTimestamp(); SearchTime = t1 - t0; Meet(); CellTime = 0; float h = StepTime / Substeps; var goal = Goal(); bool stiff = Bones.Count > 0 && !BoneSleeps; if (Several) { bool keep = (Knife is not null || Braced) && held.Count == 0; foreach (var b in Bones) b.Held = keep ? b.Held ?? b.Pose : null; } else if (led) Bone.Held = (hand + Vector3.Transform(ledFrom.Centre - ledHand, handTurn), handTurn * ledFrom.Turn); else if ((Knife is not null || Braced) && held.Count == 0) { Bone.Held ??= Bone.Pose; steady = true; } else if (steady) { steady = false; if (held.Count == 0) Bone.Held = null; } /* while the knife works the other hand keeps the bone in its place */ Spent[0] += SearchTime; Lap(-1);
        for (int sub = 0; sub < Substeps; sub++)
        {
            for (int n = 0; n < nodeCount; n++) { before[n] = x[n]; if (!still[n]) x[n] += (v[n] + Gravity * h) * h; }
            if (TugVersion == Version) foreach (var (at, newton) in Tugs) if (at.Cell >= 0 && !cells[at.Cell].Asleep) for (int k = 0; k < 8; k++) { int n = corners[at.Cell * 8 + k]; x[n] += newton * (w[n] * h * h * (k < 4 ? at.Lo[k] : at.Hi[k - 4])); }
            long c0 = System.Diagnostics.Stopwatch.GetTimestamp(); for (int colour = 0; colour < 8; colour++) { var list = batches[colour]; Team.Each(list.Count, b => { for (int k = list[b].Start; k < list[b].End; k++) SolveCell(order[k], h); }); }
            CellTime += System.Diagnostics.Stopwatch.GetTimestamp() - c0; Lap(1);
            if ((sub & 1) == 0) for (int k = 0; k < meetingCount; k++) Touch(meetings[k]); else for (int k = meetingCount - 1; k >= 0; k--) Touch(meetings[k]);
            if (Knife is { } blade) { Vector3 along = Vector3.Normalize(blade.B - blade.A), up = -blade.Travel; up = Vector3.Normalize(up - along * Vector3.Dot(up, along)); var side = Vector3.Cross(along, up); float length = Vector3.Distance(blade.A, blade.B); foreach (int n in onBlade) TouchBlade(n, blade.A, along, up, side, length); }
            foreach (var (n, offset, weight) in held) { var pull = (goal + Vector3.Transform(offset, handTurn) - Blend(x, samples[n].Cell, samples[n].Lo, samples[n].Hi)) * (.5f * weight); float l = pull.Length(), most = .003f * weight; if (l > most) pull *= most / l; Push(n, pull); }
            if (poked.Count > 0 && pokedIn == Version) foreach (var (n, from, weight) in poked) { var pull = (from + pokedBy * weight - Blend(x, samples[n].Cell, samples[n].Lo, samples[n].Hi)) * (.4f * weight); float l = pull.Length(); if (l > .002f) pull *= .002f / l; Push(n, pull); }
            foreach (var stick in OnSticks) if (stick.Pins.Count > 0) HoldOnStick(stick);
            foreach (int n in onBoard) if (cells[samples[n].Cell].Bone == 0) TouchBoard(n);
            if (stiff) SettleBone(h);
            Lap(2); float keep = 1 - .15f * h; const float fastest = 4;
            for (int n = 0; n < nodeCount; n++) { if (still[n]) continue; var u = (x[n] - before[n]) / h * keep; float l = u.LengthSquared(); if (l > fastest * fastest) { u *= fastest / MathF.Sqrt(l); x[n] = before[n] + u * h; } v[n] = u; }
            long c1 = System.Diagnostics.Stopwatch.GetTimestamp(); if (Damping > 0) for (int colour = 0; colour < 8; colour++) { var list = batches[colour]; Team.Each(list.Count, b => { for (int k = list[b].Start; k < list[b].End; k++) DampCell(order[k], h); }); }
            CellTime += System.Diagnostics.Stopwatch.GetTimestamp() - c1; Lap(1);
        }
        if (Quiet > 0 || Tack > 0) Hush(); if (volume.Kind is not null) Cling();
    }

    private struct Body { public float Mass, Xx, Yy, Zz, Xy, Xz, Yz; public Vector3 Middle, Go, Spin, Turn, First; public bool Known; public float Slow, Thick, Keep; public int Cells, Points, Touching; }
    private Body[] bodies = []; private int[] bodyOf = [];
    /// <summary>Slows what a lump does beyond travelling and turning as one body. Both of those stay as they are.</summary>
    private void Hush()
    {
        if (bodyOf.Length < nodeCount) bodyOf = new int[x.Length]; Array.Fill(bodyOf, -1, 0, nodeCount); int most = 0; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && !cells[n].Asleep) { int piece = cells[n].Piece; most = Math.Max(most, piece + 1); for (int k = 0; k < 8; k++) bodyOf[corners[n * 8 + k]] = piece; }
        if (bodies.Length < most) bodies = new Body[most + 8]; Array.Clear(bodies); for (int n = 0; n < cellCount; n++) if (cells[n].Alive && !cells[n].Asleep) { bodies[cells[n].Piece].Thick += thick[n]; bodies[cells[n].Piece].Cells++; }
        for (int n = 0; n < nodeCount; n++) if (bodyOf[n] >= 0 && w[n] > 0) { ref var b = ref bodies[bodyOf[n]]; float m = 1 / w[n]; b.Mass += m; b.Middle += x[n] * m; b.Go += v[n] * m; }
        bool leg = volume.Kind is not null; int inHand = held.Count > 0 ? cells[samples[held[0].Sample].Cell].Piece : -1;
        if (!leg)
        {
            for (int n = 0; n < sampleCount; n++) { ref readonly var s = ref samples[n]; if (cells[s.Cell].Alive && !cells[s.Cell].Asleep) bodies[cells[s.Cell].Piece].Points++; }
            foreach (int n in onBoard) { ref readonly var s = ref samples[n]; if (cells[s.Cell].Asleep) continue; var p = Blend(x, s.Cell, s.Lo, s.Hi); if (Under(p with { Y = p.Y - .001f }, cells[s.Cell].Piece).Deep > 0) bodies[cells[s.Cell].Piece].Touching++; }
        }
        for (int k = 0; k < most; k++) if (bodies[k].Mass > 0) { bodies[k].Middle /= bodies[k].Mass; bodies[k].Go /= bodies[k].Mass; }
        for (int n = 0; n < nodeCount; n++) if (bodyOf[n] >= 0 && w[n] > 0) { ref var b = ref bodies[bodyOf[n]]; float m = 1 / w[n]; var r = x[n] - b.Middle; b.Spin += Vector3.Cross(r, v[n] - b.Go) * m; b.Xx += (r.Y * r.Y + r.Z * r.Z) * m; b.Yy += (r.X * r.X + r.Z * r.Z) * m; b.Zz += (r.X * r.X + r.Y * r.Y) * m; b.Xy -= r.X * r.Y * m; b.Xz -= r.X * r.Z * m; b.Yz -= r.Y * r.Z * m; }
        for (int k = 0; k < most; k++) if (bodies[k].Mass > 0)
        {
            ref var b = ref bodies[k]; b.Keep = MathF.Exp(-Quiet * StepTime * MathF.Max(.15f, b.Thick / b.Cells)); /* a thin sheet swings slower, and loses its swing slower */ float size = (b.Xx + b.Yy + b.Zz) / 3; if (size < 1e-12f) continue; float s = 1 / size;
            if (b.Known = Matrix4x4.Invert(new(b.Xx * s, b.Xy * s, b.Xz * s, 0, b.Xy * s, b.Yy * s, b.Yz * s, 0, b.Xz * s, b.Yz * s, b.Zz * s, 0, 0, 0, 0, 1), out var back)) b.First = b.Turn = Vector3.Transform(b.Spin * s, back);
            if (!leg && k == inHand) { b.Turn *= MathF.Exp(-Hangs * StepTime); b.Slow = 1; } else b.Slow = MathF.Exp(-Tack * StepTime * Math.Clamp(((float)b.Touching / Math.Max(1, b.Points) - Sticks.X) / (Sticks.Y - Sticks.X), 0, 1));
        }
        for (int n = 0; n < nodeCount; n++) if (bodyOf[n] >= 0 && w[n] > 0 && bodies[bodyOf[n]] is { Known: true } b) { var whole = b.Go + Vector3.Cross(b.Turn, x[n] - b.Middle); v[n] = whole * b.Slow + (v[n] - (b.Go + Vector3.Cross(b.First, x[n] - b.Middle))) * b.Keep; }
    }

    private readonly HashSet<int> wet = [];
    /// <summary>Raw meat sticks to what it lies on: a muscle that is let go flops over and stays, it does not roll away like a log. Only for the pieces of a leg.</summary>
    private void Cling()
    {
        const float Tack = 8; wet.Clear(); foreach (int n in onBoard) { ref readonly var s = ref samples[n]; int piece = cells[s.Cell].Piece; if (wet.Contains(piece) || cells[s.Cell].Asleep) continue; var p = Blend(x, s.Cell, s.Lo, s.Hi); if (Under(p with { Y = p.Y - .001f }).Deep > 0) wet.Add(piece); }
        if (held.Count > 0) wet.Remove(cells[samples[held[0].Sample].Cell].Piece); if (wet.Count == 0) return; float keep = 1 - Tack * StepTime / 8; // each corner is shared by up to eight cells
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive && !cells[n].Asleep && wet.Contains(cells[n].Piece)) for (int k = 0; k < 8; k++) v[corners[n * 8 + k]] *= keep;
    }

    /// <summary>The drawn foot as balls, in the places of the uncut meat, and how deep the deepest of them lies in something.</summary>
    internal (Vector3 At, float Wide)[] Foot = [], FrontFoot = [];
    internal float FootDeep()
    {
        float deep = 0;
        if (Foot.Length == 0) return deep;
        for (int leg = 0; leg < (UsedSaw && MeatFlank.Head ? 4 : MeatFlank.Both ? 2 : 1); leg++)
        {
            if (!FootOff(leg) || BoneOf(FootGrain(leg)) is not { } bone) continue;
            foreach (var f in leg < 2 ? Foot : FrontFoot)
                deep = Math.Max(deep, Under(bone.ToWorld(OnSide(f.At, MeatKitchen.SideOfLeg(leg))) - Vector3.UnitY * f.Wide).Deep);
        }
        return deep;
    }
    private static Vector3 OnSide(Vector3 p, int side) => side > 0 ? p : p with { Y = 2 * (float)MeatFlank.Core - p.Y };

    /// <summary>The bone takes the place that fits its cells best, and stops on the board as one body.</summary>
    private void SettleBone(float h)
    {
        foreach (var b in Bones) if (!(b.Idle = cells[b.Cell].Asleep)) b.Match(x); for (int round = 0; round < 2; round++) foreach (int n in onBoard)
        {
            if (cells[samples[n].Cell].Bone == 0) continue; var bone = Bones[Several ? boneOf[samples[n].Cell] : 0]; if (bone.Idle || bone.Held is not null) continue; var p = bone.ToWorld(samples[n].Rest); var (deep, way) = Under(p); if (deep <= 0) continue; ref readonly var s = ref samples[n]; var was = Blend(before, s.Cell, s.Lo, s.Hi); var slide = p - was; float stop = Math.Min(deep, Math.Max(0, -Vector3.Dot(slide, way))); slide -= way * Vector3.Dot(slide, way); float l = slide.Length();
            var move = way * stop; if (l > 1e-9f) move -= slide * Math.Min(Grip, BoardFriction * stop / l); bone.Push(p, move);
        }
        // The foot is drawn only, but it lies on rock and plate like the rest: the bone it belongs to is lifted by it.
        if (Foot.Length > 0 && Several) for (int leg = 0; leg < (UsedSaw && MeatFlank.Head ? 4 : MeatFlank.Both ? 2 : 1); leg++)
        {
            if (!FootOff(leg) || BoneOf(FootGrain(leg)) is not { Idle: false, Held: null } foot) continue;
            int side = MeatKitchen.SideOfLeg(leg);
            for (int round = 0; round < 2; round++) foreach (var (ball, wide) in leg < 2 ? Foot : FrontFoot)
            {
                var p = foot.ToWorld(OnSide(ball, side)) - Vector3.UnitY * wide;
                var (deep, way) = Under(p); if (deep > 0) foot.Push(p, way * Math.Min(deep, .0012f));
            }
        }
        foreach (var b in Bones) b.From = b.Pose; foreach (int n in onBoard) { if (cells[samples[n].Cell].Bone == 0) continue; var bone = Bones[Several ? boneOf[samples[n].Cell] : 0]; if (bone.Idle || bone.Held is not null) continue; var p = bone.ToWorld(samples[n].Rest); var (deep, way) = Under(p); if (deep > 0) bone.Push(p, way * (Math.Min(deep, .001f) * .2f)); }
        if (Several) foreach (var b in Bones) if (!b.Idle) b.Stay(held.Count == 0 && Knife is null && !Braced && wet.Contains(cells[b.Cell].Piece), .0003f);
        foreach (var b in Bones) if (!b.Idle) b.WriteCalmly(x, before, b.From);
    }

    /// <summary>The cell's average deformation: where its three edges point now, 1 = uncut length.</summary>
    private void Frame(int cell, out Vector3 f0, out Vector3 f1, out Vector3 f2, Vector3[] of)
    {
        int c = cell * 8; Vector3 a = of[corners[c]], b = of[corners[c + 1]], d = of[corners[c + 2]], e = of[corners[c + 3]], f = of[corners[c + 4]], g = of[corners[c + 5]], i = of[corners[c + 6]], j = of[corners[c + 7]];
        float s = 1 / (4 * size); f0 = (b - a + e - d + g - f + j - i) * s; f1 = (d - a + e - b + i - f + j - g) * s; f2 = (f - a + g - b + i - d + j - e) * s;
    }

    private void SolveCell(int cell, float h)
    {
        ref var info = ref cells[cell]; float fill = Math.Max(info.Fill, LeastFill); var node = corners.AsSpan(cell * 8, 8); Span<Vector3> p = stackalloc Vector3[8]; Vector3 mean = default; float heavy = 0;
        for (int k = 0; k < 8; k++) { int n = node[k]; p[k] = x[n]; mean += p[k]; heavy = Math.Max(heavy, w[n]); }
        mean *= .125f; Frame(cell, out var f0, out var f1, out var f2, x); float s = 1 / (4 * size);
        // The turn that fits the cell best, improved from the last one.
        var turn = info.Turn; Vector3 r0 = default, r1 = default, r2 = default;
        for (int round = 0; ; round++)
        {
            Axes(turn, out r0, out r1, out r2); if (round == 2) break;
            var omega = 1.5f * (Vector3.Cross(r0, f0) + Vector3.Cross(r1, f1) + Vector3.Cross(r2, f2)) / (MathF.Abs(Vector3.Dot(r0, f0) + Vector3.Dot(r1, f1) + Vector3.Dot(r2, f2)) + 1e-6f); float angle = omega.Length(); if (angle < 1e-7f) break;
            turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(omega / angle, angle) * turn);
        }
        info.Turn = turn; ref readonly var form = ref forms[cell];
        float stiff = heavy * Shear * form.Stiff * slack[cell] * size * fill * h * h, bend = Bend(fill), half = size / 2, a = stiff / (1 + stiff), b = bend * stiff / (1 + bend * stiff);
        Vector3 e0 = (f0 - r0 * form.Size.X) * (a * half), e1 = (f1 - r1 * form.Size.Y) * (a * half), e2 = (f2 - r2 * form.Size.Z) * (a * half);
        for (int k = 0; k < 8; k++)
        {
            float i = (k & 1) != 0 ? 1 : -1, j = (k & 2) != 0 ? 1 : -1, l = (k & 4) != 0 ? 1 : -1; int n = node[k];
            var bent = p[k] - mean - (f0 * i + f1 * j + f2 * l) * half;
            // A side that shrank more pulls the cell crooked, which is how a slice curls.
            if (form.Bent) bent += (r0 * (i * (j * form.Along.Y + l * form.Along.Z)) + r1 * (j * (i * form.Across.X + l * form.Across.Z)) + r2 * (l * (i * form.Across.X + j * form.Across.Y))) * half;
            x[n] = p[k] - (e0 * i + e1 * j + e2 * l + bent * b) * (w[n] / heavy);
        }
        Frame(cell, out f0, out f1, out f2, x); Vector3 c0 = Vector3.Cross(f1, f2) * s, c1 = Vector3.Cross(f2, f0) * s, c2 = Vector3.Cross(f0, f1) * s; float swell = Vector3.Dot(f0, c0) / s - form.Size.X * form.Size.Y * form.Size.Z, sum = 0; Span<Vector3> pull = stackalloc Vector3[8];
        for (int k = 0; k < 8; k++) { pull[k] = ((k & 1) != 0 ? c0 : -c0) + ((k & 2) != 0 ? c1 : -c1) + ((k & 4) != 0 ? c2 : -c2); sum += w[node[k]] * pull[k].LengthSquared(); }
        float push = -swell / (sum + 1 / (Bulk * size * size * size * fill * h * h)); for (int k = 0; k < 8; k++) x[node[k]] += pull[k] * (w[node[k]] * push);
    }

    private static float Bend(float fill) => Math.Clamp(fill * fill / 3, .1f, .34f);

    /// <summary>Inner friction: slows the change of shape, never turning or travelling. Kept apart from the elastic part so it cannot shift where the meat comes to rest.</summary>
    private void DampCell(int cell, float h)
    {
        ref var info = ref cells[cell]; float fill = Math.Max(info.Fill, LeastFill); var node = corners.AsSpan(cell * 8, 8); Vector3 mean = default; float heavy = 0; for (int k = 0; k < 8; k++) { mean += v[node[k]]; heavy = Math.Max(heavy, w[node[k]]); } mean *= .125f;
        Frame(cell, out var g0, out var g1, out var g2, v); Axes(info.Turn, out var r0, out var r1, out var r2); float half = size / 2, slow = heavy * Shear * forms[cell].Stiff * slack[cell] * size * fill * Damping * h, bend = Bend(fill), a = slow / (1 + slow) * half, b = bend * slow / (1 + bend * slow);
        float s00 = Vector3.Dot(r0, g0), s11 = Vector3.Dot(r1, g1), s22 = Vector3.Dot(r2, g2), s01 = .5f * (Vector3.Dot(r0, g1) + Vector3.Dot(r1, g0)), s02 = .5f * (Vector3.Dot(r0, g2) + Vector3.Dot(r2, g0)), s12 = .5f * (Vector3.Dot(r1, g2) + Vector3.Dot(r2, g1));
        Vector3 e0 = (r0 * s00 + r1 * s01 + r2 * s02) * a, e1 = (r0 * s01 + r1 * s11 + r2 * s12) * a, e2 = (r0 * s02 + r1 * s12 + r2 * s22) * a;
        for (int k = 0; k < 8; k++)
        {
            float i = (k & 1) != 0 ? 1 : -1, j = (k & 2) != 0 ? 1 : -1, l = (k & 4) != 0 ? 1 : -1; int n = node[k];
            v[n] -= (e0 * i + e1 * j + e2 * l + (v[n] - mean - (g0 * i + g1 * j + g2 * l) * half) * b) * (w[n] / heavy);
        }
    }

    private static void Axes(Quaternion q, out Vector3 x, out Vector3 y, out Vector3 z)
    {
        float xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z, xy = q.X * q.Y, xz = q.X * q.Z, yz = q.Y * q.Z, wx = q.W * q.X, wy = q.W * q.Y, wz = q.W * q.Z;
        x = new(1 - 2 * (yy + zz), 2 * (xy + wz), 2 * (xz - wy)); y = new(2 * (xy - wz), 1 - 2 * (xx + zz), 2 * (yz + wx)); z = new(2 * (xz + wy), 2 * (yz - wx), 1 - 2 * (xx + yy));
    }

    private float Yield(in Sample s)
    {
        float sum = 0; int c = s.Cell * 8; for (int k = 0; k < 8; k++) { float n = k < 4 ? s.Lo[k] : s.Hi[k - 4]; sum += w[corners[c + k]] * n * n; } return sum;
    }
    private void Shift(in Sample s, Vector3 impulse) { if (cells[s.Cell].Asleep) return; int c = s.Cell * 8; for (int k = 0; k < 8; k++) { int n = corners[c + k]; x[n] += impulse * (w[n] * (k < 4 ? s.Lo[k] : s.Hi[k - 4])); } }
    private void Push(int n, Vector3 move) => Shift(samples[n], move / samples[n].Yield);

    /// <summary>Moves a point without giving it speed: used to undo an overlap that is already there.</summary>
    private void Ease(in Sample s, Vector3 impulse) { if (cells[s.Cell].Asleep) return; int c = s.Cell * 8; for (int k = 0; k < 8; k++) { int n = corners[c + k]; var d = impulse * (w[n] * (k < 4 ? s.Lo[k] : s.Hi[k - 4])); x[n] += d; before[n] += d; } }

    // Every contact stops the approach at once. What still overlaps is eased apart slowly and adds no speed.
    private struct Meeting { public Vector4 ALo, AHi, BLo, BHi; public Vector3 Way; public float Give; public int CellA, CellB, A, B; }
    private Meeting[] meetings = []; private int meetingCount;
    /// <summary>Gathers what stays the same about each touching pair during one step.</summary>
    private void Meet()
    {
        meetingCount = 0; if (meetings.Length < pairs.Count) meetings = new Meeting[pairs.Count * 3 / 2];
        foreach (var (one, two) in pairs)
        {
            ref readonly var a = ref samples[one]; ref readonly var b = ref samples[two];
            var way = Vector3.Normalize(b.Facing - a.Facing); var pace = Blend(v, a.Cell, a.Lo, a.Hi) - Blend(v, b.Cell, b.Lo, b.Hi);
            if (!Holding && Vector3.Dot(a.At - b.At, way) > .003f + 1.5f * StepTime * pace.Length()) continue; // they cannot meet within this step
            meetings[meetingCount++] = new() { ALo = a.Lo, AHi = a.Hi, BLo = b.Lo, BHi = b.Hi, Way = way, Give = 1 / (a.Yield * Firmness(a.Cell) + b.Yield * Firmness(b.Cell)), CellA = a.Cell, CellB = b.Cell, A = one, B = two };
        }
    }
    /// <summary>A corner of bone gives way no more than the whole bone does.</summary>
    private float Firmness(int cell) => cells[cell].Bone > 0 ? .08f : 1;
    private void Touch(in Meeting m)
    {
        Vector3 pa = Blend(x, m.CellA, m.ALo, m.AHi), pb = Blend(x, m.CellB, m.BLo, m.BHi), gap = pa - pb, n = m.Way; float deep = -Vector3.Dot(gap, n); if (!(deep > 0)) return;
        if ((gap + n * deep).LengthSquared() > .005f * .005f || deep > .006f || cells[m.CellA].Asleep && cells[m.CellB].Asleep) return; // beside the point, not under it
        ref readonly var a = ref samples[m.A]; ref readonly var b = ref samples[m.B];
        Vector3 slide = pa - Blend(before, a.Cell, a.Lo, a.Hi) - pb + Blend(before, b.Cell, b.Lo, b.Hi); float approach = Math.Max(0, -Vector3.Dot(slide, n)), stop = Math.Min(deep, approach); slide -= n * Vector3.Dot(slide, n); float l = slide.Length(), give = m.Give;
        var move = n * stop; if (l > 1e-9f) move -= slide * Math.Min(Grip, MeatFriction * stop / l); Shift(a, move * give); Shift(b, -move * give);
        var rest = n * (Math.Min(deep - stop, .0005f) * .15f * give); Ease(a, rest); Ease(b, -rest);
    }

    /// <summary>How deep a point lies in the board, the table or the plate, and the way out.</summary>
    private (float Deep, Vector3 Way) Under(Vector3 p, int piece = -1)
    {
        Vector3 normal = Vector3.UnitY; float deep = TableTop - p.Y;
        float ex = BoardHalf.X - MathF.Abs(p.X), ez = BoardHalf.Y - MathF.Abs(p.Z), top = BoardTop - p.Y;
        if (ex > 0 && ez > 0 && top > 0) { deep = top; if (top > .01f && Math.Min(ex, ez) < top) { deep = Math.Min(ex, ez); normal = ex < ez ? new Vector3(MathF.Sign(p.X), 0, 0) : new Vector3(0, 0, MathF.Sign(p.Z)); } }
        float qx = PlateHalf.X - MathF.Abs(p.X - PlateMiddle.X), qz = PlateHalf.Y - MathF.Abs(p.Z - PlateMiddle.Y), over = PlateTop - p.Y;
        if (!PlateOpen && qx > 0 && qz > 0 && over > 0) { deep = over; normal = Vector3.UnitY; if (over > .01f && Math.Min(qx, qz) < over) { deep = Math.Min(qx, qz); normal = qx < qz ? new Vector3(MathF.Sign(p.X - PlateMiddle.X), 0, 0) : new Vector3(0, 0, MathF.Sign(p.Z - PlateMiddle.Y)); } }
        if (Net is { } net && over > 0 && over < .03f && MathF.Abs(p.X - net.Middle.X) < net.Half.X && MathF.Abs(p.Z - net.Middle.Y) < net.Half.Y) { deep = over; normal = Vector3.UnitY; }
        if (over > 0 && Bed?.Invoke(p) is { } coals && coals.High > p.Y && p.Y > coals.High - .03f) { deep = (coals.High - p.Y) * coals.Way.Y; normal = coals.Way; }
        if (Dish?.Rest(p, piece) is { } wood && wood.High + OnWood > p.Y && p.Y > wood.High - .05f) { deep = (wood.High + OnWood - p.Y) * wood.Way.Y; normal = wood.Way; }
        if (Larder?.Under(p, piece) is { } steel && steel.Deep > deep) (deep, normal) = steel;
        return (deep, normal);
    }
    private void TouchBoard(int n)
    {
        ref readonly var s = ref samples[n]; if (Height(s.Cell, s.Lo, s.Hi) >= Math.Max(TableTop, Math.Max(BoardTop, PlateTop)) && Larder is null) return; var p = Blend(x, s.Cell, s.Lo, s.Hi); var (deep, normal) = Under(p, cells[s.Cell].Piece);
        if (deep <= 0) return; var slide = p - Blend(before, s.Cell, s.Lo, s.Hi); float stop = Math.Min(deep, Math.Max(0, -Vector3.Dot(slide, normal))), give = 1 / s.Yield; slide -= normal * Vector3.Dot(slide, normal); float l = slide.Length();
        var move = normal * stop; if (l > 1e-9f) move -= slide * Math.Min(Grip, BoardFriction * stop / l); Shift(s, move * give); Ease(s, normal * (Math.Min(deep - stop, .001f) * .5f * give));
    }

    /// <summary>The blade is thin at the edge and thicker above, so it presses the two sides apart.</summary>
    private void TouchBlade(int n, Vector3 start, Vector3 along, Vector3 up, Vector3 side, float length)
    {
        ref readonly var s = ref samples[n]; float faces = Vector3.Dot(s.Facing, side); if (MathF.Abs(faces) < .5f) return;
        var p = Blend(x, s.Cell, s.Lo, s.Hi) - start; float height = Vector3.Dot(p, up), t = Vector3.Dot(p, along); if (height < .004f || height > .04f || t < 0 || t > length) return;
        float sign = faces > 0 ? 1 : -1, deep = sign * Vector3.Dot(p, side) + Math.Min(.0015f, (height - .004f) * .08f);
        if (deep > 0 && deep < .004f) Ease(s, side * (-sign * Math.Min(deep, .0003f) * .5f / s.Yield));
    }

    // ---- hand ------------------------------------------------------------------------------------------------------

    /// <summary>Pinches the meat around a point on its surface.</summary>
    public bool Grab(Vector3 at, int anchor, float radius = .025f)
    {
        Release(); handTurn = Quaternion.Identity; int cell = grainCell[anchor]; if (cell < 0) return false; if (Wake(cells[cell].Piece)) Schedule(); Place(); hand = at;
        for (int n = 0; n < sampleCount; n++) if (cells[samples[n].Cell].Piece == cells[cell].Piece && Vector3.Distance(samples[n].At, at) < radius && (volume.Kind is null || radius > .03f || volume.Kind[samples[n].Anchor] == volume.Kind[anchor])) held.Add((n, samples[n].At - at, 1));
        // A muscle still on the leg is taken with the whole hand: what lies further along it comes along ever more loosely.
        strain = ease = idle = 0; fist = !Several && held.Count > 0 && radius <= .03f && Bone.Any && !volume.IsBone(anchor) && HasBone(cells[cell].Piece); if (fist) for (int n = 0; n < sampleCount; n++) { float far = Vector3.Distance(samples[n].At, at) - radius; if (far >= 0 && cells[samples[n].Cell].Piece == cells[cell].Piece && volume.Kind![samples[n].Anchor] == volume.Kind[anchor]) held.Add((n, samples[n].At - at, Math.Max(MathF.Exp(-far / Fade), Loosest))); }
        // While one hand draws at a muscle, the other keeps the bone where it is. Taken by the bone, the whole leg comes along.
        if (!Several && held.Count > 0 && Bone.Any && !volume.IsBone(anchor) && HasBone(cells[cell].Piece)) Bone.Held = Bone.Pose; return held.Count > 0;
    }
    public void MoveHand(Vector3 to)
    {
        if (carry is { } block)
        {
#if WEB
            if (block == grateTrip)
            {
                Move(block, handTurn, to); hand = to; return;
            }
#endif
            if (block.Plate != null)
            {
                Move(block, handTurn, to); hand = to; return;
            }
            if (!block.Measured || block.Turn != handTurn)
            {
                (block.Low, block.High) = BoundsOf(block.Piece, handTurn * Quaternion.Conjugate(block.Turn), block.At);
                block.Measured = true;
            }
            to.Y = Math.Max(BoardTop - block.Low.Y, to.Y);
            if (block.Turn == handTurn) Nudge(block, to);
            Move(block, handTurn, to);
        }
        hand = to;
    }
    /// <summary>Where the fingers really get to. On a muscle that still clings to the leg they stay close to the muscle as a whole: it follows as its seams give way, instead of being drawn out into a point.</summary>
    private Vector3 Goal()
    {
        if (!fist && ease == 0 || held.Count == 0) return hand; Vector3 mean = default; foreach (var (n, offset, _) in held) mean += Blend(x, samples[n].Cell, samples[n].Lo, samples[n].Hi) - Vector3.Transform(offset, handTurn); mean /= held.Count; var way = hand - mean; float far = way.Length(); float lead = ease > 0 ? ease : Lead * Math.Clamp(pulls.Count / 200f, .5f, 1) * Math.Clamp((Enough - strain) * 4 + 1, Math.Min(.4f, idle * .02f), 1); if (ease > 0) ease = far > lead ? ease * 1.04f : 0; /* come off, it catches up with the hand smoothly */ return far > lead ? mean + way * (lead / far) : hand;
    }
    private Quaternion handTurn = Quaternion.Identity;
    /// <summary>Turns the pinch itself, measured from when it took hold.</summary>
    public void TurnHand(Quaternion turn) => handTurn = turn; public Quaternion HandTurn => handTurn;
    /// <summary>Takes a lump by a wide grip around its middle, as tongs or a spatula would.</summary>
    public bool GrabMiddle(int anchor) => GrabMiddle(anchor, transport: false);
    internal bool GrabMiddle(int anchor, bool transport)
    {
        int piece = PieceOf(anchor); if (piece < 0 || Pole != null && piece == NailedPiece) return false; Place(); Vector3 mean = default; int count = 0; for (int n = 0; n < sampleCount; n++) if (cells[samples[n].Cell].Piece == piece) { mean += samples[n].At; count++; }
        if (count == 0) return false; mean /= count;
        served.TryGetValue(piece, out var seat);
        if (seat != null)
        {
            LiftServing(piece, !transport);
            if (transport)
            {
                var low = BoundsOf(piece, seat.Unplate, mean).Low;
                var lifted = mean with { Y = Math.Max(mean.Y, Dish!.Base + Dish.Lip - low.Y + .003f) };
                Move(Take(piece, mean), seat.Unplate, lifted);
                mean = lifted;
                // Grab will wake the cells and their contacts, even for a large leg.
                if (!seat.WasSolid) solid.Remove(piece);
            }
        }
        if (Solid(piece))
        {
            Release(); hand = mean; handTurn = Quaternion.Identity;
            carry = Take(piece, mean);
            carry.FromDish = seat;
            WatchRock(carry);
            return true;
        }
        bool got = Grab(mean, anchor, .05f);
        if (!got && (UsedSaw || seat != null)) got = Grab(At(anchor), anchor, .05f);
        if (!Several && (got && Bone.Held is not null || got && HasBone(piece))) { led = true; ledFrom = Bone.Pose; ledHand = hand; } return got;
    }
    public Vector3 Hand => hand;
    public void Release() { SetDown(); held.Clear(); parting.Clear(); ripping.Clear(); led = false; legBone.Held = null; }

    // ---- on a stick --------------------------------------------------------------------------------------------------

    /// <summary>A stick through a lump, along its own x. The pins are grains around it, with their places beside it.</summary>
    public sealed class Stick
    {
        public Vector3 At; public Quaternion Turn = Quaternion.Identity;
        /// <summary>0: every pin where it was taken; 1: in its place on the stick.</summary>
        public float Drawn; internal readonly List<(int Grain, Vector3 From, Vector3 To)> Pins = [];
    }
    /// <summary>The sticks that may carry meat, each its own lump.</summary>
    internal readonly List<Stick> OnSticks = [];
    /// <summary>Fixes a lump on the stick: a ring of grains every centimetre, far enough out that the lump cannot slip round. The stick goes through the middle of every slice, so a lump that hung bent is drawn straight, by <see cref="Stick.Drawn"/>.</summary>
    internal int Pin(Stick s, int piece, Vector3 at, Quaternion turn)
    {
        const float Slice = .010f; s.Pins.Clear(); (s.At, s.Turn, s.Drawn) = (at, turn, 0); var back = Quaternion.Conjugate(turn); var own = new List<(int Grain, Vector3 At)>(); var middles = new Dictionary<int, (Vector3 Sum, int Count)>();
        for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && PieceOf(i) == piece) { var p = Vector3.Transform(At(i) - at, back); own.Add((i, p)); int k = (int)MathF.Floor(p.X / Slice); middles.TryGetValue(k, out var m); middles[k] = (m.Sum + p, m.Count + 1); }
        int most = middles.Values.Select(m => m.Count).DefaultIfEmpty(1).Max(); var best = new Dictionary<(int, int), (float Off, int Grain, Vector3 From, Vector3 To)>();
        foreach (var (grain, p) in own)
        {
            int k = (int)MathF.Floor(p.X / Slice); var m = middles[k]; if (m.Count < most / 6) continue; /* the thin ends hang free */ var to = (p - m.Sum / m.Count) with { X = p.X }; float r = MathF.Sqrt(to.Y * to.Y + to.Z * to.Z); if (r > .011f) continue;
            var key = (k, (to.Y > 0 ? 1 : 0) + (to.Z > 0 ? 2 : 0)); float off = MathF.Abs(r - .008f); if (!best.TryGetValue(key, out var was) || off < was.Off) best[key] = (off, grain, p, to);
        }
        foreach (var (_, grain, from, to) in best.Values) s.Pins.Add((grain, from, to)); if (Wake(piece)) Schedule(); return s.Pins.Count;
    }
    /// <summary>Fixes a lump on a stick that was pushed through it: a ring of grains every centimetre of the way inside, each where it is now.</summary>
    internal int PinAlong(Stick s, int piece, Vector3 at, Quaternion turn, float half)
    {
        s.Pins.Clear(); (s.At, s.Turn, s.Drawn) = (at, turn, 1); var back = Quaternion.Conjugate(turn); var best = new Dictionary<(int, int), (float Off, int Grain, Vector3 At)>();
        for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && PieceOf(i) == piece) { var p = Vector3.Transform(At(i) - at, back); float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z); if (r > .011f || MathF.Abs(p.X) > half) continue; var key = ((int)MathF.Floor(p.X / .010f), (p.Y > 0 ? 1 : 0) + (p.Z > 0 ? 2 : 0)); float off = MathF.Abs(r - .008f); if (!best.TryGetValue(key, out var was) || off < was.Off) best[key] = (off, i, p); }
        foreach (var (_, grain, p) in best.Values) s.Pins.Add((grain, p, p)); if (Wake(piece)) Schedule(); return s.Pins.Count;
    }
    private readonly List<(int Sample, Vector3 From, float Weight)> poked = []; private Vector3 pokedBy; private int pokedIn;
    /// <summary>Something pointed presses on the skin at a place. The hand that steadies the lump leaves that place free.</summary>
    public void Poke(Vector3 at, float reach)
    {
        poked.Clear(); pokedBy = default; pokedIn = Version; Place(); for (int n = 0; n < sampleCount; n++) { float r = Vector3.Distance(samples[n].At, at); if (r < reach) poked.Add((n, samples[n].At, MathF.Exp(-r * r / (.16f * reach * reach)))); } held.RemoveAll(h => Vector3.Distance(samples[h.Sample].At, at) < reach * 1.6f);
    }
    /// <summary>The same along a straight edge.</summary>
    public void PokeLine(Vector3 a, Vector3 b, float reach)
    {
        poked.Clear(); pokedBy = default; pokedIn = Version; Place(); var d = b - a; float l = Math.Max(1e-9f, d.LengthSquared()); for (int n = 0; n < sampleCount; n++) { var p = samples[n].At; float r = Vector3.Distance(p, a + d * Math.Clamp(Vector3.Dot(p - a, d) / l, 0, 1)); if (r < reach) poked.Add((n, p, MathF.Exp(-r * r / (.16f * reach * reach)))); }
    }
    public void PokeBy(Vector3 by) => pokedBy = by;
    public void PokeEnd() => poked.Clear();
    public void MoveStick(Stick s, Vector3 at, Quaternion turn)
    {
        bool moved = Vector3.DistanceSquared(at, s.At) > 1e-10f || MathF.Abs(Quaternion.Dot(turn, s.Turn)) < .9999999f; (s.At, s.Turn) = (at, turn); if (s.Pins.Count == 0) return; s.Pins.RemoveAll(p => grainCell[p.Grain] < 0);
        if (!moved) return; bool woke = false; foreach (int piece in s.Pins.Select(p => PieceOf(p.Grain)).Distinct().ToArray()) woke |= Wake(piece); if (woke) Schedule();
    }
    /// <summary>The meat may shrink along the stick, but it stays around it and turns with it.</summary>
    private void HoldOnStick(Stick s)
    {
        var along = Vector3.Transform(Vector3.UnitX, s.Turn); float mean = 0; int count = 0;
        foreach (var (grain, near, to) in s.Pins) if (grainCell[grain] is >= 0 and var cell && !cells[cell].Asleep) { mean += Vector3.Dot(s.At + Vector3.Transform(Vector3.Lerp(near, to, s.Drawn), s.Turn) - At(grain), along); count++; }
        if (count == 0) return; mean /= count;
        foreach (var (grain, near, to) in s.Pins)
        {
            int cell = grainCell[grain]; if (cell < 0 || cells[cell].Asleep) continue; var (lo, hi) = Weights(new Vector3(grain % volume.Nx % Side + .5f, grain / volume.Nx % volume.Ny % Side + .5f, grain / (volume.Nx * volume.Ny) % Side + .5f) / Side);
            var pull = s.At + Vector3.Transform(Vector3.Lerp(near, to, s.Drawn), s.Turn) - Blend(x, cell, lo, hi); pull += along * (mean - Vector3.Dot(pull, along)); pull *= .5f; float l = pull.Length(); if (l > .003f) pull *= .003f / l;
            float yield = 0; for (int k = 0; k < 8; k++) { float t = k < 4 ? lo[k] : hi[k - 4]; yield += w[corners[cell * 8 + k]] * t * t; } if (yield < 1e-9f) continue;
            for (int k = 0; k < 8; k++) { int n = corners[cell * 8 + k]; x[n] += pull * (w[n] * (k < 4 ? lo[k] : hi[k - 4]) / yield); }
        }
    }

    // ---- cooking ---------------------------------------------------------------------------------------------------

    private readonly HashSet<int> restless = [];
    /// <summary>In a large lump on the fire some cell shrinks at every moment. Set: the lump stirs only when a tenth of its warm cells changed, and rests in between.</summary>
    public bool Patient; private readonly Dictionary<int, (int Cells, int Moved)> stirred = []; private readonly List<(int Cell, float Sum)> untold = [];
    internal void Shape(int cell, Vector3 rest, Vector3 across, Vector3 along, float stiff)
    {
        if (cells[cell].Bone > 0) return; ref var f = ref forms[cell]; f.Size = rest; f.Across = across; f.Along = along; f.Stiff = stiff; f.Bent = across != default || along != default;
        float sum = rest.X + rest.Y + rest.Z + across.X + across.Y + across.Z + along.Y + along.Z; if (Patient) { int piece = cells[cell].Piece; var m = stirred.GetValueOrDefault(piece); bool news = MathF.Abs(sum - f.Told) > .006f; stirred[piece] = (m.Cells + 1, m.Moved + (news ? 1 : 0)); if (news) untold.Add((cell, sum)); } else if (MathF.Abs(sum - f.Told) > .006f) { f.Told = sum; restless.Add(cells[cell].Piece); }
    }
    /// <summary>Wakes lumps whose rest shape moved noticeably.</summary>
    internal void ShapesChanged() { if (Patient) { foreach (var (piece, m) in stirred) if (m.Moved > 0 && m.Moved * 10 >= m.Cells) restless.Add(piece); foreach (var (cell, sum) in untold) if (restless.Contains(cells[cell].Piece)) forms[cell].Told = sum; stirred.Clear(); untold.Clear(); } bool any = false; foreach (int piece in restless) any |= Wake(piece); restless.Clear(); if (any) Schedule(); }
    /// <summary>Every point of the skin that hangs between two heights.</summary>
    internal void Below(float low, float high, Action<Vector3, int> see) { for (int n = 0; n < sampleCount; n++) { var p = Blend(x, samples[n].Cell, samples[n].Lo, samples[n].Hi); if (p.Y > low && p.Y < high) see(p, cells[samples[n].Cell].Piece); } }
    internal void Below(float low, float high, Action<Vector3> see) { for (int n = 0; n < sampleCount; n++) { var p = Blend(x, samples[n].Cell, samples[n].Lo, samples[n].Hi); if (p.Y > low && p.Y < high) see(p); } }
    /// <summary>Lumps with a point close above the hot plate.</summary>
    internal HashSet<int> LumpsOnPlate(float reach = .003f)
    {
        var found = new HashSet<int>(); if (float.IsNegativeInfinity(PlateTop)) return found;
        for (int n = 0; n < sampleCount; n++) { var p = Blend(x, samples[n].Cell, samples[n].Lo, samples[n].Hi); if (p.Y < PlateTop + reach && p.Y > PlateTop - (PlateOpen ? .12f : .01f) && MathF.Abs(p.X - PlateMiddle.X) < PlateHalf.X && MathF.Abs(p.Z - PlateMiddle.Y) < PlateHalf.Y) found.Add(cells[samples[n].Cell].Piece); }
        return found;
    }
    /// <summary>Height above the plate of the open face at a distance, in grains, along an axis from a grain. Gap: only where the face looks down. Height: also for the sides, not for the top.</summary>
    internal float PlateGap(int grain, int axis, float along, out float height)
    {
        height = float.PositiveInfinity; int cell = grainCell[grain]; if (cell < 0) return float.PositiveInfinity; var u = new Vector3(grain % volume.Nx % Side + .5f, grain / volume.Nx % volume.Ny % Side + .5f, grain / (volume.Nx * volume.Ny) % Side + .5f); u[axis] += along;
        var (lo, hi) = Weights(u / Side); var p = Blend(x, cell, lo, hi); if (p.Y > PlateTop + .034f || p.Y < PlateTop - .01f || MathF.Abs(p.X - PlateMiddle.X) > PlateHalf.X || MathF.Abs(p.Z - PlateMiddle.Y) > PlateHalf.Y) return float.PositiveInfinity;
        Frame(cell, out var f0, out var f1, out var f2, x); var way = (axis == 0 ? f0 : axis == 1 ? f1 : f2) * MathF.Sign(along); if (way.Y < .5f * way.Length()) height = p.Y - PlateTop; return way.Y < -.15f * way.Length() ? p.Y - PlateTop : float.PositiveInfinity;
    }
    /// <summary>Where the open face at a distance, in grains, along an axis from a grain lies now, and which way it looks.</summary>
    internal (Vector3 Point, Vector3 Way)? FaceAt(int grain, int axis, float along)
    {
        int cell = grainCell[grain]; if (cell < 0) return null; var u = new Vector3(grain % volume.Nx % Side + .5f, grain / volume.Nx % volume.Ny % Side + .5f, grain / (volume.Nx * volume.Ny) % Side + .5f); u[axis] += along;
        var (lo, hi) = Weights(u / Side); Frame(cell, out var f0, out var f1, out var f2, x); var way = (axis == 0 ? f0 : axis == 1 ? f1 : f2) * MathF.Sign(along); float l = way.Length(); return l < 1e-9f ? null : (Blend(x, cell, lo, hi), way / l);
    }
    /// <summary>Where a point near a grain, given in the uncut shape, is now, and which way its skin looks.</summary>
    internal (Vector3 At, Vector3 Way)? Carry(int grain, Vector3 rest, Vector3 normal)
    {
        int cell = grainCell[grain]; if (cell < 0) return null; var (lo, hi) = Weights((rest - CellCorner(cells[cell].Lattice)) / size); Frame(cell, out var f0, out var f1, out var f2, x);
        var way = Vector3.Cross(f1, f2) * normal.X + Vector3.Cross(f2, f0) * normal.Y + Vector3.Cross(f0, f1) * normal.Z; float l = way.Length(); return (Blend(x, cell, lo, hi), l > 1e-9f ? way / l : Vector3.UnitY);
    }
    /// <summary>The open side of a grain that is nearest to a point: a place on it in the uncut shape, and which way it looks there.</summary>
    internal (Vector3 Spot, Vector3 Normal)? Shell(int grain, Vector3 point)
    {
        (Vector3, Vector3)? found = null; float best = .006f * .006f; if (!volume.Inside[grain] || grainCell[grain] < 0) return null; int nx = volume.Nx, ny = volume.Ny; var middle = volume.Position(grain % nx, grain / nx % ny, grain / (nx * ny)).ToVector3();
        for (int axis = 0; axis < 3; axis++) for (int way = -1; way <= 1; way += 2)
        {
            int other = grain + way * volume.Step(axis), low = Math.Min(grain, other); if (volume.Linked(low, axis) && volume.Inside[other]) continue; float depth = .5f; Vector3 n = default; n[axis] = way; if (volume.Crossed(low, axis)) { ref readonly var c = ref volume.SeenFrom(low, axis, way < 0); depth = way > 0 ? c.T : 1 - c.T; n = new(c.Nx, c.Ny, c.Nz); if (n[axis] * way < 0) n = -n; }
            var rest = middle; rest[axis] += way * depth * (float)volume.H; if (Carry(grain, rest, n) is not { } now) continue; float far = Vector3.DistanceSquared(now.At, point); if (far < best) (best, found) = (far, (rest, n));
        }
        return found;
    }
    /// <summary>The step in the uncut shape that looks like this small step now.</summary>
    internal Vector3 Uncarry(int grain, Vector3 step)
    {
        int cell = grainCell[grain]; if (cell < 0) return default; Frame(cell, out var f0, out var f1, out var f2, x); var c = Vector3.Cross(f1, f2); float det = Vector3.Dot(f0, c); if (MathF.Abs(det) < .05f) return default;
        return new Vector3(Vector3.Dot(step, c), Vector3.Dot(step, Vector3.Cross(f2, f0)), Vector3.Dot(step, Vector3.Cross(f0, f1))) / det;
    }
    /// <summary>For checks: the mean rest size and stiffness of a lump's cells.</summary>
    internal (Vector3 Size, float Stiff) MeanForm(int piece) { Vector3 a = default; float s = 0; int c = 0; for (int n = 0; n < cellCount; n++) if (cells[n].Alive && cells[n].Piece == piece) { a += forms[n].Size; s += forms[n].Stiff; c++; } return (a / c, s / c); }

    // ---- drawing and measuring -------------------------------------------------------------------------------------

    private int drawingTopology = -1, bodyPiece = -1;
    private int[] movableCells = [], movableNodes = [];
    private bool[] bodyNodes = [];
    internal int BodyRevision { get; private set; }
    internal bool OnBody(int cell) => cell >= 0 && bodyPiece >= 0 && cells[cell].Piece == bodyPiece;

    // Separated pieces own disjoint corners. Verify this once per cut, and
    // fall back to a full rebuild if two pieces ever share a corner.
    private void SplitDrawing(int body)
    {
        drawingTopology = Version; bodyPiece = body;
        if (body < 0 || Pieces.Count < 2) { bodyNodes = []; return; }
        bodyNodes = new bool[nodeCount];
        var moving = new List<int>();
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive)
        {
            if (cells[n].Piece != body) { moving.Add(n); continue; }
            for (int k = n * 8; k < n * 8 + 8; ++k) bodyNodes[corners[k]] = true;
        }
        foreach (int cell in moving)
            for (int k = cell * 8; k < cell * 8 + 8; ++k)
                if (bodyNodes[corners[k]]) { bodyNodes = []; return; }
        var nodes = new List<int>();
        for (int n = 0; n < nodeCount; ++n) if (!bodyNodes[n]) nodes.Add(n);
        movableCells = [.. moving]; movableNodes = [.. nodes];
    }

    /// <summary>Call once before <see cref="Deform"/>: keeps the places of the nodes and averages the cells' turning at the corners, so light stays smooth across cells.</summary>
    public void PrepareDrawing()
    {
        // A sleeping piece can still be carried or turned. Compare the actual nodes
        // and the topology before reusing the picture and its normal transforms.
        int body = NailedPiece;
        bool same = shownVersion == Version && shown.Length == nodeCount && drawingTopology == Version && bodyPiece == body;
        if (same &&
            MemoryMarshal.AsBytes(shown.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(x.AsSpan(0, nodeCount)))) return;
        if (!same) SplitDrawing(body);
        bool partial = same && bodyNodes.Length == nodeCount && nodeCount != 0;
        if (partial) for (int i = 0; i < nodeCount; i++)
            if (bodyNodes[i] && x[i] != shown[i]) { partial = false; break; }
        shownVersion = Version;
        DrawingRevision++;
        if (partial)
        {
            foreach (int i in movableNodes)
            {
                shown[i] = x[i];
                int t = 3 * i; tilt[t] = tilt[t + 1] = tilt[t + 2] = default;
            }
        }
        else
        {
            BodyRevision++;
            if (shown.Length != nodeCount) shown = new Vector3[nodeCount];
            Array.Copy(x, shown, nodeCount); Array.Clear(tilt);
        }
        int count = partial ? movableCells.Length : cellCount;
        for (int index = 0; index < count; index++)
        {
            int n = partial ? movableCells[index] : index;
            if (!cells[n].Alive) continue; Frame(n, out var f0, out var f1, out var f2, x); Vector3 c0 = Vector3.Cross(f1, f2) * cells[n].Fill, c1 = Vector3.Cross(f2, f0) * cells[n].Fill, c2 = Vector3.Cross(f0, f1) * cells[n].Fill;
            for (int k = 0; k < 8; k++) { int t = corners[n * 8 + k] * 3; tilt[t] += c0; tilt[t + 1] += c1; tilt[t + 2] += c2; }
        }
    }

    public readonly record struct Hook(int Cell, Vector4 Lo, Vector4 Hi);
    /// <summary>Where a drawn point is attached. Stays valid until the next cut.</summary>
    /// <summary>The number of the lump a grain belongs to, or -1 when the grain is gone.</summary>
    internal int PieceAt(int grain) => grainCell[grain] is >= 0 and var cell ? cells[cell].Piece : -1;
    public Hook Attach(in SurfaceVertex c) { int cell = grainCell[c.Anchor]; if (cell < 0) return new(-1, default, default); var (lo, hi) = Weights((c.Position - CellCorner(cells[cell].Lattice)) / size); return new(cell, lo, hi); }
    public (Vector3 Position, Vector3 Normal) Deform(in Hook hook, Vector3 normal) => Deform(shown, hook, normal);
    /// <summary>The same with the nodes as they are now. Not while a step runs. The hide needs it: a blade may score it after the meat moved on from the last picture.</summary>
    public (Vector3 Position, Vector3 Normal) DeformNow(in Hook hook, Vector3 normal) => Deform(x, hook, normal);
    private (Vector3 Position, Vector3 Normal) Deform(Vector3[] nodes, in Hook hook, Vector3 normal) { var (p, n, _) = Deform(nodes, hook, normal, default, false); return (p, n); }
    /// <summary>Two directions at one place, for the price of little more than one.</summary>
    internal (Vector3 Position, Vector3 Normal, Vector3 Way) Deform(in Hook hook, Vector3 normal, Vector3 way) => Deform(shown, hook, normal, way, true);
    private (Vector3, Vector3, Vector3) Deform(Vector3[] nodes, in Hook hook, Vector3 normal, Vector3 way, bool two)
    {
        var p = Blend(nodes, hook.Cell, hook.Lo, hook.Hi);
        var (n, direction) = TurnNormals(hook, normal, way, two);
        return (p, n, direction);
    }
    internal Vector3 DeformNormal(in Hook hook, Vector3 normal) => TurnNormals(hook, normal, default, false).Item1;
    private (Vector3, Vector3) TurnNormals(in Hook hook, Vector3 normal, Vector3 way, bool two)
    {
        Vector3 t0 = default, t1 = default, t2 = default; int c = hook.Cell * 8;
        // Use known weight components instead of indexing a vector per corner.
        var lo = hook.Lo; var hi = hook.Hi;
        void Accumulate(int corner, float q)
        {
            int t = corners[corner] * 3; q = Math.Max(0, q);
            t0 += tilt[t] * q; t1 += tilt[t + 1] * q; t2 += tilt[t + 2] * q;
        }
        Accumulate(c, lo.X); Accumulate(c + 1, lo.Y); Accumulate(c + 2, lo.Z); Accumulate(c + 3, lo.W);
        Accumulate(c + 4, hi.X); Accumulate(c + 5, hi.Y); Accumulate(c + 6, hi.Z); Accumulate(c + 7, hi.W);
        Vector3 Turned(Vector3 u) { var n = t0 * u.X + t1 * u.Y + t2 * u.Z; float l = n.Length(); return l > 1e-9f ? n / l : u; }
        return (Turned(normal), two ? Turned(way) : default);
    }
    public Vector3 At(int grain) => grainCell[grain] < 0 ? throw new InvalidOperationException("The grain is gone.") : GrainAt(grainCell[grain], grain % volume.Nx % Side, grain / volume.Nx % volume.Ny % Side, grain / (volume.Nx * volume.Ny) % Side);
    public int CellOf(int grain) => grainCell[grain];
    public int PieceOf(int grain) => grain < 0 || grainCell[grain] < 0 ? -1 : cells[grainCell[grain]].Piece;

    public sealed record State(double Mass, double Volume, Vector3 Centre, Vector3 Momentum, Vector3 Spin, float Fastest, float Lowest, float Highest, int Inverted, float DeepestOverlap);
    public State Measure()
    {
        double mass = 0, space = 0; Vector3 centre = default, momentum = default, spin = default; float fastest = 0, low = float.MaxValue, high = float.MinValue, overlap = 0; int inverted = 0;
        for (int n = 0; n < nodeCount; n++) { float m = 1 / w[n]; mass += m; centre += x[n] * m; momentum += v[n] * m; fastest = Math.Max(fastest, v[n].Length()); } centre /= (float)mass;
        for (int n = 0; n < nodeCount; n++) spin += Vector3.Cross(x[n] - centre, v[n]) / w[n];
        for (int n = 0; n < cellCount; n++) if (cells[n].Alive) { Frame(n, out var f0, out var f1, out var f2, x); float j = Vector3.Dot(f0, Vector3.Cross(f1, f2)); space += j * cells[n].Grains * volume.H * volume.H * volume.H; if (!(j > 0)) inverted++; }
        FindContacts(all: true); for (int n = 0; n < sampleCount; n++) { low = Math.Min(low, samples[n].At.Y); high = Math.Max(high, samples[n].At.Y); }
        foreach (var (a, b) in pairs) overlap = Math.Max(overlap, -Vector3.Dot(samples[a].At - samples[b].At, samples[b].Facing));
        return new(mass, space, centre, momentum, spin, fastest, low, high, inverted, overlap);
    }
    public string Span(int axis) { float lo = 9, hi = -9; for (int n = 0; n < sampleCount; n++) { lo = Math.Min(lo, samples[n].At[axis]); hi = Math.Max(hi, samples[n].At[axis]); } return $"{lo * 1000:F1}..{hi * 1000:F1}"; }
    public string Fastest() { int m = 0; for (int n = 0; n < nodeCount; n++) if (v[n].LengthSquared() > v[m].LengthSquared()) m = n; var t = $"{v[m]} at {x[m]} mass {1000 / w[m]:F3} g cells"; for (int n = 0; n < cellCount; n++) if (cells[n].Alive) for (int k = 0; k < 8; k++) if (corners[n * 8 + k] == m) t += $" [{n} fill {cells[n].Fill:F2} k{k} lattice {cells[n].Lattice}]"; return t; }
    /// <summary>For checks: where the contact points on the surface are now. Their order holds until the next cut.</summary>
    public Vector3[] SurfacePoints() { Place(); var at = new Vector3[sampleCount]; for (int n = 0; n < sampleCount; n++) at[n] = samples[n].At; return at; }
    /// <summary>For checks: how deep each touching pair of different lumps, or of folds of one lump, overlaps, in metres, shallow to deep.</summary>
    public float[] Overlaps(bool folds = false) { FindContacts(all: true); return [.. pairs.Where(p => cells[samples[p.A].Cell].Piece == cells[samples[p.B].Cell].Piece == folds).Select(p => -Vector3.Dot(samples[p.A].At - samples[p.B].At, samples[p.B].Facing)).Order()]; }
    /// <summary>For checks: lumps that touch neither the board, the table, other meat nor the hand.</summary>
    public int Floating()
    {
        FindContacts(all: true); var lumps = new HashSet<int>(); for (int n = 0; n < cellCount; n++) if (cells[n].Alive) lumps.Add(cells[n].Piece);
        for (int n = 0; n < sampleCount; n++) { var p = samples[n].At; bool on = MathF.Abs(p.X) < BoardHalf.X && MathF.Abs(p.Z) < BoardHalf.Y; if (p.Y < (on ? BoardTop : TableTop) + .001f) lumps.Remove(cells[samples[n].Cell].Piece); }
        foreach (var (a, b) in pairs) { int one = cells[samples[a].Cell].Piece, two = cells[samples[b].Cell].Piece; if (one != two && Vector3.Dot(samples[a].At - samples[b].At, samples[b].Facing) < .001f) { lumps.Remove(one); lumps.Remove(two); } }
        foreach (var (n, _, _) in held) lumps.Remove(cells[samples[n].Cell].Piece); return lumps.Count;
    }
    /// <summary>For checks: gives every corner a velocity from its place.</summary>
    public void SetVelocity(Func<Vector3, Vector3> at) { bool any = false; for (int n = 0; n < cellCount; n++) { any |= cells[n].Asleep; cells[n].Asleep = false; } if (any) Schedule(); for (int n = 0; n < nodeCount; n++) v[n] = at(x[n]); }
}
