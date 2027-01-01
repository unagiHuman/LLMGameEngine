// The solver and the compact command both use integer degrees. Keep fractional
// motion during a drag so very slow gestures do not lose individual pixels.
class RotationBall {
  readonly node = document.createElement('canvas');
  private ctx = this.node.getContext('2d')!;
  private pose = 0;
  private step = 15;
  private drag?: { base: number; id: number; x: number; y: number; rim: boolean; axes: number; preview: number; yaw: number; pitch: number; roll: number };
  private frame = 0;
  private sent = 0;
  private continued = false;

  constructor(readonly slot: number, readonly part: number, private activate: (command: number) => boolean) {
    const node = this.node;
    node.width = node.height = 300;
    node.className = 'rotation-ball';
    node.setAttribute('role', 'img');
    node.setAttribute('aria-label', rotationText.help);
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
      this.drag = {base:this.pose,id:e.pointerId,x,y,axes:0,preview:this.pose,rim: Math.hypot(x,y) >= .71,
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
      const dx = Math.abs(x-d.x), dy = Math.abs(y-d.y);
      d.x=x; d.y=y;
      // Only snap axes actually moved. A saved 37° pitch survives a yaw
      // gesture, and a tap or a little finger jitter cannot change the pose.
      const degree = (a: number, scale: number) => {
        const initial = Math.floor(d.base / scale) % 360;
        if (Math.abs(a - initial) < this.step / 2) return initial;
        return ((Math.round(a / this.step) * this.step) % 360 + 360) % 360;
      };
      const pose = degree(d.yaw,1) + 360*degree(d.pitch,360) + 129600*degree(d.roll,129600);
      if (pose !== d.preview) {
        d.axes = d.rim ? 4 : (pose%360 !== d.preview%360 ? 1 : 0) |
          (Math.floor(pose/360)%360 !== Math.floor(d.preview/360)%360 ? 2 : 0);
        d.preview = pose;
      } else if (dx + dy > 0 && !d.axes) {
        d.axes = d.rim ? 4 : dx >= dy ? 1 : 2;
      }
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

  update(pose: number, step: number) {
    this.step = step || 1;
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
    const active = this.drag?.axes ?? 0;
    disc(147, active & 4 ? '#795023' : '#20180ff5','#daa961');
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
    disc(105,light,'#a27d4e');
    const pair = (a:number,b:number,t:number) => [a*Math.cos(t)-b*Math.sin(t),a*Math.sin(t)+b*Math.cos(t)];
    const axes = ['#ffae76','#a4e8bc','#99ceff'].map((colour,i) => {
      let x=+(i===0), y=+(i===1), z=+(i===2);
      [y,z]=pair(y,z,roll); [x,y]=pair(x,y,pitch); [x,z]=pair(x,z,yaw);
      [y,z]=pair(y,z,.63);
      return {colour,x:x*46,y:-y*46,z};
    });
    c.lineCap = 'round';
    for (const {x,y,z,colour} of axes.sort((a,b)=>a.z-b.z)) {
      c.strokeStyle=colour; c.lineWidth=7; c.globalAlpha = active ? .48 : z < 0 ? .65 : 1;
      c.beginPath(); c.moveTo(0,0); c.lineTo(x,y); c.stroke();
      c.beginPath(); c.arc(x,y,9,0,tau); c.fillStyle=colour; c.fill();
    }
    c.globalAlpha=1; disc(8,'#fff0cb','#473c2e');

    // Screen-space directions stay fixed even when the model is seen from above.
    const ink = (axis: number) => active & axis ? '#ffde69' : active ? '#a39883' : '#fff5dc';
    c.lineJoin='round';
    for (let i=0;i<4;i++) {
      const axis = i%2 ? 2 : 1;
      c.save(); c.rotate(i*tau/4);
      c.beginPath(); c.moveTo(57,0); c.lineTo(90,0);
      c.moveTo(77,-13); c.lineTo(90,0); c.lineTo(77,13);
      c.lineWidth=14; c.strokeStyle='#24180e'; c.stroke();
      c.lineWidth=active & axis ? 10 : 7; c.strokeStyle=ink(axis); c.stroke();
      c.restore();
    }
    c.font='bold 30px sans-serif'; c.textAlign='center'; c.textBaseline='middle';
    c.lineWidth=9; c.strokeStyle='#24180e'; c.fillStyle=ink(4);
    c.strokeText(rotationText.roll,0,120); c.fillText(rotationText.roll,0,120);
    if (active) {
      const title = active === 4 ? rotationText.roll + Math.floor(pose/129600) + '°' :
        active === 3 ? pose%360 + '° / ' + Math.floor(pose/360)%360 + '°' :
        active === 2 ? rotationText.pitch + Math.floor(pose/360)%360 + '°' : rotationText.yaw + pose%360 + '°';
      c.fillStyle=ink(active);
      c.strokeText(title,0,-117,141); c.fillText(title,0,-117,141);
    }
  }
}
