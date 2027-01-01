// Browser gameplay decisions. The scene reports geometry and carries out commands.
// Values crossing the WASM boundary match WebPlay.cs and Program.cs (All5..Pole5).
const enum ViewInput { Released=1, Ready=2, Wild=4, Travel=8, Fast=16 }
const enum ViewEffect {
  Destination=7, StopFast=8, LowerSaw=16, ForgetLine=32, VisitDeer=64,
  ClearBoard=128, LeaveEditor=256, FullDeer=512, LowerKnife=1024, ResetSelection=2048
}
const enum TapHit { Deer=1, Rock=2, Dish=4, Fire=8, Nailed=16 }
const enum SceneFact {
  Flow=1, Flying=2, Board=4, Armed=8, Ready=16, Plan=32, Held=64, Turning=128,
  Chop=256, Tug=512, Rip=1024, Holding=2048, Placing=4096, LegHand=8192, LegCut=16384,
  Twist=32768, Drawing=65536, Roam=131072, Wild=262144, Fold=524288, Flay=1048576,
  Boning=2097152, Rounding=4194304, Dropping=8388608, Busy=16777216, Cutting=33554432
}
const enum StationFact {
  PitVisible=1, Opening=2, Covered=4, Hot=8, FoodVisible=16, Dragging=32, Digging=64,
  Selected=128, Loaded=256, RackHot=512, Kindling=1024, YardVisible=2048, Faced=4096,
  PoleFaced=8192, Occupied=16384, Auto=32768, Fast=65536
}
const enum StationAction {
  Oven=1, Yard=2, Fast=4, CheckView=8, RoastView=16, RackMenu=32,
  Create=64, Visit=128, YardMenu=256, Spin=512, StopSpin=1024, Normal=2048, CoveredPit=4096
}
const enum PlateFact { None=0, Raw=1, Pole=2, FitsPole=4, FitsNet=8 }
const enum PlateAction { Count=1, Offer=2, Rock=4, Pole=8, Net=16, Blocked=32 }
const enum PressFact {
  Direct=1, Served=2, Yard=4, Oven=8, OvenHit=16, Leaf=32, Ring=64, Pole=128,
  PoleVisible=256, OnRock=512, FreeYard=1024, YardHit=2048, Food=4096, PitHit=8192
}
const enum PressAction {
  Block=1, Pick=2, Yard=4, Oven=8, Plate=16, Ring=32, Shaft=64, RockDrag=128,
  Ignore=256, Leaf=512, Look=1024, Turn=2048, Beside=4096, Carry=8192, Arrive=16384
}
const enum CancelFact { Shin=1, Holding=2, Moving=4, Grain=8, Empty=16 }
const enum CancelAction { Shin=1, Carry=2, Grain=4 }
const enum GripFact {
  Flow=1, Tap=2, Nailed=4, FromDeer=8, CrowdedNet=16, Moving=64,
  Valid=128, Held=256, Fresh=512, CanPreview=1024, Turning=2048
}
const enum GripAction {
  Ignore=1, Deer=2, Fire=4, Select=8, Flip=16, Carry=32, Unpin=64,
  Fresh=128, Work=256, Center=512, Preview=1024, AutoDrop=2048
}
const enum DropFact {
  Flow=1, Lifted=2, Dish=4, Grate=8, Fire=16, Wide=32, NearBars=64, Rock=128,
  Shaft=256, Flat=512, Wild=1024, HasPole=2048, Goal=4096,
  OnBoard=8192, Carrying=16384, Inside=32768, OverDish=65536, OnNet=131072,
  Rotating=262144, Release=524288, Prepared=1048576, Oversize=2097152, FromNet=4194304, FullPlate=8388608
}
const enum DropAction {
  Cancel=1, Dish=2, Pole=4, Grate=8, TooWide=16, Rock=32, Settle=64, ReleaseHere=128,
  Quarter=256, Watch=512, Commit=1024, Plain=2048
}
const enum StepFact {
  Flow=1, Rack=2, Hide=4, Cutting=8, Nailed=16, Tracing=32, Solving=64, Plan=128,
  Peeling=256, Held=512, Dropping=1024, Dropped=2048, Serving=4096, Quick=8192,
  Rotating=16384, Turned=32768, OnPlate=65536, OnFire=131072
}
const enum StepAction {
  LowerSaw=1, Slip=2, Work=4, PrepareLeg=8, Release=16, Plate=32, DishView=64,
  Fire=128, DishMessage=256, InspectPole=512
}
const enum StrokeFact {
  Up=1, Done=2, Still=4, Tap=8, Handle=16, Meat=32, Rolling=64, Flow=128, Hide=256,
  Peeling=512, Pulling=1024, Ripping=2048, Ripped=4096, Head=8192, Moving=16384,
  Looking=65536, Roam=131072, Plan=262144, PreviousStill=524288,
  Air=1048576, Flank=2097152, Loose=8388608
}
const enum StrokeAction {
  Cancel=1, Pan=2, Roll=4, Spin=8, Select=16, Start=32, Finish=64, Flick=128,
  Wait=256, Aim=512, Reset=1024, Orbit=2048, Fold=4096, Stow=8192, Undo=16384
}
const enum RescueFact {
  Holding=1, Cutting=2, Solving=4, Placed=8, Nailed=16, Served=32, Pole=64,
  Trimming=128, Chosen=256, Solid=512, Asleep=1024, Net=2048, Dish=4096
}
class PlayFlow {
  private view = HuntView.All;
  constructor(private readonly session: GameSession, private readonly cooking: CookingRules) {}
  private get hand() { return this.session.interaction; }
  private get tools() { return this.session.hunt; }
  private get atBench() { return this.view === HuntView.Work || this.view === HuntView.Rock || this.view === HuntView.All; }

