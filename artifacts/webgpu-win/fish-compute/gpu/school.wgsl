struct Params {
  time: vec4f, // n, dt, t, parity
  near: vec4f, // inv, rNear2, rSep, maxNb
  weights: vec4f, // sep, ali, coh, home
  shape: vec4f, // head, ph, bendS, bendY
  invRadius: vec4f, // xyz, floorClear
  speed: vec4f, // cruise, min, max, stride
  guide: vec4f, // xyz, amp
  guideVel: vec4f,
  heading: vec4f,
  camera: vec4f,
  rep: vec4f,
  obstacle: vec4f, // strength, count
}
struct Fish {
  p: vec3f, len: f32,
  v: vec3f, rnd: f32,
  a: vec3f, shade: f32,
  f: vec3f, bank: f32,
  phase: f32, amp: f32,
}
struct Entry {
  p: vec3f, sid: u32,
  v: vec3f, cellOf: u32,
  unordered: u32,
}
struct Grid {
  cnt: array<atomic<u32>,32768>,
  cur: array<atomic<u32>,32768>,
  start: array<u32,32769>,
  sums: array<u32,256>,
  items: array<Entry>,
}
struct World {
  rocks: array<vec4f,12>,
  heights: array<f32>,
}
@group(0) @binding(0) var<uniform> q: Params;
@group(0) @binding(1) var<storage,read_write> fish: array<Fish>;
@group(0) @binding(2) var<storage,read_write> grid: Grid;
@group(0) @binding(3) var<storage,read_write> acc: array<atomic<i32>>;
@group(0) @binding(4) var<storage,read> world: World;
@group(0) @binding(5) var<storage,read_write> inst: array<vec4f>;
@group(0) @binding(6) var<storage,read_write> centers: array<vec4f>;

fn hash(cell: vec3i) -> u32 {
  let v = vec3u(cell) * vec3u(73856093,19349663,83492791);
  return (v.x ^ v.y ^ v.z) & 32767u;
}
fn cell(p: vec3f) -> vec3i { return vec3i(floor(p*q.near.x)); }
fn n() -> u32 { return u32(q.time.x); }

@compute @workgroup_size(128)
fn countCells(@builtin(global_invocation_id) id: vec3u) {
  let i = id.x;
  if i >= n() { return; }
  let c = hash(cell(fish[i].p));
  grid.items[i].cellOf = c;
  atomicAdd(&grid.cnt[c],1u);
}

// Exclusive offsets within 128-cell blocks, then scan all block totals.
var<workgroup> scan: array<u32,256>;
fn inclusive(x: u32, i: u32, size: u32) -> u32 {
  scan[i] = x;
  for (var d=1u; d<size; d*=2u) {
    workgroupBarrier();
    let value = scan[i] + select(0u,scan[max(i,d)-d],i>=d);
    workgroupBarrier();
    scan[i] = value;
  }
  return scan[i];
}
@compute @workgroup_size(128)
fn blocks(@builtin(global_invocation_id) id: vec3u, @builtin(local_invocation_index) i: u32) {
  let x = atomicLoad(&grid.cnt[id.x]);
  let s = inclusive(x,i,128u);
  grid.start[id.x] = s-x;
  if i==127u { grid.sums[id.x/128u] = s; }
}
@compute @workgroup_size(256)
fn totals(@builtin(local_invocation_index) i: u32) {
  let x = grid.sums[i];
  let s = inclusive(x,i,256u);
  grid.sums[i] = s-x;
  if i==255u { grid.start[32768] = s; }
}
@compute @workgroup_size(128)
fn offsets(@builtin(global_invocation_id) id: vec3u) {
  let c = id.x;
  let s = grid.start[c]+grid.sums[c/128u];
  grid.start[c] = s;
  atomicStore(&grid.cur[c],s);
}
@compute @workgroup_size(128)
fn scatter(@builtin(global_invocation_id) id: vec3u) {
  let i = id.x;
  if i>=n() { return; }
  let c = grid.items[i].cellOf;
  let k = atomicAdd(&grid.cur[c],1u);
  grid.items[k].unordered = i;
}
@compute @workgroup_size(128)
fn order(@builtin(global_invocation_id) id: vec3u) {
  if id.x>=n() { return; }
  let i = grid.items[id.x].unordered;
  let c = grid.items[i].cellOf;
  var k = grid.start[c];
  // Rank by original fish index. Early neighbour cutoff depends on this.
  for (var j=k; j<grid.start[c+1u]; j++) {
    k += u32(grid.items[j].unordered < i);
  }
  grid.items[k].sid = i;
  grid.items[k].p = fish[i].p;
  grid.items[k].v = fish[i].v;
}

