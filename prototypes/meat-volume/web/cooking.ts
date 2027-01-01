// The simulation reports temperatures and surface measurements. Cards,
// serving, chat and fast-forward all consume the same reading.
const enum CookFlag {
  Turn = 1, Ready = 2, Dark = 4, Black = 8, Rare = 16, Late = 32, Over = 64,
  Scorched = 128, Warming = 256, PlatterSteam = 512
}
const enum SpeedEvent { Cancel, Toggle, Begin, Observe, Pit, Controls }
const enum StopReason { None, Flip, Roll, Ready, Dark }
const enum FireAccess { Blocked, Allowed, CheckView }

class CookingRules {
  readonly rare = 45;
  readonly ready = 54;
  readonly late = 59;
  readonly over = 67;
  // C# uses these targets for forecasts and to count exposed faces in one pass.
  readonly limits = [this.rare, this.ready, this.late, this.over, .22, 2.6];

  read(core: number, up: number, down: number, darkest: number, black: number, brown: number) {
    return (down > Math.fround(.40) && up < Math.fround(.16) ? CookFlag.Turn : 0)
      | (core >= this.ready ? CookFlag.Ready : 0)
      | (darkest >= Math.fround(2.15) ? CookFlag.Dark : 0)
      | (black > Math.fround(.15) ? CookFlag.Black : 0)
      | (core >= this.rare ? CookFlag.Rare : 0)
      | (core >= this.late ? CookFlag.Late : 0)
      | (core >= this.over ? CookFlag.Over : 0)
      | (brown > Math.fround(.7) ? CookFlag.Scorched : 0)
      | (core >= 40 ? CookFlag.Warming : 0)
      | (core >= this.ready - 1 && core < this.late + .5 ? CookFlag.PlatterSteam : 0);
  }

  access(oven: boolean, busy: boolean, nearView: boolean, yard: boolean, wild: boolean, rack: boolean) {
    if (oven) return FireAccess.Allowed;
    if (busy || (nearView && !yard)) return FireAccess.Blocked;
    if (yard) return FireAccess.Allowed;
    return wild && !rack ? FireAccess.Blocked : FireAccess.CheckView;
  }

  private active = false;
  private ticks = 1;
  private reason = StopReason.None;
  private remaining = 0;

  private setSpeed(active: boolean) {
    this.active = active;
    this.ticks = active ? 2 : 1;
    this.reason = StopReason.None;
    this.remaining = 0;
  }

  // Previous marks belong to each physical cut, never to a screen label.
  // Record them at normal speed too, so resuming skips the same milestone.
  speed(event: SpeedEvent, a: number, b: number, c: number, heap: Int32Array, at: number) {
    let marks = 0;
    switch (event) {
      case SpeedEvent.Cancel: this.setSpeed(false); break;
      case SpeedEvent.Toggle: this.setSpeed(!this.active); break;
      case SpeedEvent.Begin:
        if (this.remaining > 0 && --this.remaining === 0) this.reason = StopReason.None;
        // a = grate present, b = occupied spit, c = safe heat solver batch size.
        this.ticks = this.active ? Math.min(a || !b ? 2 : 10, c) : 1;
        break;
      case SpeedEvent.Observe: {
        const onSpit = (c & 1) !== 0, turning = (c & 2) !== 0;
        marks = a & (CookFlag.Ready | CookFlag.Dark | (turning ? 0 : CookFlag.Turn));
        const crossed = marks & ~b;
        if (this.active && crossed) {
          this.active = false;
          this.reason = crossed & CookFlag.Dark ? StopReason.Dark :
            crossed & CookFlag.Ready ? StopReason.Ready : onSpit ? StopReason.Roll : StopReason.Flip;
          this.remaining = 120;
          // Keep this frame's already scheduled heat interval intact.
        }
        break;
      }
      case SpeedEvent.Pit:
        if (a && ((!(b & 1) && (c & 1)) || ((b & 2) && !(c & 2)))) this.setSpeed(false);
        break;
      case SpeedEvent.Controls:
        if (this.active && (!a || !b)) this.setSpeed(false);
        break;
      default: throw new Error('Unknown cooking event');
    }
    heap[at] = +this.active;
    heap[at+1] = this.ticks;
    heap[at+2] = this.reason;
    return marks;
  }
}
