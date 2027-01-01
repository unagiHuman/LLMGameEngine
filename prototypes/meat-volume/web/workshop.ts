// The active simulation owns one workshop, both in the worker and in sync mode.
// WebWorkshop.cs consumes a snapshot after each event. It never edits this state.
const enum WorkshopEvent {
  Snapshot, Enter, Clear, Select, Palette, Dig, StopDig, Details, Snap, Thermal,
  Height, Committed, Begin, Take, Pick, Stroke, Release, Adjust, DigStroke, HideHeat
}
const enum ReleaseKind { Cancel, Palette, TakeFood, Select, Open, Place, Miss, Rock }
const enum ReleaseFact { Valid=1, Workspace=2, Wrapped=4, Rock=8, Seat=16 }
const enum EditTool {
  Menu=1, Heat=2, Height=4, Snap=8, Confirm=16, Materials=32, Plans=64,
  Ball=128, Precision=256, Layer=512
}
const enum SelectionFact {
  Busy=1, Placed=2, Wrapped=4, Tied=8, InFire=16, Plate=32, Dry=64, Suspended=128
}
const enum SeatChoice { Surface, Gap, Fire, Tripod, None }
const enum SeatRequest { Pointer, Alternate, FoodLayers }
const enum Adjustment { Mode, Step, Minus, Plus, Absolute, Left, Right, Up, Down, Axis, Reset }

const enum HistoryOp { Push, Pop, Clear, Probe, Turn }
interface WorkshopLayout {
  grain: number; version: number; leafAndFlip: number;
  parts: Int32Array; grid: Float32Array; origin: Float32Array;
}

const enum StartFact { Kindle=1, Loaded=2, Blocked=4, Hit=8, Soil=16, Finger=32, Wild=64, Food=128, Placed=256, NearFire=512 }
const enum StartAction { Ignore, Rub, Block, Palette, Pick, Dig, Assist, Scoop, Probe, Offset }

const enum StrokeDecision { Preview=1, Dig=2, Commit=4 }
const enum HintFact {
  Plans=1, Pending=2, Tripod=4, Landing=8, Gap=16, Kindle=32, Moving=64,
  Wrapped=128, LeafTooSmall=256, Ghost=512, Wrap=1024, Miss=2048, Edit=4096,
  Hidden=8192, Covered=16384, Spatial=32768
}
const enum EditorAdvice {
  Site, Plans, Thermal, TripodMissing, TripodSeat, GapSeat, Blocked, Seat, Rub, Dig,
  OpenLeaf, Small, Outside, Wrap, Gap, Stack, Place, Miss, Hidden, Under, Spatial,
  Move, Details, Rotate, Coal, Stone, Slab, Branch, Leaf, Spread, Soil
}

class Workshop {
  advice(f: HintFact, above: number) {
    if (f & HintFact.Plans) return EditorAdvice.Plans;
    if (f & HintFact.Pending) {
      if (f & HintFact.Tripod) return f & HintFact.Landing ? EditorAdvice.TripodSeat : EditorAdvice.TripodMissing;
      if (f & HintFact.Gap) return EditorAdvice.GapSeat;
      return f & HintFact.Landing ? EditorAdvice.Seat : EditorAdvice.Blocked;
    }
    if (f & HintFact.Kindle) return EditorAdvice.Rub;
    if (this.digging) return EditorAdvice.Dig;
    if (f & HintFact.Moving) {
      if (f & HintFact.Wrapped) return EditorAdvice.OpenLeaf;
      if (this.snap && (f & HintFact.LeafTooSmall)) return EditorAdvice.Small;
      if (!(f & HintFact.Ghost)) return EditorAdvice.Outside;
      if (f & HintFact.Wrap) return EditorAdvice.Wrap;
      if (f & HintFact.Gap) return EditorAdvice.Gap;
      return above > Math.fround(.025) ? EditorAdvice.Stack : EditorAdvice.Place;
    }
    if (f & HintFact.Miss) return EditorAdvice.Miss;
    if (this.thermal && this.palette < 0) return EditorAdvice.Thermal;
    if (f & HintFact.Edit) {
      if (!this.details && !(f & HintFact.Spatial)) {
        if (f & HintFact.Hidden) return EditorAdvice.Hidden;
        if (f & HintFact.Covered) return EditorAdvice.Under;
      }
      if (this.translating) return EditorAdvice.Move;
      if (f & HintFact.Spatial) return EditorAdvice.Spatial;
      return this.details ? EditorAdvice.Details : EditorAdvice.Rotate;
    }
    switch (this.palette) {
      case -1: return EditorAdvice.Site;
      case MaterialKind.Coal: return EditorAdvice.Coal;
      case MaterialKind.Stone: return EditorAdvice.Stone;
      case MaterialKind.Slab: return EditorAdvice.Slab;
      case MaterialKind.Branch: return EditorAdvice.Branch;
      case MaterialKind.Leaf: return this.snap ? EditorAdvice.Leaf : EditorAdvice.Spread;
      default: return EditorAdvice.Soil;
    }
  }

