using System.Numerics;
using System.Runtime.InteropServices;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    /// <summary>What was made by hand in craft.ts becomes ordinary parts of this yard: six stones round burning wood,
    /// and over it the forked posts with their pole, or the tripod. craft.ts lays everything at the same places.</summary>
    internal void TakeCampfire(bool pole, bool tripod, bool hearth = false, bool wall = false, bool pit = false, bool loose = false)
    {
        Scene.CookOn(true);
        Remember();
        const float ring = .15f;
        int stone = 0;
        handFree = loose;
        if (loose && Hottest == null && Campfire >= 0 && OnBed(Parts[Campfire])) Parts[Campfire].Heat = 1; // more wood on it
        bool fire = Hottest == null;
        if (fire) foreach (var p in Parts)
        {
            if (p.Placed || p.Kind == Stone && stone == 6 || p.Kind is not (Stone or Coal)) continue;
            bool wood = p.Kind == Coal;
            if (wood && (!p.Twigs || Hottest != null)) continue;
            var (sin, cos) = MathF.SinCos(MathF.Tau * (stone + .5f) / 6);
            p.At = Center + (wood ? default : new Vector3(cos, 0, sin) * (stone == 4 ? MathF.Min(ring, TripodBack - .019f - p.Half.Z) : ring)); // clear of the leg behind
            p.Order = Revision + 1;
            p.Placed = true;
            if (wood) { p.Heat = 1; Campfire = p.Id; } else stone++;
        }
        if ((pole || tripod) && !RackBuilt && Meat == null)
        {
            var branches = Parts.Where(p => p.Kind == Branch && !p.Lashed).Take(3).ToArray();
            if (branches.Length == 3 && pole) MakeFrame(branches);
            else if (branches.Length == 3)
            {
                handTripod = true;
                for (int i = 0; i < 3; i++)
                {
                    var p = branches[i];
                    p.Orient(i == 2 ? 0 : 90);
                    p.At = Center + new Vector3(i == 2 ? 0 : i == 0 ? -TripodSide : TripodSide, p.Half.Y, i == 2 ? -TripodBack : 0);
                    p.Order = Revision + 2 + i;
                    p.Placed = true;
                }
            }
        }
        if (Meat == null && !RackBuilt && !TripodPlan)
        {
            if (hearth) Roof(Campfire, wall);
            if (pit) OpenPit();
        }
        Changed();
    }

    // ---- A flat stone across the ring, and a second one on edge behind it ----
    private int griddle = -1;
    private void Roof(int fire, bool wall)
    {
        var slabs = Parts.FindAll(p => p.Kind == Slab);
        for (int i = 0; i < (wall ? 2 : 1); i++)
        {
            var p = slabs[i];
            if (p.Placed) continue;
            p.OnEdge(false);
            p.Orient(0);
            p.Half = new(.16f, .016f, .09f);
            p.Angle = 0;
            if (i == 1) p.OnEdge(true);
            p.At = Center + new Vector3(0, .12f, i == 1 ? -.222f : 0);
            p.Order = Revision + 2 + i;
            p.Placed = true;
            if (i == 0) griddle = p.Id;
        }
    }

    // ---- A pit beside the fire, its embers, and a cut that steams in leaves under the earth ----
    internal int PitCoal { get; private set; } = -1;
    private Vector3 PitAt => Center - new Vector3(.245f, 0, 0);
    private bool buried; // put there just now, so the page goes on with the leaves

    private void OpenPit()
    {
        DigAt(depth, PitAt - Center);
        UpdateSoil();
        SoilRevision++;
        foreach (var p in Parts) // the two stones on this side go to the rim
            if (p.Kind == Stone && p.Placed && p.At.X < Center.X - .05f && MathF.Abs(p.At.Z - Center.Z) < .12f)
                p.At = PitAt + new Vector3(0, .04f, MathF.Sign(p.At.Z - Center.Z) * .195f);
        if (Parts.Find(p => p.Kind == Coal && p.Twigs && !p.Placed) is not { } coal) return;
        PitCoal = coal.Id;
        coal.Heat = 1;
        coal.At = PitAt;
        coal.Order = Revision + 2;
        coal.Placed = true;
    }

    private bool PitMade => PitCoal >= 0 && OnBed(Parts[PitCoal]);
    private bool HearthMade => griddle >= 0 && OnBed(Parts[griddle]) && !Parts[griddle].Upright;

    /// <summary>What a cut on the rock can go to without choosing a place first.</summary>
    internal bool HandFree => handFree;
    internal string? HandPlace => handFree ? Meat == null ? "組んだ台に掛ける" : null : RackBuilt || TripodPlan ? null : PitMade ? "穴で蒸し焼き" : HearthMade ? "平たい石で焼く" : null;
    private MakePart? HandSeat(int grain)
    {
        var half = SizeFor(grain);
        if (half.X <= 0) return null;
        var food = Parts[^1].Copy();
        food.Half = half;
        food.Angle = 0;
        if (handFree)
        {
            food.At = Center + new Vector3(.30f, half.Y, .50f); // in front, where the hand takes it up
            food.Placed = true;
            return food;
        }
        if (PitMade && !FitsLeaf(food)) return null;
        return Seat(food, PitMade ? PitAt : Parts[griddle].At, true);
    }
    internal bool FitsHand(int grain) => HandSeat(grain) != null;
    internal bool PutByHand(int grain)
    {
        bool pit = PitMade && !handFree;
        if (pit)
        {
            // The leaf and the earth of the cut before it lie ready again, and embers are raked over from the fire.
            foreach (var p in Parts) if (p.Placed && p.Kind is Leaf or MakeKind.Soil) p.HomeAgain();
            UpdateSoil();
            if (Hottest is { } hot) Parts[PitCoal].Heat = MathF.Max(Parts[PitCoal].Heat, hot.Heat);
        }
        if (HandSeat(grain) is not { } seat) return false;
        if (handFree) hook = seat.At;
        if (!Put(grain, seat)) { hook = null; return false; }
        buried = pit || handFree;
        return true;
    }

    private void Bury()
    {
        if (Meat is not { } food || !PitMade) return;
        Scene.CookOn(true);
        Remember();
        foreach (var p in Parts) if (p.Placed && p.Kind is Leaf or MakeKind.Soil) p.HomeAgain();
        UpdateSoil();
        var leaf = Parts.Find(p => p.Kind == Leaf)!;
        WrapSeat(leaf, food);
        leaf.Placed = true;
        leaf.Order = Revision + 2;
        if (Seat(Soil, food.At, true) is { } earth)
        {
            earth.Order = Revision + 3;
            Parts[earth.Id] = earth;
        }
        Changed();
    }

    private void Unearth()
    {
        if (Meat == null) return;
        Scene.CookOn(true);
        Remember();
        if (Soil.Placed) { Soil.HomeAgain(); UpdateSoil(); }
        Changed();
        if (Parts.Find(p => p.Kind == Leaf && p.Wrap) is not { } leaf) return;
        // The opened leaf lies as a dish in the pit, under the cut, and does not reach over the rim.
        OpenLeaf(leaf.Id, null, 0, null);
        leaf = Parts[leaf.Id];
        leaf.Half = new(MathF.Min(Meat.Half.X + .020f, .080f), .002f, MathF.Min(Meat.Half.Z + .016f, .075f));
        leaf.At = Meat.At;
        Changed();
    }

    // ---- A stand of sticks and vines that the page keeps, see craft-free.ts. The page says where the cut is. ----
    private bool handFree;
    private Vector3? hook;
    private int settling;

    /// <summary>The middle of the cut in millimetres from the fire. Heat is measured anew only once it hangs still.</summary>
    internal void HangAt(Vector3 at)
    {
        if (!handFree || Meat is not { } food) return;
        at = Center + at * .001f;
        if (Vector3.DistanceSquared(at, food.At) < 1e-6f) return;
        Scene.CookOn(true);
        hook = food.At = at;
        lastBase = at with { Y = food.Bottom };
        Scene.Soft.LayOnBed(Grain, lastBase.Value, 0, Wild);
        settling = 12;
    }
    private void Hang()
    {
        if (Meat == null) { hook = null; settling = 0; }
        else if (handFree && hook == null) hook = Meat.At;
        if (settling > 0 && --settling == 0) Changed();
    }

    internal void ByHand(bool bury, bool unearth) { if (bury) Bury(); else if (unearth) Unearth(); }

    [DllImport("__Internal", EntryPoint = "web_craft")]
    private static extern void Tell(int state, float x, float y, float z, float bottom);
    private int told;
    /// <summary>Tells craft.ts when there is something in the pit: 1 a bare cut (+4 when it has just been laid there), 2 a buried one.</summary>
    internal void TellPit()
    {
        Hang();
        int state = handFree ? Meat == null ? 0 : buried ? 9 : 8 : Meat is not { } food || !PitMade || !Overlaps(food, Parts[PitCoal]) ? 0 :
            food.Wrap && Soil.Placed ? 2 : buried ? 5 : 1;
        buried = false;
        if (state == told) return;
        told = state == 5 ? 1 : state == 9 ? 8 : state;
        var half = Meat?.Half ?? default;
        Tell(state, half.X, half.Y, half.Z, state >= 8 ? Scene.Soft.KilosOf(Piece) : (Meat?.Bottom ?? 0) - Center.Y);
        if (state != 9) return;
        // The vines go about the meat itself, not about a box with the legs and antlers in it.
        var (left, right, along) = Scene.Soft.Girths(Piece, Meat!.At);
        Tell(10, left.X, left.Y, left.Z, left.W);
        Tell(11, right.X, right.Y, right.Z, right.W);
        Tell(12, along.X, along.Y, along.Z, along.W);
    }
}

