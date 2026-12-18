// J5: the page side of Engine.Js.Ecs (EcsRenderBridge). C# owns the Simulation (EcsWorld) and writes, per kind,
// three.js-shaped matrices (column-major float, Matrix4.compose) into memory this module sees as ArrayBuffers.
// The page decides only what each kind looks like. One direction: the page never writes the World; it can send
// integers (request) that C# takes at the next tick boundary and records as input.
//
//   import {EcsBridge} from './engine/ecs.js';
//   const ecs = new EcsBridge();                                   // globalThis.__ecs from the C# host
//   scene.add(ecs.define(0, {instanced: true, geometry, material}));   // many: one InstancedMesh on the shared array
//   ecs.define(1, {parent: scene, create: entity => new THREE.Mesh(g, m)}); // few: one object per entity
//   per frame, before renderer.render: ecs.update();
//   ecs.request('select', entity.index, entity.generation);       // integers only
// J16b (FastRenderBridge): a kind may declare instance attributes (C# FastRenderAttribute) and a request may declare
// float32 values (C# FastRequest "ifff"):
//   ecs.define(0, {instanced: true, geometry, material, attributes: ['swim']});   // geometry gets InstancedBufferAttribute 'swim'
//   ecs.request('pointer', mode, x, y, z);                         // one value per declared type letter (i or f)
import * as THREE from 'three';

const CREATE = 1, DESTROY = 2, MOVE = 3, RESET = 4;

/** Disposes what an object made by create() owns: geometry and material(s) of every mesh under it. */
export function disposeObject(object) {
  object.traverse(o => {
    if (o.geometry) o.geometry.dispose();
    const m = o.material;
    if (Array.isArray(m)) m.forEach(x => x.dispose()); else if (m) m.dispose();
  });
}

