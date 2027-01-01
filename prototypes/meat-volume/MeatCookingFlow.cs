namespace MeatVolumePrototype;

// Actions, not captions. A press must still refer to the same action and part
// on release (for example, raising a cut must never turn into lowering it).
internal enum CookingAction
{
    None, Visit, Side, Overhead, Dig, StopDig, Undo, Clear, Rotate, Return, Replace,
    Open, Peek, Hang, Raise, Lower, Untie, DigPit, Uncover, StopDigPit, StopUncover,
    ReturnLeaf, ReturnWrap, TurnLeaf, ToRock, Spin, StopSpin, Fast, Normal, Clearing, Kindle, StopKindle,
    Assemble, Bind, Dismantle, Edge
}
internal enum CookingSite { Hearth, Yard, Pit }

internal readonly record struct CookingChoice(CookingAction Action, int Part = -1, int Grain = -1, bool TooWide = false);

internal static class MeatCookingFlow
{
    internal static IEnumerable<CookingChoice> Yard(MeatMake yard, bool side, bool workshop = false)
    {
#if WEB
        return yard.WebChoices(side, workshop);
#else
        if (yard.RackLoaded)
        {
            if (yard.KindleId >= 0) yield return new(CookingAction.StopKindle, yard.KindleId);
            else if (yard.Tinder is { } dry) yield return new(CookingAction.Kindle, dry.Id);
            yield break;
        }
        if (workshop && yard.KindleId < 0 && yard.Selected < 0 && !yard.Digging && yard.Palette == null && yard.ThermalView == 0)
        {
            if (yard.RackBuilt) yield return new(CookingAction.Bind);
            else if (yard.CanBuildRack) yield return new(CookingAction.Assemble);
        }
        bool editing = !yard.Wild || yard.Creating;
        if (editing) yield return new(side ? CookingAction.Overhead : CookingAction.Side);
        if (yard.KindleId >= 0)
        {
            yield return new(CookingAction.StopKindle, yard.KindleId);
            yield break;
        }
        if (!yard.Digging && yard.Palette == null && yard.Tinder is { } wood) yield return new(CookingAction.Kindle, wood.Id);
        if (yard.Selected >= 0)
        {
            var part = yard.Parts[yard.Selected];
            if (part.Wrap) yield return new(CookingAction.Open, part.Id);
            else if (yard.Roof(part)) yield return new(CookingAction.Peek, part.Id);
            else if (!part.OnPlate && part.Suspension == 0 && part.Kind is MakeKind.Slab or MakeKind.Leaf or MakeKind.Branch or MakeKind.Stone or MakeKind.Food)
                yield return new(CookingAction.Rotate, part.Id);
            if (part.Kind != MakeKind.Food)
                yield return new(part.Kind == MakeKind.Coal && part.Placed && !yard.Wild ? CookingAction.Replace : CookingAction.Return, part.Id);
            if (!yard.Creating) yield break;
        }
        if (editing)
        {
            if (yard.Digging) yield return new(CookingAction.StopDig);
            else if (workshop && yard.RackBuilt && yard.Selected < 0) yield return new(CookingAction.Dismantle);
            else if (workshop && yard.Wild && yard.Selected >= 0 && yard.Parts[yard.Selected].Kind == MakeKind.Slab)
                yield return new(CookingAction.Edge, yard.Selected);
            else yield return new(CookingAction.Dig);
        }
        if (!yard.Digging && yard.Selected < 0 && yard.Palette == null && (!yard.Creating || yard.Tinder == null) &&
            yard.Meat is { } cut && (cut.Suspension > 0 || yard.CanHang))
        {
            yield return new(cut.Suspension switch
            {
                0 => CookingAction.Hang, 1 => CookingAction.Raise, _ => CookingAction.Lower
            }, cut.Id);
            if (cut.Suspension > 0) yield return new(CookingAction.Untie, cut.Id);
        }
        if (!editing) yield break;
        if (yard.CanUndo) yield return new(CookingAction.Undo);
        if (!yard.Wild || yard.Parts.Exists(p => p.Placed) || yard.Available(MakeKind.Soil) > 0) yield return new(CookingAction.Clear);
#endif
    }

