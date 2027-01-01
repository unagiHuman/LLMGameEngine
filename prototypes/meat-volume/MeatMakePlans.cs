using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // A plan describes construction, never a particular animal, fire or forest.
    // The array order is the stacking order. Heights are solved again on use.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private readonly record struct Placement(int Id, int Angle, float X, float Z);
    private sealed record Plan(float[] Earth, Placement[] Steps)
    {
        internal bool Pit { get; } = Earth.Any(d => d > 0);
        internal int Count => Steps.Length + (Pit ? 1 : 0);
        internal bool Empty => Steps.Length == 0 && !Pit;
    }

    private Plan CapturePlan() => new((float[])depth.Clone(), Parts
        .Where(p => p.Kind != Food && (OnBed(p) || p.Lashed))
        .OrderBy(p => p.Order)
        .Select(p => new Placement(p.Id, p.Angle | (p.Fine << 3) | (p.Elevation << 10) | (p.Twist << 19) | (p.Upright || p.Rack ? 4 : 0), p.At.X - Center.X, p.At.Z - Center.Z)).ToArray());

#if !WEB
    private static string PlanPath(int slot) => Path.Combine(MeatBook.Home + "-layouts", $"{slot}.plan");
    private const int Legacy = 0x31434C57, YawOnly = 0x32434C57, Format = 0x33434C57; // WLC3 adds two 9-bit rotations.
    private Plan? ReadPlan(int slot)
    {
        using var input = new BinaryReader(File.OpenRead(PlanPath(slot)));
        int format = input.ReadInt32();
        if (format != Legacy && format != YawOnly && format != Format) return null;
        var earth = new float[NX * NZ];
        for (int i = 0; i < earth.Length; i++)
        {
            float d = input.ReadSingle();
            if (!(d is >= 0 and <= .075f)) return null;
            earth[i] = d;
        }
        int count = input.ReadByte();
        if (count >= Parts.Count) return null;
        var steps = new Placement[count];
        var used = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            int id = input.ReadByte(), angle = format == Legacy ? input.ReadByte() : format == YawOnly ? input.ReadUInt16() : input.ReadInt32();
            float x = input.ReadSingle(), z = input.ReadSingle();
            if (id >= Parts.Count - 1 || !used.Add(id) || (angle & 7) > (Parts[id].Kind is Slab or Branch ? 7 : 3) ||
                (angle & 1023) >= 720 || (angle >> 10 & 511) >= 360 || (uint)angle >> 19 >= 360 ||
                format == YawOnly && angle >= 720 || angle >= 8 && (format == Legacy || Parts[id].Kind == MakeKind.Soil) ||
                !(Math.Abs(x) <= RadiusX && Math.Abs(z) <= RadiusZ) ||
                Parts[id].Kind == MakeKind.Soil && !earth.Any(d => d > 0)) return null;
            steps[i] = new(id, angle, x, z);
        }
        if (steps.Count(s => FramePart(s)) is not (0 or 3)) return null;
        var plan = new Plan(earth, steps);
        return input.BaseStream.Position == input.BaseStream.Length && !plan.Empty ? plan : null;
    }

    private void RequestSave()
    {
        if (occupied[selectedSlot] && !overwrite) overwrite = true;
        else SavePlan(selectedSlot);
    }
    private void SavePlan(int slot)
    {
        var plan = CapturePlan();
        if (plan.Empty) return;
        string file = PlanPath(slot);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var output = new BinaryWriter(File.Create(file + ".new")))
            {
                output.Write(Format);
                foreach (float d in plan.Earth) output.Write(d);
                output.Write((byte)plan.Steps.Length);
                foreach (var p in plan.Steps)
                {
                    output.Write((byte)p.Id);
                    output.Write(p.Angle);
                    output.Write(p.X);
                    output.Write(p.Z);
                }
            }
            File.Move(file + ".new", file, true);
            OpenPlans();
            planMessage = $"保存{slot + 1}に記録しました　次は「呼び出す」で使えます";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            planMessage = "保存できません　端末の空き容量を確認してください";
        }
    }

#endif
    private bool FramePart(Placement step) => (step.Angle & 4) != 0 && Parts[step.Id].Kind == Branch;
    private const int WholeExample = 3;
    private static readonly string[] Examples = ["石のかまど", "小肉の吊るし焼き", "穴焼き", "鹿の丸焼き"];
#if !WEB
    private Plan Example(int index)
    {
        Placement Item(MakeKind kind, int n, float x, float z, int angle = 0) =>
            new(Parts.Where(p => p.Kind == kind).ElementAt(n).Id, angle, x, z);
        var wood = Item(Coal, 0, 0, 0);
        var earth = new float[NX * NZ];
        if (index == 0) return new(earth, [wood, Item(Stone, 0, -.13f, 0),
            Item(Stone, 1, .13f, 0), Item(Slab, 0, 0, 0)]);
        if (index == 1) return new(earth, [wood, Item(Branch, 0, -TripodSide, 0, 1),
            Item(Branch, 1, TripodSide, 0, 1), Item(Branch, 2, 0, -TripodBack)]);
        if (index == WholeExample) return new(earth, [
            Item(Coal, 0, -.29f, RackZ), Item(Coal, 1, 0, RackZ), Item(Coal, 2, .29f, RackZ),
            Item(Branch, 0, -.29f, .06f, 5), Item(Branch, 1, .29f, .06f, 5),
            Item(Branch, 2, 0, .1f, 4)]);
        DigAt(earth, Vector3.Zero);
        return new(earth, [wood]);
    }

