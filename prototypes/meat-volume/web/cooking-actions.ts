// IDs and observations are shared with WebCookingActions.cs. Positions, overlap
// and clearance are sampled by the solver. Only this function chooses the wood.
const enum RigOp { Plan, Preview, Hang, Assemble, Restore, Release, Ignite, Built }
const enum RigFact {
  Branch=1, Coal=2, Bed=4, Placed=8, Tied=16, Rack=32, Center=64,
  Left=128, Right=256, Back=512, Inside=1024, High=2048, Dry=4096,
  Under=8192, Saved=16384, Chosen=32768
}
const enum RigState {
  Wild=1, Meat=2, Rack=4, Loaded=8, Dragging=16, Wrapped=32, Fits=64, InBounds=128
}

function cookingRig(op: RigOp, state: number, arg: number, parts: Int32Array) {
  const wild = state & RigState.Wild;
  let legs=0, wood=false, rack=0;
  const slots=RigFact.Left|RigFact.Right|RigFact.Back;
  for (const p of parts) {
    legs |= p & slots;
    if (p & RigFact.Center) wood=true;
    if (p & RigFact.Rack) rack++;
  }
  const plan = !!wild && !(state & RigState.Meat) && wood && legs===slots;
  if (op===RigOp.Plan) return +plan;
  if (op===RigOp.Built) return +(!!wild && rack===3);
  if (op===RigOp.Ignite) {
    if (!(state & RigState.Rack) || !(parts[arg] & RigFact.Under)) return 0;
    for (let i=0;i<parts.length;i++)
      if ((parts[i] & (RigFact.Dry|RigFact.Bed|RigFact.Under)) === (RigFact.Dry|RigFact.Bed|RigFact.Under)) parts[i]|=RigFact.Chosen;
    return 1;
  }
  if (op===RigOp.Release) {
    if (arg>0) return 0;
    for (let i=0;i<parts.length;i++)
      if ((parts[i]&RigFact.Tied) && !(parts[i]&RigFact.Rack)) parts[i]|=RigFact.Chosen;
    return 1;
  }
  if (op===RigOp.Assemble || op===RigOp.Restore) {
    if (!wild || (state & (RigState.Loaded|RigState.Dragging))) return 0;
    if (op===RigOp.Assemble && (state & RigState.Rack)) {
      for (let i=0;i<parts.length;i++) if (parts[i]&RigFact.Rack) parts[i]|=RigFact.Chosen;
      return -1;
    }
    if (op===RigOp.Assemble && (plan || (state & RigState.Meat))) return 0;
    let count=0;
    for (let i=0;i<parts.length && count<3;i++) {
      const p=parts[i];
      if ((p&RigFact.Branch) && (p & (op===RigOp.Restore ? RigFact.Saved : RigFact.Bed)) && !(p&RigFact.Tied)) {
        parts[i]|=RigFact.Chosen;
        count++;
      }
    }
    return count===3 ? 1 : 0;
  }
  const example=op===RigOp.Preview;
  if (example ? !plan : !(state & RigState.Meat)) return 0;
  if (!(state & RigState.Fits)) return -1;
  if (!example && (!(state & RigState.InBounds) || (state & RigState.Wrapped))) return 0;
  let used=0, count=0;
  for (let i=0;i<parts.length;i++) {
    const p=parts[i], slot=p&slots;
    if ((p&RigFact.Branch) && !(p&RigFact.Rack) &&
        (example ? slot : wild ? p&(RigFact.Placed|RigFact.Tied) : !(p&RigFact.Placed))) {
      if (count<3 && (!example || !(used & slot))) {
        used|=slot;
        count++;
        parts[i]|=RigFact.Chosen;
      }
    } else if ((p&RigFact.Inside) && (!(p&RigFact.Coal) || (p&RigFact.High))) return 0;
  }
  return count===3 ? (example ? 2 : 1) : 0;
}

const enum CookingOp { StandSize, LeafSize, Wrap, KeepWrap, Open, Flip, Suspend, Bind }
function cookingAction(op: CookingOp, a: number, b: number, c: number, x: number, y: number, z: number,
                       out: Int32Array, floats: Float32Array, at: number) {
  switch (op) {
    case CookingOp.StandSize: return +(x>0 && y<=Math.fround(.058) && Math.max(x,z)<=Math.fround(.138));
    case CookingOp.LeafSize: return +(y<=Math.fround(.09) && Math.max(x,z)<=Math.fround(.12) && Math.min(x,z)<=Math.fround(.08));
    case CookingOp.Wrap: return !a || b || !c ? 0 : x ? 1 : -1;
    case CookingOp.KeepWrap: return +(a<b && !!c);
    case CookingOp.Open:
      if (!a) return 0;
      out[at]=c; out[at+1]=b;
      floats[at+2]=Math.min(1,Math.max(0,(x-26)/36));
      return 1;
    case CookingOp.Flip:
      if (!a) return 0;
      out[at]=+!b;
      floats[at+3]=y; floats[at+2]=x;
      return 1;
    case CookingOp.Suspend:
      if (a===YardAction.Untie) return b>0 ? 0 : -1;
      if (!c) return -1;
      if (a===YardAction.Hang && b===0 || a===YardAction.Lower && b===2) return 1;
      return a===YardAction.Raise && b===1 ? 2 : -1;
    case CookingOp.Bind: return +(!!a && !b && !c);
    default: throw new Error('Unknown cooking action');
  }
}