  // Camera-only changes preserve the current cut and selection.
  observe(view: HuntView) { return this.view = view; }
  navigate(request: HuntView, f: ViewInput) {
    const to = request === HuntView.Deer && (f & ViewInput.Released) ? HuntView.Work : request;
    let effects = ViewEffect.LowerKnife | to;
    if ((f & ViewInput.Fast) && to !== HuntView.Fire && to !== HuntView.Pole) effects |= ViewEffect.StopFast;
    if (to === HuntView.Deer) effects |= ViewEffect.VisitDeer;
    else effects |= ViewEffect.LowerSaw | ViewEffect.ForgetLine;
    if (f & ViewInput.Ready) effects |= ViewEffect.ClearBoard;
    if (f & ViewInput.Travel) {
      effects |= ViewEffect.LeaveEditor | ViewEffect.ResetSelection | ViewEffect.ClearBoard | ViewEffect.ForgetLine;
      if ((f & ViewInput.Wild) && request === HuntView.Deer) effects |= ViewEffect.FullDeer;
    }
    this.view = to;
    return effects;
  }
  closer(hit: TapHit) {
    if (this.view === HuntView.All) {
      if ((hit & TapHit.Nailed) && (hit & TapHit.Deer)) return HuntView.Deer;
      if (hit & (TapHit.Rock | TapHit.Dish | TapHit.Fire)) return HuntView.Work;
    }
    if (this.view === HuntView.Work) {
      if (hit & TapHit.Dish) return HuntView.Dish;
      if (hit & TapHit.Fire) return HuntView.Fire;
    }
    return -1;
  }
  back(nailed: number) {
    return +(!this.atBench || (!nailed && this.view !== HuntView.Work));
  }
  astray(f: SceneFact, distance: number, angle: number, zoom: number) {
    return +(this.atBench && !(f & (SceneFact.Flying | SceneFact.Board)) &&
      (distance > Math.fround(.38) || angle > Math.fround(.8) || zoom > Math.fround(1.35)));
  }
  plate(f: SceneFact, food: PlateFact) {
    if (!(f & SceneFact.Flow) || this.session.finishing || (f & (SceneFact.Held | SceneFact.Turning))) return 0;
    let action = PlateAction.Count;
    if (!this.session.offering || this.hand.hasSelection || (f & (SceneFact.Board | SceneFact.Chop | SceneFact.Tug | SceneFact.Rip)) ||
        !(this.view === HuntView.Work || this.view === HuntView.Rock || this.view === HuntView.Dish)) return action;
    action |= PlateAction.Offer;
    if (!(food & PlateFact.Raw)) return action;
    if (f & SceneFact.Wild) return action | PlateAction.Rock;
    if (food & PlateFact.Pole) return action | PlateAction.Pole | (food & PlateFact.FitsPole ? 0 : PlateAction.Blocked);
    return action | PlateAction.Net | (food & PlateFact.FitsNet ? 0 : PlateAction.Blocked);
  }

