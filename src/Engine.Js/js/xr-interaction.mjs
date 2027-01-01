// Positions and radii are metres in a single right-handed space. Inputs are
// arrays, so the same code works with a worker and with a renderer of choice.
const valid = p => p?.length === 3 && p.every(Number.isFinite)
const sub = (a,b) => [a[0]-b[0],a[1]-b[1],a[2]-b[2]]
const dot = (a,b) => a[0]*b[0]+a[1]*b[1]+a[2]*b[2]
const add = (a,b,t) => [a[0]+t*b[0],a[1]+t*b[1],a[2]+t*b[2]]
const unit = d => valid(d) && Math.abs(dot(d,d)-1)<.001

// A panel centred on (0,0,-depth) in rig space. Return top-left normalized UV.
export function panelHit(origin, direction, depth, halfWidth, halfHeight) {
  if (!valid(origin) || !unit(direction) || ![depth,halfWidth,halfHeight].every(x=>Number.isFinite(x)&&x>0) ||
      direction[2]>=-1e-6) return null
  const t=(-depth-origin[2])/direction[2]
  if (t<=0) return null
  const p=add(origin,direction,t), u=.5+p[0]/(2*halfWidth), v=.5-p[1]/(2*halfHeight)
  return u>=0 && u<=1 && v>=0 && v<=1 ? [u,v] : null
}

// Prefer contact at the grip. Ray selection preserves the initial distance
// rather than teleporting the held object to the controller.
export function grabPoint(hand, target, radius, reach=0) {
  if (!valid(hand?.point) || !valid(target) || !(radius>0 && Number.isFinite(radius))) return null
  const local=sub(hand.point,target)
  if (dot(local,local)<=radius*radius) return {distance:0, point:[...target]}
  if (!valid(hand.origin)||!unit(hand.direction)||!(reach>0&&Number.isFinite(reach))) return null
  const t=dot(sub(target,hand.origin),hand.direction)
  if (t<0 || t>reach) return null
  const offset=sub(add(hand.origin,hand.direction,t),target)
  return dot(offset,offset)<=radius*radius ? {distance:t,point:[...target]} : null
}

// Clip the actual travel of a tool tip, including a full crossing between
// two samples. A static overlap contributes no distance.
export function sweepSphere(a,b,center,radius) {
  if (![a,b,center].every(valid)||!(radius>0&&Number.isFinite(radius))) return null
  const d=sub(b,a), c=sub(a,center), len2=dot(d,d)
  if (len2<1e-12) return null
  const t=-dot(c,d)/len2, nearest=add(c,d,t)
  const half=Math.sqrt((radius*radius-dot(nearest,nearest))/len2)
  const enter=Math.max(0,t-half), leave=Math.min(1,t+half)
  if (!(leave>enter)) return null
  return {from:add(a,d,enter), to:add(a,d,leave), distance:Math.sqrt(len2)*(leave-enter)}
}

// One instance per pair of hands. The caller assigns roles, owns the target
// and decides what a contact does. An interrupted hold requires a new press.
export class ToolGrip {
  held=null
  armed=true
  serial=0
  cancel() {
    this.held=null
    this.armed=false
  }
  update(hand, tool, target, active=true) {
    if (!active || !valid(hand?.point) || !Number.isFinite(hand.squeeze)) {
      this.cancel()
      return null
    }
    if (hand.squeeze<=.32) {
      this.held=null
      this.armed=true
      return null
    }
    if (!target || !valid(target.point) || !valid(target.center)) {
      this.cancel()
      return null
    }
    let g=this.held
    if (!g && this.armed && hand.squeeze>=.55) {
      this.armed=false
      const hit=grabPoint(hand,target.point,target.radius,target.reach)
      if (hit) g=this.held={id:++this.serial,key:target.key,hit,start:[...hand.point],
        last:[...hand.point],down:false,ready:false,stroke:0}
    }
    if (!g) return null
    const jump=sub(hand.point,g.last)
    if (g.key!==target.key || dot(jump,jump)>.18**2) {this.cancel();return null}
    g.last=[...hand.point]
    const delta=sub(hand.point,g.start), result={id:g.id,delta,point:add(g.hit.point,delta,1),down:false}
    if (!valid(tool?.origin)||!unit(tool.direction)||!Number.isFinite(tool.trigger)) {
      g.down=g.ready=false
      return result
    }
    if (tool.trigger<=.32) g.ready=true
    const down=g.ready && tool.trigger>(g.down ? .32 : .55)
    if (!g.down) {
      const depth=dot(sub(target.center,tool.origin),tool.direction)
      g.length=depth>.42 && target.reach>0 ? Math.min(depth,target.reach) : target.toolLength
    }
    if (!(g.length>0 && Number.isFinite(g.length))) {this.cancel();return null}
    const tip=add(tool.origin,tool.direction,g.length)
    if (down&&!g.down) g.stroke++
    if (down&&g.down) {
      const travel=sub(tip,g.tip)
      if (dot(travel,travel)>.14**2) {g.ready=false;g.down=false;return result}
      result.contact=sweepSphere(g.tip,tip,target.center,target.contactRadius)
    }
    g.down=down
    g.tip=tip
    return Object.assign(result,{tip,down,stroke:g.stroke})
  }
}
