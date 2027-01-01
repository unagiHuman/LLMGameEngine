// Wire values in MeatHuntRules.cs. Geometry, hit tests and cut forecasts come from the scene.
const enum HuntView { All, Deer, Work, Rock, Fire, Dish, Pole }
const enum HuntTool { Saw = 1, Knife = 2, Accepted = 4, Changed = 8 }
const enum ToolEvent { Reset, Choose, LowerKnife, LowerSaw, Focus }
const enum ToolFact { Saw = 1, Rack = 2, Cutting = 4, Leg = 8, Loose = 16 }
const enum CutFact {
  Leg = 1, Plan = 2, Ending = 4, Deer = 8, Running = 16, Solving = 32, Ready = 64,
  Hide = 128, UsedSaw = 256, Loose = 512, Unsafe = 1024, Parts = 2048, Guess = 4096,
  OfferSaw = 8192, Empty = 16384, Flow = 32768, Board = 65536, Skin = 131072
}
const enum CutChoice { Leg = 1, Cut = 2, Hide = 4, Exact = 8, Saw = 16, First = 32, Board = 64, Peel = 128 }
const enum MenuFact {
  Roam = 1, Placing = 2, LegHand = 4, LegCut = 8, Drawing = 16, Editor = 32,
  Yard = 64, Ready = 128, BoardKnife = 256, Armed = 512, Plan = 1024, Flying = 2048,
  Holding = 4096, Oven = 8192, Leg = 16384, Offered = 32768, Album = 65536,
  Thumb = 131072, Trace = 262144, Held = 524288, Deer = 1048576, Nailed = 2097152
}
const enum HuntMenu {
  Editor = 1, Main = 2, Yard = 4, Oven = 8, Meat = 16, Offer = 32, Photo = 64, Tools = 128, Lay = 256
}
const enum SideFact {
  Deer = 1, Nailed = 2, Ending = 4, Plan = 8, Trace = 16, Tug = 32, Run = 64, Held = 128,
  Peeling = 256, Leg = 512, LegHand = 1024, LegCut = 2048, Pull = 4096, Wild = 8192,
  Head = 16384, Flying = 32768, Skull = 65536, Rack = 131072, Pole = 262144,
  Rip = 524288, Fold = 1048576, Solving = 2097152, Raised = 4194304, Ready = 8388608
}
const enum SideChoice { Turn = 1, Presets = 2, Head = 4, Height = 8, Bind = 16, Mount = 32 }
const enum FoodFact {
  Rock = 1, Plate = 2, Grate = 4, Vacant = 8, Yard = 16, Knife = 32, Hidden = 64,
  Rack = 128, Wild = 256, Dish = 512, Pit = 1024, Maker = 2048, Pole = 4096
}
const enum FoodChoice {
  Maker = 1, Pit = 2, Pole = 4, Tie = 8, Extra = 16, Divide = 32, Peel = 64,
  Bind = 128, Place = 256, Bury = 512, Net = 1024, Plate = 2048, Rock = 4096,
  Turn = 8192, More = 16384, Arrange = 32768, Finish = 65536
}
const enum ViewFact { Wild = 1, Nailed = 2, High = 4, Pole = 8, Serving = 16, Dish = 32, Fire = 64, Rock = 128 }
const enum Motion { Pitch, Zoom, Pan, Retain, Ground, Turn }
const enum MotionFact { Editor = 1, Dragging = 2, Wild = 4, Glide = 8 }

const enum HuntGate { Roam, Rack, Hide, Confirm, Controls, Route }
const enum GateFact {
  Flow = 1, Deer = 2, Nailed = 4, Ending = 8, Stripped = 16, UsedSaw = 32, Loose = 64,
  Deep = 128, Hide = 256, SawParts = 512, Unsafe = 1024, Forecast = 2048, Solving = 4096,
  Busy = 8192, Dropping = 16384, Held = 32768, Tug = 65536, Trace = 131072, Run = 262144,
  Rip = 524288, Fold = 1048576, Chop = 2097152, Flay = 4194304, Boning = 8388608,
  Turning = 16777216, Rounding = 33554432, Peeling = 67108864
}

const enum AimFact { Deer=1, Side=2, Hide=4, Portion=8, Raised=16, Beside=32, Shin=64, Hit=128, Detached=256,
    Start=512, Flow=1024, Tool=2048, Miss=4096, Near=8192 }
