using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // Use the very seat that carries the meat. A grain need not be anywhere near its centre.
    internal (Vector3 Low, Vector3 High)? EarthSeat(int grain) =>
        served.TryGetValue(PieceOf(grain), out var seat) ? (seat.Low, seat.High) : null;
}

internal sealed partial class MeatScene
{
    internal MeatEarthOven? Earth { get; set; }
    private MeatEarthView? earthView;
    internal ForwardMesh? EarthMesh() => Earth is { } oven
        ? (earthView ??= new()).Mesh(oven, this) : null;

    private int parcelPicked = -1;
    private int Parcel => Earth is { Hidden: true, Piece: >= 0 } oven ? oven.Piece :
        Make is { Meat: { } food } yard && (food.Wrap || yard.OpenLeafId >= 0 && yard.Opened < .30f)
            ? yard.Piece : -1;
    private bool Wrapped(int grain) => Parcel >= 0 && Soft.PieceOf(grain) == Parcel;

    // A patch may hold pieces on both the spit and the rock in addition to this parcel.
    // Filter faces, not cells or the shared vertex buffer. A new cut can renumber the owners.
    private (int Version, int Piece) parcelKey;
    private Dictionary<string, (uint[] Source, uint[] Visible)>? parcelFaces;
    private ForwardMesh? Unwrapped(ForwardMesh mesh, Piecewise? part = null)
    {
        int parcel = Parcel;
        if (parcel < 0) return mesh;
        if (part == null && mesh.Id.StartsWith("film-") &&
            int.TryParse(mesh.Id.AsSpan(5), out int key)) meshes.TryGetValue(key, out part);
        if (part == null && mesh.Id != "hide-off" && !mesh.Id.StartsWith("hair-off-")) return mesh;
        parcelFaces ??= [];
        if (parcelKey != (Soft.Version, parcel))
        {
            parcelKey = (Soft.Version, parcel);
            parcelFaces.Clear();
        }
        var src = mesh.Indices;
        if (!parcelFaces.TryGetValue(mesh.Id, out var cut) || cut.Source != src)
        {
            var coat = part?.Coated;
            int[]? map = coat?.Faces == src ? coat?.Places : null;
            bool Belongs(uint i)
            {
                if (part != null) return Soft.PieceOf(part.Rest[map == null ? (int)i : map[i]].Anchor) == parcel;
                // Detached fur is batched without grain ids. No other loose food sits in the pit.
                var v = mesh.Vertices[i].Position;
                if (Make?.Meat is { } food)
                {
                    var offset = Vector3.Abs(v - food.At) - food.Half;
                    return offset.X <= .01f && offset.Z <= .015f && offset.Y <= .025f;
                }
                var d = Vector3.Abs(v - Earth!.MeatBase);
                return d.X <= .13f && d.Z <= .095f && d.Y <= Earth.Size.Y + .025f;
            }
            List<uint>? keep = null;
            for (int n = 0; n < src.Length; n += 3)
            {
                if (Belongs(src[n]))
                {
                    if (keep == null)
                    {
                        keep = new(src.Length);
                        for (int i = 0; i < n; i++) keep.Add(src[i]);
                    }
                }
                else if (keep != null) { keep.Add(src[n]); keep.Add(src[n + 1]); keep.Add(src[n + 2]); }
            }
            parcelFaces[mesh.Id] = cut = (src, keep == null ? src : [.. keep]);
        }
        return cut.Visible == src ? mesh : cut.Visible.Length == 0 ? null : mesh with { Indices = cut.Visible };
    }

