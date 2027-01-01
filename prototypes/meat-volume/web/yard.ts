// Numeric values match MakeKind and CookingAction. The part ID travels with
// each action so a release on a different object still cancels the press.
const enum MaterialKind { Stone, Slab, Branch, Leaf, Coal, Soil, Food }
const enum YardAction {
  Visit = 1, Side, Overhead, Dig, StopDig, Undo, Clear, Rotate, Return, Replace,
  Open, Peek, Hang, Raise, Lower, Untie, DigPit, Uncover, StopDigPit, StopUncover, ReturnLeaf, ReturnWrap, TurnLeaf, ToRock,
  Spin, StopSpin, Fast, Normal, Clearing, Kindle, StopKindle, Assemble, Bind, Dismantle, Edge
}
const enum YardFact {
  Wild = 1, Side = 4, Undo = 32,
  Placed = 64, Soil = 128, CanHang = 256, Wrap = 512, Roof = 1024,
  OnPlate = 2048, Suspended = 4096, SelectedPlaced = 8192, Rack = 16384,
  CanAssemble = 32768, Workshop = 131072, Loaded = 262144, Adjustable = 1048576
}

// Preserve the stale-slot check for angle changes on both sides of the worker.
const rotationCount = 360 ** 3;
function displayedHandle(request: number) {
  if (request <= -1000000) return -2 - Math.floor((-1000000 - request) / (rotationCount * 2));
  return request <= -1000 ? -2 - Math.floor((-1000 - request) / 360) : request;
}

class CookingYard {
  readonly rig = cookingRig;
  readonly action = cookingAction;
  editor = new Workshop();
  private left = 0;
  private right = 0;
  private intactVersion = -1;

  reset() {
    this.editor = new Workshop();
    this.intactVersion = -1;
    this.stopRubbing();
  }

  choices(facts: number, kind: MaterialKind, wood: number, rubbing: number,
          meat: number, level: number, out: Int32Array, start: number, capacity: number): number {
    const selected = this.editor.selection;
    let at = start;
    const has = (flag: YardFact) => (facts & flag) !== 0;
    const workshop = has(YardFact.Workshop) && has(YardFact.Wild);
    const simple = workshop && !this.editor.showingDetails;
    const add = (action: YardAction, part = -1) => {
      if (simple && has(YardFact.Adjustable) && (action === YardAction.Rotate || action === YardAction.Edge)) return;
      if (simple && selected >= 0 && action === YardAction.Dig) return;
      if (workshop && !simple && action === YardAction.Undo) return;
      if (workshop && (simple || has(YardFact.Adjustable)) && action === YardAction.Clear) return;
      if (at >= start + 2 * capacity) throw new Error('Too many cooking choices');
      out[at++] = action;
      out[at++] = part;
    };
    const editing = !has(YardFact.Wild) || this.editor.creating;
    const free = !this.editor.usingTool && selected < 0;
    if (has(YardFact.Workshop) && rubbing < 0 && free && !this.editor.showingHeat) {
      if (has(YardFact.Rack)) add(YardAction.Bind);
      else if (has(YardFact.CanAssemble)) add(YardAction.Assemble);
    }
    if (editing && !has(YardFact.Loaded)) add(has(YardFact.Side) ? YardAction.Overhead : YardAction.Side);
    if (rubbing >= 0) {
      add(YardAction.StopKindle, rubbing);
      return (at - start) / 2;
    }
    if (wood >= 0 && (has(YardFact.Loaded) || !this.editor.usingTool))
      add(YardAction.Kindle, wood);
    if (has(YardFact.Loaded)) return (at - start) / 2;

    if (selected >= 0) {
      if (has(YardFact.Wrap)) add(YardAction.Open, selected);
      else if (has(YardFact.Roof)) add(YardAction.Peek, selected);
      else if (!has(YardFact.OnPlate | YardFact.Suspended) && kind !== MaterialKind.Coal && kind !== MaterialKind.Soil)
        add(YardAction.Rotate, selected);
      if (kind !== MaterialKind.Food)
        add(kind === MaterialKind.Coal && has(YardFact.SelectedPlaced) && !has(YardFact.Wild)
          ? YardAction.Replace : YardAction.Return, selected);
      if (!this.editor.creating) return (at - start) / 2;
    }
    if (editing) {
      if (this.editor.diggingSoil) add(YardAction.StopDig);
      else if (has(YardFact.Workshop) && has(YardFact.Rack) && selected < 0) add(YardAction.Dismantle);
      else if (has(YardFact.Workshop) && has(YardFact.Wild) && kind === MaterialKind.Slab) add(YardAction.Edge, selected);
      else add(YardAction.Dig);
    }
    if (free && (!this.editor.creating || wood < 0) && meat >= 0 && (level > 0 || has(YardFact.CanHang))) {
      add(level === 0 ? YardAction.Hang : level === 1 ? YardAction.Raise : YardAction.Lower, meat);
      if (level > 0) add(YardAction.Untie, meat);
    }
    if (editing) {
      if (has(YardFact.Undo)) add(YardAction.Undo);
      if (!has(YardFact.Wild) || has(YardFact.Placed | YardFact.Soil)) add(YardAction.Clear);
    }
    return (at - start) / 2;
  }

  stopRubbing() { this.left = this.right = 0; }

  // A short stroke retains progress. Only lifting after both directions lights the fire.
  rub(delta: number, valid: boolean, done: boolean, lifted: boolean) {
    if (!valid || (done && !lifted)) return -1;
    const travel = Math.fround(.17);
    this.left = Math.min(travel, Math.fround(this.left + Math.max(0, -delta)));
    this.right = Math.min(travel, Math.fround(this.right + Math.max(0, delta)));
    if (done && this.left === travel && this.right === travel) return 101;
    return Math.floor(50 * (this.left + this.right) / travel);
  }

  rememberWhole(version: number) { this.intactVersion = version; }

  wholeAvailable(meat: boolean, loaded: boolean, pieces: number, nailed: boolean, version: number) {
    return !meat && !loaded && pieces === 1 && (nailed || this.intactVersion === version);
  }

  // Geometry and heat are sampled by the simulation. Only the game decides if the deer can be tied.
  rackBlock(whole: boolean, fire: boolean, obstructed: boolean, power: number) {
    if (!whole) return 1;
    if (!fire) return 2;
    if (obstructed) return 3;
    return power < Math.fround(.08) ? 4 : 0;
  }

  rackHot(loaded: boolean, fire: boolean, prepared: boolean, receivingHeat: boolean) {
    return loaded && fire && (!prepared || receivingHeat);
  }

  tinder(loaded: boolean, hot: boolean, rackWood: number, dry: boolean,
         fire: boolean, hanging: boolean, canHang: boolean, lastWood: number) {
    const selected = this.editor.selection;
    if (loaded) return hot ? -1 : rackWood;
    if (selected >= 0) return dry ? selected : -1;
    return this.editor.creating && fire && (hanging || canHang) ? -1 : lastWood;
  }
}
