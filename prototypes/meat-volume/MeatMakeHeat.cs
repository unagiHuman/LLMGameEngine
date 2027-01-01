using System.Numerics;

namespace MeatVolumePrototype;

// Distances in metres, part heat and soot in [0,1]. Geometry changes only on a committed
// edit. Heat paths remain in force while a possible move is being previewed.
internal sealed partial class MeatMake
{
    internal float Core { get; set; } = 20;
    internal float Spread { get; set; }
    internal float Water { get; set; } = 1;
    internal float Brown { get; set; }
    internal float BrownTop { get; set; }
    internal float BrownBottom { get; set; }
    internal float SmokeLevel { get; private set; }
    internal float HeatLevel { get; private set; }
    internal float Enclosed { get; private set; }
    internal float Wet { get; private set; }
    internal bool Heating => Meat != null && HeatLevel > .035f && !MovingFood;
    internal float Elapsed { get; private set; }
    internal float Remaining { get; private set; } = -1;
    private float lastTime, lastCore, rise;

    private void ResetEstimate()
    {
        lastTime = Elapsed;
        lastCore = Core;
        rise = 0;
        Remaining = -1;
    }

    // Use normal-speed game seconds, including both ticks of fast-forward.
    // The coldest quarter can lag well behind the seared surface of a head.
    private void TimeCooking(float seconds)
    {
        if (!Heating) { ResetEstimate(); return; }
        Elapsed += seconds;
        if (MeatGauge.Read(Core).Ready) { Remaining = 0; return; }
        float interval = Elapsed - lastTime;
        if (interval < 1) return;
        float rate = (Core - lastCore) / interval;
        rise = rise <= 0 ? rate : float.Lerp(rise, rate, .35f);
        lastTime = Elapsed;
        lastCore = Core;
        Remaining = rate > .005f && rise > .025f && Core > 21 ? (MeatGauge.Ready - Core) / rise : -1;
    }

    private readonly List<MakePart> fuel = [], rock = [], walls = [];
    private readonly List<(MakePart Rock, MakePart Coal, float Factor)> fires = [];
    private readonly List<(MakePart Part, float Near, float Cover)> air = [];
    private int thermalRevision = -1, thermalAnchor = -1;
    private float shelter;
    private static float UnitHeat(float t) => Math.Clamp(t, 0, 1);

    private float Passage(Vector3 from, Vector3 ray, MakePart? ignore = null, bool airGap = false)
    {
        float through = 1;
        foreach (var p in walls)
        {
            // Use the picking solid, including a slanted stone. The ray ends at parameter 1.
            if (p == ignore || Intersect(from + ray * .001f, ray, p) >= .998f) continue;
            if (p.Kind == MakeKind.Branch) through *= airGap ? .8f : .48f;
            else if (p.Kind == MakeKind.Leaf && !airGap) through *= .15f;
            else return 0;
        }
        // The ground itself forms the walls of excavations, even where no part was placed.
        for (int i = 1; i < 8; i++)
        {
            var point = from + ray * (i / 8f);
            if (point.Y < Floor(point.X, point.Z) - .001f) return 0;
        }
        return through;
    }

    // Sample escape routes around the flame and around the food, including a separate
    // upper fan. A high roof with no walls catches much less hot air than a small opening.
    private float Shelter(Vector3 at)
    {
        float gap = 0;
        for (int i = 0; i < 16; i++)
        {
            var (s, c) = MathF.SinCos((i + .5f) * MathF.PI / 8);
            gap += Passage(at, new(.20f * c, .009f, .20f * s), airGap: true);
            gap += Passage(at, new(.12f * c, .18f, .12f * s), airGap: true);
            gap += Passage(at, new(.042f * c, .20f, .042f * s), airGap: true);
        }
        return 1 - gap / 48;
    }

    private static float NearSource(MakePart source, Vector3 at, float radius)
    {
        var d = Vector3.Max(Vector3.Abs(source.Local(source.At - at)) - source.Half, default);
        return 1 / (1 + d.LengthSquared() / (radius * radius));
    }

