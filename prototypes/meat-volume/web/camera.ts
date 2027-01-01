// View order matches WebCamera. The scene uses this pose for picking before
// the renderer consumes the resulting view matrix. Never advance on draw.
const enum CameraGesture { Cancel=1, Pinch=2, Busy=4, Zoom=8, Turn=16, Pan=32, Map=64 }
const enum CameraFact {
  Flow=1, Still=2, Busy=4, Looking=8, Blocked=16, Roam=32, Map=64, Pair=128
}

class GameCamera {
  constructor(private readonly session: GameSession) {}

  duration(around: number, yaw: number) {
    return !around ? 20 : Math.abs(yaw) > 1.75 ? 32 : 26;
  }

  // Each pose contains yaw, pitch, distance, and the xyz target. An interrupted
  // flight requests the exact end pose, without taking another simulation step.
  project(data: Float32Array, base: number, elapsed: number, duration: number) {
    const done = elapsed >= duration;
    const p = done ? 1 : elapsed / duration;
    const t = this.session.showingPlatter ? p*p*(3 - 2*p) : 1 - (1-p)*(1-p);
    for (let i = base; i < base + 6; i++)
      data[i] = done ? data[i+6] : data[i]*(1-t) + data[i+6]*t;
    return done ? 1 : this.session.showingPlatter ? 0 : 2;
  }

  // Check takeover before cancellation, then re-evaluate camera access with
  // the freed hand. A held object can block roaming until cancellation.
  contact(f: CameraFact, age: number, afterCancel: number) {
    if (!(f & CameraFact.Pair)) return f & CameraFact.Busy ? 0 : CameraGesture.Busy;
    if (!afterCancel && !(f & (CameraFact.Busy | CameraFact.Looking | CameraFact.Blocked)) &&
        ((f & CameraFact.Still) || age < (f & CameraFact.Flow ? 7 : 12))) return CameraGesture.Cancel;
    if ((f & CameraFact.Looking) && (f & (CameraFact.Roam | CameraFact.Map))) return CameraGesture.Pinch;
    return f & CameraFact.Busy ? 0 : CameraGesture.Busy;
  }

  pinch(f: CameraFact, width: number, next: number, rotation: number) {
    if (!(f & (CameraFact.Roam | CameraFact.Map))) return 0;
    let action = f & CameraFact.Roam ? CameraGesture.Pan : CameraGesture.Map;
    if (width > Math.fround(.02) && next > Math.fround(.02)) action |= CameraGesture.Zoom;
    if ((f & CameraFact.Roam) && width > Math.fround(.08) && Math.abs(rotation) < .5) action |= CameraGesture.Turn;
    return action;
  }
}
