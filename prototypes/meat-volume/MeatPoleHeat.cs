using System.Numerics;

namespace MeatVolumePrototype;

// The coarse lattice already splits on every knife cut. Only intact joins conduct heat.
public sealed partial class MeatSoft
{
    internal MeatHeat? PoleHeat;
    // Rewire shares a corner only through uncut faces. Opposite banks can
    // occupy the very same rest position and still have different colours.
    internal void RoastCorners(MeatHeat.RoastCell[] heat, Vector4[] field, int[] counts)
    {
        Array.Clear(field, 0, nodeCount);
        Array.Clear(counts, 0, nodeCount);
        for (int i = 0; i < Math.Min(cellCount, heat.Length); i++)
        {
            ref readonly var r = ref heat[i];
            if (!cells[i].Alive || r.Peak <= 0) continue;
            bool skin = r.Surface != default || r.Brown > 0 || r.Worn > 0;
            var value = new Vector4(r.Cooked, r.Brown, r.Worn, skin ? 1 : 0);
            for (int j = i * 8; j < i * 8 + 8; j++)
            {
                field[corners[j]] += value;
                counts[corners[j]]++;
            }
        }
        for (int i = 0; i < nodeCount; i++)
        {
            if (counts[i] == 0) continue;
            // Fewer neighbours on a ridge or thin lip, more in a hollow.
            field[i].Y *= Math.Clamp(1.25f - .056f * counts[i], .85f, 1.18f);
            field[i] /= counts[i];
        }
    }
    internal Vector4 RoastAt(Vector4[] f, int cell, Vector3 at)
    {
        var (a, b) = Weights(Vector3.Clamp((at - CellCorner(cells[cell].Lattice)) / size, Vector3.Zero, Vector3.One));
        var c = corners.AsSpan(cell * 8, 8);
        return f[c[0]] * a.X + f[c[1]] * a.Y + f[c[2]] * a.Z + f[c[3]] * a.W +
               f[c[4]] * b.X + f[c[5]] * b.Y + f[c[6]] * b.Z + f[c[7]] * b.W;
    }
    internal IEnumerable<(int Id, int Grain, int Count, float Bone)> ThermalCells(int piece)
    {
        for (int n = 0; n < cellCount; n++)
        {
            var c = cells[n];
            if (c.Alive && c.Piece == piece) yield return (n, c.First, c.Grains, c.Bone);
        }
    }
    internal IEnumerable<(int A, int B)> ThermalJoins(int piece)
    {
        foreach (var links in joins) if (links != null)
            foreach (var (a, b) in links) if (cells[a].Piece == piece) yield return (a, b);
    }
    internal IEnumerable<(int Cell, int Grain, Vector3 At, Vector3 Normal, Vector3 Original)> ThermalSkin(int piece)
    {
        for (int i = 0; i < sampleCount; i++)
        {
            var s = samples[i];
            if (cells[s.Cell].Piece != piece) continue;
            var normal = Vector3.Transform(s.Normal, cells[s.Cell].Turn);
            yield return (s.Cell, s.Anchor, Blend(x, s.Cell, s.Lo, s.Hi), normal, s.Rest);
        }
    }
}

