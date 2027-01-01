// Numeric values match MakeKind and CookingAction. The part ID travels with
// each action so a release on a different object still cancels the press.
const enum MaterialKind { Stone, Slab, Branch, Leaf, Coal, Soil, Food }
const enum YardAction {
  Side = 2, Overhead, Dig, StopDig, Undo, Clear, Rotate, Return, Replace,
  Open, Peek, Hang, Raise, Lower, Untie, Kindle = 30, StopKindle, Assemble, Bind, Dismantle, Edge
}
const enum YardFact {
  Wild = 1, Creating = 2, Side = 4, Digging = 8, Palette = 16, Undo = 32,
  Placed = 64, Soil = 128, CanHang = 256, Wrap = 512, Roof = 1024,
  OnPlate = 2048, Suspended = 4096, SelectedPlaced = 8192, Rack = 16384,
  CanAssemble = 32768, Thermal = 65536, Workshop = 131072, Loaded = 262144
}

class CookingYard {
  private left = 0;
  private right = 0;
  private intactVersion = -1;

  reset() {
    this.intactVersion = -1;
    this.stopRubbing();
  }

  choices(facts: number, selected: number, kind: MaterialKind, wood: number, rubbing: number,
          meat: number, level: number, out: Int32Array, start: number, capacity: number): number {
    let at = start;
    const has = (flag: YardFact) => (facts & flag) !== 0;
    const add = (action: YardAction, part = -1) => {
      if (at >= start + 2 * capacity) throw new Error('Too many cooking choices');
      out[at++] = action;
      out[at++] = part;
    };
    const editing = !has(YardFact.Wild) || has(YardFact.Creating);
    const free = !has(YardFact.Digging | YardFact.Palette) && selected < 0;
    if (has(YardFact.Workshop) && rubbing < 0 && free && !has(YardFact.Thermal)) {
      if (has(YardFact.Rack)) add(YardAction.Bind);
      else if (has(YardFact.CanAssemble)) add(YardAction.Assemble);
    }
    if (editing && !has(YardFact.Loaded)) add(has(YardFact.Side) ? YardAction.Overhead : YardAction.Side);
    if (rubbing >= 0) {
      add(YardAction.StopKindle, rubbing);
      return (at - start) / 2;
    }
    if (wood >= 0 && (has(YardFact.Loaded) || !has(YardFact.Digging | YardFact.Palette)))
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
      if (!has(YardFact.Creating)) return (at - start) / 2;
    }
    if (editing) {
      if (has(YardFact.Digging)) add(YardAction.StopDig);
      else if (has(YardFact.Workshop) && has(YardFact.Rack) && selected < 0) add(YardAction.Dismantle);
      else if (has(YardFact.Workshop) && has(YardFact.Wild) && kind === MaterialKind.Slab) add(YardAction.Edge, selected);
      else add(YardAction.Dig);
    }
    if (free && (!has(YardFact.Creating) || wood < 0) && meat >= 0 && (level > 0 || has(YardFact.CanHang))) {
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

  canAssemble(wild: boolean, rack: boolean, meat: boolean, branches: number, tripod: boolean) {
    return wild && !rack && !meat && branches >= 3 && !tripod;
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

  tinder(loaded: boolean, hot: boolean, rackWood: number, selected: number, dry: boolean,
         creating: boolean, fire: boolean, hanging: boolean, canHang: boolean, lastWood: number) {
    if (loaded) return hot ? -1 : rackWood;
    if (selected >= 0) return dry ? selected : -1;
    return creating && fire && (hanging || canHang) ? -1 : lastWood;
  }
}
