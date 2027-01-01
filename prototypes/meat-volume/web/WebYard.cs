using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    [Flags] private enum Fact
    {
        Wild = 1, Side = 4, Undo = 32,
        Placed = 64, Soil = 128, CanHang = 256, Wrap = 512, Roof = 1024,
        OnPlate = 2048, Suspended = 4096, SelectedPlaced = 8192, Rack = 16384,
        CanAssemble = 32768, Workshop = 131072, Loaded = 262144, Adjustable = 1048576
    }

    [DllImport("__Internal", EntryPoint = "web_yard_reset")]
    private static extern void ResetYard();
    [DllImport("__Internal", EntryPoint = "web_choices")]
    private static extern unsafe int Choices(Fact facts, int kind, int wood, int rubbing,
        int meat, int level, int* output, int capacity);

    internal unsafe CookingChoice[] WebChoices(bool side, bool workshop)
    {
        var p = Selected < 0 ? null : Parts[Selected];
        Fact facts = (Wild ? Fact.Wild : 0) | (side ? Fact.Side : 0) |
            (CanUndo ? Fact.Undo : 0) | (Parts.Exists(part => part.Placed) ? Fact.Placed : 0) |
            (Available(MakeKind.Soil) > 0 ? Fact.Soil : 0) | (CanHang ? Fact.CanHang : 0) |
            (p?.Wrap == true ? Fact.Wrap : 0) | (p != null && Roof(p) ? Fact.Roof : 0) |
            (p?.OnPlate == true ? Fact.OnPlate : 0) | (p is { Suspension: > 0 } ? Fact.Suspended : 0) |
            (p?.Placed == true ? Fact.SelectedPlaced : 0) | (RackBuilt ? Fact.Rack : 0) |
            (workshop && CanBuildRack ? Fact.CanAssemble : 0) | (workshop && Editable != null ? Fact.Adjustable : 0) |
            (workshop ? Fact.Workshop : 0) | (RackLoaded ? Fact.Loaded : 0);
        const int capacity = 12;
        int* output = stackalloc int[capacity * 2];
        int count = Choices(facts, p == null ? -1 : (int)p.Kind, Tinder?.Id ?? -1,
            KindleId, Meat?.Id ?? -1, Meat?.Suspension ?? 0, output, capacity);
        var result = new CookingChoice[count];
        for (int i = 0; i < count; i++) result[i] = new((CookingAction)output[2*i], output[2*i+1]);
        return result;
    }

    private static int Bit(bool b) => b ? 1 : 0;
    [DllImport("__Internal", EntryPoint = "web_rub_reset")]
    private static extern void ResetRub();
    [DllImport("__Internal", EntryPoint = "web_rub")]
    private static extern int Stroke(float delta, int valid, int done, int lifted);
    [DllImport("__Internal", EntryPoint = "web_tinder")]
    private static extern int FindTinder(int loaded, int hot, int rackWood, int dry,
        int fire, int hanging, int canHang, int lastWood);
    private int RubPercent { get; set; }
    internal MakePart? Tinder
    {
        get
        {
            int id = FindTinder(Bit(RackLoaded), Bit(RackHot), RackLoaded ? RackTinder?.Id ?? -1 : -1,
                Bit(Selected >= 0 && Parts[Selected] is { Dry:true, Placed:true }),
                Bit(Hottest != null), Bit(Meat is { Suspension: > 0 }), Bit(CanHang),
                Parts.FindLastIndex(p => p.Placed && p.Dry));
            return id < 0 ? null : Parts[id];
        }
    }

    [DllImport("__Internal", EntryPoint = "web_whole_version")]
    private static extern void WholeVersion(int version);
    [DllImport("__Internal", EntryPoint = "web_whole")]
    private static extern int Whole(int meat, int loaded, int pieces, int nailed, int version);
    [DllImport("__Internal", EntryPoint = "web_rack_hot")]
    private static extern int Hot(int loaded, int fire, int prepared, int receivingHeat);
    internal void RememberWhole() => WholeVersion(Scene.Soft.Version);
    internal bool WholeAvailable => Whole(Bit(Meat != null), Bit(RackLoaded), Scene.Soft.Pieces.Count,
        Bit(Scene.Soft.Nailed), Scene.Soft.Version) != 0;
    internal bool RackHot
    {
        get
        {
            var load = RackLoaded ? RoastFrame!.Loads[0] : null;
            return Hot(Bit(RackLoaded), Bit(Hottest != null), Bit(load?.Prepared == true),
                Bit(load is { Prepared:true } && load.Heat.HasFire)) != 0;
        }
    }
}