public sealed partial class MeatHeat
{
    internal struct RoastCell
    {
        internal float T, Peak, Cooked, Firm, Water, Brown, Dry, Skin, Worn, FilmHeat;
        internal Vector3 Surface;
    }
    private RoastCell[]? roast;
    internal int PoleSlots => roast?.Length ?? 0;
    internal void Inherit(int cell, int from)
    {
        if (roast == null) return;
        if (cell >= roast.Length) Array.Resize(ref roast, cell + 512);
        roast[cell] = (uint)from < roast.Length ? roast[from] : default;
    }
    private RoastCell Saved(int grain) => roast != null && grain >= 0 && (uint)soft.CellOf(grain) < roast.Length ? roast[soft.CellOf(grain)] : default;
    internal bool PoleCell(int grain) => Saved(grain).Peak > 0;
    internal bool Roasted(int grain) => Saved(grain).Peak > Room;
    internal float PeakAt(int grain) => Math.Max(Peak[grain], Saved(grain).Peak);
    private Vector4[] colours = [];
    private int[] neighbours = [];
    private int roastAt = -1, cutAt = -1;
    internal int ColourSlots => colours.Length;
    internal void ReadCorners()
    {
        if (roast == null || roastAt == Version && cutAt == soft.Version) return;
        if (colours.Length < soft.NodeCount)
        {
            colours = new Vector4[soft.NodeCount + 512];
            neighbours = new int[colours.Length];
        }
        soft.RoastCorners(roast, colours, neighbours);
        roastAt = Version; cutAt = soft.Version;
    }
    internal float HairAt(int grain, Vector3 at)
    {
        if (Saved(grain).Peak <= 0) return 0;
        var f = soft.RoastAt(colours, soft.CellOf(grain), at);
        float surface = Math.Max(.06f, f.W);
        // Losing the insulating nap (Z) is not carbonisation. Its initial
        // singe is slight. The film on the exposed hair then browns on the
        // fuel clock, independently of the accelerated core diffusion clock.
        float worn = f.Z / surface;
        if (Fire is not { Wild:true }) return Math.Clamp(worn, 0, 1);
        float coatChar = .08f * worn + .43f * f.Y / surface;
        return Math.Clamp(coatChar, 0, 1);
    }
    internal float LegColour(int grain, out float brown)
    {
        brown = 0;
        var r = Saved(grain);
        if (r.Peak <= 0) return 0;
        var edge = AtGrain(grain);
        brown = edge.Y / Math.Max(.05f, edge.W);
        float surface = (edge.Z + .26f * edge.Y) / Math.Max(.1f, edge.W);
        return Math.Clamp(Math.Max(surface, Math.Max(.86f * edge.X, (r.Peak - 34) / 44)), 0, 1);
    }
    private Vector4 AtGrain(int grain)
    {
        ReadCorners();
        int row = grain / volume.Nx;
        var p = volume.Position(grain % volume.Nx, row % volume.Ny, row / volume.Ny);
        return soft.RoastAt(colours, soft.CellOf(grain), p.ToVector3());
    }
    internal bool FromRoast(int grain, Vector3 at, out (float Cooked, float Brown) look, bool cut = true)
    {
        var r = Saved(grain);
        look = default;
        if (r.Peak <= 0 || Peak[grain] > r.Peak) return false;
        ReadCorners();
        var f = soft.RoastAt(colours, soft.CellOf(grain), at);
        // Normalise by the exposed fraction. Only a fresh cut fades into the core.
        float glaze = f.Y / Math.Max(.05f, f.W);
        if (cut) glaze *= Ease(.06f, .85f, f.W);
        look = (Math.Max(f.X, Cooked[grain]), Math.Max(Brown[grain], Math.Min(4, glaze)));
        return true;
    }
    internal Roast PutOnPole(MeatPole.Load load, Vector3 centre)
    {
        soft.PoleHeat = this;
        var result = new Roast(this, load, centre);
        Version++;
        return result;
    }
    // A second trip to the rack must retain the thermal clock of the first one.
    private float wholeRoastTime;
    internal sealed class Roast
    {
        private struct Node
        {
            internal int Cell, Grain, Count;
            internal float Flesh, Fill, Area, Fuel, Scatter;
            internal Vector3 Local, Rest, Way;
        }
        private readonly MeatHeat heat;
        private readonly MeatPole.Load meat;
        private readonly MeatMake? yard;
        // Calibrate the game's clock against a typical lit rack. A weak fire
        // should take longer, not compensate by speeding up the simulation.
        private const float ReferencePower = .70f;
        private float relativePower = 1;
        private Node[] nodes = [];
        private (int A, int B, float Transfer)[] joins = [];
        private float[] flux = [];
        private float[]? forecastFlux;
        private RoastCell[] live = [];
        private RoastCell[]? trial;
        private float side, eased, goal, total, gram;
        private readonly Vector3 centre;
        private float elapsed, physical, preview, expected, nextJuice, lastCore = 20, coreRate;
        private float interval, sampleAngle, heatSeconds, realSeconds, vapor;
        private int steps, slices;
        internal float Sizzle { get; private set; }
        private int tick, turn, lastVersion, drip, forecastSlice;
        private float up, down;
        internal float Top => up;
        internal float Bottom => down;
        internal Vector2 HotSide { get; private set; }
        internal float TurnWeight { get; private set; }
        internal int Count => nodes.Length;
        internal int Links => joins.Length;
        internal bool OnRack => yard != null;
        internal bool HasFire => relativePower > 0;
        internal float Tempo => yard != null && heat.wholeRoastTime > 0
            ? heat.wholeRoastTime / goal / 10 : expected / goal / 10;
        internal float Elapsed => elapsed;
        internal float Liquid { get; private set; }
        internal int Drops { get; private set; }
        internal int Hits;
        internal Vector3 Outlet { get; private set; }
        internal float Bulb { get; private set; }
        internal float Neck { get; private set; }
        private int spout = -1;
        private float age, portion;
        internal Roast(MeatHeat heat, MeatPole.Load item, Vector3 centre)
        {
            this.heat = heat; meat = item; this.centre = centre;
            if (heat.Fire is { Wild: true }) yard = heat.soft.Pole!.Scene.Make!;
        }

