using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    [Flags] private enum Fact
    {
        Wild = 1, Creating = 2, Side = 4, Digging = 8, Palette = 16, Undo = 32,
        Placed = 64, Soil = 128, CanHang = 256, Wrap = 512, Roof = 1024,
        OnPlate = 2048, Suspended = 4096, SelectedPlaced = 8192, Rack = 16384,
        CanAssemble = 32768, Thermal = 65536, Workshop = 131072, Loaded = 262144
    }

    [DllImport("__Internal", EntryPoint = "web_yard_reset")]
    private static extern void ResetYard();
    [DllImport("__Internal", EntryPoint = "web_choices")]
    private static extern unsafe int Choices(Fact facts, int selected, int kind, int wood, int rubbing,
        int meat, int level, int* output, int capacity);

    internal unsafe CookingChoice[] WebChoices(bool side, bool workshop)
    {
        var p = Selected < 0 ? null : Parts[Selected];
        Fact facts = (Wild ? Fact.Wild : 0) | (Creating ? Fact.Creating : 0) |
            (side ? Fact.Side : 0) | (Digging ? Fact.Digging : 0) | (Palette != null ? Fact.Palette : 0) |
            (CanUndo ? Fact.Undo : 0) | (Parts.Exists(part => part.Placed) ? Fact.Placed : 0) |
            (Available(MakeKind.Soil) > 0 ? Fact.Soil : 0) | (CanHang ? Fact.CanHang : 0) |
            (p?.Wrap == true ? Fact.Wrap : 0) | (p != null && Roof(p) ? Fact.Roof : 0) |
            (p?.OnPlate == true ? Fact.OnPlate : 0) | (p is { Suspension: > 0 } ? Fact.Suspended : 0) |
            (p?.Placed == true ? Fact.SelectedPlaced : 0) | (RackBuilt ? Fact.Rack : 0) |
            (workshop && CanBuildRack ? Fact.CanAssemble : 0) | (ThermalView != 0 ? Fact.Thermal : 0) |
            (workshop ? Fact.Workshop : 0) | (RackLoaded ? Fact.Loaded : 0);
        const int capacity = 12;
        int* output = stackalloc int[capacity * 2];
        int count = Choices(facts, Selected, p == null ? -1 : (int)p.Kind, Tinder?.Id ?? -1,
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
    private static extern int FindTinder(int loaded, int hot, int rackWood, int selected, int dry,
        int creating, int fire, int hanging, int canHang, int lastWood);
    private int RubPercent { get; set; }
    internal MakePart? Tinder
    {
        get
        {
            int id = FindTinder(Bit(RackLoaded), Bit(RackHot), RackLoaded ? RackTinder?.Id ?? -1 : -1,
                Selected, Bit(Selected >= 0 && Parts[Selected] is { Dry:true, Placed:true }),
                Bit(Creating), Bit(Hottest != null), Bit(Meat is { Suspension: > 0 }), Bit(CanHang),
                Parts.FindLastIndex(p => p.Placed && p.Dry));
            return id < 0 ? null : Parts[id];
        }
    }

    [DllImport("__Internal", EntryPoint = "web_whole_version")]
    private static extern void WholeVersion(int version);
    [DllImport("__Internal", EntryPoint = "web_whole")]
    private static extern int Whole(int meat, int loaded, int pieces, int nailed, int version);
    [DllImport("__Internal", EntryPoint = "web_assemble")]
    private static extern int Assemble(int wild, int rack, int meat, int branches, int tripod);
    [DllImport("__Internal", EntryPoint = "web_rack_hot")]
    private static extern int Hot(int loaded, int fire, int prepared, int receivingHeat);
    [DllImport("__Internal", EntryPoint = "web_rack_block")]
    private static extern int Block(int whole, int fire, int obstructed, float power);

    internal void RememberWhole() => WholeVersion(Scene.Soft.Version);
    internal bool WholeAvailable => Whole(Bit(Meat != null), Bit(RackLoaded), Scene.Soft.Pieces.Count,
        Bit(Scene.Soft.Nailed), Scene.Soft.Version) != 0;
    internal bool CanBuildRack => Assemble(Bit(Wild), Bit(RackBuilt), Bit(Meat != null),
        Parts.Count(p => p.Kind == MakeKind.Branch && p.Placed), Bit(TripodPlan)) != 0;
    internal bool RackHot
    {
        get
        {
            var load = RackLoaded ? RoastFrame!.Loads[0] : null;
            return Hot(Bit(RackLoaded), Bit(Hottest != null), Bit(load?.Prepared == true),
                Bit(load is { Prepared:true } && load.Heat.HasFire)) != 0;
        }
    }
    internal string? RackBlock => Block(Bit(WholeAvailable), Bit(Hottest != null), Bit(RackObstructed), RoastPower(0)) switch
    {
        0 => null, 1 => "一頭の鹿が必要", 2 => "先に火を起こそう",
        3 => "竿の下を空けよう", 4 => "火を竿の真下へ",
        _ => throw new InvalidOperationException("Unknown rack restriction")
    };
}
