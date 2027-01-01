// The solver and the compact command both use integer degrees. Keep fractional
// motion during a drag so very slow gestures do not lose individual pixels.
class RotationBall {
  readonly node = document.createElement('canvas');
  private ctx = this.node.getContext('2d')!;
  private pose = 0;
  private drag?: { id: number; x: number; y: number; rim: boolean; yaw: number; pitch: number; roll: number };
  private frame = 0;
  private sent = 0;
  private continued = false;

  constructor(readonly slot: number, readonly part: number, private activate: (command: number) => boolean) {
    const node = this.node;
    node.width = node.height = 300;
    node.className = 'rotation-ball';
    node.setAttribute('role', 'img');
    node.setAttribute('aria-label', '回転球　左右で水平、上下で傾き、外周でひねり');
    const point = (e: PointerEvent) => {
      const rect = node.getBoundingClientRect();
      return {x: (e.clientX - rect.left) * 2 / rect.width - 1, y: (e.clientY - rect.top) * 2 / rect.height - 1};
    };
    node.onpointerdown = e => {
      if (!e.isPrimary || e.button !== 0 || this.drag) return;
      e.preventDefault();
      node.setPointerCapture(e.pointerId);
      const {x,y} = point(e);
      cancelAnimationFrame(this.frame);
      this.frame = 0;
      this.continued = false;
      this.sent = this.pose;
      this.drag = {id:e.pointerId,x,y,rim: Math.hypot(x,y) >= .71,
        yaw:this.pose%360, pitch:Math.floor(this.pose/360)%360, roll:Math.floor(this.pose/129600)};
      this.paint(this.pose);
    };
    const move = (e: PointerEvent) => {
      const d = this.drag;
      if (!d || d.id !== e.pointerId) return;
      const {x,y} = point(e);
      if (d.rim) {
        if (Math.hypot(x,y) < .2) return;
        d.roll += Math.atan2(d.x*y - d.y*x, d.x*x + d.y*y) * 180/Math.PI;
      } else {
        d.yaw += (x-d.x)*90;
        d.pitch -= (y-d.y)*90;
      }
      d.x=x; d.y=y;
      const degree = (a: number) => (Math.round(a)%360+360)%360;
      const pose = degree(d.yaw) + 360*(degree(d.pitch) + 360*degree(d.roll));
      this.paint(pose);
      this.queue(pose);
    };
    node.onpointermove = move;
    node.onpointerup = e => {
      if (this.drag?.id !== e.pointerId) return;
      move(e);
      this.drag = undefined;
      this.paint(this.pose);
    };
    node.onpointercancel = node.onlostpointercapture = e => {
      if (this.drag?.id !== e.pointerId) return;
      this.drag = undefined;
      cancelAnimationFrame(this.frame);
      this.frame = 0;
      this.paint(this.pose);
    };
  }

  // Only one command can be accepted per simulation step. Always keep the
  // most recent absolute pose, including the release while a reply is in flight.
  private queue(pose: number) {
    cancelAnimationFrame(this.frame);
    this.frame = 0;
    if (pose === this.sent) return;
    const until = performance.now() + 1000;
    const submit = () => {
      this.frame = 0;
      if (!this.node.isConnected || document.hidden || performance.now() > until) return;
      const code = 1000000 + (this.slot*2 + Number(this.continued))*rotationCount + pose;
      if (this.activate(-code)) { this.continued = true; this.sent = pose; }
      else this.frame = requestAnimationFrame(submit);
    };
    this.frame = requestAnimationFrame(submit);
  }

  update(pose: number) {
    this.pose = pose;
    if (!this.drag) this.paint(pose);
  }

  // An orthographic orientation indicator. The outer band has a moving
  // reference mark for twist. The central axes turn with the selected part.
  private paint(pose: number) {
    const c = this.ctx, tau = Math.PI*2, rad = tau/360;
    const yaw = pose%360*rad, pitch = Math.floor(pose/360)%360*rad, roll = Math.floor(pose/129600)*rad;
    c.setTransform(1,0,0,1,150,150);
    c.clearRect(-150,-150,300,300);
    const disc = (r: number, fill: string | CanvasGradient, line: string) => {
      c.beginPath(); c.arc(0,0,r,0,tau); c.fillStyle = fill; c.fill();
      c.strokeStyle = line; c.lineWidth = 4; c.stroke();
    };
    disc(147, this.drag?.rim ? '#795023' : '#20180ff5','#daa961');
    c.save(); c.rotate(roll);
    for (let i=0;i<24;i++) {
      c.fillStyle = i%6 ? '#be9866' : '#ffdc92';
      c.fillRect(-2,-141,4,i%6 ? 8 : 18);
      c.rotate(tau/24);
    }
    c.beginPath(); c.moveTo(-13,-141); c.lineTo(13,-141); c.lineTo(0,-116);
    c.fillStyle = '#ffda80'; c.fill(); c.restore();
    const light = c.createRadialGradient(-36,-52,0,0,0,130);
    light.addColorStop(0,'#846c50'); light.addColorStop(1,'#221a13');
    disc(105,light, this.drag && !this.drag.rim ? '#fff2bd' : '#a27d4e');
    const pair = (a:number,b:number,t:number) => [a*Math.cos(t)-b*Math.sin(t),a*Math.sin(t)+b*Math.cos(t)];
    const axes = ['#ffae76','#a4e8bc','#99ceff'].map((colour,i) => {
      let x=+(i===0), y=+(i===1), z=+(i===2);
      [y,z]=pair(y,z,roll); [x,y]=pair(x,y,pitch); [x,z]=pair(x,z,yaw);
      [y,z]=pair(y,z,.63);
      return {colour,x:x*80,y:-y*80,z};
    });
    c.lineCap = 'round';
    for (const {x,y,z,colour} of axes.sort((a,b)=>a.z-b.z)) {
      c.strokeStyle=colour; c.lineWidth=9; c.globalAlpha=z<0?.65:1;
      c.beginPath(); c.moveTo(0,0); c.lineTo(x,y); c.stroke();
      c.beginPath(); c.arc(x,y,13,0,tau); c.fillStyle=colour; c.fill();
    }
    c.globalAlpha=1; disc(11,'#fff0cb','#473c2e');
  }
}
