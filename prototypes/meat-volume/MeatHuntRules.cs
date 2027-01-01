using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

// Wire values shared with web/hunt.ts. Keep handles and geometry in the scene.
internal enum HuntGate { Roam, Rack, Hide, Confirm, Controls, Route }
[Flags] internal enum GateFact {
  Flow = 1, Deer = 2, Nailed = 4, Ending = 8, Stripped = 16, UsedSaw = 32, Loose = 64,
  Deep = 128, Hide = 256, SawParts = 512, Unsafe = 1024, Forecast = 2048, Solving = 4096,
  Busy = 8192, Dropping = 16384, Held = 32768, Tug = 65536, Trace = 131072, Run = 262144,
  Rip = 524288, Fold = 1048576, Chop = 2097152, Flay = 4194304, Boning = 8388608,
  Turning = 16777216, Rounding = 33554432, Peeling = 67108864
}
[Flags] internal enum HuntTool { Saw = 1, Knife = 2, Accepted = 4, Changed = 8 }
internal enum ToolEvent { Reset, Choose, LowerKnife, LowerSaw, Focus }
[Flags] internal enum ToolFact { Saw = 1, Rack = 2, Cutting = 4, Leg = 8, Loose = 16 }
[Flags] internal enum CutFact {
  Leg = 1, Plan = 2, Ending = 4, Deer = 8, Running = 16, Solving = 32, Ready = 64,
  Hide = 128, UsedSaw = 256, Loose = 512, Unsafe = 1024, Parts = 2048, Guess = 4096,
  OfferSaw = 8192, Empty = 16384, Flow = 32768, Board = 65536, Skin = 131072
}
[Flags] internal enum CutChoice { Leg = 1, Cut = 2, Hide = 4, Exact = 8, Saw = 16, First = 32, Board = 64, Peel = 128 }
[Flags] internal enum MenuFact {
  Roam = 1, Placing = 2, LegHand = 4, LegCut = 8, Drawing = 16, Editor = 32,
  Yard = 64, Ready = 128, BoardKnife = 256, Armed = 512, Plan = 1024, Flying = 2048,
  Holding = 4096, Oven = 8192, Leg = 16384, Offered = 32768, Album = 65536,
  Thumb = 131072, Trace = 262144, Held = 524288, Deer = 1048576, Nailed = 2097152
}
[Flags] internal enum HuntMenu {
  Editor = 1, Main = 2, Yard = 4, Oven = 8, Meat = 16, Offer = 32, Photo = 64, Tools = 128, Lay = 256
}
[Flags] internal enum SideFact {
  Deer = 1, Nailed = 2, Ending = 4, Plan = 8, Trace = 16, Tug = 32, Run = 64, Held = 128,
  Peeling = 256, Leg = 512, LegHand = 1024, LegCut = 2048, Pull = 4096, Wild = 8192,
  Head = 16384, Flying = 32768, Skull = 65536, Rack = 131072, Pole = 262144,
  Rip = 524288, Fold = 1048576, Solving = 2097152, Raised = 4194304, Ready = 8388608
}
[Flags] internal enum SideChoice { Turn = 1, Presets = 2, Head = 4, Height = 8, Bind = 16, Mount = 32 }
[Flags] internal enum FoodFact {
  Rock = 1, Plate = 2, Grate = 4, Vacant = 8, Yard = 16, Knife = 32, Hidden = 64,
  Rack = 128, Wild = 256, Dish = 512, Pit = 1024, Maker = 2048, Pole = 4096
}
[Flags] internal enum FoodChoice {
  Maker = 1, Pit = 2, Pole = 4, Tie = 8, Extra = 16, Divide = 32, Peel = 64,
  Bind = 128, Place = 256, Bury = 512, Net = 1024, Plate = 2048, Rock = 4096,
  Turn = 8192, More = 16384, Arrange = 32768, Finish = 65536
}
[Flags] internal enum ViewFact { Wild = 1, Nailed = 2, High = 4, Pole = 8, Serving = 16, Dish = 32, Fire = 64, Rock = 128 }
internal enum Motion { Pitch, Zoom, Pan, Retain, Ground, Turn }
[Flags] internal enum MotionFact { Editor = 1, Dragging = 2, Wild = 4, Glide = 8 }

internal sealed class MeatHuntRules
{
#if WEB
    internal MeatHuntRules(MeatInteraction interaction) { Reset(); Preset(ControlKind.DeerFull); }
    internal CutChoice Cuts(CutFact f) => QueryCuts(f);
    internal HuntMenu Menu(MenuFact f) => QueryMenu(f);
    internal SideChoice Sides(SideFact f) => QuerySides(f);
    internal FoodChoice Food(FoodFact f) => QueryFood(f);
#else
    private readonly MeatInteraction interaction;
    internal MeatHuntRules(MeatInteraction interaction) => this.interaction = interaction;
#endif
    private int state;
    internal bool Saw => (state & (int)HuntTool.Saw) != 0;
    internal bool Knife => (state & (int)HuntTool.Knife) != 0;
    internal ControlKind Focus => (state >> 4) switch { 1 => ControlKind.Head, 2 => ControlKind.Tail, _ => ControlKind.DeerFull };

