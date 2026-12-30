// A conifer, in metres. One set of bearings for all distances, two maps shared by all seeds.
import * as THREE from 'three';
import {dice, hooked, known, number} from './outdoor.js';

const TAU = 2 * Math.PI;
const {smoothstep: smooth, clamp, lerp} = THREE.MathUtils;
function noise(n, cells, octaves, seed, decay = 0.55) {
  const out = new Float32Array(n * n);
  let sum = 0;
  for (let o = 0, weight = 1; o < octaves; o++, weight *= decay) {
    const c = cells << o, grid = Float32Array.from({length: c * c}, dice(seed + o));
    sum += weight;
    for (let y = 0; y < n; y++) {
      const v = y / n * c, k = Math.floor(v), b = smooth(v - k, 0, 1), k1 = (k + 1) % c;
      for (let x = 0; x < n; x++) {
        const u = x / n * c, i = Math.floor(u), a = smooth(u - i, 0, 1), i1 = (i + 1) % c;
        out[y * n + x] += weight * lerp(lerp(grid[k * c + i], grid[k * c + i1], a), lerp(grid[k1 * c + i], grid[k1 * c + i1], a), b);
      }
    }
  }
  for (let i = 0; i < out.length; i++) out[i] /= sum;
  return out;
}

function texture(n, data, repeat = true, aniso = 1) {
  const t = new THREE.DataTexture(data, n, n);
  if (repeat) t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.magFilter = THREE.LinearFilter;
  t.minFilter = THREE.LinearMipmapLinearFilter;
  t.generateMipmaps = true;
  t.anisotropy = aniso;
  t.needsUpdate = true;
  return t;
}
// Indexed strips and fans for the organic shapes. Normals can follow a whole spray of leaves.
class Shape {
  p = []; n = []; c = []; uv = []; index = [];
  point(x, y, z, nx, ny, nz, color, light, u = 0, v = 0) {
    this.p.push(x, y, z);
    this.n.push(nx, ny, nz);
    this.c.push(color.r * light, color.g * light, color.b * light);
    this.uv.push(u, v);
    return this.p.length / 3 - 1;
  }
  quad(a, b, c, d) { this.index.push(a, b, c, c, b, d); }
  geometry() {
    const g = new THREE.BufferGeometry();
    for (const [name, array] of [['position', this.p], ['normal', this.n], ['color', this.c]])
      g.setAttribute(name, new THREE.Float32BufferAttribute(array, 3));
    g.setAttribute('uv', new THREE.Float32BufferAttribute(this.uv, 2));
    g.setIndex(this.index);
    return g;
  }
}

// Split vertical grain interrupted by knots and islands of pale lichen.
function bark() {
  const n = 512, ridge = noise(n, 48, 4, 281), warp = noise(n, 7, 5, 38), flake = noise(n, 32, 4, 94);
  const fine = noise(n, 116, 3, 77), flecks = dice(662);
  const data = new Uint8Array(n * n * 4);
  for (let i = 0; i < ridge.length; i++) {
    const x = i % n, y = Math.floor(i / n), u = Math.floor(x + 17 * warp[i] + 3 * flake[i]) % n;
    const h = ridge[y * n + u], slit = smooth(h + (flake[i] - 0.5) * 0.18, 0.29, 0.44);
    // Long, fine seams at different depths. Grain runs along the tree.
    const strip = ridge[y * n + (u * 2) % n] + 0.13 * (fine[i] - 0.5);
    const groove = 0.52 + 0.48 * smooth(strip, 0.21, 0.39);
    const l = (0.78 + 0.22 * slit) * (0.21 + 0.64 * h + 0.27 * flake[i] + 0.48 * fine[i] + .22*(flecks()-.5)) * groove;
    const moss = smooth(warp[i] + 0.58 * flake[i] + .42 * fine[i], 1.12, 1.23);
    data[4*i] = Math.min(255, 164 * l + moss * 47);
    data[4*i+1] = Math.min(255, 171 * l + moss * 92);
    data[4*i+2] = Math.min(255, 168 * l + moss * 66);
    data[4*i+3] = 255;
  }
  return texture(n, data, true, 4);
}