#endif
    // Reuse the material in this forest. A different forest can have larger
    // stones or longer leaves, so recheck the edge before settling each one.
    private void BuildStep(Plan plan, int step)
    {
        if (plan.Pit && step == 0)
        {
            depth = (float[])plan.Earth.Clone();
            UpdateSoil();
            SoilRevision++;
        }
        else
        {
            var entry = plan.Steps[step - (plan.Pit ? 1 : 0)];
            var p = Parts[entry.Id];
            // Bit 2 means on edge for slabs and assembled into a spit for branches.
            p.Orient((entry.Angle & 3)*90 + (entry.Angle >> 3 & 127), entry.Angle >> 10 & 511, entry.Angle >> 19);
            p.OnEdge((entry.Angle & 4) != 0);
            float dx = RadiusX - p.Extent.X, dz = RadiusZ - p.Extent.Z;
            p.At = Center + new Vector3(Math.Clamp(entry.X, -dx, dx), 0, Math.Clamp(entry.Z, -dz, dz));
            p.Order = Revision + 1;
            p.Placed = true;
        }
        if (step == plan.Count-1 && plan.Steps.Any(FramePart))
            MakeFrame(plan.Steps.Where(FramePart).Select(s => Parts[s.Id]));
        Changed();
    }

    private readonly Plan?[] slots = new Plan?[3];
    private readonly bool[] occupied = new bool[3];
    private string? planMessage;
    private Plan? lesson;
    private int lessonStep;
    private int selectedExample = -1, selectedSlot = -1;
    private bool hasBuild, overwrite;
    internal bool PlansOpen { get; private set; }
    internal bool Learning => lesson != null;
#if !WEB
    private string? PlanRestriction => selectedExample == WholeExample && !WholeAvailable ? "切る前の鹿が必要" :
        Meat == null ? null : "肉を岩へ戻そう";
    private void SelectPlan(int index, bool example)
    {
        if (example) selectedExample = index;
        else selectedSlot = index;
        planMessage = null;
    }

    internal void ClosePlans()
    {
        PlansOpen = false;
        lesson = null;
        selectedSlot = selectedExample = -1;
        planMessage = null;
        overwrite = false;
    }

#endif
    internal void OpenPlans()
    {
        if (Dragging) return;
        Deselect();
#if WEB
        Edit(EditorEvent.HideHeat);
#else
        ThermalView = 0;
#endif
        hasBuild = !CapturePlan().Empty;
#if WEB
        Menu(PlanEvent.Open);
        for (int i = 0; i < slots.Length; i++) slots[i] = Fetch(PlanIO.Read, i);
#else
        ClosePlans();
        PlansOpen = true;
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = null;
            occupied[i] = File.Exists(PlanPath(i));
            if (!occupied[i]) continue;
            try { slots[i] = ReadPlan(i); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
#endif
    }

    private void UsePlan(Plan plan, bool guided)
    {
        if (PlanRestriction != null || Dragging) return;
#if WEB
        int example = selectedExample;
#endif
        ClosePlans();
        Clear(); // one undo restores the previous construction
        if (guided)
        {
            lesson = plan;
#if WEB
            Menu(PlanEvent.Guide, plan.Count, example);
#else
            lessonStep = 0;
#endif
            return;
        }
        for (int i = 0; i < plan.Count; i++) BuildStep(plan, i);
    }

    private Placement? NextItem => lesson == null || lesson.Pit && lessonStep == 0
        ? null : lesson.Steps[lessonStep - (lesson.Pit ? 1 : 0)];
    private Vector3 LessonPoint()
    {
        if (NextItem is not { } step) return Center;
        var at = Center + new Vector3(step.X, 0, step.Z);
        return at with { Y = Parts[step.Id].Kind == Slab ? Center.Y + .08f : Floor(at.X, at.Z) };
    }

    private void NextStep()
    {
        if (lesson == null) return;
        BuildStep(lesson, lessonStep);
#if WEB
        Menu(PlanEvent.Next);
#else
        if (++lessonStep == lesson.Count) ClosePlans();
#endif
    }

    internal void LessonTap(Vector2 at, Func<Vector3, Vector2> screen)
    {
        if (!Learning) return;
        float distance = ((screen(LessonPoint()) - at) * new Vector2(1920, 1080)).Length();
#if WEB
        if (LessonHit(distance) != 0) NextStep();
#else
        if (distance < 116) NextStep();
#endif
    }
}
