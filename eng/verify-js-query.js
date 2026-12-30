import {World, Body, Sphere, Vec3, RaycastResult} from 'cannon-es';
function travel(x) {
  const w=new World(), b=new Body({mass:1, shape:new Sphere(1), linearDamping:0, angularDamping:0});
  w.addBody(b); w.step(1/60); b.position.x=3; b.velocity.x=6; b.angularVelocity.z=2;
  if(x!==null) w.raycastClosest(new Vec3(x,4,0),new Vec3(x,-4,0),{},new RaycastResult());
  w.step(1/60); return [b.position.x,b.velocity.x,b.angularVelocity.z].join();
}
console.log([0,3].every(x=>travel(x)===travel(null)) ? 'PASS query' : 'FAIL query');