export class EcsBridge {
  constructor(shared = globalThis.__ecs) {
    if (!shared) throw Error('EcsBridge: no shared memory (the C# host sets globalThis.__ecs)');
    const d = JSON.parse(shared.describe);
    this.d = d;
    this.tables = d.kinds.map((k, i) => ({
      table: i, kind: k.kind, name: k.name, capacity: k.capacity,
      matrices: new Float32Array(shared.matrices[i]), entities: new Int32Array(shared.entities[i]),
      def: null, mesh: null, objects: [], rows: [],   // rows[row] = {index, generation} from the events
      attributes: (k.attributes ?? []).map(a => ({name: a.name, itemSize: a.itemSize, interpolation: a.interpolation,
        buffer: shared.attributes?.[i]?.[a.name]})),
      instanceAttributes: [],                         // the InstancedBufferAttributes define() made
    }));
    this.byKind = new Map(this.tables.map(t => [t.kind, t]));
    this.counts = new Int32Array(shared.counts);
    this.events = new Int32Array(shared.events);
    this.read = 0;
    this.requests = new Int32Array(shared.requests);
    this.requestFloats = new Float32Array(shared.requests);   // the same ring: a float32 value is written as its bits
    this.requestNames = new Map(d.requests.map((r, i) => [r.name, {index: i, args: r.args, types: r.types ?? 'i'.repeat(r.args),
      min: r.min ?? -3.4028234663852886e38, max: r.max ?? 3.4028234663852886e38}]));
    this.stats = {events: 0, resyncs: 0, created: 0, destroyed: 0};
  }
  table(kind) {
    const t = this.byKind.get(kind);
    if (!t) throw Error(`EcsBridge: kind ${kind} is not declared in C# (declared: ${this.tables.map(x => x.kind + ' ' + x.name).join(', ')})`);
    return t;
  }
  /** instanced: {instanced: true, geometry, material, max?, attributes?: [names]} returns the InstancedMesh (add it to
   *  the scene). attributes: instance attributes C# declared for the kind (FastRenderAttribute); each becomes an
   *  InstancedBufferAttribute of the geometry on the shared array (C# writes it every frame, like the matrices).
   *  individual: {create(entity) -> Object3D, parent, dispose?(object)} adds and removes objects itself. */
  define(kind, opts) {
    const t = this.table(kind);
    if (t.def) throw Error(`EcsBridge: kind ${kind} (${t.name}) is already defined`);
    const wanted = opts.attributes ?? [];
    if (!Array.isArray(wanted)) throw Error(`EcsBridge: kind ${t.name}: attributes is a list of names`);
    if (wanted.length > 0 && !opts.instanced) throw Error(`EcsBridge: kind ${t.name}: attributes need {instanced: true} (an individual object has no instance attributes)`);
    if (opts.instanced) {
      const max = opts.max ?? t.capacity;
      if (!Number.isInteger(max) || max < 1 || max > t.capacity) throw Error(`EcsBridge: kind ${t.name} max ${max} (1..${t.capacity}, the C# capacity)`);
      const mesh = new THREE.InstancedMesh(opts.geometry, opts.material, max);
      // The instance matrices are the shared array itself: C# writes, three.js uploads the live rows.
      mesh.instanceMatrix = new THREE.InstancedBufferAttribute(new Float32Array(t.matrices.buffer, 0, max * 16), 16);
      mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
      mesh.count = 0;
      mesh.frustumCulled = false; // instances move every frame; the bounding sphere is computed only for raycasts
      mesh.userData.ecsKind = kind;
      for (const name of wanted) {
        const a = t.attributes.find(x => x.name === name);
        if (!a) throw Error(`EcsBridge: kind ${t.name}: attribute '${name}' is not declared in C# (declared: ${t.attributes.map(x => x.name).join(', ') || 'none'})`);
        if (!a.buffer) throw Error(`EcsBridge: kind ${t.name}: attribute '${name}' has no shared memory (FastJsGame.ExposeEcs sets it)`);
        if (wanted.indexOf(name) !== wanted.lastIndexOf(name)) throw Error(`EcsBridge: kind ${t.name}: attribute '${name}' is listed twice`);
        const own = opts.geometry.getAttribute(name);
        if (own && own.itemSize !== a.itemSize) throw Error(`EcsBridge: kind ${t.name}: the geometry already has attribute '${name}' with itemSize ${own.itemSize}; C# declares ${a.itemSize}`);
        const attr = new THREE.InstancedBufferAttribute(new Float32Array(a.buffer, 0, max * a.itemSize), a.itemSize);
        attr.setUsage(THREE.DynamicDrawUsage);
        opts.geometry.setAttribute(name, attr);
        t.instanceAttributes.push(attr);
      }
      t.def = {instanced: true, max}; t.mesh = mesh;
      return mesh;
    }
    if (typeof opts.create !== 'function' || !opts.parent) throw Error(`EcsBridge: kind ${t.name}: define with {instanced: true, geometry, material} or {create(entity), parent}`);
    t.def = {create: opts.create, parent: opts.parent, dispose: opts.dispose ?? disposeObject};
    // Rows that exist before define (born at load): create them now.
    for (let row = 0; row < this.counts[t.table]; row++) if (t.rows[row]) this._create(t, row);
    return null;
  }
  _create(t, row) {
    const e = t.rows[row];
    const o = t.def.create({index: e.index, generation: e.generation, kind: t.kind});
    if (!o || !o.isObject3D) throw Error(`EcsBridge: kind ${t.name} create() did not return an Object3D`);
    o.matrixAutoUpdate = false;
    o.userData.entity = {index: e.index, generation: e.generation};
    t.objects[row] = o; t.def.parent.add(o); this.stats.created++;
  }
  _destroy(t, row) {
    const o = t.objects[row];
    if (o) { o.removeFromParent(); t.def.dispose(o); t.objects[row] = undefined; this.stats.destroyed++; }
  }
  /** Apply C#'s events and this frame's matrices. Call once per frame before rendering. */
  update() {
    const ev = this.events, cap = ev[1], written = ev[0] >>> 0;
    if (written - this.read > cap) this._resync(written);
    for (; this.read < written; this.read++) {
      const b = 4 + (this.read % cap) * 6;
      const type = ev[b], t = this.tables[ev[b + 1]], row = ev[b + 2], index = ev[b + 3], generation = ev[b + 4], aux = ev[b + 5];
      this.stats.events++;
      if (type === RESET) { for (const x of this.tables) this._dropAll(x); continue; }
      if (type === CREATE) { t.rows[row] = {index, generation}; if (t.def && !t.def.instanced) this._create(t, row); }
      else if (type === DESTROY) { if (t.def && !t.def.instanced) this._destroy(t, row); t.rows[row] = undefined; }
      else if (type === MOVE) { t.rows[row] = t.rows[aux]; t.rows[aux] = undefined; t.objects[row] = t.objects[aux]; t.objects[aux] = undefined; }
      else throw Error(`EcsBridge: event type ${type}`);
    }
    for (const t of this.tables) {
      const n = this.counts[t.table];
      if (!t.def) continue;
      if (t.def.instanced) {
        if (n > t.def.max) throw Error(`EcsBridge: kind ${t.name} has ${n} entities, more than max ${t.def.max}`);
        t.mesh.count = n;
        const a = t.mesh.instanceMatrix;
        a.clearUpdateRanges();
        if (n > 0) { a.addUpdateRange(0, n * 16); a.needsUpdate = true; }
        for (const x of t.instanceAttributes) {
          x.clearUpdateRanges();
          if (n > 0) { x.addUpdateRange(0, n * x.itemSize); x.needsUpdate = true; }
        }
      } else {
        for (let row = 0; row < n; row++) {
          const o = t.objects[row];
          o.matrix.fromArray(t.matrices, row * 16);
          o.matrixWorldNeedsUpdate = true;
        }
      }
    }
  }
  _dropAll(t) {
    if (t.def && !t.def.instanced) for (let row = 0; row < t.objects.length; row++) this._destroy(t, row);
    t.objects.length = 0; t.rows.length = 0;
  }
  /** The ring overran (more events than it holds since the last update): start again from the entity tables. */
  _resync(written) {
    this.stats.resyncs++;
    for (const t of this.tables) {
      this._dropAll(t);
      for (let row = 0; row < this.counts[t.table]; row++) {
        t.rows[row] = {index: t.entities[row * 2], generation: t.entities[row * 2 + 1]};
        if (t.def && !t.def.instanced) this._create(t, row);
      }
    }
    this.read = written;
  }
  /** The entity a raycast hit: an individual object (or a child of one) or an InstancedMesh instance. */
  entityOf(hit) {
    if (hit.instanceId !== undefined && hit.object.userData.ecsKind !== undefined) {
      const e = this.table(hit.object.userData.ecsKind).rows[hit.instanceId];
      return e ? {index: e.index, generation: e.generation} : null;
    }
    for (let o = hit.object; o; o = o.parent) if (o.userData.entity) return {...o.userData.entity};
    return null;
  }
  /** Values to C#, taken at the next tick boundary and recorded there. Integers, and (J16b, C# FastRequest) float32
   *  values where the declared types say f: one value per type letter, in order. */
  request(name, ...ints) {
    const r = this.requestNames.get(name);
    if (!r) throw Error(`EcsBridge: request '${name}' is not declared in C# (declared: ${[...this.requestNames.keys()].join(', ') || 'none'})`);
    const typed = r.types.includes('f');
    if (ints.length !== r.args) throw Error(typed ? `EcsBridge: request '${name}' takes ${r.args} values (types '${r.types}'), got ${ints.length}` : `EcsBridge: request '${name}' takes ${r.args} integers, got ${ints.length}`);
    for (let i = 0; i < ints.length; i++) {
      const v = ints[i];
      if (r.types[i] === 'f') {
        const f = typeof v === 'number' ? Math.fround(v) : NaN;
        if (!Number.isFinite(f)) throw Error(`EcsBridge: request '${name}' value ${i}: ${v} is not a finite float32 (types '${r.types}')`);
        if (f < r.min || f > r.max) throw Error(`EcsBridge: request '${name}' value ${i}: ${v} is outside [${r.min}, ${r.max}] (declared in C#)`);
      } else if (!Number.isInteger(v) || v < -2147483648 || v > 2147483647) {
        throw Error(typed ? `EcsBridge: request '${name}' value ${i}: ${v} is not a 32-bit integer (types '${r.types}')` : `EcsBridge: request '${name}': ${v} is not a 32-bit integer (only integers and entity ids go to C#)`);
      }
    }
    const q = this.requests, cap = q[1], w = q[0];
    if (w - q[3] >= cap) throw Error(`EcsBridge: ${cap} requests are waiting for the next tick`);
    const b = 4 + (w % cap) * 10;
    q[b] = r.index; q[b + 1] = ints.length;
    for (let i = 0; i < ints.length; i++) { if (r.types[i] === 'f') this.requestFloats[b + 2 + i] = ints[i]; else q[b + 2 + i] = ints[i]; }
    q[0] = w + 1;
  }
}