  oven(f: SceneFact, s: StationFact) {
    return +(this.atBench && (s & StationFact.PitVisible) && !(s & StationFact.Opening) && !this.tools.knife &&
      !(f & (SceneFact.Flying | SceneFact.Board | SceneFact.Ready | SceneFact.Armed | SceneFact.Plan |
        SceneFact.Held | SceneFact.Turning | SceneFact.Holding | SceneFact.Placing)));
  }
  station(f: SceneFact, s: StationFact, heat: number) {
    const pit = !!this.oven(f, s), covered = pit && !!(s & StationFact.Covered);
    const yard = this.atBench && !!(s & StationFact.FoodVisible) && heat > Math.fround(.035) &&
      !(s & (StationFact.Dragging | StationFact.Digging | StationFact.Selected));
    const rack = !!(s & StationFact.Loaded) && !!(s & StationFact.RackHot) && !(s & StationFact.Kindling);
    const offered = this.plate(f, 0) & PlateAction.Offer;
    const busy = !(f & SceneFact.Flow) || !(f & SceneFact.Roam) || this.tools.knife || this.tools.saw ||
      this.hand.hasSelection || this.hand.touching || !!offered || !!(f & (SceneFact.Flying | SceneFact.Board |
      SceneFact.Armed | SceneFact.Ready | SceneFact.Placing | SceneFact.Holding | SceneFact.LegHand |
      SceneFact.LegCut | SceneFact.Plan | SceneFact.Twist | SceneFact.Drawing));
    const near = this.view === HuntView.Deer || this.view === HuntView.Work || this.view === HuntView.Rock || this.view === HuntView.Dish;
    const access = this.cooking.access(covered && !this.hand.hasSelection && !!(s & StationFact.Hot),
      busy, near, yard, !!(f & SceneFact.Wild), rack);
    let result = (pit ? StationAction.Oven : 0) | (yard ? StationAction.Yard : 0) | (covered ? StationAction.CoveredPit : 0);
    if (s & StationFact.Loaded) {
      result |= StationAction.RackMenu;
      if (this.view !== HuntView.Pole) result |= StationAction.RoastView;
    } else {
      result |= f & SceneFact.Wild ? StationAction.Create : StationAction.Visit;
      if (this.atBench && (s & StationFact.YardVisible) && !offered) result |= StationAction.YardMenu;
    }
    if (access === FireAccess.Blocked) return result;
    if (access === FireAccess.CheckView && !(s & (StationFact.Faced | StationFact.PoleFaced))) return result | StationAction.CheckView;
    if (!yard && !covered && (s & StationFact.PoleFaced) && (s & StationFact.Occupied))
      result |= s & StationFact.Auto ? StationAction.StopSpin : StationAction.Spin;
    return result | (s & StationFact.Fast ? StationAction.Normal : StationAction.Fast);
  }