    internal static IEnumerable<CookingChoice> Pit(MeatEarthOven pit)
    {
#if WEB
        return WebCookingHud.Choices(pit);
#else
        if (pit.Covered)
            yield return new(pit.Highlight ? CookingAction.StopUncover : CookingAction.Uncover);
        else if (!pit.Dug)
            yield return new(pit.Highlight ? CookingAction.StopDigPit : CookingAction.DigPit);
        else if (pit.Vacant || pit.Wrapped)
            yield return new(pit.Wrapped ? CookingAction.ReturnWrap : CookingAction.ReturnLeaf);
        else if (pit.OnLeaf && !pit.Opened)
        {
            yield return new(CookingAction.TurnLeaf, Grain: pit.Grain, TooWide: pit.Size.X > .16f);
            yield return new(CookingAction.ToRock, Grain: pit.Grain);
        }
#endif
    }

    // Only reached after the current enabled choice has been re-checked on release.
    internal static void Apply(CookingChoice choice, MeatScene scene, MeatPole? pole, MeatFastForward speed,
        MeatChat chat, int tick, MeatSound? sound)
    {
        switch (choice.Action)
        {
            case CookingAction.DigPit:
            case CookingAction.StopDigPit:
            case CookingAction.Uncover:
            case CookingAction.StopUncover:
                scene.Earth!.Arm(); sound?.Button(); break;
            case CookingAction.ReturnLeaf:
            case CookingAction.ReturnWrap:
                scene.Earth!.Back(); sound?.PickGreens(); break;
            case CookingAction.TurnLeaf:
                var pit = scene.Earth!;
                if (pit.Put(choice.Grain, true)) sound?.PickGreens();
                else sound?.Cannot();
                break;
            case CookingAction.Spin:
            case CookingAction.StopSpin:
                if (pole != null) Spin(pole, choice.Action == CookingAction.Spin, chat, tick, sound);
                break;
            case CookingAction.Fast:
            case CookingAction.Normal:
                if (speed.Active != (choice.Action == CookingAction.Fast)) speed.Toggle();
                sound?.Button();
                break;
            default: ApplyYard(scene.Make!, choice, chat, tick, sound); break;
        }
    }

    internal static void Spin(MeatPole pole, bool active, MeatChat chat, int tick, MeatSound? sound)
    {
        pole.Auto = active;
        if (active) chat.Tell(MeatChat.About.Roll, tick);
        sound?.Button();
    }

    private static void ApplyYard(MeatMake yard, CookingChoice choice, MeatChat chat, int tick, MeatSound? sound)
    {
        switch (choice.Action)
        {
            case CookingAction.Kindle: yard.StartRubbing(choice.Part); break;
            case CookingAction.StopKindle: yard.StopRubbing(); break;
            case CookingAction.Open: yard.OpenLeaf(choice.Part, chat, tick, sound); return;
            case CookingAction.Peek: yard.Peek(false); return;
            case CookingAction.Dig:
            case CookingAction.StopDig: yard.Arm(); return;
            case CookingAction.Undo: yard.Undo(); return;
            case CookingAction.Clear: yard.Clear(); return;
            case CookingAction.Rotate: yard.Turn(); break;
            case CookingAction.Return:
            case CookingAction.Replace: yard.Back(); break;
            case CookingAction.Hang:
#if WEB
            case CookingAction.Lower:
            case CookingAction.Raise:
            case CookingAction.Untie: yard.Suspend(choice); break;
#else
            case CookingAction.Lower: yard.Suspend(1); break;
            case CookingAction.Raise: yard.Suspend(2); break;
            case CookingAction.Untie: yard.Suspend(0); break;
#endif
            default: throw new ArgumentOutOfRangeException(nameof(choice));
        }
        sound?.Button();
    }
}