public sealed partial class MeatSoft
{
    /// <summary>Low, high, back and front of the meat at two places along x; then those places, and x and z of the middle of its weight.</summary>
    internal (Vector4, Vector4, Vector4) Girths(int piece, Vector3 from)
    {
        var sum = Vector3.Zero;
        float weight = 0;
        foreach (var (id, _, count, _) in ThermalCells(piece))
            for (int k = 0; k < 8; k++) { sum += x[corners[id * 8 + k]] * count; weight += count; }
        var middle = sum / Math.Max(1, weight) - from;
        var skin = ThermalSkin(piece).Select(s => s.At - from).ToArray();
        float lo = skin.Min(p => p.X), hi = skin.Max(p => p.X);
        Vector4 About(float at)
        {
            var near = skin.Where(p => Math.Abs(p.X - at) < .012f).ToArray();
            if (near.Length < 8) near = skin;
            return new(near.Min(p => p.Y), near.Max(p => p.Y), near.Min(p => p.Z), near.Max(p => p.Z));
        }
        float a = lo + .25f * (hi - lo), b = hi - .25f * (hi - lo);
        return (About(a), About(b), new(a, b, middle.X, middle.Z));
    }
    internal float KilosOf(int piece)
    {
        int grains = 0;
        foreach (var cell in ThermalCells(piece)) grains += cell.Count;
        return (float)(grains * volume.H * volume.H * volume.H * 1060);
    }
}