    private float steamDue;
    private int steamSeed;
    private bool venting;
    private void ParcelSteam(float dt)
    {
        if (Earth is not { } oven) return;
        bool covered = oven.Covered && oven.Steam > 0;
        if (covered || venting) Smoke.SoilSteam(oven, covered ? oven.Steam * oven.Soil : 0);
        venting = covered;
        if (!oven.Opening || oven.Steam <= 0) { steamDue = 0; return; }
        // The trapped cloud escapes as the lips separate. Stop feeding it
        // early, so the fillet is visible again when the leaf lies flat.
        float pulse = Math.Max(0, 1 - MathF.Abs(oven.Reveal - .26f) * 3.1f);
        steamDue = Math.Min(5, steamDue + dt * pulse * 74 * MathF.Sqrt(oven.Steam));
        while (steamDue >= 1)
        {
            steamDue--;
            var (sn, cs) = MathF.SinCos(steamSeed++ * 2.4f);
            var start = oven.MeatBase + new Vector3(.044f * cs, oven.Size.Y + .013f, .024f * sn);
            Smoke.Unfurl(start, new(.097f * cs, .132f + .059f * pulse, .083f * sn),
                (.56f + .31f * pulse) * MathF.Sqrt(oven.Steam));
        }
    }
}

// All the soil, stones, wet leaves and juice share a single opaque camp slot.
internal sealed partial class MeatEarthView
{
    private ForwardMesh? mesh;
    private MeatEarthOven? last;
    private (int Revision, int Heat0, int Heat1, Vector2 Plate, float Floor, Vector2 Half) stamp;
    private readonly List<(Vector3 Low, Vector3 High, float Juice)> seats = [];
    private readonly float[] roof = new float[17];
    private (int Grain, int Cut) measured = (-1, -1);

    internal ForwardMesh Mesh(MeatEarthOven o, MeatScene scene)
    {
        var dish = scene.Dish!;
        var now = (o.Revision, Heat(o, 0), Heat(o, 1), dish.Middle, dish.Floor, dish.Half);
        bool changed = o != last || now != stamp;
        int count = 0;
        foreach (int grain in o.PlateGrains)
        {
            if (scene.Soft.EarthSeat(grain) is not { } cut) continue;
            var seat = (cut.Low, cut.High, o.PlateJuice(grain));
            if (count >= seats.Count) { seats.Add(seat); changed = true; }
            else if (seats[count] != seat) { seats[count] = seat; changed = true; }
            count++;
        }
        if (count < seats.Count) { seats.RemoveRange(count, seats.Count - count); changed = true; }
        if (mesh != null && !changed) return mesh;
        if (last != o || o.Fold <= 0) measured = (-1, -1);
        stamp = now;
        last = o;
        var s = new CampShape();
        Earth(s, o);
        for (int i = 0; i < o.StoneCount; i++) Stone(s, o, i);
        if (o.Soil < .999f) Leaf(s, new(o.Grain, o.Piece, o.MeatBase, o.Size, o.Leaf, o.Site.LongLeaf,
            o.Wet, o.Juice, o.Fold, o.Lined), scene);
        if (seats.Count != 0) Liner(s, o, dish);
        return mesh = s.Mesh("hunt-earth", MeatScene.Hash);
    }

    private static int Heat(MeatEarthOven o, int n) =>
        n < o.StoneCount ? (int)(o.Heat(n) * 32) : 0;

