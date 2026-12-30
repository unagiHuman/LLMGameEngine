import {Body, World, Heightfield, ConvexPolyhedron, Vec3, RaycastResult} from 'cannon-es';
const w=new World(), h=new Heightfield([[0,0],[0,0]],{elementSize:1});
const a=new Body({shape:h}), b=new Body({shape:h,position:new Vec3(2,0,0)});
w.addBody(a); w.addBody(b);
for(let i=1;i<=8;i++){h.setHeightValueAtIndex(0,0,i);w.step(1/60);}
w.removeBody(a);
const V=(...v)=>new Vec3(...v);
  const vs = [V(0, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0), V(0, 0, 1), V(1, 0, 1), V(1, 1, 1), V(0, 1, 1)], fs = [[3, 2, 1, 0], [4, 5, 6, 7], [0, 1, 5, 4], [2, 3, 7, 6], [0, 4, 7, 3], [1, 2, 6, 5]];
const hull=new ConvexPolyhedron({vertices:vs,faces:fs});
for(let i=0;i<5;i++){const c=new Body({shape:hull});w.addBody(c);w.step(1/60);w.removeBody(c);}
const hit=new RaycastResult();
const ok=w.raycastClosest(V(2.1,.1,10),V(2.1,.1,-1),{},hit) && hit.body===b && hit.hitPointWorld.z>5;
console.log(ok && !('id' in h._mesh) && !('id' in hull._hull) ? 'PASS shared shapes' : 'FAIL shape registry '+h._mesh.id+' '+hull._hull.id+' '+ok);