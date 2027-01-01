using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    [Flags] private enum StrokeDecision { Preview=1, Dig=2, Commit=4 }
    [Flags] private enum HintFact {
      Plans=1, Pending=2, Tripod=4, Landing=8, Gap=16, Kindle=32, Moving=64,
      Wrapped=128, LeafTooSmall=256, Ghost=512, Wrap=1024, Miss=2048, Edit=4096,
      Hidden=8192, Covered=16384, Spatial=32768
    }
    private enum EditorAdvice {
      Site, Plans, Thermal, TripodMissing, TripodSeat, GapSeat, Blocked, Seat, Rub, Dig,
      OpenLeaf, Small, Outside, Wrap, Gap, Stack, Place, Miss, Hidden, Under, Spatial,
      Move, Details, Rotate, Coal, Stone, Slab, Branch, Leaf, Spread, Soil
    }
    [DllImport("__Internal", EntryPoint="web_editor_advice")]
    private static extern EditorAdvice Advice(HintFact facts, float height);

    internal void PublishGuide()
    {
        var facts = (PlansOpen || Learning ? HintFact.Plans : 0) |
            (KindleId >= 0 ? HintFact.Kindle : 0) | (MissedPlacement ? HintFact.Miss : 0);
        if (pending != null)
        {
            facts |= HintFact.Pending;
            if (TripodPlan) facts |= HintFact.Tripod;
            if (Landing != null) facts |= HintFact.Landing;
            if (Landing != null && Landing.Order <= Revision) facts |= HintFact.Gap;
        }
        else if (MovingPart)
        {
            facts |= HintFact.Moving;
            if (HeldPart.Wrap) facts |= HintFact.Wrapped;
            if (Ghost == null && HeldPart.Kind == MakeKind.Leaf && Meat is { } cut && !FitsLeaf(cut))
                facts |= HintFact.LeafTooSmall;
            if (Ghost is { } ghost)
            {
                facts |= HintFact.Ghost;
                if (ghost.Wrap) facts |= HintFact.Wrap;
                if (Wild && ghost.Order <= Revision) facts |= HintFact.Gap;
            }
        }
        var edit = Editable;
        if (edit != null)
        {
            facts |= HintFact.Edit;
            if (edit.Spatial) facts |= HintFact.Spatial;
            if (!Details && !edit.Spatial)
            {
                if (edit.Kind == MakeKind.Slab && Parts.Exists(b => OnBed(b) && b.Order < edit.Order &&
                    b.Top < edit.Bottom-Epsilon && Overlaps(edit,b))) facts |= HintFact.Hidden;
                else if (Covered(edit) && OtherLayer(edit) != null) facts |= HintFact.Covered;
            }
        }
        var hint = Advice(facts, Ghost == null ? 0 : Ghost.Bottom - Center.Y);
        switch (hint)
        {
            case EditorAdvice.Plans: WebHud.Hint(PlansHint()); break;
            case EditorAdvice.Thermal: WebHud.Hint(ThermalHint()); break;
            case EditorAdvice.Site: WebHud.Hint(SiteHint()); break;
            case EditorAdvice.Rub: WebHud.Advice((int)hint, "", RubPercent); break;
            case EditorAdvice.Miss: WebHud.Advice((int)hint, "", (int)miss); break;
            case EditorAdvice.Move:
                var mm = (edit!.At-Center)*1000;
                WebHud.Advice((int)hint, edit.Name, MathF.Round(mm.X), MathF.Round(mm.Z));
                break;
            case EditorAdvice.Spatial:
            case EditorAdvice.Rotate:
            case EditorAdvice.Details:
            case EditorAdvice.Under:
                WebHud.Advice((int)hint, edit!.Name, edit.Degrees, edit.Elevation, edit.Twist);
                break;
            default: WebHud.Advice((int)hint, ""); break;
        }
    }

    // Keep these wire values and the snapshot layout aligned with workshop.ts.
    [Flags] private enum StartFact { Kindle=1, Loaded=2, Blocked=4, Hit=8, Soil=16, Finger=32, Wild=64, Food=128, Placed=256, NearFire=512 }
    private enum StartAction { Ignore, Rub, Block, Palette, Pick, Dig, Assist, Scoop, Probe, Offset }
    [DllImport("__Internal", EntryPoint="web_editor_start")]
    private static extern StartAction StartGesture(int phase, StartFact facts);
    private enum EditorEvent
    {
        Snapshot, Enter, Clear, Select, Palette, Dig, StopDig, Details, Snap, Thermal,
        Height, Committed, Begin, Take, Pick, Stroke, Release, Adjust, DigStroke, HideHeat
    }
    [Flags] private enum SelectionFact { Busy=1, Placed=2, Wrapped=4, Tied=8, InFire=16, Plate=32, Dry=64, Suspended=128 }
    [Flags] private enum ReleaseFact { Valid=1, Workspace=2, Wrapped=4, Rock=8, Seat=16 }
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct WorkshopSnapshot
    {
        public readonly int Selected, Palette, Digging, Snap, Details, Moving, Axis, TurnStep, MoveStep,
            Moved, Thermal, Height, Active;
    }
    private WorkshopSnapshot editor;
    [DllImport("__Internal", EntryPoint="web_editor")]
    private static extern unsafe int EditorInput(EditorEvent op, int a, int b, int c, int d, WorkshopSnapshot* output);
    [DllImport("__Internal", EntryPoint="web_editable")]
    private static extern int CanAdjust(MakeKind kind, SelectionFact facts);
    [DllImport("__Internal", EntryPoint="web_tools")]
    private static extern EditTool EditorTools(int wild, int rubbing, int placing, int editable, int suspended);
    [DllImport("__Internal", EntryPoint="web_seat")]
    private static extern SeatChoice ChooseSeat(SeatRequest request, MakeKind kind, int wild, int tripod,
        int meat, int gap, int under, int surface);

    private unsafe int Edit(EditorEvent op, int a=0, int b=0, int c=0, int d=0)
    {
        WorkshopSnapshot snapshot;
        int result = EditorInput(op,a,b,c,d,&snapshot);
        editor = snapshot;
        return result;
    }
    [DllImport("__Internal", EntryPoint="web_initial_target")]
    private static extern int InitialTarget(int tripod, int hot, int slab);
    internal int Selected { get => editor.Selected; private set => Edit(EditorEvent.Select,value); }
    internal bool Digging => editor.Digging != 0;
    internal MakeKind? Palette => editor.Palette < 0 ? null : (MakeKind)editor.Palette;
    internal bool Snap => editor.Snap != 0;
    internal bool Details => editor.Details != 0;
    private bool translating => editor.Moving != 0;
    private int rotationAxis => editor.Axis;
    private int turnStep => editor.TurnStep;
    private int moveStep => editor.MoveStep;
    private bool moved => editor.Moved != 0;
    internal int ThermalView => editor.Thermal;
    internal int HeightCm => editor.Height;
    internal void ChangeHeight() => Edit(EditorEvent.Height);
    internal void ToggleDetails() => Edit(EditorEvent.Details);
    internal void StopDigging() => Edit(EditorEvent.StopDig);
    internal void Arm()
    {
        Edit(EditorEvent.Dig);
        MissedPlacement = false;
        StopRubbing();
    }
    internal void Choose(MakeKind kind)
    {
        if (Edit(EditorEvent.Palette,(int)kind,Available(kind),Bit(Dragging)) == 0) return;
        MissedPlacement = false;
        StopRubbing();
    }

    internal MakePart? Editable
    {
        get
        {
            if (Selected < 0) return null;
            var p = Parts[Selected];
            var facts = (Dragging || KindleId >= 0 || RackLoaded ? SelectionFact.Busy : 0) |
                (p.Placed ? SelectionFact.Placed : 0) | (p.Wrap ? SelectionFact.Wrapped : 0) |
                (p.Lashed ? SelectionFact.Tied : 0) | (p.InFire ? SelectionFact.InFire : 0) |
                (p.OnPlate ? SelectionFact.Plate : 0) | (p.Dry ? SelectionFact.Dry : 0) |
                (p.Suspension > 0 ? SelectionFact.Suspended : 0);
            return CanAdjust(p.Kind,facts) != 0 ? p : null;
        }
    }
    internal EditTool Tools() => EditorTools(Bit(Wild),Bit(KindleId>=0),Bit(PlacingGrain>=0),
        Bit(Editable != null),Bit(Meat is { Suspension: > 0 }));

    private SeatChoice SeatPolicy(SeatRequest request, MakePart part, bool gap, bool under, bool surface = false) =>
        ChooseSeat(request,part.Kind,Bit(Wild),Bit(part.Kind == MakeKind.Food && TripodPlan),
            Bit(Meat != null),Bit(gap),Bit(under),Bit(surface));

    private ReleaseKind Release(MakePart part, bool valid, bool workspace)
    {
        var facts = (valid ? ReleaseFact.Valid : 0) | (workspace ? ReleaseFact.Workspace : 0) |
            (part.Wrap ? ReleaseFact.Wrapped : 0) | (MovingFood && OverRock ? ReleaseFact.Rock : 0) |
            (Ghost != null ? ReleaseFact.Seat : 0);
        int leaf = part.Wrap ? Parts.FindIndex(p => p.Kind == MakeKind.Leaf && p.Wrap) : -1;
        return (ReleaseKind)Edit(EditorEvent.Release,part.Id,(int)part.Kind,leaf,(int)facts);
    }
    private void AdjustPart(Adjust command, int value = 0)
    {
        if (Editable is not { } part) return;
        int result = Edit(EditorEvent.Adjust,(int)command,part.Pose,value);
        if (command is Adjust.Left or Adjust.Right or Adjust.Up or Adjust.Down)
            ShiftPart(part,command,result);
        else if (result >= 0 && result != part.Pose)
            TransformPart(part,result%360,default,result/360%360,result/129600);
    }
}
