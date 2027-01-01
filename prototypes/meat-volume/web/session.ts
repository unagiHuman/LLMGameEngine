// Wire values shared with WebProgress.cs. Each event returns one snapshot
// synchronously, even when several controls are handled in the same frame.
const enum SessionEvent {
  Reset = 0, Resume = 1, Offer = 2, Plate = 3, Finish = 4,
  Reveal = 5, Advance = 6, Review = 7
}
const enum SessionCue { None = 0, Farewell = 1, WideView = 2, Stages = 3 }
const enum SessionFlag {
  Offering = 1, Scored = 2, PlatterShot = 4, Results = 8, BroadcastOver = 16
}
const enum Route { Bench = 1, Deer = 2 }

const enum ResultButton {
  Workshop=1, Resume=2, Review=4, CloseReview=8, Photo=16, SameForest=32,
  OtherForest=64, Album=128, Restart=256
}

class GameSession {
  resultMenu(album: number, workshop: number) {
    if (!this.results) return 0;
    const reviewing = this.reviewAt >= 0;
    let buttons = ResultButton.Resume | ResultButton.SameForest | ResultButton.OtherForest;
    buttons |= reviewing ? ResultButton.CloseReview | ResultButton.Restart : ResultButton.Review;
    if (album) {
      buttons |= ResultButton.Photo;
      if (reviewing) buttons |= ResultButton.Album;
      else if (workshop) buttons |= ResultButton.Workshop;
    }
    return buttons;
  }

  readonly interaction = new GameInteraction();
  readonly hunt = new HuntRules(this.interaction);
  get finishing() { return this.ending >= 0; }
  get offering() { return this.offered && this.plated > 0 && !this.finishing; }
  private plated = 0;
  private offered = false;
  private ending = -1;
  private scored = false;
  private platterShot = false;
  get showingPlatter() { return this.platterShot; }
  private reviewAt = -1;
  private static readonly broadcastEnd = 520;

  // The camera duration comes from the scene. Hold the wide shot for 90 frames.
  private revealAt = 0;

  private resume() {
    // The plate survives Resume. Recounting it must not offer completion again.
    this.offered = this.scored = this.platterShot = false;
    this.ending = this.reviewAt = -1;
    this.revealAt = 0;
  }

  private advance(chosen: boolean): SessionCue {
    if (this.ending < 0) return SessionCue.None;
    switch (++this.ending) {
      case 170: case 330: return SessionCue.Farewell;
      case 230: if (!this.scored) return SessionCue.WideView; break;
      case GameSession.broadcastEnd: if (chosen && !this.scored) return SessionCue.Stages; break;
    }
    return SessionCue.None;
  }

  private get results() { return this.scored && this.ending >= this.revealAt; }

  dispatch(event: SessionEvent, value: number, heap: Int32Array, at: number): number {
    let response = 0;
    switch (event) {
      case SessionEvent.Reset:
        this.plated = 0;
        this.resume();
        break;
      case SessionEvent.Resume:
        this.resume();
        break;
      case SessionEvent.Offer:
        this.offered = value !== 0;
        break;
      case SessionEvent.Plate:
        if (value > this.plated) {
          this.offered = true;
          response = 1;
        } else if (value === 0) this.offered = false;
        this.plated = value;
        break;
      case SessionEvent.Finish:
        // Negative duration means the older broadcast without a scored dish.
        this.offered = false;
        this.scored = value >= 0;
        this.platterShot = value > 0;
        this.revealAt = this.platterShot ? value + 90 : 24;
        this.reviewAt = -1;
        this.ending = 0;
        break;
      case SessionEvent.Reveal:
        if (this.scored) this.ending = Math.max(this.ending, this.revealAt);
        break;
      case SessionEvent.Advance:
        response = this.advance(value !== 0);
        break;
      case SessionEvent.Review:
        if (this.results) this.reviewAt = value;
        break;
      default: throw new Error('Unknown session event ' + event);
    }

    heap[at] = this.plated;
    heap[at + 1] = this.ending;
    heap[at + 2] = this.reviewAt;
    heap[at + 3] = (this.offering ? SessionFlag.Offering : 0)
      | (this.scored ? SessionFlag.Scored : 0)
      | (this.platterShot ? SessionFlag.PlatterShot : 0)
      | (this.results ? SessionFlag.Results : 0)
      | (!this.scored && this.ending >= GameSession.broadcastEnd ? SessionFlag.BroadcastOver : 0);
    return response;
  }

  // The same transition supplies the forest preview and the next launch.
  forest(current: number, same: boolean): number {
    if (same) return current;
    switch (current) {
      case 1: return 2;
      case 2: return 4;
      case 4: return 3;
      default: return 1;
    }
  }

  routes(hasDeer: boolean, back: boolean, astray: boolean, atDeer: boolean, selecting: boolean): number {
    if (!hasDeer && !back && !astray) return 0;
    if ((back || astray) && !atDeer && hasDeer && !selecting) return Route.Bench | Route.Deer;
    return back || !hasDeer ? Route.Bench : Route.Deer;
  }
}