const enum AimAction { Ignore, Trace, Edge, Pull, Consume, Tip, Carry, Look, Extend, Air }
class HuntRules {

  // A held knife consumes the stroke before any attempt to pull meat.
  aim(f: AimFact) {
    if (f & AimFact.Start) {
      if (f & AimFact.Miss) {
        if (!(f & AimFact.Tool) && (f & AimFact.Near)) return AimAction.Extend;
        return f & AimFact.Flow ? AimAction.Air : AimAction.Look;
      }
      if ((f & AimFact.Flow) && !this.knife && (f & AimFact.Tool) && !(f & AimFact.Side))
        return AimAction.Look;
      return AimAction.Ignore;
    }
    if (!(f & AimFact.Deer)) return AimAction.Ignore;
    if (this.knife) return f & AimFact.Side ? AimAction.Trace : AimAction.Ignore;
    if (f & AimFact.Hide) return AimAction.Edge;
    if (f & AimFact.Portion) return AimAction.Pull;
    if ((f & AimFact.Raised) && (f & AimFact.Side)) return AimAction.Consume;
    if (this.saw && !(f & (AimFact.Side | AimFact.Beside)) && (f & AimFact.Shin)) return AimAction.Tip;
    if (!(f & AimFact.Hit)) return AimAction.Ignore;
    return f & AimFact.Detached ? AimAction.Carry : AimAction.Trace;
  }

  edge(open: number, bare: number, finger: number, handle: number, distance: number) {
    if (open) return +(bare || handle || distance < (finger ? .022 : .015));
    return +(distance < (bare ? (finger ? .028 : .021) : (finger ? .016 : .010)));
  }

  get saw() { return !!(this.tool & HuntTool.Saw); }
  get knife() { return !!(this.tool & HuntTool.Knife); }
  private tool = 0;
  private focus = 0;
  constructor(private readonly interaction: GameInteraction) {}

  change(event: ToolEvent, f: number) {
    switch (event) {
      case ToolEvent.Reset: this.tool = 0; break;
      case ToolEvent.LowerKnife: this.tool &= ~HuntTool.Knife; break;
      case ToolEvent.LowerSaw: this.tool &= ~HuntTool.Saw; break;
      case ToolEvent.Focus: this.focus = f; break;
      case ToolEvent.Choose: {
        if (!(f & ToolFact.Rack) || (f & (ToolFact.Cutting | ToolFact.Leg))) break;
        const saw = f & ToolFact.Saw;
        if (saw !== (this.tool & HuntTool.Saw)) {
          this.tool = saw ? HuntTool.Saw : 0;
          return this.snapshot | HuntTool.Accepted | HuntTool.Changed;
        }
        if (!saw && !(f & ToolFact.Loose)) this.tool ^= HuntTool.Knife;
        return this.snapshot | HuntTool.Accepted;
      }
    }
    return this.snapshot;
  }
  private get snapshot() { return this.tool | (this.focus << 4); }

  gate(which: HuntGate, f: number): boolean {
    switch (which) {
      case HuntGate.Roam:
        return !!(f & GateFact.Flow) && !(f & (GateFact.Busy | GateFact.Dropping | GateFact.Ending |
          GateFact.Held | GateFact.Tug | GateFact.Trace | GateFact.Run | GateFact.Solving | GateFact.Rip |
          GateFact.Fold | GateFact.Chop | GateFact.Flay | GateFact.Boning | GateFact.Turning |
          GateFact.Rounding | GateFact.Peeling));
      case HuntGate.Rack:
        return !!(f & GateFact.Flow) && !!(f & GateFact.Deer) && !!(f & GateFact.Nailed) && !(f & GateFact.Ending);
      case HuntGate.Hide:
        return !!(f & GateFact.Flow) && !!(f & GateFact.Deer) && !!(f & GateFact.Nailed) &&
          !(this.tool & HuntTool.Saw) && !(f & GateFact.Stripped) && !((f & GateFact.UsedSaw) && (f & GateFact.Loose));
      case HuntGate.Confirm: {
        // The forecast may have changed since the menu was drawn.
        const deep = !!(f & GateFact.Deep), hide = !!(f & GateFact.Hide);
        if ((this.tool & HuntTool.Saw) && (hide || !(f & GateFact.SawParts))) return false;
        if (deep && ((f & GateFact.Unsafe) || ((f & GateFact.UsedSaw) && (f & GateFact.Loose)))) return false;
        return !(f & GateFact.Flow) || (deep !== hide && (!deep || (!!(f & GateFact.Forecast) && !(f & GateFact.Solving))));
      }
      case HuntGate.Controls: case HuntGate.Route:
        return !!(f & MenuFact.Roam) && !(f & (MenuFact.LegHand | MenuFact.LegCut | MenuFact.Drawing)) &&
          (which === HuntGate.Route || !(f & MenuFact.Placing));
    }
  }