    private void ArrangeHeat()
    {
        thermalRevision = Revision;
        if (thermalAnchor != Grain)
        {
            thermalAnchor = Grain;
            Elapsed = 0;
            Core = 20; Spread = Brown = BrownTop = BrownBottom = 0; Water = 1;
        }
        ResetEstimate();
        rock.Clear(); walls.Clear(); fuel.Clear(); fires.Clear(); air.Clear();
        foreach (var p in Parts)
        {
            if (p.Kind == MakeKind.Coal) { if (p.Placed && !p.InFire) fuel.Add(p); continue; }
            if (p.Kind is MakeKind.Stone or MakeKind.Slab) rock.Add(p);
            if (p.Placed && (!Wild || p.Id != PeekId) && !p.InFire && !p.OnPlate && p.Kind != MakeKind.Food) walls.Add(p);
        }
        if (!Wild) foreach (var stone in rock)
        {
            if (!stone.Placed || stone.InFire) continue;
            foreach (var coal in fuel)
            {
                float range = NearSource(stone, coal.At, .11f);
                float up = coal.At.Y < stone.At.Y - .01f ? 1 : .46f;
                float path = Passage(coal.At, stone.At - coal.At, stone);
                fires.Add((stone, coal, range * up * path));
            }
        }

        HeatLevel = Wet = Enclosed = SmokeLevel = shelter = 0;
        if (Wild) ArrangeThermals();
        if (Meat is not { } food)
        {
            // Lighting a fire inside an empty chamber can already make its seams smoke.
            foreach (var coal in fuel) air.Add((coal, 1, Shelter(coal.At)));
            return;
        }
        shelter = Shelter(food.At);
        Wet = food.Wrap ? 1 : 0;
        foreach (var wall in walls)
        {
            if (wall.Kind is not (MakeKind.Leaf or MakeKind.Soil)) continue;
            bool overhead = wall.At.Y > food.At.Y;
            if (!Overlaps(wall,food)) continue;
            float gap = Math.Abs(wall.At.Y-food.At.Y)-wall.Half.Y-food.Half.Y;
            float touch = UnitHeat(1 - gap / .02f);
            float damp = wall.Kind == MakeKind.Leaf ? overhead ? .88f : .48f : overhead ? 1 : .25f;
            Wet = Math.Max(Wet, damp * touch);
        }
        foreach (var coal in fuel)
            air.Add((coal, NearSource(coal, food.At, .18f), Shelter(coal.At)));
        foreach (var p in rock)
            if (p.Placed && !p.InFire) air.Add((p, NearSource(p, food.At, .085f) * .88f, shelter));
    }

    internal void AdvanceHeat(float seconds)
    {
        Scene.Heat.Workshop = this;
        if (thermalRevision != Revision || thermalAnchor != Grain) ArrangeHeat();
        if (Wild) AdvanceThermals(seconds);
        else LegacyHeat(seconds);
        UpdateLevels(seconds);
    }

    private void LegacyHeat(float seconds)
    {
        foreach (var coal in fuel) coal.Heat = Math.Max(0, coal.Heat - seconds / 240);
        foreach (var p in rock)
        {
            float input = p.InFire ? 1 : 0;
            if (!p.InFire)
                foreach (var link in fires)
                    if (link.Rock == p) input += link.Factor * link.Coal.Heat;
            input = UnitHeat(input);
            p.Soot = UnitHeat(p.Soot + seconds * input / 18);
            // Rapid heating in the fire, much slower cooling when carried away.
            float rate = input > p.Heat ? p.InFire ? .42f : .33f : .005f;
            p.Heat += (input - p.Heat) * UnitHeat(seconds * rate);
        }
    }

