using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

// Workshop decisions are made in workshop.ts for both Web execution modes.
// Native games have no JS host and use the local equivalents below.
[Flags] internal enum EditTool
{
    Menu=1, Heat=2, Height=4, Snap=8, Confirm=16, Materials=32, Plans=64,
    Ball=128, Precision=256, Layer=512
}
internal sealed partial class MeatMake
{
    private enum ReleaseKind { Cancel, Palette, TakeFood, Select, Open, Place, Miss, Rock }
    private enum SeatChoice { Surface, Gap, Fire, Tripod, None }
    private enum SeatRequest { Pointer, Alternate, FoodLayers }

#if !WEB
    internal EditTool Tools()
    {
        if (KindleId >= 0) return 0;
        if (PlacingGrain >= 0) return EditTool.Confirm | EditTool.Snap | EditTool.Layer;
        var mask = EditTool.Materials;
        if (!Wild) return mask | EditTool.Snap | (Editable != null ? EditTool.Precision : 0);
        mask |= EditTool.Menu;
        mask |= Details ? EditTool.Snap | EditTool.Heat : EditTool.Plans | EditTool.Layer;
        if (ThermalView != 0)
        {
            mask |= EditTool.Heat;
            if (Selected < 0 && Meat is not { Suspension: > 0 }) mask |= EditTool.Height;
        }
        if (Editable != null)
        {
            if (Details) mask |= EditTool.Precision;
            else if (ThermalView == 0) mask |= EditTool.Ball;
        }
        return mask;
    }

    private SeatChoice SeatPolicy(SeatRequest request, MakePart part, bool gap, bool under, bool surface = false)
    {
        if (part.Kind == Food && TripodPlan)
            return request == SeatRequest.Alternate ? SeatChoice.None : SeatChoice.Tripod;
        if (request == SeatRequest.Alternate)
            return !Creating || !Wild ? SeatChoice.None : under ? SeatChoice.Surface : gap ? SeatChoice.Gap : SeatChoice.None;
        if (request == SeatRequest.FoodLayers)
            return gap && (under || !surface) ? SeatChoice.Gap : surface ? SeatChoice.Surface : SeatChoice.None;
        if (!Wild) return SeatChoice.Surface;
        if (part.Kind == Food) return Assist ? SeatChoice.Fire : SeatChoice.Surface;
        if (part.Kind == Leaf && Assist && Meat != null) return SeatChoice.Surface;
        return Creating && gap ? SeatChoice.Gap : SeatChoice.Surface;
    }

    private ReleaseKind Release(MakePart part, bool valid, bool workspace)
    {
        if (!valid) return ReleaseKind.Cancel;
        if (MovingFood && OverRock) return ReleaseKind.Rock;
        if (palettePress && !moved) return ReleaseKind.Palette;
        if (Creating && !workspace) return ReleaseKind.Cancel;
        if (!moved)
        {
            if (part.Kind == Food && !Creating) return ReleaseKind.TakeFood;
            Selected = tapThrough >= 0 ? tapThrough : part.Kind == Food && part.Wrap
                ? Parts.FindIndex(p => p.Kind == Leaf && p.Wrap) : part.Id;
            return ReleaseKind.Select;
        }
        if (part.Wrap) return ReleaseKind.Open;
        return Ghost == null ? ReleaseKind.Miss : ReleaseKind.Place;
    }
#endif
}