  // Resolve the hit in stages so a lower priority target never starts a gesture.
  press(f: SceneFact, hit: PressFact) {
    if (f & (SceneFact.Busy | SceneFact.Dropping | SceneFact.Rip | SceneFact.Fold | SceneFact.Chop |
      SceneFact.Flay | SceneFact.Boning | SceneFact.Rounding | SceneFact.Turning | SceneFact.Held | SceneFact.Cutting))
      return PressAction.Block;
    if (!(f & SceneFact.Flow)) return 0;
    const deer = this.view === HuntView.Deer, board = f & SceneFact.Board;
    let out = (f & SceneFact.Flying) && (deer || board) ? PressAction.Arrive : 0;
    if (deer || (f & (SceneFact.Armed | SceneFact.Ready))) return out;
    out |= PressAction.Pick;
    if ((hit & PressFact.Yard) && !this.tools.knife && !(f & (SceneFact.Flying | SceneFact.Board | SceneFact.Plan))) out |= PressAction.Yard;
    if ((hit & PressFact.Oven) && (!(hit & PressFact.Direct) || (hit & PressFact.OvenHit))) out |= PressAction.Oven;
    if (this.view === HuntView.Dish && !board && (hit & PressFact.Served)) {
      out |= PressAction.Plate;
      if (!(hit & PressFact.Direct) && !this.hand.tying && this.hand.hasSelection) out |= PressAction.Ring;
    }
    if (hit & PressFact.YardHit) return out | PressAction.Ignore;
    if (hit & PressFact.PitHit) return out | PressAction.Ignore |
      ((hit & PressFact.Leaf) && !board && !(f & SceneFact.Flying) ? PressAction.Leaf : 0);
    if (!board && !(hit & (PressFact.Direct | PressFact.Ring))) out |= PressAction.Shaft;
    if (hit & PressFact.Pole) return out | (!(hit & PressFact.PoleVisible) || this.tools.knife ||
      (f & (SceneFact.Flying | SceneFact.Board | SceneFact.Placing)) ? PressAction.Look : PressAction.Turn);
    if (!(hit & PressFact.Food)) return out;
    if (board) return out | PressAction.Beside;
    if ((hit & PressFact.OnRock) && (hit & PressFact.FreeYard)) out |= PressAction.RockDrag;
    return out | PressAction.Carry;
  }

  cancel(f: CancelFact) {
    if (f & CancelFact.Shin) return CancelAction.Shin;
    if ((f & CancelFact.Holding) && (f & CancelFact.Moving)) return CancelAction.Carry;
    return (f & CancelFact.Grain) && (f & CancelFact.Empty) ? CancelAction.Grain : 0;
  }
  grip(f: GripFact, offset: number) {
    const flow = f & GripFact.Flow, tap = f & GripFact.Tap, fromDeer = f & GripFact.FromDeer;
    let out = (this.hand.fromRock && (f & GripFact.CanPreview) && !(f & GripFact.Fresh)) ? GripAction.Preview : 0;
    if ((f & GripFact.Held) || !(f & GripFact.Valid) || !(f & (GripFact.Moving | GripFact.Tap))) return out;
    if (flow && (f & GripFact.Nailed)) return tap ? GripAction.Deer : GripAction.Ignore;
    if (tap && !fromDeer) {
      if (!flow || this.view === HuntView.Deer) return GripAction.Flip;
      if ((this.view === HuntView.Work || this.view === HuntView.All) && (f & GripFact.CrowdedNet)) return GripAction.Fire;
      return GripAction.Select;
    }
    out |= GripAction.Carry;
    if (fromDeer) out |= GripAction.Unpin;
    if (this.view === HuntView.Deer || (f & GripFact.Turning)) out |= GripAction.Fresh;
    if ((!flow || (out & GripAction.Fresh)) && (this.view !== HuntView.Work || fromDeer)) out |= GripAction.Work;
    if (fromDeer || offset > Math.fround(.1)) out |= GripAction.Center;
    if (tap) out |= GripAction.AutoDrop;
    return out;
  }