    internal void Reset() => state = Change(ToolEvent.Reset, 0);
    internal void LowerKnife() { if (Knife) state = Change(ToolEvent.LowerKnife, 0); }
    internal void LowerSaw() { if (Saw) state = Change(ToolEvent.LowerSaw, 0); }
    internal void Preset(ControlKind kind) => state = Change(ToolEvent.Focus,
        kind switch { ControlKind.Head => 1, ControlKind.Tail => 2, _ => 0 });
    internal HuntTool Choose(ToolFact facts)
    {
        state = Change(ToolEvent.Choose, (int)facts);
        return (HuntTool)state;
    }

#if WEB
    [DllImport("__Internal", EntryPoint = "web_hunt_gate")]
    private static extern int Gate(HuntGate op, int flags);
    internal static bool Check(HuntGate op, GateFact facts) => Gate(op, (int)facts) != 0;
    internal static bool Check(HuntGate op, MenuFact facts) => Gate(op, (int)facts) != 0;
    [DllImport("__Internal", EntryPoint = "web_hunt_change")]
    private static extern int Change(ToolEvent op, int f);
    [DllImport("__Internal", EntryPoint = "web_hunt_cuts")]
    private static extern CutChoice QueryCuts(CutFact f);
    [DllImport("__Internal", EntryPoint = "web_hunt_menu")]
    private static extern HuntMenu QueryMenu(MenuFact f);
    [DllImport("__Internal", EntryPoint = "web_hunt_sides")]
    private static extern SideChoice QuerySides(SideFact f);
    [DllImport("__Internal", EntryPoint = "web_hunt_food")]
    private static extern FoodChoice QueryFood(FoodFact f);
    [DllImport("__Internal", EntryPoint = "web_hunt_zone")]
    internal static extern int Zone(int view, ViewFact f, float distance, float beside);
    [DllImport("__Internal", EntryPoint = "web_hunt_motion")]
    internal static extern float Move(Motion op, int view, MotionFact f, float a, float b = 0);
#else
    // Mac and iOS do not load the browser session.
    private int Change(ToolEvent op, int value)
    {
        int current = state & ~(int)(HuntTool.Accepted | HuntTool.Changed);
        var facts = (ToolFact)value;
        switch (op)
        {
            case ToolEvent.Reset: return current & ~(int)(HuntTool.Knife | HuntTool.Saw);
            case ToolEvent.Focus: return (current & (int)(HuntTool.Knife | HuntTool.Saw)) | value << 4;
            case ToolEvent.LowerKnife: return current & ~(int)HuntTool.Knife;
            case ToolEvent.LowerSaw: return current & ~(int)HuntTool.Saw;
            case ToolEvent.Choose:
                if (!facts.HasFlag(ToolFact.Rack) || (facts & (ToolFact.Cutting | ToolFact.Leg)) != 0) return current;
                current |= (int)HuntTool.Accepted;
                if (Saw != facts.HasFlag(ToolFact.Saw))
                    return (current & ~(int)(HuntTool.Knife | HuntTool.Saw)) | (Saw ? 0 : (int)HuntTool.Saw) | (int)HuntTool.Changed;
                if (!Saw && !facts.HasFlag(ToolFact.Loose)) current ^= (int)HuntTool.Knife;
                break;
        }
        return current;
    }

    internal CutChoice Cuts(CutFact f)
    {
        bool Any(CutFact mask) => (f & mask) != 0;
        if (Any(CutFact.Leg) && !Any(CutFact.Plan | CutFact.Ending) && Any(CutFact.Deer)) return CutChoice.Leg;
        if (Any(CutFact.Running | CutFact.Ending | CutFact.Solving) || !Any(CutFact.Plan | CutFact.Ready)) return 0;
        if (!Any(CutFact.Plan)) return Any(CutFact.Board) ? CutChoice.Board |
            (!Any(CutFact.Flow) && Any(CutFact.Skin) ? CutChoice.Peel : 0) : 0;
        bool hide = Any(CutFact.Hide);
        if (!hide && Any(CutFact.UsedSaw) && Any(CutFact.Loose)) return 0;
        CutChoice result = hide ? CutChoice.Hide : 0;
        if ((!Any(CutFact.Flow) || !hide) && !Any(CutFact.Unsafe) && (!Saw || Any(CutFact.Parts))) result |= CutChoice.Cut;
        if (Any(CutFact.Flow) && !hide && Any(CutFact.Guess)) result |= CutChoice.Exact;
        if (Any(CutFact.OfferSaw) && !Saw && !hide) result |= CutChoice.Saw | (Any(CutFact.Empty) ? CutChoice.First : 0);
        return result;
    }