    private void UpdateLevels(float seconds)
    {
        float total = 0, around = 0, strong = 0, embers = 0;
        foreach (var source in air)
        {
            float power = source.Near * source.Part.Output;
            total += power;
            around += power * source.Cover;
            strong = Math.Max(strong, power);
            if (source.Part.Kind == MakeKind.Coal) embers += power;
        }
        float covered = total > .001f ? around / total : shelter;
        Enclosed = Meat == null ? covered : .65f * shelter + .35f * covered;
        HeatLevel = Wild && Meat != null ? Delivered() : UnitHeat(strong + .24f * (total - strong));
        // A raised lid vents the hot air, without cooling the supporting
        // stones or interrupting the charcoal's direct radiant heat.
        if (Peeking)
        {
            HeatLevel *= 1 - .19f * Enclosed;
            Enclosed *= .56f;
        }
        SmokeLevel = UnitHeat(embers + .15f * strong) * (.05f + .95f * Enclosed);
        if (Wild && Meat != null) TimeCooking(seconds);
    }

    // The expensive visibility work happens just once per exposed face per layout.
    internal readonly record struct HeatPath(MakePart Source, float Strength, MakePart? Reflector = null)
    {
        internal float Power => Strength * Source.Output * (Reflector == null ? 1 : Reflectivity(Reflector));
    }
    internal void Paths(Vector3 point, Vector3 normal, List<HeatPath> paths, out float damp)
    {
        damp = Wet;
        foreach (var p in walls)
        {
            if (p.Kind == MakeKind.Branch) continue;
            var local = p.Local(point - p.At);
            var half = p.Half;
            float slope = p.Tilt * (half.Y - .016f);
            if (p.Tilt != 0)
            {
                half.Y = .016f;
                local.Y -= slope * Math.Clamp(Long(p, local) / Long(p, half), -1, 1);
            }
            var delta = p.World(Vector3.Clamp(local, -half, half) - local);
            float distance = delta.Length();
            float facing = distance < .0001f ? Vector3.Dot(p.At - point, normal) >= 0 ? 1 : 0 :
                UnitHeat(Vector3.Dot(delta, normal) / distance);
            if (p.Kind is MakeKind.Leaf or MakeKind.Soil)
            {
                damp = Math.Max(damp, facing * UnitHeat(1 - distance / .008f));
                continue;
            }
            if (distance > .10f || facing <= 0) continue;
            if (Wild && distance > .005f && Passage(point,delta,p) <= 0) continue;
            float near = .14f / (1 + distance * distance * 1800);
            float contact = .86f * UnitHeat(1 - distance / .005f);
            paths.Add(new(p, (contact + near) * facing));
        }
        foreach (var coal in fuel)
        {
            var ray = coal.At - point;
            float facing = normal == default ? 1 : UnitHeat(.25f + .75f * Vector3.Dot(ray, normal) / Math.Max(.001f, ray.Length()));
            float factor = facing * NearSource(coal, point, .115f) * Passage(point, ray);
            if (factor > 0) paths.Add(new(coal, factor));
        }
        if (Wild) Reflections(point,normal,paths);
    }
}

public sealed partial class MeatHeat
{
    // A solver pass spans several ticks. Keep its links stable, even if the player's hand
    // commits an edit between measuring the faces and solving for their temperatures.
    internal MeatMake? Workshop;
    private MeatMake? layout;
    private int makePiece = -1, makeRevision = -1;
    private float makeWet, makeEnclosed, makeHeat, makeSmoke, makePace = 1;
    private const float InMake = -3;
    private Paged<float>? smoked;
    internal float SmokedAt(int grain) => smoked is null ? 0 : smoked[grain];
    private readonly List<MeatMake.HeatPath> heatPaths = [];
    private (int Start, int End, float Damp, float Up)[] connections = [];
    private (int Cell, float Gas, float Contact, float Temperature)[] climate = [];
    private readonly List<int> makeSamples = [];
    private readonly List<float> makePeaks = [];