  // The same surface priority drives the moving preview and the final drop.
  drop(f: DropFact, distance: number) {
    const flow = f & DropFact.Flow, release = f & DropFact.Release;
    if (f & DropFact.Prepared) {
      if ((f & DropFact.OnBoard) && !(f & (DropFact.Carrying | DropFact.OverDish)) &&
          (f & DropFact.Inside) && distance < Math.fround(.04)) return DropAction.ReleaseHere;
      if (!(f & DropFact.OnNet)) return DropAction.Settle;
      return DropAction.Settle | (!(f & DropFact.Rotating) && (f & DropFact.Oversize) ? DropAction.Quarter : 0) |
        (!(f & DropFact.FromNet) ? DropAction.Watch : 0);
    }
    if (release && !(f & DropFact.Lifted)) return DropAction.Cancel;
    if (release && !flow) return DropAction.Plain;
    let out = release && flow ? DropAction.Commit : 0;
    if (f & DropFact.Dish) return out | (!flow && (f & DropFact.FullPlate) ? DropAction.TooWide : DropAction.Dish);
    const grate = !(f & DropFact.Dish) && (f & (DropFact.Grate | DropFact.Fire));
    if (!(f & DropFact.Goal) && !(f & DropFact.Wild) && (f & DropFact.HasPole) && this.view === HuntView.Work) {
      const bars = (f & DropFact.Grate) || ((f & DropFact.Fire) && (f & DropFact.NearBars));
      if ((grate && (f & DropFact.Wide)) || (!bars && !(f & DropFact.Rock) && (f & DropFact.Shaft)))
        return out | DropAction.Pole;
    }
    if (release && (!flow || !(f & DropFact.Flat))) return out | DropAction.Plain;
    if (grate && (f & DropFact.Wide)) return out | DropAction.TooWide | (release ? DropAction.Settle : 0);
    if (grate) out |= DropAction.Grate;
    else out |= DropAction.Rock;
    if (!release) return out;
    return out | DropAction.Settle;
  }

  step(f: StepFact) {
    let out = 0;
    if (this.tools.saw && (!(f & StepFact.Rack) || (f & StepFact.Hide)) && !(f & StepFact.Cutting)) out |= StepAction.LowerSaw;
    if (!this.session.finishing) {
      out |= StepAction.InspectPole;
      if (f & StepFact.Dropped) out |= StepAction.Work;
    }
    if ((f & StepFact.Flow) && !(f & StepFact.Held)) {
      out |= StepAction.Slip;
      if (this.view === HuntView.Deer && (f & StepFact.Nailed) &&
          !(f & (StepFact.Tracing | StepFact.Cutting | StepFact.Solving | StepFact.Plan | StepFact.Peeling | StepFact.Dropping)))
        out |= StepAction.PrepareLeg;
    }
    return out;
  }
  settle(f: StepFact, frames: number, duration: number, distance: number) {
    const quick = f & StepFact.Quick;
    if (f & StepFact.Serving) return frames >= duration ? StepAction.Release : 0;
    if (frames <= 0 || ((f & StepFact.Rotating) && !(f & StepFact.Turned))) return 0;
    return (distance < Math.fround(.004) && frames > (quick ? 6 : 10)) || frames > (quick ? 48 : 170) ? StepAction.Release : 0;
  }
  landed(f: StepFact) {
    if (f & StepFact.OnPlate) return StepAction.Plate | (f & StepFact.Serving ? 0 : StepAction.DishView) |
      (f & StepFact.Flow ? 0 : StepAction.DishMessage);
    return f & StepFact.OnFire ? StepAction.Fire : 0;
  }