function stem(detail, seed) {
  const m = new Shape(), sides = detail ? 14 : 7, r = dice(977 + seed);
  const heights = [-0.32, 0.06, 0.38, 1.6, 3.3, 7, 10, 11.95], radii = [0.42, 0.34, 0.261, 0.22, 0.178, 0.114, 0.056, 0.009];
  const bumps = Array.from({length: sides}, () => r()), tint = new THREE.Color();
  for (let j = 0; j < heights.length; j++) {
    const y = heights[j];
    for (let i = 0; i <= sides; i++) {
      const a = TAU * i / sides, u = Math.cos(a), v = Math.sin(a), b = bumps[i % sides];
      const radius = radii[j] * (0.89 + b * (j < 2 ? 0.46 : 0.18));
      const l = (0.65 + b * 0.46) * (0.45 + smooth(y, -0.2, 1.4) * 0.74);
      tint.setHex(j <= 1 && b < 0.62 ? 0x60703b : 0x926e57);
      const k = m.point(u * radius + 0.035 * Math.sin(y * 1.7), y, v * radius, u, j < 2 ? 0.43 : 0, v, tint, l, i / sides, y / 2.7);
      if (j && i) m.quad(k - sides - 2, k - 1, k - sides - 1, k);
    }
  }
  if (!detail) return m.geometry();
  // Buttresses sink into the soil before they reach the player's path.
  for (let i = 0; i < 7; i++) {
    const a = i * 2.4, u = Math.cos(a), v = Math.sin(a), len = 0.42 + 0.39 * r();
    const p = (d, w, h, l) => m.point(d*u - v*w, h, d*v + u*w, u - v*w*10, 1, v + u*w*10, tint, l, w, d / 2);
    const k = p(0.19, 0, 0.31 + 0.46 * r(), 0.97);
    p(0.24, -0.14, -0.18, 0.31); p(0.24, 0.14, -0.18, 0.31);
    p(0.41, 0.024, 0.125, 0.87); p(len, 0.07, -0.12, 0.46);
    m.index.push(k,k+3,k+1, k,k+2,k+3, k+3,k+4,k+1, k+3,k+2,k+4);
  }
  // Swollen collars with the grain of the trunk wrapping around the break.
  // Interpolate on the actual stem rings to bury the outer lip on all sides.
  function surface(y,a) {
    const j = heights.findIndex(h => h >= y), f = (y-heights[j-1])/(heights[j]-heights[j-1]);
    const q = a/TAU*sides, k = Math.floor(q), d = q-k;
    const coord = axis => {
      const ring = i => {
        const start = 3*(i*(sides+1)+(k+sides)%sides)+axis;
        return lerp(m.p[start],m.p[start+3],d);
      };
      return lerp(ring(j-1),ring(j),f);
    };
    return [coord(0),coord(2)];
  }
  const wood = new THREE.Color(0x72523e), cut = new THREE.Color(0x9b7756);
  for (let i = 0; i < 8; i++) {
    const a = i * 2.4 + r() * .61, u = Math.cos(a), v = Math.sin(a);
    const y = 1.19+.34*i, length = i < 3 ? .03+.035*r() : .085+.17*r();
    const rise = (r()-.27)*length*.61, w = .024+.008*Math.sin(i*4);
    const [x,z] = surface(y,a), segments = 10;
    const middle = m.point(x+u*length,y+rise,z+v*length,u,.15,v,cut,1.21,.43,.55);
    for (let j = 0; j <= segments; j++) {
      const b = j*TAU/segments, c = Math.cos(b), s = Math.sin(b);
      const collar = (width,depth,tilt,light) => {
        const h = y+s*width*(1.64-.37*s+.14*Math.sin(3*b)), angle = a+c*width/.215;
        const [px,pz] = surface(h,angle);
        return m.point(px+u*depth,h,pz+v*depth,u-v*c*tilt,s*tilt,v+u*c*tilt,
          tint,light,angle/TAU+c*.007*tilt,h/2.7);
      };
      const k = collar(w*2.98,-.007,0,.98);
      collar(w*1.82,.008,.22,1.01);
      collar(w*1.18,.016,.73,.81);
      const end = length + .012*Math.sin(3*b+i) + .006*c, width = w*(.75+.13*Math.cos(5*b+i));
      const edge = (d,rad,h,l) => m.point(x+u*d-v*c*rad,y+h+s*rad,z+v*d+u*c*rad,
        -v*c,s,u*c,wood,l,a/TAU+c*.026,y/2.7+d*.34+s*.005);
      edge(.015,w,0,.62);
      edge(end,width,rise,1.24);
      m.point(x+u*end-v*c*width,y+rise+s*width,z+v*end+u*c*width,u,.15,v,cut,.92,.43+c*.009,.55+s*.006);
      if (j) {
        for (let q = k; q < k+4; q++) m.quad(q-6,q-5,q,q+1);
        m.index.push(middle,k+5,k-1);
      }
    }
  }
  return m.geometry();
}