  cuts(f: number) {
    if ((f & CutFact.Leg) && !(f & (CutFact.Plan | CutFact.Ending)) && (f & CutFact.Deer)) return CutChoice.Leg;
    if ((f & (CutFact.Running | CutFact.Ending | CutFact.Solving)) || !(f & (CutFact.Plan | CutFact.Ready))) return 0;
    if (!(f & CutFact.Plan)) return f & CutFact.Board ?
      CutChoice.Board | (!(f & CutFact.Flow) && (f & CutFact.Skin) ? CutChoice.Peel : 0) : 0;
    const hide = f & CutFact.Hide, saw = this.tool & HuntTool.Saw;
    if (!hide && (f & CutFact.UsedSaw) && (f & CutFact.Loose)) return 0;
    let out = hide ? CutChoice.Hide : 0;
    if ((!(f & CutFact.Flow) || !hide) && !(f & CutFact.Unsafe) && (!saw || (f & CutFact.Parts))) out |= CutChoice.Cut;
    if ((f & CutFact.Flow) && !hide && (f & CutFact.Guess)) out |= CutChoice.Exact;
    if ((f & CutFact.OfferSaw) && !saw && !hide) out |= CutChoice.Saw | (f & CutFact.Empty ? CutChoice.First : 0);
    return out;
  }

  menu(f: number) {
    if (!this.gate(HuntGate.Controls, f)) return 0;
    if (f & MenuFact.Editor) return HuntMenu.Editor;
    const selected = this.interaction.hasSelection;
    let out = HuntMenu.Main;
    if ((f & MenuFact.Deer) && (f & MenuFact.Nailed)) out |= HuntMenu.Tools;
    if ((f & MenuFact.BoardKnife) || ((this.tool & HuntTool.Knife) && (f & MenuFact.Deer))) out |= HuntMenu.Lay;
    if ((f & MenuFact.Album) && (!(f & MenuFact.Thumb) || (!selected &&
      !(f & (MenuFact.Plan | MenuFact.Trace | MenuFact.Leg | MenuFact.Ready | MenuFact.BoardKnife | MenuFact.Held))))) out |= HuntMenu.Photo;
    if (selected) return out | HuntMenu.Meat;
    if ((f & MenuFact.Yard) && !(this.tool & HuntTool.Knife) &&
      !(f & (MenuFact.Ready | MenuFact.BoardKnife | MenuFact.Armed | MenuFact.Plan | MenuFact.Flying | MenuFact.Holding))) out |= HuntMenu.Yard;
    if (f & MenuFact.Oven) out |= HuntMenu.Oven;
    if ((f & MenuFact.Offered) && !(f & (MenuFact.Plan | MenuFact.Ready | MenuFact.Leg)) && !this.interaction.touching) out |= HuntMenu.Offer;
    return out;
  }

  sides(f: number) {
    if (!(f & SideFact.Deer) || !(f & SideFact.Nailed) || this.interaction.hasSelection ||
      (f & (SideFact.Ending | SideFact.Plan | SideFact.Trace | SideFact.Tug | SideFact.Run | SideFact.Held |
        SideFact.Peeling | SideFact.Leg | SideFact.LegHand | SideFact.LegCut | SideFact.Pull))) return 0;
    const focus = (f & SideFact.Wild) && (f & SideFact.Head);
    if (!focus && this.tool) return 0;
    let out = !this.tool && !this.interaction.manual && !(f & SideFact.Flying) ? SideChoice.Turn : 0;
    if (focus) out |= SideChoice.Presets | (f & SideFact.Skull ? SideChoice.Head : 0);
    else if (f & SideFact.Head) out |= SideChoice.Height;
    if (!(f & (SideFact.Rip | SideFact.Fold | SideFact.Solving | SideFact.Raised | SideFact.Ready))) {
      if (f & SideFact.Wild) { if (!this.tool && (f & SideFact.Rack)) out |= SideChoice.Bind; }
      else if (f & SideFact.Pole) out |= SideChoice.Mount;
    }
    return out;
  }