  shaft(f: StrokeFact, dx: number, dy: number) {
    if ((f & StrokeFact.Done) && !(f & StrokeFact.Up)) return StrokeAction.Cancel;
    if (!(f & StrokeFact.Still)) {
      if (!(f & StrokeFact.Rolling) && Math.abs(dx) * 16 > Math.abs(dy) * 9) return StrokeAction.Pan;
      return StrokeAction.Roll | (f & StrokeFact.Rolling ? 0 : StrokeAction.Start);
    }
    if (!(f & StrokeFact.Tap)) return 0;
    return f & StrokeFact.Handle ? StrokeAction.Spin : f & StrokeFact.Meat ? StrokeAction.Select : 0;
  }
  pull(f: StrokeFact, distance: number, age: number) {
    const up = f & StrokeFact.Up, long = distance >= Math.fround(.03);
    if (f & StrokeFact.Done) {
      if (up && (long || (f & StrokeFact.Moving)) && (f & StrokeFact.Flow)) return StrokeAction.Flick;
      if (!up && (f & StrokeFact.Pulling) && age < 45) return StrokeAction.Undo;
    }
    if (!up && !(f & StrokeFact.Ripping) && (f & StrokeFact.Done)) return StrokeAction.Cancel;
    if ((f & StrokeFact.Flow) && (f & StrokeFact.Hide) && (f & StrokeFact.Peeling) &&
        !(f & (StrokeFact.Pulling | StrokeFact.Still)) && distance > Math.fround(.012) && age >= 7)
      return StrokeAction.Start;
    return 0;
  }
  peel(f: StrokeFact, age: number) {
    if ((f & StrokeFact.Ripped) && age > 8 || age > (f & StrokeFact.Head ? 170 : 110)) return StrokeAction.Finish;
    return 0;
  }
  fold(f: StrokeFact, age: number) {
    if (age < 34) return 0;
    return f & StrokeFact.Loose ? StrokeAction.Stow : StrokeAction.Fold;
  }
  drag(f: StrokeFact, distance: number) {
    if (!(f & StrokeFact.Looking)) return 0;
    let result = 0;
    if (f & StrokeFact.Air) {
      if (distance <= Math.fround(.02)) {
        if (!(f & StrokeFact.Done)) return StrokeAction.Wait;
      } else if (!(f & StrokeFact.Done) || (f & StrokeFact.Up)) result |= StrokeAction.Aim;
    }
    if (!(f & StrokeFact.Still)) {
      if ((f & StrokeFact.Flow) && (f & StrokeFact.PreviousStill)) result |= StrokeAction.Reset;
      if ((f & StrokeFact.Flank) && !(f & StrokeFact.Done) && (f & (StrokeFact.Roam | StrokeFact.Plan)))
        result |= this.view === HuntView.Deer ? StrokeAction.Orbit : StrokeAction.Pan;
    }
    return result;
  }
  canRecover(f: SceneFact, hand: RescueFact) {
    return +(!(f & (SceneFact.Dropping | SceneFact.Held | SceneFact.Holding | SceneFact.Tug |
      SceneFact.Turning | SceneFact.Chop | SceneFact.Cutting)) &&
      !(hand & (RescueFact.Holding | RescueFact.Cutting | RescueFact.Solving)));
  }
  recover(f: RescueFact, grams: number, x: number, z: number, aboveBoard: number, aboveGround: number) {
    if ((f & (RescueFact.Placed | RescueFact.Nailed | RescueFact.Served | RescueFact.Pole | RescueFact.Chosen)) ||
        (!(f & RescueFact.Trimming) && grams < 2) || x < -1) return 0;
    const stranded = z < Math.fround(-.305) && aboveBoard > Math.fround(.035) && (f & RescueFact.Trimming) &&
      !(f & RescueFact.Solid) && (f & RescueFact.Asleep);
    return +(!!stranded || (aboveGround < Math.fround(.032) && !(f & (RescueFact.Net | RescueFact.Dish))));
  }
}