    private bool ChooseMake()
    {
        int nextPiece = Workshop is { Wild:true, MovingFood:true } ? -1 : Workshop?.Piece ?? -1;
        bool changed = nextPiece != makePiece || nextPiece >= 0 &&
            (layout != Workshop || makeRevision != Workshop!.Revision);
        layout = Workshop;
        makePiece = nextPiece;
        if (layout != null && makePiece >= 0)
        {
            makeRevision = layout.Revision;
            makeWet = layout.Wet;
            makeEnclosed = layout.Enclosed;
            makeHeat = layout.HeatLevel;
            makeSmoke = layout.SmokeLevel;
            smoked ??= new(Temperature.Length);
            if (makeWet >= .6f) steamed ??= new(Temperature.Length);
        }
        return changed;
    }

    private void IndexMake()
    {
        heatPaths.Clear();
        makeSamples.Clear();
        if (makePiece < 0 || layout == null || !byPiece.TryGetValue(makePiece, out var exposedFaces)) return;
        if (connections.Length < faces.Length) connections = new (int, int, float, float)[faces.Length];
        if (layout.Wild && climate.Length < faces.Length) climate = new (int,float,float,float)[faces.Length];
        foreach (int n in exposedFaces)
        {
            ref var f = ref faces[n];
            int first = heatPaths.Count;
            float damp = 0, up = 0;
            if (layout.Wild) climate[n].Cell = -1;
            if (soft.FaceAt(f.Grain, f.Axis, f.Way * f.Depth) is { } at)
            {
                layout.Paths(at.Point, at.Way, heatPaths, out damp);
                if (layout.Wild) climate[n].Cell = layout.SurfaceCell(at.Point,at.Way);
                up = at.Way.Y;
            }
            connections[n] = (first, heatPaths.Count, damp, up);
        }
        foreach (int i in active)
            if (i % 5 == 0 && soft.PieceOf(i) == makePiece && !volume.IsBone(i) && volume.Kind?[i] != MeatFlank.Gap)
                makeSamples.Add(i);
        if (makeSamples.Count == 0) makeSamples.Add(layout.Grain);
    }

    private void MeasureMake(int n, ref Face f)
    {
        var path = connections[n];
        float radiant = 0, stone = 0, weight = 0, temp = 0;
        for (int k = path.Start; k < path.End; k++)
        {
            var link = heatPaths[k];
            float power = link.Power;
            if (link.Source.Kind == MakeKind.Coal) radiant += power;
            else
            {
                stone = Math.Max(stone, power);
                if (link.Strength > weight)
                {
                    weight = link.Strength;
                    temp = 20 + 260 * link.Source.Heat;
                }
            }
        }
        if (layout is { Wild: true })
        {
            ref var local = ref climate[n];
            local.Gas = layout.HotAir(local.Cell);
            local.Contact = weight;
            local.Temperature = temp;
        }
        f.Glow = InMake;
        f.Press = stone;
        f.Gap = Math.Min(1.45f, radiant);
        f.Height = path.Damp;
    }

    // On a grate the drips hit the glowing coals under the meat. Only
    // account this as contact for sound, vapour and juice, never as stone
    // conduction in the next thermal substep.
    private float VentContact(int n, in Face f)
    {
        if (f.Glow != InMake) return f.Press;
        float down = Math.Max(0, -connections[n].Up);
        return (1 - f.Height) * Math.Max(f.Press, f.Gap * down);
    }