  food(f: number) {
    if (f & FoodFact.Maker) return FoodChoice.Maker;
    if (f & FoodFact.Pit) return FoodChoice.Pit;
    if (f & FoodFact.Pole) return FoodChoice.Pole;
    if (this.interaction.tying) return FoodChoice.Tie;
    const rock = f & FoodFact.Rock, plate = f & FoodFact.Plate, knife = f & FoodFact.Knife;
    const room = (f & FoodFact.Vacant) || (rock && (f & FoodFact.Yard));
    if (rock && this.interaction.extra) return FoodChoice.Extra | (room && !knife ? FoodChoice.Divide : 0) |
      (f & FoodFact.Hidden ? FoodChoice.Peel : 0);
    let out = plate ? FoodChoice.Finish : FoodChoice.Plate;
    if ((rock || plate) && (f & FoodFact.Rack)) out |= FoodChoice.Bind;
    else if (rock && (f & FoodFact.Yard)) out |= FoodChoice.Place;
    if (rock && (f & FoodFact.Vacant)) out |= FoodChoice.Bury;
    if ((rock || plate) && !(f & FoodFact.Wild)) out |= FoodChoice.Net;
    if (!rock) out |= FoodChoice.Rock | (f & FoodFact.Hidden ? FoodChoice.Peel : 0);
    if (!(f & FoodFact.Grate) && !knife && !(rock && room)) out |= FoodChoice.Divide;
    if (rock) out |= knife && !room && !(f & FoodFact.Hidden) ? FoodChoice.Turn : FoodChoice.More;
    if (plate && (f & FoodFact.Dish) && !knife) out |= FoodChoice.Arrange;
    return out;
  }

  zone(view: HuntView, f: number, distance: number, beside: number) {
    if (f & ViewFact.Pole) return HuntView.Pole;
    if (view === HuntView.Dish && (f & ViewFact.Serving)) return HuntView.Dish;
    const deer = view === HuntView.Deer;
    if ((f & ViewFact.Nailed) && (f & ViewFact.High) && beside < Math.fround(deer ? .42 : .34) &&
        ((deer && (f & ViewFact.Wild)) || distance < Math.fround(deer ? 2.15 : 1.95))) return HuntView.Deer;
    if ((f & ViewFact.High) || distance > Math.fround(view === HuntView.All ? 2.15 : 2.35)) return HuntView.All;
    if (distance > Math.fround(view >= HuntView.Rock && view <= HuntView.Dish ? 1.45 : 1.25)) return HuntView.Work;
    if (f & ViewFact.Dish) return HuntView.Dish;
    if (!(f & ViewFact.Wild) && (f & ViewFact.Fire)) return HuntView.Fire;
    return f & ViewFact.Rock ? HuntView.Rock : HuntView.Work;
  }

  motion(op: Motion, view: HuntView, f: number, a: number, b: number) {
    const editor = f & MotionFact.Editor;
    switch (op) {
      case Motion.Pitch: return Math.max(editor ? .32 : -.20, Math.min(a, editor ? b : 1.35));
      case Motion.Zoom:
        if (editor) return f & MotionFact.Dragging ? -1 : Math.max(.72, Math.min(1.95, a));
        return Math.max(view === HuntView.Deer ? .42 : view === HuntView.Fire || view === HuntView.Pole ? .11 : .30,
          Math.min(view === HuntView.Deer && (f & MotionFact.Wild) ? 3.8 : 2.9, a));
      case Motion.Pan: return a > Math.fround(.30) ? .30 / a : 1;
      case Motion.Ground: return +(a > .50);
      case Motion.Retain: return +(!(f & MotionFact.Glide) && a > .75 && a < Math.fround(1.9) && Math.abs(b) < .5);
      case Motion.Turn: {
        let best = Math.fround(2.6), index = -1;
        for (let i = 0; i < HuntRules.stops.length; i++) {
          const delta = Math.fround(Math.fround(HuntRules.stops[i]) - a);
          const tau = Math.fround(2 * Math.PI);
          const angle = b * Math.fround(delta - Math.round(delta / tau) * tau);
          if (angle > Math.fround(.45) && angle < best) { best = angle; index = i; }
        }
        return index;
      }
    }
  }
  static readonly stops = [-1.57, .02, 1.57, 3.12];
}