        // Surface samples are stored at angle zero. Undo the roll on the ray.
        internal bool NearSurface(Vector3 eye, Vector3 way, float radius)
        {
            foreach (ref readonly var q in nodes.AsSpan())
            {
                if (q.Area <= 0) continue;
                var d = q.Local - eye;
                float z = Vector3.Dot(d, way);
                if (z > 0 && (d - way * z).LengthSquared() < radius * radius) return true;
            }
            return false;
        }
        internal IEnumerable<int> Prepare()
        {
            var item = meat;
            var soft = heat.soft;
            int piece = soft.PieceOf(item.Grain);
            side = MeatSoft.Side * (float)heat.volume.H;
            gram = (float)(heat.volume.H * heat.volume.H * heat.volume.H * 1.06e6);
            var ids = new Dictionary<int, int>();
            var cells = soft.ThermalCells(piece).ToArray();
            nodes = new Node[cells.Length];
            if (heat.roast == null || heat.roast.Length <= cells[^1].Id)
                Array.Resize(ref heat.roast, cells[^1].Id + 512);
            live = new RoastCell[nodes.Length];
            for (int n = 0; n < nodes.Length; n++)
            {
                var (id, i, count, bone) = cells[n]; ids[id] = n;
                float fill = count / (float)(MeatSoft.Side * MeatSoft.Side * MeatSoft.Side);
                nodes[n] = new() { Cell = id, Grain = i, Count = count, Flesh = count * (1 - bone), Fill = Math.Max(.22f, fill) };
                total += nodes[n].Flesh;
                item.Mass += count * gram;
                var r = heat.roast[id];
                if (r.Peak < heat.Peak[i] || r.Peak == 0)
                    r = new() { T = heat.Temperature[i], Peak = heat.Peak[i], Skin = heat.Temperature[i], Cooked = heat.Cooked[i],
                        Brown = heat.Brown[i], Firm = heat.Firm[i], Water = heat.Water[i] };
                // Mark the whole patch together, including its still-cold vertices.
                heat.roast[id] = live[n] = r;
            }
            heat.roastAt = -1;
            yield return 0;
            int batch = 0;
            foreach (var (id, i, at, way, rest) in soft.ThermalSkin(piece))
            {
                if (++batch % 6144 == 0) yield return 0;
                ref var node = ref nodes[ids[id]];
                var p = at - centre;
                var radial = p with { X = 0 };
                // The inside of an intact rib cage is shielded from the coals.
                if (item.Body && Vector3.Dot(way, radial) < -.012f) continue;
                float outward = radial.LengthSquared();
                if (node.Area == 0 || outward > node.Local.Y * node.Local.Y + node.Local.Z * node.Local.Z)
                {
                    node.Local = p; node.Grain = i; node.Rest = rest;
                }
                node.Way += way; node.Area += .006f * .006f;
            }
            yield return 0;
            float area = 0;
            for (int n = 0; n < nodes.Length; n++)
            {
                ref var q = ref nodes[n];
                if (q.Area == 0) continue;
                q.Area = Math.Min(side * side * 2, q.Area * .88f);
                if (yard == null) q.Fuel = .72f + .35f * MeatPole.Fuel(q.Local.X);
                area += q.Area;
                var radial = q.Local with { X = 0 };
                if (item.Body)
                {
                    q.Way = Vector3.Normalize(q.Way + radial * 30 + Vector3.UnitY * .0001f);
                    // The row also irradiates sloping shoulders from either side.
                    q.Scatter = .10f + .09f * q.Way.X * q.Way.X;
                }
                else
                {
                    // On a tied joint the pole can be outside the meat. Use the
                    // exposed normal, not the vector from the shaft, for each face.
                    var facing = q.Way with { X = 0 };
                    if (facing.LengthSquared() < .0001f) facing = radial;
                    q.Way = facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.UnitY;
                }
                live[n].Surface = q.Rest;
            }
            float depth = item.Mass / 1.06e6f / Math.Max(.0001f, area);
            eased = Math.Clamp(depth * depth / (Thin * Thin), 1, Quickest);
            yield return 0;
            var pairs = new List<(int, int, float)>(nodes.Length * 3);
            foreach (var (a, b) in soft.ThermalJoins(piece))
            {
                if (++batch % 8192 == 0) yield return 0;
                int i = ids[a], j = ids[b];
                float contact = Math.Min(nodes[i].Fill, nodes[j].Fill);
                float bone = Math.Max(cells[i].Bone, cells[j].Bone);
                pairs.Add((i, j, contact * (1 - .5f * bone) * eased * Conductivity / (HeatPerVolume * side * side)));
            }
            yield return 0;
            joins = [.. pairs];
            flux = new float[nodes.Length];
            trial = (RoastCell[])live.Clone();
            forecastFlux = new float[nodes.Length];
            goal = item.Whole || item.Body && item.Mass > 3500 ? 420 : item.Ankles.Count > 0 ? 210 :
                Math.Clamp(22 + 6 * MathF.Sqrt(item.Mass), 32, 300);
            expected = goal * 2;
            if (yard != null) goal = 78;
            item.Card.Left = yard == null ? goal : -1;
            lastVersion = soft.Version;
        }