// A shoot and a whole bough, drawn in linear colour. The fine side shoots are
// forked first, then combed with individual needles on either side of the wood.
function needles() {
  const n = 1024, half = n / 2, data = new Uint8Array(n * n * 4), r = dice(1978);
  for (let i = 0; i < data.length; i += 4) {
    data[i] = 134; data[i+1] = 171; data[i+2] = 131;
  }
  // Sweep the narrow axis of a tapered line. Retain subtexel coverage at the
  // tips and pigment in the margin for filtered samples between needles.
  function line(x, y, dx, dy, root, end, red, green, blue) {
    const swap = Math.abs(dy) > Math.abs(dx);
    if (swap) { [x,y] = [y,x]; [dx,dy] = [dy,dx]; }
    const len = Math.hypot(dx,dy), margin = root + 1;
    for (let i = Math.floor(Math.min(x,x+dx)-margin); i <= Math.max(x,x+dx)+margin; i++) {
      const centre = y + dy * clamp((i-x)/dx,0,1);
      for (let j = Math.floor(centre-margin*1.5); j <= centre+margin*1.5; j++) {
        const u = swap ? j : i, v = swap ? i : j;
        if (u < 0 || u >= n || v < 0 || v >= n) continue;
        const t = clamp(((i-x)*dx+(j-y)*dy)/(len*len),0,1);
        const width = root + (end-root)*t;
        const dist = Math.hypot(i-x-t*dx,j-y-t*dy);
        if (dist > width + .6) continue;
        const k = (v*n+u)*4, a = clamp(width + .58 - dist,0,1);
        const light = (.72 + .46*t) * (1 - .23*dist/width);
        const f = data[k+3] ? a : 1;
        data[k] = Math.min(255, data[k]*(1-f) + f*red*light);
        data[k+1] = Math.min(255, data[k+1]*(1-f) + f*green*light);
        data[k+2] = Math.min(255, data[k+2]*(1-f) + f*blue*light);
        data[k+3] += (255-data[k+3])*a;
      }
    }
  }
  function comb(x,y,dx,dy,light,scale) {
    const a = Math.atan2(dy,dx), count = Math.ceil(Math.hypot(dx,dy) / (3.5*scale));
    line(x,y,dx,dy,5*scale,1.8,232*light,124*light,54*light);
    for (let i = 0; i < count; i++) {
      const t = (i+r())/count, tip = smooth(t,.64,1);
      const b = a + (i%2 ? -1 : 1)*(.53 + .88*r() - .36*tip);
      const len = scale*(23 + 24*r())*(1-.26*tip);
      const silver = r() < .23, l = light * (.62 + .79*r() + .21*tip);
      line(x+dx*t,y+dy*t,Math.cos(b)*len,Math.sin(b)*len,2.08*scale,.96*scale,
        (silver ? 193 : 135+44*tip)*l, (silver ? 208 : 184+22*tip)*l, (silver ? 231 : 117)*l);
    }
  }
  {
    const x = half/2;
    line(x,0,0,963,10,2,172,140,108);
    for (let i = 0; i < 18; i++) {
      const t = (i+r()*.6)/18, y = 35+780*t, side = i%2 ? 1 : -1;
      const dx = side*(107+65*r())*(1-.55*t**3);
      const dy = (117+116*r())*(1-.48*t), light = .67+.49*r();
      if (r() < .74) {
        const f = .32+.32*r(), sign = r() < .5 ? 1 : -1;
        comb(x+dx*f,y+dy*f,dx*(.42+.18*sign),dy*(.48-.28*sign),light*.84,.78);
      }
      comb(x,y,dx,dy,light,1);
    }
    comb(x,740,0,224,1.19,1);
  }

  // Farther away a single folded surface carries the branch. Keep the gaps
  // between its secondary shoots even after several rounds of mip filtering.
  const x = half*1.5;
  line(x,0,0,960,10,2,177,111,63);
  for (let i = 0; i < 20; i++) {
    const t = (i+.5*r())/20, side = i%2 ? -1 : 1;
    const y = 60+t*777, dx = side*(130+71*r())*(1-.68*t*t), dy = (97+r()*164)*(1-.54*t);
    line(x,y,dx,dy,5,1,144,123,67);
    for (let j = 0; j < 11; j++) {
      const a = (j+r())/11, d = j%2 ? 1 : -1;
      comb(x+dx*a,y+dy*a,dx*.19+d*side*dy*.14,dy*.16-d*Math.abs(dx)*.25,.72+r()*.47,.44);
    }
  }
  comb(x,866,0,98,1,.62);
  return texture(n,data,false,2);
}

