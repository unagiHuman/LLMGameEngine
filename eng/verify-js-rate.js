import {World, Body, Sphere, Vec3, RaycastResult} from 'cannon-es';
const w=new World(), b=new Body({mass:1, shape:new Sphere(1), velocity:new Vec3(12,0,0), linearDamping:0});
w.addBody(b); w.raycastClosest(new Vec3(0,4,0),new Vec3(0,-4,0),{},new RaycastResult());
try { w.step(1/120,1/120); console.log(Math.abs(b.position.x-.1)<1e-5 ? 'PASS rate' : 'FAIL rate'); }
catch(e){ console.error('FAIL rate '+e); }