  // Delay expensive picking until the gesture actually needs a target.
  start(phase: number, f: StartFact) {
    if (phase === 0) {
      if (f & StartFact.Kindle) return StartAction.Rub;
      if (f & StartFact.Loaded) return StartAction.Ignore;
      if (f & StartFact.Blocked) return StartAction.Block;
      return this.palette >= 0 ? StartAction.Palette : StartAction.Pick;
    }
    if (f & StartFact.Hit) {
      const keep = this.active || ((f & StartFact.Wild) && (f & StartFact.Food));
      return keep && (f & StartFact.Placed) ? StartAction.Offset : StartAction.Pick;
    }
    if (phase === 1) {
      if (this.digging && (f & StartFact.Soil)) return StartAction.Dig;
      if (f & StartFact.Finger) return StartAction.Assist;
    }
    if (phase === 2 && !(f & StartFact.Wild) && (f & StartFact.NearFire)) return StartAction.Scoop;
    return this.active && this.thermal ? StartAction.Probe : StartAction.Ignore;
  }

  private active = false;
  private selected = -1;
  private previous = -1;
  private inside = -1;
  private palette = -1;
  private fromButton = false;
  private moved = false;
  private digging = false;
  private snap = true;
  private details = false;
  private translating = false;
  private axis = 0;
  private turnStep = 15;
  private moveStep = 10;
  private thermal = 0;
  private height = 0;
  private readonly heights = [6, 12, 20, 30, -4, 2];

  get creating() { return this.active; }
  get selection() { return this.selected; }
  get diggingSoil() { return this.digging; }
  get usingTool() { return this.digging || this.palette >= 0; }
  get showingDetails() { return this.details; }
  get showingHeat() { return this.thermal !== 0; }

  private readonly history: WorkshopLayout[] = [];
  private turnPart = -1;
  private turnRevision = -1;

  // PartState contains 20 words. Copy the mixed float/int payload bit for bit.
  // Only the current gesture may share an undo entry with the previous update.
  layout(op: HistoryOp, a: number, b: number, c: number, heap: Int32Array, floats: Float32Array,
         parts: number, grid: number, cells: number, origin: number, count: number, result: number) {
    const last = this.history.at(-1);
    switch (op) {
      case HistoryOp.Clear:
        this.history.length = 0;
        this.turnPart = -1;
        return 0;
      case HistoryOp.Turn: {
        const group = c && this.turnPart === a && this.turnRevision === b;
        this.turnPart = a;
        this.turnRevision = b + 1;
        return +group;
      }
      case HistoryOp.Probe:
        // -2 blocked, -1 ready, otherwise check this grain for serving.
        if (!last) return -2;
        if (last.grain < 0 || a >= 0) return -1;
        return last.version === b ? last.grain : -2;
      case HistoryOp.Push:
        if (this.history.length === 32) this.history.shift();
        this.history.push({grain:a, version:b, leafAndFlip:c,
          parts:heap.slice(parts,parts+20*count), grid:floats.slice(grid,grid+cells),
          origin:floats.slice(origin,origin+3)});
        return 0;
      case HistoryOp.Pop: {
        if (!last || last.parts.length !== 20*count || last.grid.length !== cells)
          throw new Error('Workshop layout mismatch');
        // Preserve heat except when restoring a different fuel state. Soot
        // belongs to the live simulation and is never in a layout.
        for (let i=0;i<last.parts.length;i+=20) {
          const flags = last.parts[i+4];
          const dry = (flags & 2) && last.parts[i+6] <= 0;
          if (last.parts[i+5] !== MaterialKind.Coal || (!dry && !((flags ^ heap[parts+i+4]) & 1)))
            last.parts[i+6] = heap[parts+i+6];
        }
        heap.set(last.parts,parts);
        floats.set(last.grid,grid);
        floats.set(last.origin,origin);
        heap[result] = last.grain;
        heap[result+1] = last.leafAndFlip;
        heap[result+2] = a < 0 ? 0 : last.grain < 0 ? 1 : (last.leafAndFlip & 1) !== b ? 2 : 0;
        this.history.pop();
        return 0;
      }
      default: throw new Error('Unknown workshop history command');
    }
  }

