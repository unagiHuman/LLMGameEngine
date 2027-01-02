using System.Numerics;
using System.Runtime.InteropServices;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    /// <summary>What was made by hand in craft.ts becomes ordinary parts of this yard: six stones round burning wood,
    /// and over it the forked posts with their pole, or the tripod. craft.ts lays everything at the same places.</summary>
    internal void TakeCampfire(bool pole, bool tripod, bool hearth = false, bool wall = false, bool pit = false)
    {
        Scene.CookOn(true);
        Remember();
        const float ring = .15f;
        int stone = 0;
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
    internal string? HandPlace => RackBuilt || TripodPlan ? null : PitMade ? "穴で蒸し焼き" : HearthMade ? "平たい石で焼く" : null;
    private MakePart? HandSeat(int grain)
    {
        var half = SizeFor(grain);
        if (half.X <= 0) return null;
        var food = Parts[^1].Copy();
        food.Half = half;
        food.Angle = 0;
        if (PitMade && !FitsLeaf(food)) return null;
        return Seat(food, PitMade ? PitAt : Parts[griddle].At, true);
    }
    internal bool FitsHand(int grain) => HandSeat(grain) != null;
    internal bool PutByHand(int grain)
    {
        bool pit = PitMade;
        if (pit)
        {
            // The leaf and the earth of the cut before it lie ready again, and embers are raked over from the fire.
            foreach (var p in Parts) if (p.Placed && p.Kind is Leaf or MakeKind.Soil) p.HomeAgain();
            UpdateSoil();
            if (Hottest is { } hot) Parts[PitCoal].Heat = MathF.Max(Parts[PitCoal].Heat, hot.Heat);
        }
        if (HandSeat(grain) is not { } seat || !Put(grain, seat)) return false;
        buried = pit;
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

    internal void ByHand(bool bury, bool unearth) { if (bury) Bury(); else if (unearth) Unearth(); }

    [DllImport("__Internal", EntryPoint = "web_craft")]
    private static extern void Tell(int state, float x, float y, float z, float bottom);
    private int told;
    /// <summary>Tells craft.ts when there is something in the pit: 1 a bare cut (+4 when it has just been laid there), 2 a buried one.</summary>
    internal void TellPit()
    {
        int state = Meat is not { } food || !PitMade || !Overlaps(food, Parts[PitCoal]) ? 0 :
            food.Wrap && Soil.Placed ? 2 : buried ? 5 : 1;
        buried = false;
        if (state == told) return;
        told = state == 5 ? 1 : state;
        var half = Meat?.Half ?? default;
        Tell(state, half.X, half.Y, half.Z, (Meat?.Bottom ?? 0) - Center.Y);
    }
}
