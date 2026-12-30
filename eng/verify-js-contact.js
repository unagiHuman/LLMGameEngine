// Run as src/index.js of the js-three sample with --capture. See verify-js-webgl2.mjs.
import {World, Body, Sphere, Vec3} from 'cannon-es';
const sphere = (x, mass = 1) => new Body({mass, shape: new Sphere(1), position: new Vec3(x,0,0), linearDamping: 0, angularDamping: 0});
const check = (name, f) => { try { if (!f()) throw Error(name); console.log('PASS '+name); } catch(e) { console.error('FAIL '+name+' '+e); } };
for (const x of [1, 10]) for (const callback of [false,true]) check('reuse '+x+' '+callback, () => {
  const w = new World(), sensor=sphere(0,0), a=sphere(1), b=sphere(x), starts=[], ends=[];
  sensor.collisionResponse=false;
  const swap = () => { w.removeBody(a); w.addBody(b); };
  w.addEventListener('beginContact', e => { starts.push(e.bodyA === sensor ? e.bodyB : e.bodyA); if(callback && starts.length===1) swap(); });
  w.addEventListener('endContact', e => ends.push(e.bodyA === sensor ? e.bodyB : e.bodyA));
  w.addBody(sensor); w.addBody(a); w.step(1/60); if(!callback) swap(); w.step(1/60);
  b.position.x=12; w.step(1/60);
  return starts[0]===a && ends[0]===undefined && starts.length===ends.length &&
    (x===1 ? starts.length===2 && starts[1]===b && ends[1]===b : starts.length===1);
});