fn floorAt(p: vec2f) -> f32 {
  let uv = clamp(p+90.,vec2f(0),vec2f(179.999));
  let t = fract(uv);
  let i = u32(uv.y)*181u + u32(uv.x);
  let a = world.heights[i]; let b = world.heights[i+1u];
  let c = world.heights[i+181u]; let d = world.heights[i+182u];
  return a+(b-a)*t.x+(c-a)*t.y+(a-b-c+d)*t.x*t.y;
}
@compute @workgroup_size(128)
fn steer(@builtin(global_invocation_id) id: vec3u) {
  let k = id.x;
  if k>=n() { return; }
  let i = grid.items[k].sid;
  if ((i+u32(q.time.w))&1u)!=0u { return; }
  let p = grid.items[k].p;
  let v = grid.items[k].v;
  let g = cell(p);
  var sep = vec3f(0); var al = vec3f(0); var co = vec3f(0);
  var ws = 0.; var nb = 0u;
  let maxNb = u32(q.near.w);
  for (var dz=-1; dz<=1 && nb<maxNb; dz++) {
    for (var dy=-1; dy<=1 && nb<maxNb; dy++) {
      for (var dx=-1; dx<=1 && nb<maxNb; dx++) {
        let c = hash(g+vec3i(dx,dy,dz));
        for (var m=grid.start[c]; m<grid.start[c+1u]; m++) {
          if m==k { continue; }
          let diff = grid.items[m].p-p;
          let d2 = dot(diff,diff);
          if d2>q.near.y { continue; }
          let d = sqrt(d2)+1e-5;
          if d<q.near.z { sep -= diff*((q.near.z-d)/(q.near.z*d)); }
          let wa = 1.-d*d/q.near.y;
          al += grid.items[m].v*wa;
          ws += wa;
          co += diff;
          nb++;
          if nb>=maxNb { break; }
        }
      }
    }
  }
  var a = sep*q.weights.x*vec3f(1,.6,1);
  if nb>0u {
    a += (al*(1./ws)-v)*q.weights.y + co*(1./f32(nb))*q.weights.z*vec3f(1,.5,1);
  }
  a += (q.guideVel.xyz-v)*q.shape.x;
  let h = q.heading.xyz;
  let side = vec3f(-h.z,0,h.x);
  let o = p-q.guide.xyz;
  let oa = dot(o,h);
  let ea = oa*q.invRadius.x;
  let t = q.time.z;
  let ph = q.shape.y;
  let db = o.y-q.shape.w*sin(ea*1.6-t*.17+ph+1.1);
  let dc = dot(o,side)-q.shape.z*sin(ea*2.2+t*.21+ph);
  let ell = vec3f(ea,db*q.invRadius.y,dc*q.invRadius.z);
  let e = length(ell)+1e-5;
  let u = ell/e;
  let lobe = .34*sin(2.1*u.x+1.7*u.y+t*.13+ph)*cos(1.9*u.z-1.3*u.x+t*.09+ph*.7)
    +.18*sin(4.3*u.y+3.1*u.z-t*.21+ph*1.3)+.1*sin(7.*u.x-5.*u.z+t*.3);
  let r2 = fish[i].rnd*fish[i].rnd;
  let lim = (.36+.5*r2+.35*r2*r2*r2)*(1.+lobe);
  if e>lim {
    let od = length(vec3f(oa,db,dc))+1e-5;
    a -= (oa*h+dc*side+vec3f(0,db,0))*(q.weights.w*(e-lim)/od);
  }
  let clr = p.y-floorAt(p.xz);
  let fc = q.invRadius.w;
  if clr<fc { a.y += 1.6*(fc-clr)*(fc-clr)*5.76/(fc*fc); }
  if p.y > -2.2 { a.y -= 2.5*(p.y+2.2); }
  for (var j=0; j<12; j++) {
    let rk = world.rocks[j];
    let diff = p.xz-rk.xy;
    let d2 = dot(diff,diff);
    if d2<rk.z*rk.z && p.y<rk.w {
      let d = sqrt(d2)+1e-4;
      let push = 3.*(rk.z-d)/rk.z;
      a += vec3f(diff.x/d,.8,diff.y/d)*push;
    }
  }
  let cam = p-q.camera.xyz;
  if dot(cam,cam)<q.camera.w*q.camera.w {
    let d = length(cam)+1e-4;
    let s = 1.-d/q.camera.w;
    a += cam*(3.*s*s/d)*vec3f(1,.4,1);
  }
  let diff = p-q.rep.xyz;
  if q.obstacle.y>0. && dot(diff,diff)<q.rep.w*q.rep.w {
    let d = length(diff)+1e-4;
    a += diff*(q.obstacle.x*(1.-d/q.rep.w)/d)*vec3f(1,.5,1);
  }
  fish[i].a = a;
}