    internal HuntMenu Menu(MenuFact f)
    {
        bool Any(MenuFact mask) => (f & mask) != 0;
        if (!Any(MenuFact.Roam) || Any(MenuFact.Placing | MenuFact.LegHand | MenuFact.LegCut | MenuFact.Drawing)) return 0;
        if (Any(MenuFact.Editor)) return HuntMenu.Editor;
        var result = HuntMenu.Main;
        if (Any(MenuFact.Deer) && Any(MenuFact.Nailed)) result |= HuntMenu.Tools;
        if (Any(MenuFact.BoardKnife) || Knife && Any(MenuFact.Deer)) result |= HuntMenu.Lay;
        if (Any(MenuFact.Album) && (!Any(MenuFact.Thumb) || interaction.Selected < 0 &&
            !Any(MenuFact.Plan | MenuFact.Trace | MenuFact.Leg | MenuFact.Ready | MenuFact.BoardKnife | MenuFact.Held))) result |= HuntMenu.Photo;
        if (interaction.Selected >= 0) return result | HuntMenu.Meat;
        if (Any(MenuFact.Yard) && !Knife && !Any(MenuFact.Ready | MenuFact.BoardKnife | MenuFact.Armed |
            MenuFact.Plan | MenuFact.Flying | MenuFact.Holding)) result |= HuntMenu.Yard;
        if (Any(MenuFact.Oven)) result |= HuntMenu.Oven;
        if (Any(MenuFact.Offered) && !Any(MenuFact.Plan | MenuFact.Ready | MenuFact.Leg) && interaction.Contact < 0) result |= HuntMenu.Offer;
        return result;
    }

    internal SideChoice Sides(SideFact f)
    {
        bool Any(SideFact mask) => (f & mask) != 0;
        if (!Any(SideFact.Deer) || !Any(SideFact.Nailed) || interaction.Selected >= 0 ||
            Any(SideFact.Ending | SideFact.Plan | SideFact.Trace | SideFact.Tug | SideFact.Run | SideFact.Held |
                SideFact.Peeling | SideFact.Leg | SideFact.LegHand | SideFact.LegCut | SideFact.Pull)) return 0;
        bool focus = Any(SideFact.Wild) && Any(SideFact.Head);
        if (!focus && (Knife || Saw)) return 0;
        SideChoice result = !Knife && !Saw && !interaction.Manual && !Any(SideFact.Flying) ? SideChoice.Turn : 0;
        if (focus) result |= SideChoice.Presets | (Any(SideFact.Skull) ? SideChoice.Head : 0);
        else if (Any(SideFact.Head)) result |= SideChoice.Height;
        if (!Any(SideFact.Rip | SideFact.Fold | SideFact.Solving | SideFact.Raised | SideFact.Ready))
        {
            if (Any(SideFact.Wild)) { if (!Knife && !Saw && Any(SideFact.Rack)) result |= SideChoice.Bind; }
            else if (Any(SideFact.Pole)) result |= SideChoice.Mount;
        }
        return result;
    }

    internal FoodChoice Food(FoodFact f)
    {
        bool Any(FoodFact mask) => (f & mask) != 0;
        if (Any(FoodFact.Maker)) return FoodChoice.Maker;
        if (Any(FoodFact.Pit)) return FoodChoice.Pit;
        if (Any(FoodFact.Pole)) return FoodChoice.Pole;
        if (interaction.Knot) return FoodChoice.Tie;
        bool rock = Any(FoodFact.Rock), plate = Any(FoodFact.Plate), knife = Any(FoodFact.Knife);
        bool room = Any(FoodFact.Vacant) || rock && Any(FoodFact.Yard);
        if (rock && interaction.Extra) return FoodChoice.Extra | (room && !knife ? FoodChoice.Divide : 0) |
            (Any(FoodFact.Hidden) ? FoodChoice.Peel : 0);
        var result = plate ? FoodChoice.Finish : FoodChoice.Plate;
        if ((rock || plate) && Any(FoodFact.Rack)) result |= FoodChoice.Bind;
        else if (rock && Any(FoodFact.Yard)) result |= FoodChoice.Place;
        if (rock && Any(FoodFact.Vacant)) result |= FoodChoice.Bury;
        if ((rock || plate) && !Any(FoodFact.Wild)) result |= FoodChoice.Net;
        if (!rock) result |= FoodChoice.Rock | (Any(FoodFact.Hidden) ? FoodChoice.Peel : 0);
        if (!Any(FoodFact.Grate) && !knife && !(rock && room)) result |= FoodChoice.Divide;
        if (rock) result |= knife && !room && !Any(FoodFact.Hidden) ? FoodChoice.Turn : FoodChoice.More;
        if (plate && Any(FoodFact.Dish) && !knife) result |= FoodChoice.Arrange;
        return result;
    }
#endif
}
