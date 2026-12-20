import * as THREE from 'three';

// Coordinates in body lengths. The nose is at +Z, the soles at Y=0.
type V = [number,number,number];
export type Detail = 0 | 1 | 2 | 3;
const profile = globalThis.pigProfile.split('|').map(row => row.split(',').map(Number));
// Shape-preserving tangents round the crown and rump without overshooting the stations.
function slope(i: number,k: number) {
  const a=profile[i-1], b=profile[i], c=profile[i+1];
  const left=a ? (b[k]-a[k])/(b[0]-a[0]) : 0;
  const right=c ? (c[k]-b[k])/(c[0]-b[0]) : 0;
  if (!a || !c) return 1.45*(left+right);
  return left*right<=0 ? 0 : 2*left*right/(left+right);
}
const stations=profile.flatMap((p,i)=>{
  const q=profile[i+1];
  if (!q) return [p];
  const span=q[0]-p[0];
  return [0,1/3,2/3].map(t=>p.map((v,k)=>k===0 ? v+t*span :
    v+(q[k]-v)*t*t*(3-2*t)+span*t*(1-t)*((1-t)*slope(i,k)-t*slope(i+1,k))));
});
const tau = Math.PI*2;
const sub = (a: V,b: V): V => [a[0]-b[0],a[1]-b[1],a[2]-b[2]];
const add = (p: V,n: V,k: number): V => [p[0]+k*n[0],p[1]+k*n[1],p[2]+k*n[2]];
function unit(v: V): V {
  const d = Math.hypot(...v) || 1;
  return [v[0]/d,v[1]/d,v[2]/d];
}
function cross(a: V,b: V): V {
  return unit([a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]]);
}

function skin(u: number,a: number): V {
  let j=1;
  while (j<stations.length-1 && stations[j][0]<u) j++;
  const lo=stations[j-1], hi=stations[j], t=(u-lo[0])/(hi[0]-lo[0]);
  const bottom=lo[1]+t*(hi[1]-lo[1]), top=lo[2]+t*(hi[2]-lo[2]);
  const x=Math.sin(a), y=Math.cos(a);
  const height=y<0 ? y*Math.sqrt(1+.36*x*x) : y;
  const pad=(u0:number,r:number)=>Math.max(0,1-((u-u0)/r)**2);
  const bulge=1+(.126*pad(.155,.134)+.078*pad(.765,.165))*Math.max(0,1-((height+.32)/.64)**2);
  return [(lo[3]+t*(hi[3]-lo[3]))*x*bulge,(top+bottom+(top-bottom)*height)*.5,.5-u];
}
function outward(u: number,a: number): V {
  if (u<=0 || u>=1) return [0,0,u<=0?1:-1];
  return cross(sub(skin(u,a+.01),skin(u,a-.01)),
    sub(skin(Math.min(1,u+.016),a),skin(Math.max(0,u-.016),a)));
}