// The crown is built at 12 m, then scaled together with the stem.
// Keep random choices for the main limbs independent of twig tessellation.
function crown(seed, level, scale) {
  const limbs = [];
  const m = new Shape(), r = dice(437 + seed);
  const base = 3.04 + .84*r(), radius = 2.15 + .54*r(), count = 94 + Math.floor(23*r());
  const green = new THREE.Color(0x517364).lerp(new THREE.Color(0x65764a),r()*.84);
  const bud = new THREE.Color(0xacc65c), wood = new THREE.Color(0x8c7a6a), tint = new THREE.Color();
  for (let j = 0; j < count; j++) {
    const t = j/count, angle = j*2.4+.71*r(), u = Math.cos(angle), v = Math.sin(angle);
    const y = base+(11.9-base)*t+.16*(r()-.5), x0 = .035*Math.sin(y*1.7);
    const length = (.17+radius*(1-t)**.68)*(.66+.49*r());
    const dip = (.13+r()*.42)*length*(1-t)-.22*t*t;
    const hook = r()*.31-.155, up = .04+.16*r(), fall = .21+.48*r(), roll = (r()-.5)*.65;
    const sheen = (.74+.42*r())*(1.01+.12*t);
    const spine = f => y-dip*f*(1.78-.78*f)+up*length*f**4;
    const tip = [(x0+(u-v*hook)*length)*scale, (spine(1)-.16*length)*scale, (v+u*hook)*length*scale, y*scale];
    const vertex = (x,h,z,nx,ny,nz,c,l,a,b) => {
      limbs.push(...tip);
      return m.point(x0+u*x-v*z,h,v*x+u*z,u*nx-v*nz,ny,v*nx+u*nz,c,l,a,b);
    };
    const detail = dice(712 + seed*131 + j);
    if (level === 2) {
      for (let q = 0; q <= 2; q++) {
        const f = q*.54;
        for (let side = -1; side <= 1; side++) {
          const w = length*side*(q ? .42 : .15);
          const k = vertex(length*f,spine(f)-Math.abs(w)*(fall+roll*side),hook*length*f*f+w,
            .8,.69,side,green,sheen*(.26+.55*f),.75+.25*side,q*.5);
          if (q && side > -1) m.quad(k-4,k-3,k-1,k);
        }
      }
      continue;
    }
    const lower = !level && t < .43, steps = lower ? 5 : 3, sides = lower ? 5 : 3;
    const thick = .005+length*(.009+.008*detail()), joints = [];
    for (let i = 0; i <= steps; i++) {
      const f = i/steps*.89, w = thick*(1-.94*f);
      const y0 = spine(f), z0 = hook*length*f*f;
      joints.push([y0,z0]);
      for (let s = 0; s < sides; s++) {
        const a = s*TAU/sides, c = Math.cos(a), h = Math.sin(a);
        const k = vertex(length*f,y0+h*w,z0+c*w,0,h,c,wood,(.65+.39*f)*(.9+.28*h), .25,.004);
        const next = k+1-(s === sides-1 ? sides : 0);
        if (i) m.quad(k-sides,next-sides,k,next);
      }
    }
    // Alternate hanging shoots with flatter ones reaching out to either side.
    // Anchor to the actual polygonal limb and fold the lowest sprays along the midrib.
    const shoots = level ? 10 : lower ? 24 : 18;
    for (let i = 0; i <= shoots; i++) {
      const leader = i === shoots, side = leader ? 0 : i%2 ? 1 : -1;
      const f = leader ? .6 : .09+.74*(i+detail()*.82)/shoots;
      const a = side*(.78+.59*detail()-.25*f), c = Math.cos(a), s = Math.sin(a);
      const len = length*(leader ? .48 : (.24+.32*detail())*(1.18-.39*f)) + .11*t;
      const wide = Math.max(len,.5)*(level ? .195 : .162)*(.73+.46*detail());
      const drop = fall+roll*side+.56*(detail()-.5)+(i%4 === 1 ? .55 : 0);
      const bank = (detail()-.5)*2.36, tilt = Math.sin(bank), flat = Math.cos(bank);
      const light = sheen*(.65+.74*detail())*(.62+.54*f), flip = detail() < .5 ? -1 : 1;
      tint.copy(green).lerp(bud,.14*detail()**3);
      const sections = lower ? 2 : 1, folded = lower && j < 26, stride = folded ? 3 : 2;
      const p = f*steps/.89, joint = Math.floor(p);
      const anchor = k => lerp(joints[joint][k],joints[joint+1][k],p-joint);
      for (let q = 0; q <= sections; q++) {
        const b = q/sections, along = f+len*c*b/length;
        const h = q ? spine(Math.min(1.06,along))-(leader ? 0 : len*b*(drop+.42*(1-b))) : anchor(0);
        const z = q ? hook*length*along*along+s*len*b : anchor(1);
        for (let sign = -1; sign <= 1; sign += folded ? 1 : 2) {
          const width = wide*sign*(1-.24*b*b);
          const fold = folded ? Math.abs(width)*(.34+.15*Math.sin(i+j+b)) : 0;
          const w = width*flat+fold*tilt;
          const k = vertex(length*along-s*w,h+width*tilt-fold*flat,z+c*w,
            c-s*sign,.73+.32*tilt*sign,s+c*sign,tint,
            light*(.5+b*.78+sign*.12*tilt),.25+sign*flip*.25,b);
          if (q && sign > -1) m.quad(k-stride-1,k-stride,k-1,k);
        }
      }
    }
  }
  return m.geometry().setAttribute('firLimb',new THREE.Float32BufferAttribute(limbs,4));
}