    // The same boundary condition for every layout. The contact term is largest on
    // a pressed-down face; a wet leaf converts absorbed heat into condensing vapour.
    private float MakeSkin(int n, ref Face f, float dt, float inner, float h, float t, out float crust)
    {
        int i = f.Grain;
        float wet = f.Height, dry = 1 - wet, bare = Worn == null ? 1 : 1 - .8f * Worn[i];
        bool wild = layout is { Wild: true };
        var local = wild ? climate[n] : default;
        float heat = wild ? Math.Min(1, local.Gas + .36f * f.Press + .25f * f.Gap
            + makeHeat * (.23f * makeEnclosed + .86f * wet)) : makeHeat;
        float contact = 174 * (wild ? local.Contact : f.Press) * dry * bare;
        float air = AirContact + ((wild ? 12 + 30 * dry : 12) + 9 * makeEnclosed + 49 * wet) * heat * bare;
        float gas = Room + heat * (79 + dry * (wild ? 117 : 5 + 12 * makeEnclosed));
        // Restricting the draft favours heating by air over direct radiation.
        float light = f.Gap * (1 - .45f * makeEnclosed);
        float drive = contact * (wild ? local.Temperature : 218) + 21600 * light * dry * bare + air * gas;
        float skin = (drive + t * inner) / (contact + air + inner);
        // Drafts cool the upward face of an open grill. A shelter trades
        // this directional heat for a more even, golden crust on all faces.
        float direct = Math.Min(1, 2.08f * light + 1.52f * f.Press);
        float draft = 1 - makeEnclosed;
        float incident = Math.Min(1, .18f * heat + direct * draft * draft
            + .62f * makeEnclosed * heat);
        float evaporating = Math.Max(0, Math.Min(1, (skin - 30) / 70));
        float mist = evaporating * heat * (.00006f + .00145f * dry * (1 - .5f * makeEnclosed));
        if (Evaporates)
        {
            f.Steam += mist * dt;
            Water[i] = Math.Max(.1f, Water[i] - mist * dt * f.Share / (h * WaterPerVolume * filled[i]));
        }
        float film = dry * incident;
        f.Dry = Math.Clamp(f.Dry + dt * (film / 48 - wet * heat / 45), 0, 1);
        // The thin exposed fibres lose their redness before the whole
        // 2–3 mm grain turns. Use the same pigment range as the interior.
        // A pale upper face earns no sear, and cannot advance the core.
        if (dry > 0 && bare > .5f)
        {
            float outer = skin + Math.Max(0, gas - skin) * (.235f + .08f * makeEnclosed) * heat;
            Cooked[i] = Math.Max(Cooked[i], dry * f.Dry * Ease(52, 74, outer));
        }
        // The unresolved outer crust is hotter than the nearest grain. Surface
        // temperatures are capped as in FireSkin, and remain below searing when wet.
        crust = wet >= .6f || bare < .5f ? 0 : 110 + 61 * film * bare;
        if (crust > 115) f.Smoke += dt * f.Dry * incident * MathF.Pow(2, (crust - 160) / 11);
        if (smoked != null && makeSmoke > 0 && dry > 0)
            smoked[i] = Math.Min(.42f, smoked[i] + f.Part * dt * dry * makeSmoke * .0018f);
        return skin;
    }

    private void ReadMake()
    {
        if (layout == null || layout.Revision != makeRevision || makeSamples.Count == 0) return;
        makePeaks.Clear();
        float water = 0, surface = 0, area = 0, top = 0, bottom = 0, topArea = 0, bottomArea = 0;
        foreach (int i in makeSamples)
        {
            makePeaks.Add(PeakAt(i));
            water += Water[i];
        }
        foreach (int n in byPiece[makePiece])
        {
            ref var f = ref faces[n];
            surface += Brown[f.Grain] * f.Share;
            area += f.Share;
            float up = connections[n].Up;
            if (up > .6f) { top += Brown[f.Grain] * f.Share; topArea += f.Share; }
            if (up < -.6f) { bottom += Brown[f.Grain] * f.Share; bottomArea += f.Share; }
        }
        layout.Core = MeatSteamHeat.Core(makePeaks);
        layout.Water = water / makeSamples.Count;
        layout.Brown = surface / Math.Max(.001f, area);
        layout.BrownTop = top / Math.Max(.001f, topArea);
        layout.BrownBottom = bottom / Math.Max(.001f, bottomArea);
        int count = Math.Max(1, makePeaks.Count / 4);
        float above = 0;
        for (int n = 1; n <= count; n++) above += makePeaks[^n];
        layout.Spread = above / count - layout.Core;
        if (makeWet >= .6f && makeHeat > .1f && steamed != null)
            foreach (int i in active)
                if (soft.PieceOf(i) == makePiece && Temperature[i] > 34)
                    steamed[i] = Math.Max(steamed[i], (byte)(1 + 254 * makeWet));
    }
}