// Part IDs are constant within each triangle, including the cut edges of the ear.
const coat=0, ear=1, lid=2, eye=3, leg=5, paw=6, claw=7, hair=8;
export function model(level: Detail, mounted=false, flying=false, recessed=false, horizon=false) {
  const pos: number[]=[], normals: number[]=[], parts: number[]=[], uv: number[]=[], indices: number[]=[];
  function point(p: V,n: V,part: number,u=0,v=0) {
    pos.push(...p); normals.push(...n); parts.push(part); uv.push(u,v);
    return parts.length-1;
  }
  function quad(a: number,b: number,c: number,d: number) { indices.push(a,b,c,a,c,d); }
  function hull(rows: number[], sides: number, sample: (t: number,a: number)=>number) {
    const start=sample(rows[0],0);
    for (let r=1;r<rows.length-1;r++) {
      const base=parts.length;
      for (let i=0;i<sides;i++) sample(rows[r],tau*i/sides);
      for (let i=0;i<sides;i++) {
        const a=base+i, b=base+(i+1)%sides;
        if (r===1) indices.push(start,b,a);
        else quad(a-sides,b-sides,b,a);
      }
    }
    const end=sample(rows[rows.length-1],0);
    for (let i=0;i<sides;i++) indices.push(end-sides+i,end-sides+(i+1)%sides,end);
  }
  // Oriented ellipsoid, with its local pole along the outward normal.
  function oval(origin: V,r: V,part: number, sides: number,rings: number,axis: V=[0,0,1]) {
    const z=unit(axis), x=cross([0,1,0],z), y=cross(z,x);
    const frame=(a: number,b: number,c: number): V => add(add(add([0,0,0],x,a),y,b),z,c);
    hull(Array.from({length:rings+2},(_,i)=>Math.PI*i/(rings+1)),sides,(t,a)=>{
      const h=Math.sin(t)*Math.cos(a), w=Math.sin(t)*Math.sin(a), d=Math.cos(t);
      const p=add(origin,frame(w*r[0],h*r[1],d*r[2]),1);
      return point(p,unit(frame(w/r[0],h/r[1],d/r[2])),part,part>=paw?2:w,part>=paw?Math.sign(origin[2]):h);
    });
  }
  // A small section count leaves room for four articulated silhouettes.
  const field=globalThis.runMode==="1";
  const compact=flying && level===0;
  const smallRunner=level===0 && globalThis.valleyMode==='1';
  const rows = horizon ? [0,.197,.758,1] : smallRunner ? (field?[0,.114,.275,.48,.777,.936,1]:[0,.135,.48,.838,1]) : compact ? [0,.154,.805,1] : mounted && level>=1 ?
    (level===1?[0,.052,.19,.302,.56,.78,.937,1]:[0,.015,.052,.114,.201,.29,.36,.555,.755,.866,.95,.99,1]) :
    level===0 ? [0,.114,.374,.793,1] : level===1 ?
    [0,.056,.204,.32,.527,.758,.919,1] : (level===3?stations:profile).map(s=>s[0]);
  const sides=horizon ? 4 : field && smallRunner?8:level===1 && globalThis.valleyMode==='1' ? 8 : compact ? 4 : mounted && level===1 ? 6 : mounted && level===2 ? 10 : [5,6,12,30][level];
  function shapeHead(p:V,u:number,a:number){
    if(mounted || field){
      // Round crown, dipped nape and higher rump seen from the outside of the pile.
      const nape=Math.max(0,1-Math.abs(u-.30)*8);
      p[0]*=1+.11*Math.max(0,1-Math.abs(u-.17)*6)-.10*nape;
      p[1]+=(field?.038:0)*Math.max(0,1-u*3);
      p[1]+=(.044*Math.max(0,1-Math.abs(u-.174)*5)-.024*nape)*Math.max(0,Math.cos(a));
    }
  }
  hull(rows,sides,(u,a)=>{
    // The six-sided section has no vertex on its equator.
    const p=skin(u,a);
    if (horizon){p[0]*=1.14;p[1]*=1.055;}
    if (sides===6) p[0]*=1.14;
    if (sides===10) p[0]*=1.046;
    if (sides===5 && Math.cos(a)<-.7) p[1]=skin(u,Math.PI)[1];
    shapeHead(p,u,a);
    return point(p,outward(u,a),coat);
  });

  function pinna(s: number) {
    // A folded leaf: narrow root, rolled outside edge, drooping front corner.
    const steps=mounted?level+1:[2,2,5,13][level], across=mounted?level+1:[1,1,4,11][level];
    const surface=(t: number,v: number): V => {
      if (level>=2 || mounted) {
        // Map the square to a disk before curling the edge.
        const l=2*t-1;
        t=.5+.5*l*Math.sqrt(1-.5*v*v);
        v*=Math.sqrt(1-.5*l*l);
      }
      const arch=Math.sin(Math.PI*t);
      const width=(.058+.018*arch-.014*t)*(mounted?1.09:field?1.23:1);
      const fold=Math.max(0,-v)**3;
      const u=.287-.069*t+width*v+.014*arch-.017*fold;
      const h=(mounted?.447:.417)-.136*t+.013*arch+.019*v*t+.011*t*v*v;
      // Root follows the actual head surface. The leading edge wraps back in.
      const top=skin(u,0)[1], bottom=skin(u,Math.PI)[1];
      const angle=Math.acos(Math.max(-1,Math.min(1,(2*h-top-bottom)/(top-bottom))));
      const cheek=skin(u,angle)[0];
      const lift=-.004+.013*t+(mounted?.057:.027)*arch+.011*v*v*arch-.010*fold*t;
      return [s*(cheek+lift+(field?.062*arch:0)),h+(field?.099*arch+.026*t:0),.5-u-(field?.047*t:0)];
    };
    if (level===0 && !field) {
      const n: V=[s,.28,.22];
      const root=point(surface(0,0),n,ear);
      const back=point(surface(.83,1),n,ear), front=point(surface(.88,-1),n,ear);
      indices.push(root,s>0?front:back,s>0?back:front);
      return;
    }
    for (let k=0;k<=steps;k++) for (let j=0;j<=across;j++) {
      const t=k/steps,v=j*2/across-1;
      const n=cross(sub(surface(t+.01,v),surface(t-.01,v)),sub(surface(t,v+.01),surface(t,v-.01)));
      const i=point(surface(t,v),[n[0]*s,n[1]*s,n[2]*s],ear,v,t);
      if (j && k) {
        if (s>0) quad(i-across-2,i-1,i,i-across-1);
        else quad(i-across-2,i-across-1,i,i-1);
      }
    }
  }
  function face(s: number) {
    const p=skin(.112,s*1.14), n=outward(.112,s*1.14), hi=level===3;
    // The eye socket has to follow the lifted, widened cheek as well.
    if (field) shapeHead(p,.112,s*1.14);
    if (!mounted && level>=2) oval(add(p,n,-.001),[.0295,.0295,.009],lid,hi?18:8,hi?4:1,n);
    // A recessed round globe retains curvature at oblique angles.
    const r=mounted ? .035 : field ? .0268 : .0252;
    oval(add(p,n,mounted ? .018 : level<=1 ? .002 : -.002),[r,r,.024],eye,
      mounted?level===2?7:4:hi?18:level===2?9:4,hi?8:level===2?2:1,n);
  }
  function foot(s: number, front: boolean) {
    const x=s*(front?.13:.176), z=front?.20:-.34, sign=front?1:-1;
    const length=front?.09:.142, hi=level===3;
    if(level===0){
      // Two outward-facing triangles meet along the wrist crease.
      const k=parts.length;
      const v=(y:number,dz:number,j:number,w:number)=>
        point([x+s*w,y,z+dz],[s,.05,.14],leg,j,sign*(2+Math.sign(dz)));
      v(.16,front?-.072:.026,.81,.047);
      v(.15,front?.025:.154,.65,-.029);
      v(0,0,2,0);
      v(.006,length,2,.012);
      if(s>0) quad(k,k+1,k+3,k+2); else quad(k,k+2,k+3,k+1);
      return;
    }
    if(mounted){
      // Bent forearm with its palm turned over the adjacent flank.
      const dz=front?.044:.061;
      const base=parts.length;
      const wrist=s*(front?.224:.275);
      point([x,.31,z],[s,.6,0],leg,0,sign);
      point([wrist,.226,z-dz],[s,.5,-.55],leg,0,sign);
      point([wrist,.212,z+dz],[s,.5,.55],leg,0,sign);
      point([wrist+s*.023,.202,z+.027],[s,.2,.25],leg,0,sign);
      if(s>0) quad(base,base+2,base+3,base+1); else quad(base,base+1,base+3,base+2);
      oval([wrist+s*.021,.17,z+.046],[.041,.038,.063],paw,level===2?6:4,1);
      return;
    }
    // Cross-sections run from the shoulder or hip through the opposing hinges.
    // The last ring is shared with the rigid foot in the skinning weights.
    const bands=front?[
      [.30,.17,.036,.05,0,-.019],[.212,.162,.071,.086,.36,.017],
      [.132,.139,.062,.068,1,.012],[.072,.174,.042,.046,1.55,.003],
      [.024,.20,.024,.024,2,0]
    ]:[
      [.387,-.256,.058,.076,0,-.022],[.284,-.271,.101,.137,.29,.012],
      [.20,-.243,.114,.149,.56,.018],[.131,-.221,.097,.116,1,.018],
      [.081,-.289,.067,.083,1.54,.005],[.026,-.34,.028,.029,2,0]
    ];
    // Round the outer silhouette and carry flank normals through the insertion.
    const smooth=level>=2;
    const sides=smooth?(hi?14:8):4, steps=smooth?(hi?3:2):1;
    function band(t:number){
      const last=bands.length-1,r=Math.max(0,Math.min(last-1,Math.floor(t))),v=t-r;
      const a=bands[Math.max(0,r-1)],b=bands[r],c=bands[r+1],d=bands[Math.min(last,r+2)];
      return b.map((q,i)=>{
        const delta=c[i]-q;
        return q+v*delta+.5*v*(1-v)*((q-a[i]-delta)*(1-v)+(delta-d[i]+c[i])*v);
      });
    }
    function limb(t:number,a:number):V{
      const [y,zz,w,d,,offset]=band(t);
      return [x+s*offset+w*Math.sin(a),y,zz+d*Math.cos(a)];
    }
    function limbNormal(t:number,a:number,p:V,j:number){
      let n=cross(sub(limb(t,a+.01),limb(t,a-.01)),sub(limb(t-.01,a),limb(t+.01,a)));
      if(smooth && j<1.25){
        const u=.5-p[2],top=skin(u,0)[1],bottom=skin(u,Math.PI)[1];
        const angle=s*Math.acos(Math.max(-1,Math.min(1,(2*p[1]-top-bottom)/(top-bottom))));
        const blend=Math.min(1,(1.25-j)*1.55);
        n=unit(add(n,sub(outward(u,angle),n),blend));
      }
      return n;
    }
    let prev=-1;
    for(let r=0;r<=(bands.length-1)*steps;r++){
      if(!smooth && r!==0 && r!==bands.length-1 && bands[r][4]!==1) continue;
      const t=r/steps,j=band(t)[4],k=parts.length;
      for(let i=0;i<sides;i++){
        const a=tau*i/sides,p=limb(t,a);
        const n=limbNormal(t,a,p,j);
        point(p,n,leg,j,sign*(2+Math.cos(a)));
      }
      if(prev>=0) for(let i=0;i<sides;i++){
        // The inner cap stays within the trunk through the whole stride.
        if(smooth && t<=1 && s*Math.sin(tau*(i+.5)/sides)<-.35) continue;
        const b=(i+1)%sides;
        quad(prev+i,k+i,k+b,prev+b);
      }
      prev=k;
    }
    if(smooth){
      // Short locks cross the seam with the same joint weights as the coat below.
      const count=hi?145:26;
      for(let i=0;i<count;i++){
        const a=2.39996*i,t=.68+((i*71)%count)/count*(bands.length-2.12);
        const end=t+.26+.28*(i%11)/11;
        const n:V=[Math.sin(a),-.22,Math.cos(a)];
        if(n[0]*s<-.23) continue;
        const v=(t:number,a:number,r:number)=>{
          const base=limb(t,a);
          const normal=limbNormal(t,a,base,band(t)[4]);
          return point(add(base,n,r),normal,leg,band(t)[4],sign*(2+Math.cos(a)));
        };
        indices.push(v(t,a-.032,-.001),v(t,a+.032,-.001),v(end,a-s*.08,.004+.004*(i%7)/7));
      }
    }
    if(!front && globalThis.valleyMode==='1'){
      // Overlap the foot and shin through the entire kick, including the four-sided LOD.
      oval([x,.024,z],[.036,.034,.045],paw,hi?9:level===2?5:4,hi?3:level===2?2:1);
    }else if(level>=2) oval([x,.024,z],[.028,.023,.029],paw,hi?9:5,hi?3:1);
    oval([x,.018,z+length*.31],[field?.044:.032,field?.024:.018,length*(field?.61:.51)],paw,hi?12:level===2?7:4,hi?5:level===2?2:1);
    if(level===1) return;
    const count=front?4:3;
    for(let i=0;i<count;i++){
      const t=2*i/(count-1)-1, reach=length*(.76-.104*t*t);
      const dir: V=[t*.39,-.10,1];
      const w=front?.009:.011, d=front?.022:.034;
      oval([x+t*.029,.010,z+reach],[w,.009,d],paw,hi?8:4,hi?3:1,dir);
      oval([x+t*(.029+.36*d),.006,z+reach+d],[.0045,.004,.012],claw,hi?6:3,hi?2:1,dir);
    }
  }
  for (const s of [-1,1]) {
    if(!horizon)pinna(s);
    if (level>=1) face(s);
    if(!recessed && (!smallRunner || field && !horizon)){foot(s,true); foot(s,false);}
  }
  if (level===3 || field && level>0) {
    // Tapered locks skim the surface, following the curved flank rather than its tangent.
    let seed=2719;
    const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296);
    for (let i=0;i<(level===3?4500:level===2?108:26);i++) {
      const u=field?(i%3?.69:.26)+rand()*.28:.025+rand()*.945,a=field?(rand()-.5)*3.65:tau*rand(),p=skin(u,a),n=outward(u,a);
      if (u<.048 || (Math.abs(u-.112)<.037 && Math.abs(Math.cos(a)-.42)<.19)) continue;
      const flank=Math.abs(Math.sin(a)), low=1-Math.cos(a);
      const reach=(.015+.048*rand()**1.45)*(1+.39*flank+.21*low);
      const bend=(u<.30 ? .86:.45)+.31*low;
      const turn=reach*(bend*3.9*Math.sin(a)+(rand()-.5)*1.25);
      const v=Math.min(.999,u+(field && u<.46?-reach:reach));
      const end=skin(v,a+turn), endN=outward(v,a+turn);
      const lateral=cross(n,sub(end,p)), base=add(p,n,-.00065);
      const tip=add(end,endN,field?.014+.022*rand():.0013+.006*rand()**2);
      tip[1]=Math.max(.002,tip[1]-.004*flank*low*rand());
      const width=field?.008+.011*rand():.00055+.00145*rand(), shade=rand();
      indices.push(point(add(base,lateral,width),n,hair,shade),point(add(base,lateral,-width),n,hair,shade),
        point(tip,endN,hair,shade,1));
    }
  }
  if(mounted && level>0){
    // Raise the muzzle and forepaws to break the outline of each back.
    for(let i=0;i<parts.length;i++){
      const j=i*3;
      const head=Math.min(1,Math.max(0,(pos[j+2]-.18)*4.2));
      pos[j+1]+=.051*head+(parts[i]===paw?.12:parts[i]===leg && pos[j+1]<.3?.084:0);
    }
  }
  const g=new THREE.InstancedBufferGeometry();
  g.setIndex(indices);
  g.setAttribute('position',new THREE.Float32BufferAttribute(pos,3));
  g.setAttribute('normal',new THREE.Float32BufferAttribute(normals,3));
  g.setAttribute('part',new THREE.Float32BufferAttribute(parts,1));
  g.setAttribute('uv',new THREE.Float32BufferAttribute(uv,2));
  return g;
}
