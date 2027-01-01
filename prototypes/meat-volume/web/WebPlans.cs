using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private enum PlanEvent { Close, Open, Example, Slot, Save, Guide, Next }
    private enum PlanIO { Read, Write, Example }
    private const int Missing = -1, PageOnly = -4;

    [DllImport("__Internal", EntryPoint = "web_plan_menu")]
    private static extern unsafe int PlanMenu(PlanEvent action, int value, int* snapshot);
    [DllImport("__Internal", EntryPoint = "web_plan_block")]
    private static extern int PlanBlock(int meat, int whole);
    [DllImport("__Internal", EntryPoint = "web_layout")]
    private static extern unsafe int LayoutIO(PlanIO op, int index, float* earth, int cells, Placement* items,
        int count, byte* kinds, int size, float rx, float rz, float rackZ, float side, float back);

    private unsafe bool Menu(PlanEvent action, int value = 0)
    {
        int* snapshot = stackalloc int[5];
        bool save = PlanMenu(action, value, snapshot) != 0;
        PlansOpen = snapshot[0] != 0;
        selectedExample = snapshot[1];
        selectedSlot = snapshot[2];
        overwrite = snapshot[3] != 0;
        lessonStep = snapshot[4];
        if (lessonStep < 0) lesson = null;
        planMessage = null;
        return save;
    }

    private string? PlanRestriction => PlanBlock(Bit(Meat != null), Bit(WholeAvailable)) switch
    {
        0 => null, 1 => "肉を岩へ戻そう", 2 => "切る前の鹿が必要",
        _ => throw new InvalidOperationException("Unknown plan restriction")
    };
    internal void ClosePlans() => Menu(PlanEvent.Close);
    private void SelectPlan(int index, bool example) => Menu(example ? PlanEvent.Example : PlanEvent.Slot, index);

    private unsafe int Exchange(PlanIO op, int index, float[] earth, Placement[] steps)
    {
        byte* kinds = stackalloc byte[Parts.Count];
        foreach (var p in Parts) kinds[p.Id] = (byte)p.Kind;
        fixed (float* grid = earth)
        fixed (Placement* items = steps)
            return LayoutIO(op, index, grid, earth.Length, items, steps.Length, kinds, Parts.Count,
                RadiusX, RadiusZ, RackZ, TripodSide, TripodBack);
    }

    private Plan? Fetch(PlanIO op, int index)
    {
        var earth = new float[NX * NZ];
        if (op == PlanIO.Example && index == 2) DigAt(earth, default);
        var steps = new Placement[Parts.Count];
        int count = Exchange(op, index, earth, steps);
        if (op == PlanIO.Read) occupied[index] = count != Missing;
        return count < 0 ? null : new(earth, steps[..count]);
    }
    private Plan Example(int index) => Fetch(PlanIO.Example, index)
        ?? throw new InvalidOperationException("Invalid construction example");

    private void RequestSave()
    {
        int slot = selectedSlot;
        if (!Menu(PlanEvent.Save, Bit(occupied[slot]))) return;
        var plan = CapturePlan();
        int result = Exchange(PlanIO.Write, slot, plan.Earth, plan.Steps);
        if (result >= 0 || result == PageOnly) OpenPlans();
        planMessage = result switch
        {
            >= 0 => $"保存{slot + 1}に記録しました　次は「呼び出す」で使えます",
            PageOnly => "端末に保存できません　このページ内だけで使えます",
            _ => "保存できません　配置と端末の空き容量を確認してください"
        };
    }
}
