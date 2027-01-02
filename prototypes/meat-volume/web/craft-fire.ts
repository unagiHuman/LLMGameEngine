// Making fire by hand, without any drawing. The bow drill follows MeatKindle.cs: rubbing heats the foot of the
// spindle and grinds off dust; enough hot dust glows by itself; breath spreads the glow until the nest flames.
// Its numbers are chosen for brisk strokes of about ten seconds, not measured.
const enum FireStep { Yard, Fluff, Twine, Split, Notch, Palm, Strike, Lens, Drill, Carry, Blow, Lay, Grow, Build }

class BowDrill {
  static readonly reach = .15;
  bow = 0; speed = 0; turn = 0; rubbing = 0;
  tip = 14; dustHeat = 14; dust = 0; ember = 0;
  air = 1; breath = 0; glow = 0; spent = false; lost = 0;
  high = 1; // where the hands are on the stalk, 1 at its top
  private idle = 0;
  private roll = 0;

  /** One moment of sawing; `to` is where the hand wants the bow, -1..1. True once there is an ember. */
  saw(dt: number, to?: number) {
    const was = this.bow, far = BowDrill.reach, fastest = 1.8 * dt;
    if (to !== undefined) {
      const want = Math.max(-1, Math.min(1, to)) * far - this.bow;
      this.bow += Math.max(-fastest, Math.min(fastest, want));
    }
    this.speed = (this.bow - was) / dt;
    this.turn += (this.bow - was) / .0085;
    return this.grind(dt);
  }

  /** The stalk between the palms: `rub` metres of the hands against each other. They wander down it as they work. */
  palm(dt: number, rub: number) {
    this.roll += (Math.max(-1.7, Math.min(1.7, rub / dt)) - this.roll) * (1 - Math.exp(-dt / .04));
    this.speed = this.high > 0 ? this.roll : 0;
    this.high = Math.max(0, this.high - Math.abs(this.speed) * dt / 2.3);
    this.turn += this.speed * dt / .012;
    return this.grind(dt);
  }

  private grind(dt: number) {
    this.rubbing += (Math.abs(this.speed) - this.rubbing) * (1 - Math.exp(-dt / .25));
    this.tip += (14 + 800 * this.rubbing - this.tip) * (1 - Math.exp(-dt / 4));
    if (this.tip > 150) this.dust += .034 * this.rubbing * Math.min(1, (this.tip - 150) / 200) * dt;
    const busy = this.rubbing > .1;
    this.dustHeat += (this.tip * (busy ? .97 : .3) - this.dustHeat) * (1 - Math.exp(-dt / (busy ? 1.2 : 5)));
    const lit = this.dust > .10 && this.dustHeat > 380 || this.ember > .5;
    this.ember = Math.max(0, Math.min(1, this.ember + (lit ? .45 : -.3) * dt));
    this.idle = this.rubbing < .06 ? this.idle + dt : 0;
    if (this.ember < 1 && !(this.ember > .5 && this.idle > .4)) return false;
    this.ember = 1;
    this.glow = .3;
    return true;
  }

  /** 1 the nest flames, -1 the ember has died, 0 neither yet. */
  blow(dt: number, held: boolean): -1 | 0 | 1 {
    if (this.air <= 0) this.spent = true;
    if (!held || this.air > .6) this.spent = false;
    const can = held && this.air > 0 && !this.spent;
    this.breath += ((can ? 1 : 0) - this.breath) * (1 - Math.exp(-dt / .12));
    this.air = Math.max(0, Math.min(1, this.air + (can ? -dt / 2.1 : dt / 1.2)));
    this.glow += (.17 * this.breath * (.6 + this.glow) - .035) * dt;
    if (this.glow >= 1) { this.glow = 1; return 1; }
    if (this.glow > .02) return 0;
    this.lost++;
    this.high = 1;
    this.glow = this.ember = this.dust = this.breath = this.idle = 0;
    this.tip = this.dustHeat = 40;
    this.air = 1;
    return -1;
  }
}

/** What has been made so far. Any order is allowed that the things themselves allow. */
class FireCraft {
  step = FireStep.Yard;
  since = 0;
  burning = 0; // seconds since the nest was laid under the twigs
  stones = 0; leaves = false; twigs = 0; wood = 0;
  fluff = 0; twine = 0; strung = false; split = 0; notch = 0;
  flame = 0; fire = 0;
  lit = false;
  drill = new BowDrill();
  way?: FireWay; // what was taken up; the yard proposes all four until then
  source = FireStep.Drill; // where the ember comes from
  pad = new SparkBed();
  sun = new SunLens();