        // Sample the player's actual fire line once per thermal interval. The
        // shaft turns about X, so every surface sample keeps its place along it.
        private float SampleFire(MeatMake site)
        {
            float sum = 0, area = 0;
            foreach (ref var q in nodes.AsSpan())
            {
                if (q.Area <= 0) continue;
                q.Fuel = site.RoastPower(q.Local.X);
                sum += q.Area * q.Fuel;
                area += q.Area;
            }
            return sum / Math.Max(.0001f, area * ReferencePower);
        }

        // Predict a turning roast on a private copy, with the same heat step as play.
        internal void Forecast()
        {
            if (trial == null) return;
            float dt = Math.Min(goal < 120 && !meat.Whole ? 1.25f : 4, .65f * HeatPerVolume * side * side / (6 * Conductivity * eased));
            int parts = nodes.Length > 4200 ? 4 : nodes.Length > 1800 ? 2 : 1;
            for (int n = 0; n < (parts == 1 ? 3 : 1) && trial != null; n++)
            {
                HeatStep(trial, forecastFlux!, dt, turn * 2.399963f, false, forecastSlice, parts);
                if (++forecastSlice < parts) continue;
                forecastSlice = 0; turn++;
                preview += dt;
                if (turn % 4 != 0) continue;
                if (!MeatGauge.Read(Core(trial)).Ready && preview < 3600) continue;
                expected = Math.Max(dt, preview - dt * 1.5f);
                if (yard != null && heat.wholeRoastTime == 0) heat.wholeRoastTime = expected;
                trial = null;
                forecastFlux = null;
            }
        }

        // Thin outer film on a raised body, J/m². Use the projected solid angle
        // of the broad fire line, not the lowest point of a whole lattice cell.
        // Surface exposure follows the crank and fuel clock. Tempo compresses
        // diffusion through thick meat and must not amplify each pass of the skin.
        private static void ToastFilm(ref RoastCell r, float exposure, float seconds)
        {
            // First evaporate 60 g/m² of free moisture, then integrate the
            // energy absorbed by the exposed layer, including across remounts.
            const float evaporation = .060f * BoilHeat, browning = 500000;
            // The drying layer initially spends some incident energy warming
            // the hide. Absorption rises as it darkens. Integrate the difference
            // in cumulative dose so the result is independent of slice length.
            static float Toast(float energy)
            {
                float dose = Math.Max(0, energy - evaporation) / browning;
                float dark = Math.Min(1, dose / 2.2f);
                return dose * (.68f + .32f * dark * dark);
            }
            float before = Toast(r.FilmHeat);
            r.FilmHeat += MeatFire.Radiance * exposure * seconds;
            r.Brown = Math.Min(4, r.Brown + (Toast(r.FilmHeat) - before));
        }

