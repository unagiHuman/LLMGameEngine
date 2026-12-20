import * as THREE from 'three';

export function follow(size: number, demo: boolean, low: boolean) {
  const camera = new THREE.PerspectiveCamera(42, innerWidth/innerHeight, .035, 650);
  const rig: {
    camera: THREE.PerspectiveCamera; yaw: number; pitch: number; zoom: number;
    update(now: number,boss: Float32Array,mode: number,count: number,lead: Float32Array): void;
  } = {camera, yaw: .73, pitch: demo ? .87 : .50, zoom: 1, update};
  let range = 0, height = 0, previous: number | undefined, elapsed = 0, last: number | undefined, automatic = demo;
  const initialPitch = rig.pitch;
  const inspect=demo && globalThis.giantView==='1';
  function update(now: number,boss: Float32Array,mode: number,count: number,lead: Float32Array) {
    const dt = last === undefined ? 0 : Math.min(.1, (now-last)*.001);
    last = now;
    if (previous !== mode) { previous = mode; elapsed = 0; }
    elapsed += dt;
    const forming = mode === 1 || mode === 2;
    if (inspect && mode===2) {
      // Follow the same cheek through the turn. Keep the small pigs legible at both sizes.
      const inv=1/(Math.hypot(lead[0],lead[1])||1);
      const x=lead[0]*inv, z=x===0 && lead[1]===0 ? 1 : lead[1]*inv;
      const tx=boss[12]+size*(2.08*x-1.16*z), tz=boss[14]+size*(2.08*z+1.16*x);
      const distance=2.86*size;
      camera.position.set(tx+distance*(.55*x-.79*z),1.85*size+.27*distance,
        tz+distance*(.55*z+.79*x));
      camera.lookAt(tx,1.85*size,tz);
      return;
    }
    if (low) {
      const target=forming?6.2*size:1.85;
      const ease=1-Math.exp(-dt*3.8);
      range=range?range+(target-range)*ease:target;
      height+=((forming?1.24*size:.12)-height)*ease;
      camera.position.set(boss[12]+range*Math.sin(rig.yaw),.185,boss[14]+range*Math.cos(rig.yaw));
      camera.lookAt(boss[12],height,boss[14]);
      return;
    }
    if (rig.pitch !== initialPitch || rig.zoom !== 1) automatic = false;
    const wide = Math.min(162, Math.sqrt(count)*.51);
    const base = automatic ? Math.max(12, mode === 0 ? wide * Math.max(.23,1.3-elapsed*.34) : wide*.6) : 19;
    const fit = 3.36*size / Math.sin(Math.atan(Math.tan(Math.PI*42/360)*Math.min(1,camera.aspect)));
    const goal = forming ? Math.max(fit,fit*1.1*rig.zoom) : Math.min(215,Math.max(.8,base*rig.zoom));
    const ease = 1 - Math.exp(-dt*(mode === 3 ? 4 : 3.5));
    range = range ? range+(goal-range)*ease : goal;
    if (forming) range = Math.max(range,fit);
    height += ((forming ? 1.47*size : .14)-height)*ease;
    const pitch = automatic ? .26 + .61*THREE.MathUtils.smoothstep(range,12,90) : rig.pitch;
    const r = range*Math.cos(pitch);
    camera.position.set(boss[12]+r*Math.sin(rig.yaw), height+range*Math.sin(pitch), boss[14]+r*Math.cos(rig.yaw));
    camera.lookAt(boss[12], height, boss[14]);
  };
  return rig;
}
