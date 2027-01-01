// Same controller in the page and the simulation worker. WASM owns the
// geometry of one stage. It never schedules another frame or stage itself.
const enum FramePhase { Input, Controls, Advance, Present, Simulate, Restart }
const enum FrameFact {
    Preparing=1, Leaving=2, Next=4, Exit=8, Reading=16, Chosen=32, Choosing=64,
    Free=128, Hunt=256, Reset=512, Night=1024, Mute=2048, Wheel=4096, Pointer=8192
}
const enum FrameCommand {
    Discard=1, CloseBook=2, Choose=4, Stages=8, Interrupt=16,
    Camp=32, Night=64, Meat=128, Mute=256
}
type ExecutePhase = (phase: FramePhase, argument: number) => number;

class GameLoop {
  private last = 0;
  private debt = 0;

  private remaining = -1;

  private controls(f: FrameFact) {
    let action = 0;
    if (f & FrameFact.Leaving) {
      if (this.remaining < 0) this.remaining = f & FrameFact.Next ? 3 : 0;
      if (this.remaining-- === 0) return -1;
      action |= FrameCommand.Discard;
    } else if (f & FrameFact.Exit) {
      if (f & FrameFact.Reading) action |= FrameCommand.CloseBook;
      else if ((f & FrameFact.Chosen) && !(f & FrameFact.Choosing))
        action |= (f & FrameFact.Free) && !(f & FrameFact.Hunt) ? FrameCommand.Choose : FrameCommand.Stages;
      else return -1;
    }
    if ((f & (FrameFact.Exit | FrameFact.Reset | FrameFact.Wheel)) ||
        (!(action & FrameCommand.Discard) && (f & FrameFact.Pointer))) action |= FrameCommand.Interrupt;
    if (f & FrameFact.Reset)
      action |= f & FrameFact.Free ? FrameCommand.Camp : f & FrameFact.Night ? FrameCommand.Night : FrameCommand.Meat;
    if (f & FrameFact.Mute) action |= FrameCommand.Mute;
    return action;
  }

  frame(execute: ExecutePhase): -1 | 0 | 1 | 2 {
    const input = execute(FramePhase.Input, 0);
    if (input < 0) return -1;
    if (input & FrameFact.Preparing) return 2;
    const controls = this.controls(input);
    if (controls < 0) {
      this.remaining = -1;
      this.last = this.debt = 0;
      return execute(FramePhase.Restart, 0) < 0 ? -1 : 1;
    }
    if (execute(FramePhase.Controls, controls) < 0) return -1;
    const paused = execute(FramePhase.Advance, 0);
    if (paused < 0) return -1;
    // Time in 60 Hz solver steps. Limit catch-up after backgrounding.
    const now = performance.now();
    this.debt = Math.min(2.5, this.debt + (this.last ? (now - this.last) * .06 : 1));
    this.last = now;
    const steps = Math.floor(this.debt + .02);
    this.debt -= steps;
    // Snapshot before mutation, exactly as in the native producer/solver order.
    if (execute(FramePhase.Present, 0) < 0) return -1;
    return execute(FramePhase.Simulate, paused ? 0 : steps) < 0 ? -1 : 0;
  }
}