        // One explicit conduction step. No heat crosses an open link.
        private void HeatStep(RoastCell[] state, float[] flow, float dt, float angle, bool actual, int slice, int count, int batch = 1)
        {
            // Read every link before changing temperatures. Surface work runs on later frames.
            if (slice == 0) Array.Clear(flow);
            int linkSlices = Math.Max(1, count / 4);
            int through = slice + batch;
            int endLink = joins.Length * Math.Min(linkSlices, through) / linkSlices;
            for (int j = joins.Length * slice / linkSlices; j < endLink; j++)
            {
                var (a, b, k) = joins[j];
                float diff = (state[b].T - state[a].T) * k * dt;
                flow[a] += diff; flow[b] -= diff;
            }
            if (count > 1)
            {
                through -= linkSlices;
                if (through <= 0) return;
                slice = Math.Max(0, slice - linkSlices);
                count -= linkSlices;
            }
            var (sin, cos) = MathF.SinCos(angle);
            float room = .5f * Vapour(heat.Room);
            const float inner = Conductivity / .003f;
            int endNode = nodes.Length * through / count;
            for (int n = nodes.Length * slice / count; n < endNode; n++)
            {
                ref readonly var q = ref nodes[n]; ref var r = ref state[n];
                float delta = flow[n];
                if (q.Area > 0)
                {
                    float y = q.Local.Y * cos - q.Local.Z * sin, face = q.Way.Y * cos - q.Way.Z * sin;
                    // A small piece sees a broad bed of embers from both sides.
                    float fuel = !actual && yard != null ? ReferencePower : q.Fuel;
                    float glow = (meat.Body ? Math.Clamp(.17f - .82f * face - 1.6f * y, 0, 1.2f)
                        : Math.Clamp(.18f - .87f * face - .16f * y, 0, 1.06f)) * fuel;
                    // Raised above three small bundles, the spit sees a smaller
                    // radiant source and some diffuse heat on the far side.
                    if (yard != null) glow = .78f * glow + .036f * fuel;
                    float hide = meat.Hair ? .48f * (1 - r.Worn * .55f) : 0;
                    Face f = new() { Glow = glow, Dry = r.Dry, Skin = r.Skin };
                    r.Skin = heat.FireSkin(ref f, dt, inner, r.T, r.T, hide, room, out float crust, out float mist);
                    if (actual) vapor += f.Steam * q.Area * 1000;
                    r.Dry = f.Dry;
                    float m = Math.Min(q.Area / (side * side * side), q.Fill * 2 / side);
                    delta += (r.Skin - r.T) * inner * m * dt / HeatPerVolume;
                    if (meat.Hair) r.Worn = Math.Min(1, r.Worn + glow * dt / (yard == null ? 34 : 260));
                    if (yard != null && meat.Body)
                    {
                        if (actual) ToastFilm(ref r, fuel * (q.Scatter + .75f * Math.Max(0, -face)), realSeconds / steps);
                    }
                    else if (crust > 115) r.Brown = Math.Min(4, r.Brown + Crust(1, f.Dry, dt, crust));
                    r.Water = Math.Max(.1f, r.Water - mist * m * dt / (q.Fill * WaterPerVolume));
                }
                float t = r.T + delta / q.Fill;
                if (t > 100 && r.Water > .15f)
                {
                    r.Water -= HeatPerVolume * (t - 100) / (WaterPerVolume * BoilHeat); t = 100;
                }
                r.T = t; r.Peak = Math.Max(t, r.Peak);
                var (c, s, quick) = Pigment(t, dt);
                float cooked = Math.Max(0, c - r.Cooked) * quick;
                r.Cooked += cooked;
                float more = Math.Max(0, s - r.Firm) * quick;
                r.Firm += more; r.Water = Math.Max(.1f, r.Water - .33f * more - .014f * cooked);
                if (actual)
                {
                    Liquid += .5f * (.33f * more + .014f * cooked) * WaterPerVolume / 1060 * gram * q.Flesh;
                    heat.roast![q.Cell] = r;
                }
            }
        }
        // Coldest quarter by weight, as on the grate. Bin centres are actual temperatures.
        private float Core(RoastCell[] state)
        {
            Span<float> mass = stackalloc float[161], sums = stackalloc float[161];
            mass.Clear(); sums.Clear();
            for (int n = 0; n < nodes.Length; n++)
            {
                float t = state[n].Peak;
                int bin = Math.Clamp((int)t, 0, 160);
                float size = total > 0 ? nodes[n].Flesh : nodes[n].Count;
                mass[bin] += size; sums[bin] += size * t;
            }
            float quarter = (total > 0 ? total : meat.Mass / gram) * .25f, left = quarter, sum = 0;
            for (int n = 0; n < mass.Length && left > .0001f; n++) if (mass[n] > 0)
            {
                float use = Math.Min(left, mass[n]); sum += use * sums[n] / mass[n]; left -= use;
            }
            return sum / Math.Max(.01f, quarter);
        }
        private void Read(float dt)
        {
            var card = meat.Card;
            int high = 0, low = 0, outside = 0, black = 0;
            bool small = !meat.Body && meat.Ankles.Count == 0 && meat.Mass < 180;
            Vector2 faces = default, toasted = default;
            float area = 0, crust = 0;
            // Judge turning against the coals, even when the handle was
            // parked sideways. Keep the two original sides for comparison.
            var (sin, cos) = MathF.SinCos(sampleAngle);
            int away = 0, toward = 0;
            card.Up = card.Down = 0;
            up = down = 0;
            for (int n = 0; n < nodes.Length; n++)
            {
                ref readonly var q = ref nodes[n];
                if (q.Area <= 0) continue;
                if (q.Way.Y > .4f) { up += live[n].Brown; high++; }
                if (q.Way.Y < -.4f) { down += live[n].Brown; low++; }
                float face = q.Way.Y * cos - q.Way.Z * sin;
                if (face > .4f) { card.Up += live[n].Brown; away++; }
                if (face < -.4f) { card.Down += live[n].Brown; toward++; }
                if (small)
                {
                    var dir = new Vector2(q.Way.Y, q.Way.Z);
                    float weight = q.Area * live[n].Brown;
                    faces += dir * q.Area; area += q.Area;
                    toasted += dir * weight; crust += weight;
                }
                card.Darkest = Math.Max(card.Darkest, live[n].Brown);
                outside++; if (live[n].Brown > MeatGauge.Charred) black++;
            }
            // Subtract the shape's own bias, including any oblique cut ends.
            if (area > 0)
            {
                float mean = crust / area;
                HotSide = (toasted - faces * mean) / (crust + .012f * area);
                // Late additions still need to brown after the first ones are done.
                TurnWeight = 1 / (1 + 16 * mean * mean);
            }
            up /= Math.Max(1, high); down /= Math.Max(1, low);
            card.Up /= Math.Max(1, away); card.Down /= Math.Max(1, toward);
            card.Black = black / (float)Math.Max(1, outside);
            card.Core = Core(live); card.Seconds = elapsed;
            float rate = (card.Core - lastCore) / dt;
            coreRate += (rate - coreRate) * Math.Min(1, dt / 8);
            lastCore = card.Core; card.Rate = coreRate;
            float left = (expected - physical) * realSeconds / Math.Max(.001f, heatSeconds * relativePower);
            Sizzle = Math.Min(.24f, vapor / Math.Max(.01f, heatSeconds));
            float measured = (MeatGauge.Ready - card.Core) / Math.Max(.001f, coreRate);
            if (card.Core > 43 || left < 1) left = float.Lerp(Math.Max(0, left), measured, Ease(43, 51, card.Core));
            // While calibrating or with a fading fire, report elapsed time
            // instead of a countdown that may grow by minutes each second.
            bool uncertain = yard != null && (trial != null || relativePower < .38f ||
                left > 175 || left < 1 && card.Core < MeatGauge.Ready - 1);
            card.Left = card.Reading.Ready || uncertain ? -1 : Math.Max(1, left);
        }
        const int Frames = 20;
        private int Parts(float speed) => Math.Max(1, (int)MathF.Ceiling(Frames / 60f * speed * Tempo / 3));