  // Insert beneath an existing ceiling without renumbering its dependants.
  install(id: number, order: number, revision: number, onBed: boolean, orders: Int32Array) {
    if (!onBed || order > revision) return order;
    for (let i=0;i<orders.length;i++) if (i !== id && orders[i] < order) orders[i]--;
    return order-1;
  }

  // Nonnegative values identify real parts. -1 means center, -2 the tripod.
  initialTarget(tripod: boolean, hot: number, slab: number) {
    return tripod ? -2 : hot >= 0 ? hot : slab;
  }

  private clear() {
    this.selected = this.palette = this.inside = -1;
    this.digging = false;
  }

  private closePanel() {
    this.details = this.translating = this.fromButton = this.moved = false;
    this.inside = -1;
  }

  private release(part: number, kind: MaterialKind, leaf: number, flags: number): ReleaseKind {
    if (!(flags & ReleaseFact.Valid)) return ReleaseKind.Cancel;
    if (flags & ReleaseFact.Rock) return ReleaseKind.Rock;
    if (this.fromButton && !this.moved) return ReleaseKind.Palette;
    if (this.active && !(flags & ReleaseFact.Workspace)) return ReleaseKind.Cancel;
    if (!this.moved) {
      if (kind === MaterialKind.Food && !this.active) return ReleaseKind.TakeFood;
      this.selected = this.inside >= 0 ? this.inside :
        kind === MaterialKind.Food && (flags & ReleaseFact.Wrapped) ? leaf : part;
      return ReleaseKind.Select;
    }
    if (flags & ReleaseFact.Wrapped) return ReleaseKind.Open;
    return flags & ReleaseFact.Seat ? ReleaseKind.Place : ReleaseKind.Miss;
  }

  // Return an absolute pose, a signed distance in mm, or -1 for a UI-only change.
  private adjust(command: Adjustment, pose: number, value: number) {
    switch (command) {
      case Adjustment.Reset: this.axis = 0; return 0;
      case Adjustment.Axis: this.axis = (this.axis + 1) % 3; return -1;
      case Adjustment.Mode: this.translating = !this.translating; return -1;
      case Adjustment.Step: {
        const next = (steps: number[], step: number) => steps[(steps.indexOf(step) + 1) % steps.length];
        if (this.translating) this.moveStep = next([10,5,1], this.moveStep);
        else this.turnStep = next([15,5,1,45], this.turnStep);
        return -1;
      }
      case Adjustment.Left: case Adjustment.Up: return -this.moveStep;
      case Adjustment.Right: case Adjustment.Down: return this.moveStep;
      case Adjustment.Absolute: case Adjustment.Plus: case Adjustment.Minus: {
        const unit = 360 ** this.axis;
        const angle = Math.floor(pose / unit) % 360;
        const next = command === Adjustment.Absolute ? value :
          (angle + 360 + (command === Adjustment.Plus ? this.turnStep : -this.turnStep)) % 360;
        return next >= 0 && next < 360 ? pose + (next - angle) * unit : -1;
      }
      default: throw new Error('Unknown placement command');
    }
  }