    private static float Ramp(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static float Grain(int seed)
    {
        // Position-independent flecks stay on their clods and leaves when moved.
        uint x = unchecked((uint)(seed * 747796405 + 289133645));
        x = unchecked(((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u);
        return ((x >> 22) ^ x) / 4294967296f;
    }

    private static Vector4 Pigment(Vector3 rgb, float light) =>
        new(Vector3.Clamp(rgb * light, Vector3.Zero, Vector3.One), 1);

    private static void Faces(CampShape s, int start, int width, int height, bool flip = false)
    {
        for (int j = 1; j < height; j++)
        for (int i = 1; i < width; i++)
        {
            uint d = (uint)(start + j * width + i), a = d - (uint)width - 1;
            uint b = flip ? d - 1 : a + 1, c = flip ? a + 1 : d - 1;
            s.I.Add(a); s.I.Add(b); s.I.Add(d);
            s.I.Add(a); s.I.Add(d); s.I.Add(c);
        }
    }

    private static void Grid(CampShape s, int width, int height, bool ring = false, int start = -1)
    {
        if (start < 0) start = s.V.Count - width * height;
        for (int j = 0; j < height; j++)
        for (int i = 0; i < width; i++)
        {
            int k = start + j * width + i;
            var dx = s.V[i < width - 1 ? k + 1 : ring ? k - width + 2 : k].Position -
                     s.V[i > 0 ? k - 1 : ring ? k + width - 2 : k].Position;
            var dy = s.V[j < height - 1 ? k + width : k].Position - s.V[j > 0 ? k - width : k].Position;
            var n = Vector3.Cross(dx, dy);
            s.V[k] = s.V[k] with { Normal = n.LengthSquared() > 1e-18f ? Vector3.Normalize(n) : Vector3.UnitY };
        }
        Faces(s, start, width, height);
    }

    // Sample the actual cut once for the lengthwise contour. The three-point
    // envelope rounds off sharp knife edges under a taut, overlapping leaf.
    internal readonly record struct LeafState(int Grain, int Piece, Vector3 MeatBase, Vector3 Size, Vector3 Leaf,
        bool Reed, bool Wet, float Juice, float Fold, bool Lined, Vector2 Spread = default);

    private void Measure(LeafState o, MeatScene scene, float half)
    {
        if (o.Piece < 0 || measured == (o.Grain, scene.Soft.Version)) return;
        measured = (o.Grain, scene.Soft.Version);
        Array.Clear(roof);
        foreach (var p in scene.Shell(o.Piece))
        {
            Vector3 d = p - o.MeatBase;
            if (MathF.Abs(d.X) > half || MathF.Abs(d.Z) > .105f || d.Y > o.Size.Y + .012f) continue;
            int k = (int)MathF.Round(8 + 16 / MathF.PI * MathF.Asin(d.X / half));
            roof[k] = Math.Max(roof[k], d.Y);
        }
        for (int k = 1; k < roof.Length; k++) roof[k] = Math.Max(roof[k], roof[k - 1] - .012f);
        for (int k = roof.Length - 2; k >= 0; k--) roof[k] = Math.Max(roof[k], roof[k + 1] - .012f);
    }

    private static Vector3 Colour(bool reed, bool wet, bool back) =>
        wet ? back ? new(.288f, .269f, .102f) : new(.193f, .183f, .053f) :
        reed ? back ? new(.232f, .32f, .112f) : new(.111f, .239f, .073f) :
               back ? new(.252f, .311f, .091f) : new(.137f, .277f, .062f);

    // Local blade coordinates remain attached as it folds and moves onto the dish.
    // W is the signed level of a thin film, not opacity. Keeping the liquid in
    // the cuticle lets veins show through even at grazing angles.
    private static Vector2 Blade(float u, float v, bool reed, bool wet) =>
        new(18.46f + .40f * u, 10 + v + (reed ? 4 : 0) + (wet ? 8 : 0));

    private static float Juice(Vector2 delta, Vector2 half, float height, float amount)
    {
        if (amount <= 0) return 0;
        float level = MathF.Sqrt(amount);
        // Capillary band around the bottom of the cut. Bias the meniscus
        // toward the low front trough and stop it on the rising lip.
        Vector2 offset = delta - new Vector2(-.003f, .006f) * level;
        Vector2 radii = Vector2.Max(half, new(.008f)) + new Vector2(.013f, .011f) * level;
        float edge = (offset / radii).Length() - 1;
        return Math.Clamp(.52f - .93f * edge - height * 26, 0, 1);
    }

    private static float BladeLight(float u, float v, float wave, float seed) =>
        1.06f + .17f * seed - .16f * u - .11f * v + .061f * wave;

    internal void Leaf(CampShape s, LeafState o, MeatScene scene)
    {
        const int rows = 17, width = 15;
        int start = s.V.Count;
        bool reed = o.Reed;
        float spread = o.Spread.X > 0 ? o.Spread.X : reed ? .157f : .122f;
        float widthZ = o.Spread.Y > 0 ? o.Spread.Y : reed ? .063f : .098f;
        float half = .5f * o.Size.X + .013f;
        float fold = o.Fold;
        if (fold > 0) Measure(o, scene, half);
        var near = Colour(reed, o.Wet, false);
        var far = Colour(reed, o.Wet, true);
        for (int j = 0; j < rows; j++)
        {
            float meridian = MathF.Sin((j - 8) * (MathF.PI / 16));
            // More samples under the cut for the meniscus, and at the two points.
            float u = float.Lerp(meridian * (.56f + .44f * meridian * meridian), meridian, fold);
            float breadth = Ramp(1, .80f, Math.Abs(u));
            float taper = MathF.Pow(Math.Max(.0001f, 1 - u * u), reed ? .81f : .60f) * (1 - .15f * u);
            float arch = Math.Max(.005f, Math.Max(roof[j], o.Size.Y * (.88f - .44f * u * u)));
            for (int i = 0; i < width; i++)
            {
                float v = (i - 7) / 7f, q = MathF.Abs(v);
                float waviness = MathF.Sin(9 * u + v * 1.5f * breadth);
                float irregular = .008f * u * u + .0014f * waviness;
                float rim = Ramp(.65f, 1, q);
                float x = spread * u + .003f * q * u * waviness * breadth;
                float z = widthZ * taper * v + .007f * u * u + .003f * waviness;
                float rise = .0014f + irregular * u * u + breadth * (q * q * (.006f + .003f * waviness) +
                    rim * (.002f * MathF.Sin(27 * u - .8f * v) + .004f * u * v));
                if (o.Lined)
                {
                    float distance = x * x / (.118f * .118f) + z * z / (.078f * .078f);
                    rise += .026f * Ramp(.58f, .99f, distance);
                }
                // Slight depression below the front edge of the fillet.
                rise -= o.Juice * .0018f * Ramp(.02f, .31f, v) * Ramp(.73f, .34f, v);
                var p = new Vector3(x, rise, z);
                if (fold > 0)
                {
                    // The far lip tucks under the near one. On release the near
                    // tip comes unstuck first, lifting before it unrolls.
                    float side = v < 0 ? -1 : 1;
                    float delay = v < 0 ? .02f : .19f;
                    float t = Ramp(delay + .05f * (1 + u), .94f, fold);
                    float tip = Ramp(.64f, 1, Math.Abs(u));
                    float radius = (.008f + .5f * o.Size.Z) * (1 - .92f * tip);
                    float a = Ramp(.25f, .71f, q);
                    float both = Ramp(.54f, 1, q);
                    float creases = .0017f * MathF.Cos(18 * u + 4 * v) + .002f * u * side;
                    float top = .006f + arch + (side > 0 ? .0055f : 0);
                    float y = a * top + MathF.Sin(q * MathF.PI) * .004f + both * creases;
                    // A diagonal, slightly lifted edge crosses a deeper tuck.
                    // Flatten the two ends into points beyond the meat.
                    float overlap = (.008f + (side > 0 ? .010f * (1 + u) : 0)) * (1 - tip);
                    float over = side * (radius * (MathF.Sin(MathF.Min(1, q / .47f) * 1.57f) - both)
                        - overlap * both) + .002f * a * waviness;
                    y = float.Lerp(y, .57f * top + .007f * u + .001f * v, tip);
                    float outwards = u * (half + tip * (u > 0 ? .025f : .013f));
                    var closed = new Vector3(outwards + .005f * side * a * (1 - tip), y, over + .009f * u * tip);
                    p = Vector3.Lerp(p, closed, t);
                    p.Y += 4 * t * (1 - t) * breadth * q * q * (.043f + .010f * waviness);
                }
                float rib = i == 7 ? .00125f : .00024f * MathF.Cos(i * MathF.PI);
                p.Y += rib * breadth;
                float light = BladeLight(u, v, waviness, Grain(i + 7 * j));
                float level = Juice(new(x, z), new(o.Size.X * .5f, o.Size.Z * .5f), rise - .001f, o.Juice);
                s.V.Add(new(o.Leaf + p, default, Blade(u, v, reed, o.Wet)));
                s.C.Add(Pigment(near, light * (1 - .29f * level)) with { W = level });
            }
        }
        Grid(s, width, rows);
        // A separate pale reverse is essential while the lip curls over itself.
        int back = s.V.Count;
        for (int i = start; i < back; i++)
        {
            var front = s.V[i];
            s.V.Add(front with { Normal = -front.Normal, Position = front.Position - front.Normal * .00056f });
            float v = ((i - start) % width - 7) / 7f;
            float u = (front.Uv.X - 18.46f) / .40f;
            float shadow = 1 - .35f * fold * Ramp(-.36f, -.88f, v);
            float hem = .34f * Ramp(.84f, 1, v);
            s.C.Add(Pigment(far, shadow * (BladeLight(u, -v, MathF.Sin(12 * u + v), Grain(i - start)) + hem)) with { W = 0 });
        }
        Faces(s, back, width, rows, true);
        // Join the skins at the cuticle. Reuse their edge vertices so the
        // thickness still reads when seen edge-on, without another strip.
        void Edge(int i, int j)
        {
            s.I.Add((uint)(start + i)); s.I.Add((uint)(back + i)); s.I.Add((uint)(back + j));
            s.I.Add((uint)(start + i)); s.I.Add((uint)(back + j)); s.I.Add((uint)(start + j));
        }
        int end = rows * width - 1;
        for (int i = 1; i < width; i++) { Edge(i - 1, i); Edge(end - i + 1, end - i); }
        for (int j = width; j <= end; j += width)
        {
            Edge(j, j - width);
            Edge(end - j, end - j + width);
        }

        var petiole = s.V[start + 7].Position;
        var stalk = petiole + new Vector3(-.022f, .002f, .006f);
        s.Rod(petiole, stalk, .00165f, 5, 18.25f, taper: .35f, colour: new(.255f, .231f, .073f, 1));
        if (fold > .87f)
        {
            float top = Math.Max(roof[7], o.Size.Y * .87f) + .0155f;
            Tie(s, o.Leaf - Vector3.UnitX * (.19f * half), .010f + .5f * o.Size.Z, top, Ramp(.87f, .99f, fold));
        }
    }

    // One fine straw binding, with a small loop and two cut ends. The binding
    // lifts off before the top lip unrolls. The underside is hidden in the pit.
    private static void Tie(CampShape s, Vector3 centre, float r, float h, float pull)
    {
        Vector3 knot = new(0, h + .002f, -.003f);
        void Fibre(ReadOnlySpan<Vector3> path, float radius)
        {
            const int around = 5;
            int first = s.V.Count;
            for (int i = 0; i < path.Length; i++)
            {
                var tangent = Vector3.Normalize(path[Math.Min(i + 1, path.Length - 1)] - path[Math.Max(0, i - 1)]);
                var axis = Vector3.Normalize(Vector3.Cross(tangent, Math.Abs(tangent.X) > .94f ? Vector3.UnitZ : Vector3.UnitX));
                var across = Vector3.Cross(tangent, axis);
                for (int a = 0; a <= around; a++)
                {
                    var (sn, cs) = MathF.SinCos(a * MathF.Tau / around);
                    var n = axis * cs + across * sn;
                    var p = centre + path[i] + n * (radius * pull);
                    s.V.Add(new(p, n, new(18.31f, 0)));
                    s.C.Add(Pigment(new(.52f, .336f, .125f), .77f + .26f * Grain(a + i)));
                }
            }
            Faces(s, first, around + 1, path.Length);
        }
        Fibre([new(-.002f, .002f, -r * .73f), new(-.002f, h * .36f, -r),
            new(-.003f, h * .76f, -r), new(-.002f, h - .003f, -r * .71f), knot,
            new(.003f, h, r * .71f), new(.003f, h * .77f, r), new(.002f, h * .41f, r),
            new(.004f, .002f, r * .69f)], .00155f);
        Fibre([knot + new Vector3(-.025f, .002f, -.009f), knot + new Vector3(-.009f, .004f, .002f),
            knot, knot + new Vector3(.010f, .008f, -.008f), knot + new Vector3(.017f, .006f, -.005f),
            knot + new Vector3(.014f, .003f, .002f), knot + new Vector3(0, .002f, .001f),
            knot + new Vector3(-.012f, .003f, .014f), knot + new Vector3(-.017f, -.002f, .018f)], .0012f);
    }

    private void Liner(CampShape s, MeatEarthOven o, MeatDish dish)
    {
        // Most dishes need one blade. Under many cuts, overlap leaves across
        // the platter instead of increasing the vertex budget with the count.
        bool longLeaf = o.Site.LongLeaf;
        // At most four blades. Reserve the actual space left after the
        // larger pair of stones, visible steam liquid and the armed rim.
        int n = Math.Min(dish.LongPlate ? 4 : 2, seats.Count);
        int width = n == 1 ? 13 : 7;
        int rows = Math.Min(27, (2048 - s.V.Count) / (width * n));
        for (int k = 0; k < n; k++)
        {
            var seat = seats[k];
            bool wet = seat.Juice > 0;
            var green = Colour(longLeaf, wet, false);
            var center = (seat.Low + seat.High) * .5f;
            var half = (seat.High - seat.Low) * .5f;
            var middle = new Vector2(center.X, center.Z);
            float rx = Math.Max(half.X + .034f, longLeaf ? .110f : .096f);
            float rz = Math.Max(half.Z + .024f, longLeaf ? .050f : .078f);
            if (!dish.LongPlate)
            {
                middle = dish.Middle;
                rx = longLeaf ? .109f : .099f;
                rz = longLeaf ? .058f : .084f;
            }
            else if (seats.Count > n)
            {
                middle = dish.Middle + new Vector2((2f * (k + .5f) / n - 1) * dish.Half.X, 0);
                rx = dish.Half.X * 1.65f / n;
                rz = dish.Half.Y * .87f;
            }
            var (sn, cs) = MathF.SinCos(k == 0 ? -.15f : k == 1 && !dish.LongPlate ? 1.12f : .19f * MathF.Sin(2 * k));
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < width; i++)
            {
                float u = MathF.Sin(MathF.PI * (j / (rows - 1f) - .5f)), v = 2 * i / (width - 1f) - 1;
                float breadth = Ramp(1, .78f, Math.Abs(u));
                float span = MathF.Pow(Math.Max(.0001f, 1 - u * u), longLeaf ? .81f : .60f);
                float x = u * rx, z = v * rz * span * (1 - .12f * u) + .004f * u * u + .0014f * MathF.Sin(13 * u);
                var point = middle + new Vector2(x * cs - z * sn, z * cs + x * sn);
                // Follow the actual bowl lip, including a resized platter.
                for (int b = 0; b < 12 && dish.WoodInset(point) < .006f; b++)
                    point = Vector2.Lerp(point, dish.Middle, .10f);
                var p = new Vector3(point.X, dish.Floor, point.Y);
                float wood = dish.Top(p)?.High ?? dish.Floor;
                p.Y = wood + .0011f + .00055f * k + .004f * breadth * MathF.Pow(v, 4) * (.8f + .5f * MathF.Sin(12 * u + v));
                if (v == 0) p.Y += .0009f * breadth;
                s.V.Add(new(p, default, Blade(u, v, longLeaf, wet)));
                var contact = point - new Vector2(center.X, center.Z);
                float edge = Math.Max(MathF.Abs(contact.X) - half.X, MathF.Abs(contact.Y) - half.Z);
                float shadow = .58f + .42f * Ramp(-.007f, .017f, edge);
                float level = Juice(contact, new(half.X, half.Z), p.Y - wood - .001f, seat.Juice);
                float light = BladeLight(u, v, MathF.Sin(13 * u + v), Grain(j * width + i));
                s.C.Add(Pigment(green, shadow * light) with { W = level });
            }
            Grid(s, width, rows);
        }
    }
}