  constructor(kit = false) {
    if (kit) { this.twine = this.split = this.notch = 1; this.strung = true; } // the bow and the board of last time
  }

  go(step: FireStep) { this.step = step; this.since = 0; }
  get ready() { return this.fluff >= 1 && this.strung && this.split >= 1 && this.notch >= 1; }
  get bed() { return this.leaves && this.twigs > 0; }

  /** What could come next. Only a proposal: it chooses the one line of advice and what shines. */
  get next() {
    if (this.stones < 6) return 'stone';
    if (!this.leaves) return 'leaves';
    if (this.twigs < 2) return 'twigs';
    if (this.fluff < 1) return 'bark';
    if (!this.way) return '';
    if (this.way === 'stone') return 'flint';
    if (this.way === 'lens') return 'lens';
    if (this.way === 'hand') return this.split < 1 ? 'billet' : this.notch < 1 ? 'board' : 'stalk';
    if (this.twine < 1) return 'fibre';
    if (!this.strung) return 'cord';
    if (this.split < 1) return 'billet';
    if (this.notch < 1) return 'board';
    return 'drill';
  }

  /** What still keeps the bow from turning. */
  get missing() {
    return this.fluff < 1 ? 'bark' : !this.strung ? (this.twine < 1 ? 'fibre' : 'cord') : this.split < 1 ? 'billet' : this.notch < 1 ? 'board' : '';
  }

  rub(amount: number) { // returns whether the work is done with this stroke
    switch (this.step) {
      case FireStep.Fluff: this.fluff = Math.min(1, this.fluff + amount / 3.2); return this.fluff >= 1;
      case FireStep.Twine: this.twine = Math.min(1, this.twine + amount / 1.1); return this.twine >= 1;
      case FireStep.Notch: this.notch = Math.min(1, this.notch + amount / .9); return this.notch >= 1;
    }
    return false;
  }
  strike() { this.split = Math.min(1, this.split + .34); return this.split >= 1; }

  /** The pad of fungus carries the ember, not the dust of a board. */
  get padded() { return this.source === FireStep.Strike || this.source === FireStep.Lens; }
  work(step: FireStep) { // one of the four ways
    this.source = step;
    this.way = step === FireStep.Palm ? 'hand' : step === FireStep.Strike ? 'stone' : step === FireStep.Lens ? 'lens' : 'bow';
    this.go(step);
  }

  advance(dt: number, bow: number | undefined, held: boolean, rub = 0) {
    this.since += dt;
    if (this.step === FireStep.Drill) {
      if (this.drill.saw(dt, bow)) this.go(FireStep.Carry);
    } else if (this.step === FireStep.Palm) {
      if (this.drill.palm(dt, rub)) this.go(FireStep.Carry);
    } else if (this.step === FireStep.Strike || this.step === FireStep.Lens) {
      const d = this.drill;
      if (this.step === FireStep.Strike) { this.pad.advance(dt); if (this.pad.caught >= 1) d.ember = Math.min(1, d.ember + .45 * dt); }
      else d.ember = this.sun.advance(dt, d.ember);
      if (d.ember >= 1) { d.glow = .3; this.go(FireStep.Carry); }
    } else if (this.step === FireStep.Blow) {
      const end = this.drill.blow(dt, held);
      if (end > 0) { this.flame = .05; this.go(FireStep.Lay); }
      if (end < 0) { this.pad = new SparkBed(); this.sun = new SunLens(); this.go(this.source); }
    } else if (this.step === FireStep.Lay) {
      this.drill.breath = 0;
      this.flame = Math.min(1, this.flame + dt / 1.4);
    } else if (this.step >= FireStep.Grow) {
      this.burning += dt;
      // Leaves and twigs carry the fire only so far. Each piece of wood lifts it further.
      const most = .46 + .18 * Math.min(3, this.wood), t = Math.min(1, this.burning / 6);
      this.fire += (most * t * t * (3 - 2 * t) - this.fire) * (1 - Math.exp(-dt / .9));
      this.flame = Math.max(0, this.flame - dt / 7);
      if (this.burning > 5) this.lit = true;
      if (this.step === FireStep.Grow && (this.wood >= 3 && this.burning > 6 || this.burning > 16)) this.go(FireStep.Build);
    }
  }
}
