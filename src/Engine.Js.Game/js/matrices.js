// three.js works out the matrices of every object in every render, also of those that have not moved. This leaves those out.
//
//   import {skipStillObjects} from '../js/engine/matrices.js';
//   skipStillObjects(THREE.Object3D);                    // once, for the whole page
//   skipStillObjects(THREE.Object3D, {check: true});     // works everything out and names what would have been wrong
//
// The matrices come from three.js's own functions and are the same to the last bit. One thing differs: an object with matrixAutoUpdate
// whose `matrix` or `matrixWorld` the page writes itself keeps what was written until it or a parent moves (three.js puts its own
// matrix back in the next render). Set matrixAutoUpdate = false for such objects, as three.js's manual says; they are left as they are.
// Docs: spec/js-instanced-lod-v1.md.
const SEEN = Symbol('engine.still');
let scratch = null;

export function skipStillObjects(Object3D, {check = false} = {}) {
  const proto = Object3D.prototype, base = proto.updateMatrix;
  if (proto[SEEN]) { proto[SEEN].check = check; return; }
  const setting = {check};
  Object.defineProperty(proto, SEEN, {value: setting, writable: true, enumerable: false});
  const own = (o, value) => Object.defineProperty(o, SEEN, {value, writable: true, enumerable: false});
  proto.updateMatrixWorld = function (force) {
    let s = Object.hasOwn(this, SEEN) ? this[SEEN] : null; const parent = this.parent;
    if (s === null) { s = {x: NaN, y: 0, z: 0, a: 0, b: 0, c: 0, d: 0, sx: 0, sy: 0, sz: 0, parent: null, from: -1, turn: 0}; own(this, s); }
    // turn: goes up whenever matrixWorld may have changed; from: the turn of the parent that matrixWorld was made with
    const up = parent === null ? null : Object.hasOwn(parent, SEEN) ? parent[SEEN] : undefined;
    const plain = this.matrixAutoUpdate && this.matrixWorldAutoUpdate === true && this.updateMatrix === base && up !== undefined;
    if (plain) {
      const p = this.position, q = this.quaternion, k = this.scale;
      if (!this.matrixWorldNeedsUpdate && s.x === p.x && s.y === p.y && s.z === p.z && s.a === q.x && s.b === q.y && s.c === q.z && s.d === q.w
        && s.sx === k.x && s.sy === k.y && s.sz === k.z && s.parent === parent && (up === null || s.from === up.turn)) {
        if (setting.check) compare(this);
      } else {
        s.x = p.x; s.y = p.y; s.z = p.z; s.a = q.x; s.b = q.y; s.c = q.z; s.d = q.w; s.sx = k.x; s.sy = k.y; s.sz = k.z; s.parent = parent; s.from = up === null ? 0 : up.turn;
        this.updateMatrix();
        if (parent === null) this.matrixWorld.copy(this.matrix); else this.matrixWorld.multiplyMatrices(parent.matrixWorld, this.matrix);
        this.matrixWorldNeedsUpdate = false; s.turn++;
      }
      force = true;
    } else { // as three.js does it
      s.x = NaN; s.turn++;
      if (this.matrixAutoUpdate) this.updateMatrix();
      if (this.matrixWorldNeedsUpdate || force) {
        if (this.matrixWorldAutoUpdate === true) { if (parent === null) this.matrixWorld.copy(this.matrix); else this.matrixWorld.multiplyMatrices(parent.matrixWorld, this.matrix); }
        this.matrixWorldNeedsUpdate = false; force = true;
      }
    }
    const children = this.children;
    for (let i = 0, l = children.length; i < l; i++) children[i].updateMatrixWorld(force);
  };
  const same = (a, b) => { for (let i = 0; i < 16; i++) if (a.elements[i] !== b.elements[i] && !(a.elements[i] !== a.elements[i] && b.elements[i] !== b.elements[i])) return false; return true; };
  function compare(o) {
    scratch ||= [o.matrix.clone(), o.matrix.clone()]; const [m, w] = scratch;
    m.compose(o.position, o.quaternion, o.scale); if (o.parent === null) w.copy(m); else w.multiplyMatrices(o.parent.matrixWorld, m);
    if (same(m, o.matrix) && same(w, o.matrixWorld)) return;
    console.error(`JS_STILL_MATRIX_WRITTEN: ${o.type} "${o.name}": its matrix was written by hand; set matrixAutoUpdate = false`);
    o.matrix.copy(m); o.matrixWorld.copy(w); o[SEEN].turn++;
  }
}