var<workgroup> partial: array<vec3f,128>;
fn reduce(p: vec3f, i: u32, group: u32, divisor: f32) {
  partial[i] = p;
  for (var d=64u; d>0u; d/=2u) {
    workgroupBarrier();
    if i<d { partial[i] += partial[i+d]; }
  }
  if i==0u { centers[group] = vec4f(partial[0]/divisor,0); }
}
@compute @workgroup_size(128)
fn integrate(@builtin(global_invocation_id) id: vec3u, @builtin(local_invocation_index) lane: u32) {
  let i = id.x;
  var p = vec3f(0);
  if i<n() {
    var b = fish[i];
    let dt = q.time.y; let t = q.time.z;
    var v = b.v+b.a*dt;
    let speed = length(v)+1e-6;
    let goal = q.speed.x*(.9+.2*b.rnd)*(1.+.08*sin(t*.37+b.rnd*20.));
    let sp = clamp(speed+(goal-speed)*min(1.,dt*.8),q.speed.y,q.speed.z);
    v *= sp/speed;
    v.y = clamp(v.y,-.32*sp,.32*sp);
    b.v = v;
    b.p += v*dt;
    p = b.p;
    var f = b.f+(v*(1./sp)-b.f)*(1.-exp(-dt*4.5));
    f *= 1./(length(f)+1e-6);
    let yaw = (b.f.z*f.x-b.f.x*f.z)/max(dt,1e-3);
    b.f = f;
    let r7 = fract(b.rnd*7.31);
    let pulse = max(0.,sin(t*6.28318530718/(9.+6.*r7)+b.rnd*61.));
    let fourth = pulse*pulse*pulse*pulse;
    let flash = select(-.32,.32,r7<.5)*fourth*fourth;
    let tb = clamp(clamp(yaw*.3,-.3,.3)+flash,-.6,.6);
    b.bank += (tb-b.bank)*(1.-exp(-dt*2.5));
    let mag = length(b.a);
    let freq = sp/(q.speed.w*b.len)*(1.+min(mag*.12,.3));
    b.phase = (b.phase+dt*6.28318530718*freq)%125.663706144;
    let ta = q.guide.w*(.85+min(mag*.06,.2));
    b.amp += (ta-b.amp)*min(1.,dt*2.);
    fish[i] = b;
  }
  reduce(p,lane,id.x/128u,1.);
}
@compute @workgroup_size(128)
fn centroid(@builtin(local_invocation_index) i: u32) {
  var p = vec3f(0);
  for (var j=i; j<(n()+127u)/128u; j+=128u) { p += centers[j].xyz; }
  storageBarrier();
  reduce(p,i,0u,q.time.x);
}

const SCALE = 8388608.;
fn key(p: vec3f) -> u32 { return hash(vec3i(floor(p*.625))); }
@compute @workgroup_size(128)
fn deposit(@builtin(global_invocation_id) id: vec3u) {
  let i = id.x;
  if i>=n() { return; }
  let l = fish[i].len;
  atomicAdd(&acc[key(fish[i].p)],i32(round(l*l*.046875*SCALE)));
}
@compute @workgroup_size(128)
fn write(@builtin(global_invocation_id) id: vec3u) {
  let i = id.x;
  if i>=n() { return; }
  let b = fish[i];
  var tau = f32(atomicLoad(&acc[key(b.p)]))/SCALE*.45;
  for (var j=1; j<=4; j++) {
    tau += f32(atomicLoad(&acc[key(b.p+vec3f(0,1.6*f32(j),0))]))/SCALE;
  }
  let shade = b.shade+(exp(-tau*.85)-b.shade)*min(1.,q.time.y*3.);
  fish[i].shade = shade;
  inst[i*3u] = vec4f(b.p,b.len);
  inst[i*3u+1u] = vec4f(b.f,b.bank);
  inst[i*3u+2u] = vec4f(b.phase,b.amp,shade,b.rnd);
}