        // Never cross a change of angle or a card update. Consecutive slices
        // are contiguous runs of the same arrays, so they can be done together.
        internal int Batch(float speed)
        {
            if (trial != null && tick == 0) return 1;
            int count = tick == 0 ? Parts(speed) : steps;
            int per = Math.Max(1, Frames / count);
            int left = Math.Min(Frames - tick, per - tick % per);
            return trial == null ? left : Math.Min(2, left);
        }
        internal void Step(float speed, float angle, int ticks)
        {
            Forecast();
            if (lastVersion != heat.soft.Version)
            {
                lastVersion = heat.soft.Version;
                meat.Card.Piece = heat.soft.PieceOf(meat.Grain);
                // Rebuilding a cut lattice can renumber cells even on the other bank.
                for (int n = 0; n < nodes.Length; n++) nodes[n].Cell = heat.soft.CellOf(nodes[n].Grain);
            }
            if (meat.Ticks < MeatPole.FixFrames || speed <= 0) return;

            if (yard != null)
            {
                if (yard.Hottest == null) relativePower = 0;
                else if (tick == 0 || relativePower == 0) relativePower = SampleFire(yard);
                if (relativePower <= .01f)
                {
                    relativePower = 0;
                    Sizzle = meat.Card.Rate = coreRate = 0;
                    meat.Card.Left = -1;
                    return;
                }
            }

            if (tick == 0)
            {
                realSeconds = Frames / 60f;
                heatSeconds = realSeconds * speed * Tempo;
                steps = Parts(speed);
                interval = heatSeconds / steps; slices = Math.Max(1, Frames / steps);
                sampleAngle = angle; vapor = 0;
            }
            // Forecasting is already sliced. Its second slice follows the
            // choice of this interval's tempo, exactly as at normal speed.
            if (ticks > 1 && trial != null) Forecast();
            if (steps > Frames)
            {
                for (int k = tick; k < steps; k += Frames) HeatStep(live, flux, interval, angle, true, 0, 1);
            }
            else if (tick < steps * slices)
            {
                if (tick % slices == 0) sampleAngle = angle;
                HeatStep(live, flux, interval, sampleAngle, true, tick % slices, slices, ticks);
            }
            tick += ticks;
            if (tick < Frames) return;
            tick = 0; physical += heatSeconds * relativePower; elapsed += realSeconds;
            Read(realSeconds); heat.Version++;
        }
        // A pendant stays on its own surface point as the load rolls.
        // Count it only when it separates, then let gravity carry it to the coals.
        internal void Drip(MeatScene scene, float angle, bool show, int ticks)
        {
            if (meat.Ticks < MeatPole.FixFrames || elapsed < 2) return;
            float size = Math.Clamp(MathF.Sqrt(meat.Mass / 900), .18f, 1.6f);
            if (spout < 0)
            {
                if (nextJuice > elapsed || Liquid < .003f) return;
                // Sample towards the bottom at the middle of the necking interval.
                var spin = Matrix4x4.CreateRotationX(angle + (scene.Soft.Pole!.Auto ? .16f : 0));
                float best = float.NegativeInfinity;
                int start = drip;
                drip = (drip + 191) % nodes.Length;
                for (int i = 0; i < Math.Min(256, nodes.Length); i++)
                {
                    int index = nodes.Length <= 256 ? (start + i) % nodes.Length : (start + i * 7919) % nodes.Length;
                    ref readonly var q = ref nodes[index];
                    if (q.Area == 0 || live[index].Peak < 31) continue;
                    float down = -Vector3.TransformNormal(q.Way, spin).Y;
                    if (down < .28f) continue;
                    float score = -Vector3.TransformNormal(q.Local, spin).Y + .012f * down;
                    if (score > best) (best, spout) = (score, index);
                }
                if (spout < 0) return;
                portion = Math.Min(.006f + .035f * size, Liquid);
                age = 0;
            }
            age += MeatSoft.StepTime * ticks;
            float t = Math.Min(1, age / (.36f + .089f * size));
            float pull = Ease(.52f, 1, t);
            Bulb = MeatJuice.PoleRadius(portion) * (.24f + .76f * Ease(0, .72f, t));
            Neck = .5f + 1.55f * Ease(0, .67f, t) + 4.1f * pull * pull;
            var p = Vector3.TransformNormal(nodes[spout].Local, Matrix4x4.CreateRotationX(angle));
            Outlet = centre + p - Vector3.UnitY * (meat.Hair ? .005f : .0006f);
            if (t < 1) return;
            var speed = Vector3.Cross(Vector3.UnitX * scene.Soft.Pole!.SpinRate, p);
            if (!scene.Juice.FromPole(Outlet - Vector3.UnitY * ((Neck - 1) * Bulb), nodes[spout].Grain, portion, speed)) return;
            if (show && live[spout].Dry > .3f) scene.Smoke.Wisp(Outlet, .14f * size, .11f);
            Liquid -= portion;
            nextJuice = elapsed + (.35f + .33f * MathF.Abs(MathF.Sin(spout * 1.7f))) / (.78f + size);
            Drops++; Bulb = 0; Neck = 0; spout = -1;
        }
    }
}