  handle(event: WorkshopEvent, a: number, b: number, c: number, d: number, out: Int32Array, i: number) {
    let result = 0;
    switch (event) {
      case WorkshopEvent.Snapshot: break;
      case WorkshopEvent.Enter:
        this.active = !!a;
        this.closePanel();
        this.clear();
        this.thermal = 0;
        break;
      case WorkshopEvent.Clear: this.clear(); break;
      case WorkshopEvent.Select: this.selected = a; break;
      case WorkshopEvent.Palette: {
        if (!this.active || !b || c) break;
        const next = this.palette === a ? -1 : a;
        this.clear();
        this.palette = next;
        result = 1;
        break;
      }
      case WorkshopEvent.Dig: {
        const digging = !this.digging;
        this.clear();
        this.digging = digging;
        break;
      }
      case WorkshopEvent.StopDig: this.digging = false; break;
      case WorkshopEvent.Details: this.details = !this.details; this.translating = false; break;
      case WorkshopEvent.Snap: if (!a) this.snap = !this.snap; break;
      case WorkshopEvent.Thermal: this.thermal = (this.thermal + 1) % 3; break;
      case WorkshopEvent.Height: this.height = (this.height + 1) % this.heights.length; break;
      case WorkshopEvent.HideHeat: this.thermal = 0; break;
      case WorkshopEvent.Committed: this.selected = this.active ? a : -1; break;
      case WorkshopEvent.Begin:
        this.closePanel();
        this.previous = this.selected;
        this.selected = -1;
        break;
      case WorkshopEvent.Take:
        this.closePanel();
        this.selected = -1;
        this.digging = false;
        this.fromButton = !!a;
        this.moved = !this.fromButton;
        break;
      case WorkshopEvent.Pick:
        this.digging = false;
        this.inside = this.active && c && a === this.previous ? b : -1;
        break;
      case WorkshopEvent.Stroke:
        this.moved ||= a > (this.fromButton ? 28 : 14) ** 2;
        if (this.moved && b && !c) result = StrokeDecision.Preview;
        break;
      case WorkshopEvent.Release: result = this.release(a,b,c,d); break;
      case WorkshopEvent.Adjust: result = this.adjust(a,b,c); break;
      case WorkshopEvent.DigStroke:
        if (this.moved && a && b && (!this.active || c))
          result = StrokeDecision.Dig | (d ? StrokeDecision.Commit : 0);
        break;
      default: throw new Error('Unknown workshop event');
    }
    // Matches WorkshopSnapshot exactly. Do not retain a view of the WASM heap.
    out[i++] = this.selected;
    out[i++] = this.palette;
    out[i++] = +this.digging;
    out[i++] = +this.snap;
    out[i++] = +this.details;
    out[i++] = +this.translating;
    out[i++] = this.axis;
    out[i++] = this.turnStep;
    out[i++] = this.moveStep;
    out[i++] = +this.moved;
    out[i++] = this.thermal;
    out[i++] = this.heights[this.height];
    out[i] = +this.active;
    return result;
  }

  editable(kind: MaterialKind, facts: number) {
    return this.active && this.selected >= 0 && !!(facts & SelectionFact.Placed) &&
      !(facts & (SelectionFact.Busy | SelectionFact.Wrapped | SelectionFact.Tied |
        SelectionFact.InFire | SelectionFact.Plate | SelectionFact.Suspended)) &&
      (kind === MaterialKind.Stone || kind === MaterialKind.Slab || kind === MaterialKind.Branch ||
       kind === MaterialKind.Leaf || (kind === MaterialKind.Coal && !!(facts & SelectionFact.Dry)));
  }

  tools(wild: boolean, rubbing: boolean, placing: boolean, editable: boolean, suspended: boolean) {
    if (rubbing) return 0;
    if (placing) return EditTool.Confirm | EditTool.Snap | EditTool.Layer;
    let mask = EditTool.Materials;
    if (!wild) return mask | EditTool.Snap | (editable ? EditTool.Precision | EditTool.Ball : 0);
    mask |= EditTool.Menu;
    if (this.details) mask |= EditTool.Snap | EditTool.Heat;
    else mask |= EditTool.Plans | EditTool.Layer;
    if (this.thermal) {
      mask |= EditTool.Heat;
      if (this.selected < 0 && !suspended) mask |= EditTool.Height;
    }
    if (editable) {
      if (this.details) mask |= EditTool.Precision;
      else if (!this.thermal) mask |= EditTool.Ball;
    }
    return mask;
  }

  // The solver reports a feasible opening, never the player's preferred layer.
  // An explicit layer change or turn must not silently jump to a different one.
  seat(request: SeatRequest, kind: MaterialKind, wild: boolean, tripod: boolean,
       hasMeat: boolean, gap: boolean, under: boolean, surface: boolean) {
    if (kind === MaterialKind.Food && tripod)
      return request === SeatRequest.Alternate ? SeatChoice.None : SeatChoice.Tripod;
    if (request === SeatRequest.Alternate) {
      if (!this.active || !wild) return SeatChoice.None;
      return under ? SeatChoice.Surface : gap ? SeatChoice.Gap : SeatChoice.None;
    }
    // A new drop prefers the roof. Preserve an explicit lower choice on rotation
    // while it still fits, and fall back to the only feasible layer either way.
    if (request === SeatRequest.FoodLayers)
      return gap && (under || !surface) ? SeatChoice.Gap : surface ? SeatChoice.Surface : SeatChoice.None;
    if (!wild) return SeatChoice.Surface;
    const assist = !this.active || this.snap;
    if (kind === MaterialKind.Food) return assist ? SeatChoice.Fire : SeatChoice.Surface;
    if (kind === MaterialKind.Leaf && assist && hasMeat) return SeatChoice.Surface;
    return this.active && gap ? SeatChoice.Gap : SeatChoice.Surface;
  }
}
