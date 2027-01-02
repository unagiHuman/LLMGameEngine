using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // Match guide.ts and plans.ts. The bridge borrows both spans for this call only.
    private enum GuideKind { Site, Fire, Rack, RackBlock, Meter, Step, Lesson, Plan, Slot, Save, Restriction }
    [Flags] private enum SiteFlag {
      Wild=1, Rack=2, Loaded=4, Hot=8, Whole=16, Nailed=32, Tinder=64, Fire=128,
      Meat=256, Wrapped=512, Suspended=1024, Fits=2048, Hang=4096, Tripod=8192,
      Pit=16384, OverFire=32768, Soil=65536, Buried=131072, Roof=262144,
      Sides=524288, Slab=1048576, Suggest=2097152, Upright=4194304, HalfTurn=8388608,
      SelectedWrap=16777216, Unplaced=33554432, Plate=67108864, Heating=134217728,
      Near=268435456, Obstructed=536870912, Side=1073741824
    }
    [Flags] private enum DragFlag { Holding=1, Food=2, Wrap=4, Rock=8, Ghost=16, Placing=32 }
    private enum MeterSample { Radiation, Selected, Earth, Inside, Air }
    [Flags] private enum PlanFlag { Meat=1, Whole=2, Build=4, Occupied=8, Pit=16, Rack=32, Slab=64 }

    [DllImport("__Internal", EntryPoint="web_guide")]
    private static extern unsafe int GuideText(GuideKind request, int flags, int kind, int count, int drag,
        float a, float b, float c, char* name, int length, char* output, int capacity);

    private readonly string?[] captions = new string?[(int)GuideKind.Restriction+1];

    private unsafe string? Caption(GuideKind request, int flags=0, int kind=-1, int count=0, int drag=0,
        float a=0, float b=0, float c=0, string? name=null)
    {
        const int capacity = 160;
        char* text = stackalloc char[capacity];
        int length;
        fixed (char* input = name)
            length = GuideText(request, flags, kind, count, drag, a,b,c, input, name?.Length ?? 0, text, capacity);
        if ((uint)length > capacity) throw new InvalidOperationException("Guide caption overflow");
        if (length == 0) return null;
        var span = new ReadOnlySpan<char>(text, length);
        ref string? last = ref captions[(int)request];
        if (!span.SequenceEqual(last.AsSpan())) last = new string(span);
        return last;
    }

    private string StepName => LessonText(GuideKind.Step);
    private string LessonText(GuideKind request) => NextItem is { } step
        ? Caption(request, Bit(FramePart(step)), (int)Parts[step.Id].Kind, a:step.X)!
        : Caption(request)!;

    private string PlansHint()
    {
        if (lesson != null) return LessonText(GuideKind.Lesson);
        if (planMessage != null) return planMessage;
        var plan = selectedSlot < 0 ? null : slots[selectedSlot];
        var flags = (Meat != null ? PlanFlag.Meat : 0) | (WholeAvailable ? PlanFlag.Whole : 0) |
            (hasBuild ? PlanFlag.Build : 0) | (selectedSlot >= 0 && occupied[selectedSlot] ? PlanFlag.Occupied : 0) |
            (plan?.Pit == true ? PlanFlag.Pit : 0);
        return Caption(GuideKind.Plan, (int)flags, count:plan?.Steps.Length ?? -1)!;
    }

    private string SlotLabel(int slot)
    {
        var flags = occupied[slot] ? PlanFlag.Occupied : 0;
        int branches = 0;
        if (slots[slot] is { } plan)
        {
            if (plan.Pit) flags |= PlanFlag.Pit;
            foreach (var step in plan.Steps)
            {
                if (FramePart(step)) flags |= PlanFlag.Rack;
                if (Parts[step.Id].Kind == MakeKind.Branch) branches++;
                if (Parts[step.Id].Kind == MakeKind.Slab) flags |= PlanFlag.Slab;
            }
        }
        return Caption(GuideKind.Slot, (int)flags, branches, slots[slot]?.Steps.Length ?? -1)!;
    }

    private string ThermalHint()
    {
        if (ThermalView == 2)
        {
            var (direct,bounce) = Reading(Probe);
            return Caption(GuideKind.Meter, (int)MeterSample.Radiation, a:direct*Radiance, b:bounce*Radiance)!;
        }
        if (Selected >= 0 && Parts[Selected] is { Kind: MakeKind.Stone or MakeKind.Slab } selected)
            return Caption(GuideKind.Meter, (int)MeterSample.Selected, (int)selected.Kind,
                a:selected.Heat, b:Capacity(selected), c:Reflectivity(selected), name:selected.Name)!;
        int cell = AirCell(Probe);
        int block = plume?.Block[cell] ?? 0;
        if (block < 0) return Caption(GuideKind.Meter, (int)MeterSample.Earth)!;
        if (block == 0) return Caption(GuideKind.Meter, (int)MeterSample.Air, a:HotAir(cell))!;
        var part = Parts[block-1];
        return Caption(GuideKind.Meter, (int)MeterSample.Inside, (int)part.Kind, a:part.Heat, name:part.Name)!;
    }

    private SiteFlag RackFacts() =>
        (WholeAvailable ? SiteFlag.Whole : 0) | (Hottest != null ? SiteFlag.Fire : 0) |
        (RackObstructed ? SiteFlag.Obstructed : 0) | (RackLoaded ? SiteFlag.Loaded : 0) |
        (RackHot ? SiteFlag.Hot : 0) | (Scene.Soft.Nailed ? SiteFlag.Nailed : 0);

    internal string? RackBlock => Caption(GuideKind.RackBlock, (int)RackFacts(), b:RoastPower(0));
    internal string RackHint() => Caption(GuideKind.Rack, (int)(RackFacts() |
        (Tinder != null ? SiteFlag.Tinder : 0)), b:RoastPower(0))!;
    internal string? FireHint(bool near) => SiteCaption(GuideKind.Fire, near);
    private string SiteHint() => SiteCaption(GuideKind.Site, true)!;

    private string? SiteCaption(GuideKind request, bool near)
    {
        var selected = Selected < 0 ? null : Parts[Selected];
        var fire = Hottest;
        var food = Meat;
        if (handFree && Meat == null && Held == -1 && Scene.PlateOut) return "岩の肉を選んで「組んだ台に掛ける」";
        var facts = (Wild ? SiteFlag.Wild : 0) | (near ? SiteFlag.Near : 0) |
            (fire != null ? SiteFlag.Fire : 0) | (Heating ? SiteFlag.Heating : 0) |
            (Tinder != null ? SiteFlag.Tinder : 0) | (Scene.PlateOut ? SiteFlag.Plate : 0) |
            (selected?.Placed == false ? SiteFlag.Unplaced : 0) |
            (selected?.Wrap == true ? SiteFlag.SelectedWrap : 0);
        if (RackBuilt) facts |= SiteFlag.Rack | RackFacts();
        if (food != null)
        {
            facts |= SiteFlag.Meat;
            if (food.Suspension > 0) facts |= SiteFlag.Suspended;
            if (food.Wrap) facts |= SiteFlag.Wrapped;
            if (FitsStand(food)) facts |= SiteFlag.Fits;
            if (CanHang) facts |= SiteFlag.Hang;
        }
        else if (TripodPlan) facts |= SiteFlag.Tripod;
        if (request == GuideKind.Site)
        {
            if (selected?.Upright == true) facts |= SiteFlag.Upright;
            if (Scene.Pitch < .61f) facts |= SiteFlag.Side;
            if (HalfTurn) facts |= SiteFlag.HalfTurn;
            if (fire != null)
            {
                if (InPit(fire)) facts |= SiteFlag.Pit;
                if (Available(MakeKind.Slab) > 0) facts |= SiteFlag.Slab;
                if (selected?.Kind == MakeKind.Stone && Suggestion() != null) facts |= SiteFlag.Suggest;
                var hearth = HearthAt(fire);
                if (hearth.Covered) facts |= SiteFlag.Roof;
                if (hearth.Sides == 2) facts |= SiteFlag.Sides;
                if (food != null && Overlaps(food,fire))
                {
                    facts |= SiteFlag.OverFire;
                    if (OnBed(Soil))
                    {
                        facts |= SiteFlag.Soil;
                        if (Soil.Order > food.Order && Overlaps(Soil,food)) facts |= SiteFlag.Buried;
                    }
                }
            }
        }
        var drag = (Held >= 0 ? DragFlag.Holding : 0) | (Held == -2 ? DragFlag.Placing : 0) |
            (Held >= 0 && HeldPart.Kind == MakeKind.Food ? DragFlag.Food : 0) |
            (Held >= 0 && HeldPart.Wrap ? DragFlag.Wrap : 0) |
            (OverRock ? DragFlag.Rock : 0) | (Ghost != null ? DragFlag.Ghost : 0);
        int sticks = 0;
        foreach (var part in Parts) if (part.Kind == MakeKind.Branch && part.Placed) sticks++;
        return Caption(request, (int)facts, selected == null ? -1 : (int)selected.Kind, sticks, (int)drag,
            HeatLevel, RackBuilt ? RoastPower(0) : 0, KindleId >= 0 ? RubPercent : -1);
    }
}
