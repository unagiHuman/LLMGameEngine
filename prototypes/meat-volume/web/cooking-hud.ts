// Numeric contracts shared with WebCookingHud.cs. Positions are in the same
// 1920 x 1080 space used by the canvas picker and the DOM overlay.
const enum CookSite { Hearth, Yard, Pit }
const enum OvenFact {
  Covered=1, Highlight=2, Dug=4, Vacant=8, Wrapped=16, OnLeaf=32, Opened=64,
  Hot=128, Ready=256, Cleared=512, Lined=1024, HoldingStone=2048, HasStone=4096,
  CoalA=8192, CoalB=16384, Blocked=32768
}
const enum TimerFact {
  Sample=1, Shaft=2, Rack=4, Fire=8, Brief=16, Hot=32, Head=64, Wrap=128, Hanging=256, Inside=512
}
const enum CookCaption { Hearth, Yard, Readout, Oven, Notice, Stop }
type CookBox = [number, number, number, number];

const enum OverlayFact {
  Ending=1, Creating=2, WildFood=4, Deer=8, MovingCamera=16, InFrame=32, Kindling=64,
  MovingFood=128, Loaded=256, Selected=512, Offered=1024, Busy=2048, Pole=4096, Hot=8192, Auto=16384
}
const enum RackAdvice { None, Kindle, Binding, Rack, Turning }

class CookingDisplay {
  timers(f: OverlayFact) {
    if (f & OverlayFact.Ending) return 0;
    if (!(f & OverlayFact.WildFood)) return f & OverlayFact.Creating ? 0 : 1;
    return (f & OverlayFact.InFrame) && !(f & (OverlayFact.Deer | OverlayFact.MovingCamera |
      OverlayFact.Kindling | OverlayFact.MovingFood)) ? 2 : 0;
  }

  rackAdvice(f: OverlayFact) {
    if (!(f & OverlayFact.Loaded) || (f & (OverlayFact.Ending | OverlayFact.Selected | OverlayFact.Offered)))
      return RackAdvice.None;
    if (f & OverlayFact.Kindling) return RackAdvice.Kindle;
    if (f & OverlayFact.Busy) return RackAdvice.Binding;
    if (!(f & OverlayFact.Pole) || !(f & OverlayFact.Hot)) return RackAdvice.Rack;
    return f & OverlayFact.Auto ? RackAdvice.Turning : RackAdvice.None;
  }

  readonly caption = cookingCaption;
  box(action: YardAction, site: CookSite, mode: number, row: number): CookBox {
    const finger = mode & 1, thumb = mode & 2;
    if (row >= 0) {
      const bench = row === 0 && (mode & 4);
      return thumb ? [1540, bench ? 250 : 624+row*152,356,128] :
        [1500, bench ? 280 : 648+row*122,330,row===2 ? 92 : 104];
    }
    const pit = (n: number): CookBox => finger ? [24,338+n*152,300,128] : [48,326+n*118,260,94];
    switch (action) {
      case YardAction.Kindle: return finger ? [24,632,308,126] : [48,550,272,92];
      case YardAction.Visit: case YardAction.Clearing: return thumb ? [548,24,292,128] : [796,42,254,94];
      case YardAction.Side: case YardAction.Overhead: return thumb ? [1196,24,288,128] : [1376,42,114,94];
      case YardAction.Open: case YardAction.Peek: case YardAction.Rotate:
      case YardAction.StopKindle: case YardAction.Dig: case YardAction.StopDig:
        return finger ? [1616,730,280,126] : [1624,792,272,92];
      case YardAction.Replace: case YardAction.Return: case YardAction.Undo:
        return thumb ? [864,24,308,128] : [1070,42,292,94];
      case YardAction.Hang: case YardAction.Raise: case YardAction.Lower:
        return finger ? [24,332,308,126] : [48,318,272,92];
      case YardAction.Untie: return finger ? [24,482,308,126] : [48,434,272,92];
      case YardAction.Clear: return finger ? [1588,902,308,126] : [1624,926,272,92];
      case YardAction.Uncover: case YardAction.StopUncover: case YardAction.DigPit: case YardAction.StopDigPit:
      case YardAction.ReturnWrap: case YardAction.ReturnLeaf: case YardAction.TurnLeaf: return pit(0);
      case YardAction.ToRock: return pit(1);
      case YardAction.Spin: case YardAction.StopSpin: return thumb ? [1610,756,270,128] : [1590,540,260,92];
      case YardAction.Fast: case YardAction.Normal:
        if (site === CookSite.Pit) return pit(1);
        if (site === CookSite.Yard) return finger ? [1616,580,280,126] : [1624,676,272,92];
        return thumb ? [1610,908,270,128] : [1590,664,260,92];
      default: throw new Error('No cooking button for ' + action);
    }
  }

  // Two action bytes, then the disabled bit for turning an oversized cut.
  oven(f: OvenFact, width: number) {
    if (f & OvenFact.Covered) return f & OvenFact.Highlight ? YardAction.StopUncover : YardAction.Uncover;
    if (!(f & OvenFact.Dug)) return f & OvenFact.Highlight ? YardAction.StopDigPit : YardAction.DigPit;
    if (f & OvenFact.Wrapped) return YardAction.ReturnWrap;
    if (f & OvenFact.Vacant) return YardAction.ReturnLeaf;
    if ((f & OvenFact.OnLeaf) && !(f & OvenFact.Opened))
      return YardAction.TurnLeaf | (YardAction.ToRock << 8) | (width > Math.fround(.16) ? 65536 : 0);
    return 0;
  }

  visible(ratio: number, shaft: number, previous: number) {
    return ratio >= Math.fround(shaft ? previous ? .4 : .6 : previous ? .1 : .18);
  }

  priority(bits: number, left: number) {
    return bits & (CookFlag.Black | CookFlag.Dark) ? -3000 : bits & CookFlag.Over ? -2500 :
      bits & CookFlag.Ready ? -2000 : bits & CookFlag.Turn ? -1000 : left >= 0 ? left : 5000;
  }
}