function foliage(map) {
  const m = new THREE.MeshStandardMaterial({vertexColors:true, side:THREE.DoubleSide,
    roughness:.91, map, alphaTest:.265, alphaToCoverage:true});
  return hooked(m, shader => {
    // All vertices of a bough carry its end and trunk height. Retract the
    // entire bough into the stem instead of clipping a circular hole through
    // its sprays or picking off bright texels. Only the colour pass changes.
    shader.vertexShader = shader.vertexShader.replace('#include <common>', `
      #include <common>
      #ifdef ENGINE_REVEAL
        uniform vec4 shown;
        attribute vec4 firLimb;
        float firVisibility(vec3 p, vec3 target) {
          float along = dot(p,target)/max(dot(target,target),.01);
          float side = length(p-target*along)/max(along,.15);
          return max(smoothstep(.7,1.85,side/shown.w),smoothstep(.87,1.08,along))
            * smoothstep(.85,2.05,length(p)/shown.w);
        }
      #endif
    `).replace('#include <begin_vertex>', `
      #include <begin_vertex>
      #ifdef ENGINE_REVEAL
        if (shown.w > 0.) {
          vec3 target = (viewMatrix*vec4(shown.xyz,1.)).xyz;
          vec3 root = vec3(0.,firLimb.w,0.);
          mat4 mv = modelViewMatrix*instanceMatrix;
          vec3 end = (mv*vec4(firLimb.xyz,1.)).xyz;
          vec3 base = (mv*vec4(root,1.)).xyz;
          float keep = min(firVisibility(end,target),firVisibility(mix(base,end,.58),target));
          transformed = mix(root,transformed,keep);
        }
      #endif
    `);
    // Use the crown's normal on either face. Leave light types, shadows, fog,
    // weather, tone mapping and colour management to three and the terrain.
    shader.fragmentShader = shader.fragmentShader.replace('#include <normal_fragment_begin>',
      'vec3 normal = normalize(vNormal); vec3 nonPerturbedNormal = normal;')
      .replace('#include <lights_fragment_end>', '#include <lights_fragment_end>\n reflectedLight.indirectDiffuse *= 1.65;')
      .replace('#include <map_fragment>', 'diffuseColor *= texture2D(map, vMapUv, -.65);')
      .replace('#include <alphatest_fragment>', `
        #ifdef ALPHA_TO_COVERAGE
          diffuseColor.a = smoothstep(alphaTest-.11,alphaTest+.12,diffuseColor.a);
          if (diffuseColor.a < .01) discard;
        #else
          if (diffuseColor.a < alphaTest) discard;
        #endif
      `);
  }, 'fir-foliage');
}

let grain, sprays;
/** A three-level THREE.LOD. Height in metres, seed selects the tree. */
export function fir(options = {}) {
  const {height, seed} = known(options, {height: 24, seed: 1}, 'fir()');
  const scale = number(height,'height',.1)/12;
  number(seed,'seed');
  grain ??= bark();
  const wood = new THREE.MeshStandardMaterial({vertexColors:true, roughness:.96, map:grain, bumpMap:grain, bumpScale:.038});
  const leaves = foliage(sprays ??= needles()), tree = new THREE.LOD();
  tree.name = 'fir';
  tree.userData.plantDefaults = {pixels:[290,100,1.5], solid:'post', shadowLevel:2};
  for (let i = 0; i < 3; i++) {
    const group = new THREE.Group();
    for (const [g,material] of [[stem(!i,seed),wood],[crown(seed,i,scale),leaves]]) {
      g.scale(scale,scale,scale);
      const mesh = new THREE.Mesh(g,material);
      mesh.castShadow = mesh.receiveShadow = true;
      group.add(mesh);
    }
    tree.addLevel(group, [0,1.4,5][i]*height,.08);
  }
  return tree;
}
