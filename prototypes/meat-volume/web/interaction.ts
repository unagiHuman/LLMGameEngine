// Synchronous scene events. Wire values match MeatInteraction.cs.
// Grain ids are opaque physics handles. Never retain scene objects or callbacks.
const enum PlayEvent {
  Reset, Inspect, Select, Contact, Rock, Plate, More, Tie, Camera,
  Deer, Reveal, Press, DropPress, Sample, Button, Travel, Begin
}
const enum PlayFlag {
  Closed = 1, Extra = 2, Knot = 4, Manual = 8, FromRock = 16, Pressed = 32
}
const enum SampleFlag {
  Down = 1, Up = 2, Cancel = 4, Flow = 8, Finger = 16, Still = 32,
  Placing = 64, Moving = 128, Pit = 256, Outside = 512, Same = 1024, Known = 2048, Owner = 4096, Pending = 8192
}
const enum PlayResult {
  Still = 1, Tap = 2, Deer = 4, Reveal = 8, Place = 16, Move = 32,
  Pit = 64, Button = 128, Accept = 256, Start = 512, Pinch = 1024, Wait = 2048
}

class GameInteraction {
  private selected = -1;
  private contact = -1;
  private flags = 0;
  private onTap: PlayResult | 0 = 0;

  get hasSelection() { return this.selected >= 0; }
  get touching() { return this.contact >= 0; }
  get manual() { return !!(this.flags & PlayFlag.Manual); }
  get tying() { return !!(this.flags & PlayFlag.Knot); }
  get fromRock() { return !!(this.flags & PlayFlag.FromRock); }
  get extra() { return !!(this.flags & PlayFlag.Extra); }

  private select(grain: number) {
    this.selected = grain;
    this.flags &= ~(PlayFlag.Knot | PlayFlag.Extra);
  }

  // After switching to the camera the surviving finger has no owner.
  // Ignore replacement contacts until the last one lifts.
  private begin(input: number, count: number) {
    if (input & SampleFlag.Pending) return PlayResult.Wait;
    if ((input & SampleFlag.Known) || count >= 2) return 0;
    if (!count) return PlayResult.Start;
    return input & SampleFlag.Owner ? PlayResult.Pinch : 0;
  }

  private sample(input: number, age: number, distance: number) {
    if (input & SampleFlag.Down) {
      this.contact = -1;
      this.flags &= ~(PlayFlag.FromRock | PlayFlag.Pressed);
      this.onTap = 0;
      return PlayResult.Still;
    }
    const flow = input & SampleFlag.Flow;
    const limit = Math.fround(flow && (input & SampleFlag.Finger) ? .022 : .012);
    const still = (input & SampleFlag.Still) && distance <= limit;
    let result = still ? PlayResult.Still : 0;
    if (still && (input & SampleFlag.Up) && (flow || age < 30))
      result |= PlayResult.Tap | this.onTap;
    if (input & (SampleFlag.Up | SampleFlag.Cancel)) {
      if (flow) this.contact = -1;
      this.onTap = 0;
    }
    if (!flow) return result;
    // A material gesture keeps ownership past the edge of its starting area.
    if ((input & SampleFlag.Placing) && !(this.flags & PlayFlag.Pressed)) return result | PlayResult.Place;
    if (input & SampleFlag.Moving) return result | PlayResult.Move;
    if (input & SampleFlag.Pit) return result | PlayResult.Pit;
    if (this.flags & PlayFlag.Pressed) return result | PlayResult.Button;
    return result;
  }

  dispatch(event: PlayEvent, value: number, detail: number, distance: number, heap: Int32Array, at: number) {
    let result = 0;
    switch (event) {
      case PlayEvent.Reset:
        this.selected = this.contact = -1;
        this.flags = this.onTap = 0;
        break;
      case PlayEvent.Inspect:
        this.flags &= ~(PlayFlag.Closed | PlayFlag.Extra);
        if (this.selected >= 0) this.flags |= PlayFlag.Closed;
        break;
      case PlayEvent.Select: this.select(value); break;
      case PlayEvent.Contact: this.contact = value; break;
      case PlayEvent.Rock: this.flags |= PlayFlag.FromRock; break;
      case PlayEvent.Plate:
        this.select(value);
        this.contact = value;
        this.flags &= ~PlayFlag.Closed;
        break;
      case PlayEvent.More:
        if (value) this.flags |= PlayFlag.Extra;
        else this.flags &= ~PlayFlag.Extra;
        break;
      case PlayEvent.Tie: this.flags |= PlayFlag.Knot; break;
      case PlayEvent.Camera:
        if (value) this.flags |= PlayFlag.Manual;
        else this.flags &= ~PlayFlag.Manual;
        break;
      case PlayEvent.Travel:
        this.select(-1);
        this.flags &= ~(PlayFlag.Closed | PlayFlag.Manual);
        break;
      case PlayEvent.Deer: this.onTap = PlayResult.Deer; break;
      case PlayEvent.Reveal: this.onTap = PlayResult.Reveal; break;
      case PlayEvent.Press: this.flags |= PlayFlag.Pressed; break;
      case PlayEvent.DropPress: this.flags &= ~PlayFlag.Pressed; break;
      case PlayEvent.Begin: result = this.begin(value, detail); break;
      case PlayEvent.Sample: result = this.sample(value, detail, distance); break;
      case PlayEvent.Button:
        if (value & SampleFlag.Outside) this.flags &= ~PlayFlag.Pressed;
        if ((this.flags & PlayFlag.Pressed) && (value & SampleFlag.Up) && (value & SampleFlag.Same))
          result = PlayResult.Accept;
        if (value & (SampleFlag.Up | SampleFlag.Cancel)) this.flags &= ~PlayFlag.Pressed;
        break;
    }
    heap[at] = this.selected;
    heap[at + 1] = this.contact;
    heap[at + 2] = this.flags;
    return result;
  }
}
