// Engine physics (J24): the public spelling and meaning of cannon-es (World, Body, shapes, Vec3, Quaternion, materials,
// events, rays) over the engine's SoftStep solver. Written for the engine from the documented behaviour; it contains no
// cannon-es code. What differs is either stopped where it is used (JS_PHYSICS_UNSUPPORTED_<NAME>: ...) or listed in
// spec/js-physics-cannon-v1.md ("silently different").
//
// Numbers: the page's values are float64; SoftStep runs in float32. Every value crosses as Math.fround (C# (float) of the
// double), and the state written back after a step is float32 (exact in a double). The same inputs give the same bits.
// The step runs on the page's thread inside world.step(); SoftStep's parallel parts use the engine's worker threads.
const native = globalThis.__enginePhysics;
if (!native) throw new Error("JS_PHYSICS_NOT_ENABLED: this game's C# does not enable the engine physics (Engine.Js.Physics.JsPhysics.Enable(); SDK games get it from build/js.props)");

export const ENGINE_PHYSICS = 'softstep';
const STRIDE = 16, EVENT_STRIDE = 12, COMMAND_STRIDE = 12;
const now = () => performance.now();
const unsupported = (name, text) => { throw new Error(`JS_PHYSICS_UNSUPPORTED_${name}: ${text}`); };
const notes = new Set();
const note = (code, text) => { if (!notes.has(code)) { notes.add(code); console.warn(`${code}: ${text}`); } };

// ---------------------------------------------------------------- math

export class Vec3 {
  constructor(x = 0, y = 0, z = 0) { this.x = x; this.y = y; this.z = z; }
  cross(v, target = new Vec3()) {
    const ax = this.x, ay = this.y, az = this.z, bx = v.x, by = v.y, bz = v.z;
    target.x = ay * bz - az * by; target.y = az * bx - ax * bz; target.z = ax * by - ay * bx;
    return target;
  }
  set(x, y, z) { this.x = x; this.y = y; this.z = z; return this; }
  setZero() { this.x = this.y = this.z = 0; return this; }
  vadd(v, target) { if (target) { target.x = this.x + v.x; target.y = this.y + v.y; target.z = this.z + v.z; return target; } return new Vec3(this.x + v.x, this.y + v.y, this.z + v.z); }
  vsub(v, target) { if (target) { target.x = this.x - v.x; target.y = this.y - v.y; target.z = this.z - v.z; return target; } return new Vec3(this.x - v.x, this.y - v.y, this.z - v.z); }
  crossmat() { return new Mat3([0, -this.z, this.y, this.z, 0, -this.x, -this.y, this.x, 0]); }
  normalize() {
    const n = Math.sqrt(this.x * this.x + this.y * this.y + this.z * this.z);
    if (n > 0) { const i = 1 / n; this.x *= i; this.y *= i; this.z *= i; } else { this.x = this.y = this.z = 0; }
    return n;
  }
  unit(target = new Vec3()) {
    const n = Math.sqrt(this.x * this.x + this.y * this.y + this.z * this.z);
    if (n > 0) { const i = 1 / n; target.x = this.x * i; target.y = this.y * i; target.z = this.z * i; } else { target.x = 1; target.y = 0; target.z = 0; }
    return target;
  }
  length() { return Math.sqrt(this.x * this.x + this.y * this.y + this.z * this.z); }
  norm() { return this.length(); }
  lengthSquared() { return this.x * this.x + this.y * this.y + this.z * this.z; }
  norm2() { return this.lengthSquared(); }
  distanceTo(p) { const x = p.x - this.x, y = p.y - this.y, z = p.z - this.z; return Math.sqrt(x * x + y * y + z * z); }
  distanceSquared(p) { const x = p.x - this.x, y = p.y - this.y, z = p.z - this.z; return x * x + y * y + z * z; }
  scale(s, target = new Vec3()) { target.x = this.x * s; target.y = this.y * s; target.z = this.z * s; return target; }
  mult(s, target = new Vec3()) { return this.scale(s, target); }
  vmul(v, target = new Vec3()) { target.x = v.x * this.x; target.y = v.y * this.y; target.z = v.z * this.z; return target; }
  addScaledVector(s, v, target = new Vec3()) { target.x = this.x + s * v.x; target.y = this.y + s * v.y; target.z = this.z + s * v.z; return target; }
  dot(v) { return this.x * v.x + this.y * v.y + this.z * v.z; }
  isZero() { return this.x === 0 && this.y === 0 && this.z === 0; }
  negate(target = new Vec3()) { target.x = -this.x; target.y = -this.y; target.z = -this.z; return target; }
  tangents(t1, t2) {
    const n = this.length();
    if (n > 0) {
      const ux = this.x / n, uy = this.y / n, uz = this.z / n;
      if (Math.abs(ux) < 0.9) { t1.set(0, -uz, uy); } else { t1.set(uz, 0, -ux); }   // perpendicular to an axis far from n
      t1.normalize();
      t2.set(uy * t1.z - uz * t1.y, uz * t1.x - ux * t1.z, ux * t1.y - uy * t1.x);
    } else { t1.set(1, 0, 0); t2.set(0, 1, 0); }
  }
  toString() { return `${this.x},${this.y},${this.z}`; }
  toArray() { return [this.x, this.y, this.z]; }
  copy(v) { this.x = v.x; this.y = v.y; this.z = v.z; return this; }
  lerp(v, t, target) { target.x = this.x + (v.x - this.x) * t; target.y = this.y + (v.y - this.y) * t; target.z = this.z + (v.z - this.z) * t; return target; }
  almostEquals(v, precision = 1e-6) { return Math.abs(this.x - v.x) <= precision && Math.abs(this.y - v.y) <= precision && Math.abs(this.z - v.z) <= precision; }
  almostZero(precision = 1e-6) { return Math.abs(this.x) <= precision && Math.abs(this.y) <= precision && Math.abs(this.z) <= precision; }
  isAntiparallelTo(v, precision) { const n = this.negate(new Vec3()); return n.almostEquals(v, precision); }
  clone() { return new Vec3(this.x, this.y, this.z); }
}
Vec3.ZERO = new Vec3(0, 0, 0);
Vec3.UNIT_X = new Vec3(1, 0, 0);
Vec3.UNIT_Y = new Vec3(0, 1, 0);
Vec3.UNIT_Z = new Vec3(0, 0, 1);

export class Quaternion {
  constructor(x = 0, y = 0, z = 0, w = 1) { this.x = x; this.y = y; this.z = z; this.w = w; }
  set(x, y, z, w) { this.x = x; this.y = y; this.z = z; this.w = w; return this; }
  toString() { return `${this.x},${this.y},${this.z},${this.w}`; }
  toArray() { return [this.x, this.y, this.z, this.w]; }
  setFromAxisAngle(axis, angle) {
    const s = Math.sin(angle * 0.5);
    this.x = axis.x * s; this.y = axis.y * s; this.z = axis.z * s; this.w = Math.cos(angle * 0.5);
    return this;
  }
  toAxisAngle(targetAxis = new Vec3()) {
    this.normalize();
    const angle = 2 * Math.acos(this.w), s = Math.sqrt(1 - this.w * this.w);
    if (s < 0.001) targetAxis.set(this.x, this.y, this.z); else targetAxis.set(this.x / s, this.y / s, this.z / s);
    return [targetAxis, angle];
  }
  setFromVectors(u, v) {
    if (u.isAntiparallelTo(v)) {
      const t1 = new Vec3(), t2 = new Vec3();
      u.tangents(t1, t2);
      this.setFromAxisAngle(t1, Math.PI);
    } else {
      const a = u.cross(v);
      this.x = a.x; this.y = a.y; this.z = a.z;
      this.w = Math.sqrt(u.lengthSquared() * v.lengthSquared()) + u.dot(v);
      this.normalize();
    }
    return this;
  }
  mult(q, target = new Quaternion()) {
    const ax = this.x, ay = this.y, az = this.z, aw = this.w, bx = q.x, by = q.y, bz = q.z, bw = q.w;
    target.x = ax * bw + aw * bx + ay * bz - az * by;
    target.y = ay * bw + aw * by + az * bx - ax * bz;
    target.z = az * bw + aw * bz + ax * by - ay * bx;
    target.w = aw * bw - ax * bx - ay * by - az * bz;
    return target;
  }
  inverse(target = new Quaternion()) {
    this.conjugate(target);
    const n2 = this.x * this.x + this.y * this.y + this.z * this.z + this.w * this.w, i = n2 > 0 ? 1 / n2 : 0;
    target.x *= i; target.y *= i; target.z *= i; target.w *= i;
    return target;
  }
  conjugate(target = new Quaternion()) { target.x = -this.x; target.y = -this.y; target.z = -this.z; target.w = this.w; return target; }
  normalize() {
    let l = Math.sqrt(this.x * this.x + this.y * this.y + this.z * this.z + this.w * this.w);
    if (l === 0) { this.x = this.y = this.z = this.w = 0; } else { l = 1 / l; this.x *= l; this.y *= l; this.z *= l; this.w *= l; }
    return this;
  }
  normalizeFast() {
    const f = (3 - (this.x * this.x + this.y * this.y + this.z * this.z + this.w * this.w)) / 2;
    if (f === 0) { this.x = this.y = this.z = this.w = 0; } else { this.x *= f; this.y *= f; this.z *= f; this.w *= f; }
    return this;
  }
  vmult(v, target = new Vec3()) {
    const x = v.x, y = v.y, z = v.z, qx = this.x, qy = this.y, qz = this.z, qw = this.w;
    // t = 2 q.xyz x v; v' = v + w t + q.xyz x t
    const tx = 2 * (qy * z - qz * y), ty = 2 * (qz * x - qx * z), tz = 2 * (qx * y - qy * x);
    target.x = x + qw * tx + qy * tz - qz * ty;
    target.y = y + qw * ty + qz * tx - qx * tz;
    target.z = z + qw * tz + qx * ty - qy * tx;
    return target;
  }
  copy(q) { this.x = q.x; this.y = q.y; this.z = q.z; this.w = q.w; return this; }
  toEuler(target, order = 'YZX') {
    if (order !== 'YZX') unsupported('EULER_ORDER', `Quaternion.toEuler supports the order 'YZX' (got '${order}')`);
    const x = this.x, y = this.y, z = this.z, w = this.w;
    let heading, attitude, bank;
    const test = x * y + z * w;
    if (test > 0.499) { heading = 2 * Math.atan2(x, w); attitude = Math.PI / 2; bank = 0; }
    else if (test < -0.499) { heading = -2 * Math.atan2(x, w); attitude = -Math.PI / 2; bank = 0; }
    else {
      heading = Math.atan2(2 * y * w - 2 * x * z, 1 - 2 * y * y - 2 * z * z);
      attitude = Math.asin(2 * test);
      bank = Math.atan2(2 * x * w - 2 * y * z, 1 - 2 * x * x - 2 * z * z);
    }
    target.y = heading; target.z = attitude; target.x = bank;
  }
  setFromEuler(x, y, z, order = 'XYZ') {
    const c1 = Math.cos(x / 2), c2 = Math.cos(y / 2), c3 = Math.cos(z / 2), s1 = Math.sin(x / 2), s2 = Math.sin(y / 2), s3 = Math.sin(z / 2);
    switch (order) {
      case 'XYZ': this.x = s1 * c2 * c3 + c1 * s2 * s3; this.y = c1 * s2 * c3 - s1 * c2 * s3; this.z = c1 * c2 * s3 + s1 * s2 * c3; this.w = c1 * c2 * c3 - s1 * s2 * s3; break;
      case 'YXZ': this.x = s1 * c2 * c3 + c1 * s2 * s3; this.y = c1 * s2 * c3 - s1 * c2 * s3; this.z = c1 * c2 * s3 - s1 * s2 * c3; this.w = c1 * c2 * c3 + s1 * s2 * s3; break;
      case 'ZXY': this.x = s1 * c2 * c3 - c1 * s2 * s3; this.y = c1 * s2 * c3 + s1 * c2 * s3; this.z = c1 * c2 * s3 + s1 * s2 * c3; this.w = c1 * c2 * c3 - s1 * s2 * s3; break;
      case 'ZYX': this.x = s1 * c2 * c3 - c1 * s2 * s3; this.y = c1 * s2 * c3 + s1 * c2 * s3; this.z = c1 * c2 * s3 - s1 * s2 * c3; this.w = c1 * c2 * c3 + s1 * s2 * s3; break;
      case 'YZX': this.x = s1 * c2 * c3 + c1 * s2 * s3; this.y = c1 * s2 * c3 + s1 * c2 * s3; this.z = c1 * c2 * s3 - s1 * s2 * c3; this.w = c1 * c2 * c3 - s1 * s2 * s3; break;
      case 'XZY': this.x = s1 * c2 * c3 - c1 * s2 * s3; this.y = c1 * s2 * c3 - s1 * c2 * s3; this.z = c1 * c2 * s3 + s1 * s2 * c3; this.w = c1 * c2 * c3 + s1 * s2 * s3; break;
      default: unsupported('EULER_ORDER', `Quaternion.setFromEuler order '${order}'`);
    }
    return this;
  }
  clone() { return new Quaternion(this.x, this.y, this.z, this.w); }
  slerp(toQuat, t, target = new Quaternion()) {
    const ax = this.x, ay = this.y, az = this.z, aw = this.w;
    let bx = toQuat.x, by = toQuat.y, bz = toQuat.z, bw = toQuat.w;
    let cosom = ax * bx + ay * by + az * bz + aw * bw, s0, s1;
    if (cosom < 0) { cosom = -cosom; bx = -bx; by = -by; bz = -bz; bw = -bw; }
    if (1 - cosom > 1e-6) { const omega = Math.acos(cosom), sinom = Math.sin(omega); s0 = Math.sin((1 - t) * omega) / sinom; s1 = Math.sin(t * omega) / sinom; }
    else { s0 = 1 - t; s1 = t; }
    target.x = s0 * ax + s1 * bx; target.y = s0 * ay + s1 * by; target.z = s0 * az + s1 * bz; target.w = s0 * aw + s1 * bw;
    return target;
  }
  integrate(angularVelocity, dt, angularFactor, target = new Quaternion()) {
    const ax = angularVelocity.x * angularFactor.x, ay = angularVelocity.y * angularFactor.y, az = angularVelocity.z * angularFactor.z;
    const bx = this.x, by = this.y, bz = this.z, bw = this.w, h = dt * 0.5;
    target.x += h * (ax * bw + ay * bz - az * by);
    target.y += h * (ay * bw + az * bx - ax * bz);
    target.z += h * (az * bw + ax * by - ay * bx);
    target.w += h * (-ax * bx - ay * by - az * bz);
    return target;
  }
}

export class Mat3 {
  constructor(elements = [0, 0, 0, 0, 0, 0, 0, 0, 0]) { this.elements = elements; }
  identity() { const e = this.elements; e.fill(0); e[0] = e[4] = e[8] = 1; }
  setZero() { this.elements.fill(0); }
  setTrace(v) { const e = this.elements; e[0] = v.x; e[4] = v.y; e[8] = v.z; }
  getTrace(target = new Vec3()) { const e = this.elements; target.x = e[0]; target.y = e[4]; target.z = e[8]; return target; }
  vmult(v, target = new Vec3()) {
    const e = this.elements, x = v.x, y = v.y, z = v.z;
    target.x = e[0] * x + e[1] * y + e[2] * z; target.y = e[3] * x + e[4] * y + e[5] * z; target.z = e[6] * x + e[7] * y + e[8] * z;
    return target;
  }
  e(row, column, value) { if (value === undefined) return this.elements[column + 3 * row]; this.elements[column + 3 * row] = value; }
  copy(m) { for (let i = 0; i < 9; i++) this.elements[i] = m.elements[i]; return this; }
  clone() { return new Mat3(this.elements.slice()); }
  toString() { return this.elements.join(','); }
}

export class AABB {
  constructor(options = {}) {
    this.lowerBound = new Vec3(); this.upperBound = new Vec3();
    if (options.lowerBound) this.lowerBound.copy(options.lowerBound);
    if (options.upperBound) this.upperBound.copy(options.upperBound);
  }
  copy(a) { this.lowerBound.copy(a.lowerBound); this.upperBound.copy(a.upperBound); return this; }
  clone() { return new AABB().copy(this); }
  extend(a) {
    const l = this.lowerBound, u = this.upperBound;
    l.x = Math.min(l.x, a.lowerBound.x); l.y = Math.min(l.y, a.lowerBound.y); l.z = Math.min(l.z, a.lowerBound.z);
    u.x = Math.max(u.x, a.upperBound.x); u.y = Math.max(u.y, a.upperBound.y); u.z = Math.max(u.z, a.upperBound.z);
  }
  overlaps(a) {
    const l1 = this.lowerBound, u1 = this.upperBound, l2 = a.lowerBound, u2 = a.upperBound;
    return l2.x <= u1.x && u2.x >= l1.x && l2.y <= u1.y && u2.y >= l1.y && l2.z <= u1.z && u2.z >= l1.z;
  }
  volume() { const l = this.lowerBound, u = this.upperBound; return (u.x - l.x) * (u.y - l.y) * (u.z - l.z); }
  contains(a) {
    const l1 = this.lowerBound, u1 = this.upperBound, l2 = a.lowerBound, u2 = a.upperBound;
    return l1.x <= l2.x && u1.x >= u2.x && l1.y <= l2.y && u1.y >= u2.y && l1.z <= l2.z && u1.z >= u2.z;
  }
}

// ---------------------------------------------------------------- events

export class EventTarget {
  addEventListener(type, listener) {
    if (this._listeners === undefined) this._listeners = {};
    const l = this._listeners;
    if (l[type] === undefined) l[type] = [];
    if (!l[type].includes(listener)) l[type].push(listener);
    return this;
  }
  hasEventListener(type, listener) { const l = this._listeners; return !!(l && l[type] && l[type].includes(listener)); }
  hasAnyEventListener(type) { const l = this._listeners; return !!(l && l[type] && l[type].length); }
  removeEventListener(type, listener) {
    const l = this._listeners;
    if (!l || !l[type]) return this;
    const i = l[type].indexOf(listener);
    if (i !== -1) l[type].splice(i, 1);
    return this;
  }
  dispatchEvent(event) {
    const l = this._listeners;
    if (!l || !l[event.type]) return this;
    event.target = this;
    for (const f of l[event.type].slice()) f.call(this, event);
    return this;
  }
}

// ---------------------------------------------------------------- shapes and materials

export const SHAPE_TYPES = {SPHERE: 1, PLANE: 2, BOX: 4, COMPOUND: 8, CONVEXPOLYHEDRON: 16, HEIGHTFIELD: 32, PARTICLE: 64, CYLINDER: 128, TRIMESH: 256};

export class Shape {
  constructor(options = {}) {
    this.id = Shape.idCounter++;
    this.type = options.type || 0;
    this.boundingSphereRadius = 0;
    this.collisionResponse = options.collisionResponse ?? true;
    this.collisionFilterGroup = options.collisionFilterGroup ?? 1;
    this.collisionFilterMask = options.collisionFilterMask ?? -1;
    this.material = options.material ?? null;
    this.body = null;
  }
  updateBoundingSphereRadius() {}
  volume() { return 0; }
  calculateLocalInertia(mass, target = new Vec3()) { return target.set(0, 0, 0); }
}
Shape.idCounter = 0;
Shape.types = SHAPE_TYPES;

export class Box extends Shape {
  constructor(halfExtents) {
    super({type: SHAPE_TYPES.BOX});
    if (!halfExtents || typeof halfExtents.x !== 'number') throw new Error('Box: halfExtents must be a Vec3');
    this.halfExtents = halfExtents;
    this.convexPolyhedronRepresentation = null;
    this.updateBoundingSphereRadius();
  }
  updateConvexPolyhedronRepresentation() {}
  updateBoundingSphereRadius() { this.boundingSphereRadius = this.halfExtents.length(); }
  volume() { return 8 * this.halfExtents.x * this.halfExtents.y * this.halfExtents.z; }
  calculateLocalInertia(mass, target = new Vec3()) {
    const e = this.halfExtents;
    target.x = (1 / 12) * mass * (4 * e.y * e.y + 4 * e.z * e.z);
    target.y = (1 / 12) * mass * (4 * e.x * e.x + 4 * e.z * e.z);
    target.z = (1 / 12) * mass * (4 * e.y * e.y + 4 * e.x * e.x);
    return target;
  }
}

export class Sphere extends Shape {
  constructor(radius) {
    super({type: SHAPE_TYPES.SPHERE});
    this.radius = radius !== undefined ? radius : 1;
    if (this.radius < 0) throw new Error('The sphere radius cannot be negative.');
    this.updateBoundingSphereRadius();
  }
  updateBoundingSphereRadius() { this.boundingSphereRadius = this.radius; }
  volume() { return (4 * Math.PI * this.radius * this.radius * this.radius) / 3; }
  calculateLocalInertia(mass, target = new Vec3()) { const I = (2 * mass * this.radius * this.radius) / 5; return target.set(I, I, I); }
}

export class Plane extends Shape {
  constructor() { super({type: SHAPE_TYPES.PLANE}); this.worldNormal = new Vec3(); this.worldNormalNeedsUpdate = true; this.boundingSphereRadius = Number.MAX_VALUE; }
  computeWorldNormal(quat) { quat.vmult(new Vec3(0, 0, 1), this.worldNormal); this.worldNormalNeedsUpdate = false; }
  volume() { return Number.MAX_VALUE; }
}

const stub = (name, code, text) => {
  const C = class { constructor() { unsupported(code, `${name} ${text}`); } };
  Object.defineProperty(C, 'name', {value: name});
  return C;
};
const shapeText = 'is not in the engine physics (SoftStep has boxes, spheres, cylinders, convex polyhedra, static planes, static triangle meshes and height fields)';
const cylinderToken = Symbol('cylinder');

// J24c: a convex polyhedron, as cannon-es: vertices (Vec3) and faces (vertex index lists, counter-clockwise seen from
// outside). The engine checks it when it is made (SOFT_CONVEX_<NAME>: not closed, not convex, not planar, wound clockwise,
// 4..64 vertices, ...; spec/js-physics-cannon-v1.md) and keeps one SoftStep shape for every body that uses it. The body
// position is the origin of the vertices' frame (as cannon-es); the engine turns the body about the solid's centre of
// mass with the solid's full inertia (cannon-es: about the origin, with the inertia of the bounding box).
const convexInternal = (name) => function () { unsupported('CONVEX_INTERNAL', `ConvexPolyhedron.${name}: part of cannon-es' own collision code; SoftStep collides convex polyhedra itself`); };
export class ConvexPolyhedron extends Shape {
  constructor(props = {}, token = undefined) {
    super({type: SHAPE_TYPES.CONVEXPOLYHEDRON});
    const {vertices = [], faces = [], normals = [], axes} = props;
    this.vertices = vertices;
    this.faces = faces;
    this.faceNormals = normals.length === faces.length ? normals : [];
    this.worldVertices = []; this.worldVerticesNeedsUpdate = true;
    this.worldFaceNormals = []; this.worldFaceNormalsNeedsUpdate = true;
    this.uniqueAxes = axes ? axes.slice() : null;
    this.uniqueEdges = [];
    this._props = null;
    if (token !== cylinderToken) {
      this._hull = native.convex(ConvexPolyhedron._pack(vertices, faces));
      const h = this._hull;
      this._props = {volume: h.volume, cx: h.cx, cy: h.cy, cz: h.cz, ixx: h.ixx, iyy: h.iyy, izz: h.izz};
      // the centre of mass (getVelocityAtWorldPoint turns about it) and the inverse of the unit-density tensor (applyImpulse)
      this._com = h.cx !== 0 || h.cy !== 0 || h.cz !== 0 ? new Vec3(Math.fround(h.cx), Math.fround(h.cy), Math.fround(h.cz)) : null;
      const a = h.ixx, b = h.ixy, c = h.ixz, d = h.iyy, e = h.iyz, f = h.izz;
      const A = d * f - e * e, B = c * e - b * f, C = b * e - c * d, det = a * A + b * B + c * C;
      this._invUnit = [A / det, B / det, C / det, B / det, (a * f - c * c) / det, (b * c - a * e) / det, C / det, (b * c - a * e) / det, (a * d - b * b) / det];
    }
    if (this.faceNormals.length === 0) this.computeNormals();
    this.computeEdges();
    this.updateBoundingSphereRadius();
  }
  static _pack(vertices, faces) {
    if (!Array.isArray(vertices) || !Array.isArray(faces)) throw new Error('SOFT_CONVEX_FACE: ConvexPolyhedron({vertices, faces}) needs an array of Vec3 and an array of index arrays');
    let n = 2 + 3 * vertices.length;
    for (let f = 0; f < faces.length; f++) {
      if (!Array.isArray(faces[f])) throw new Error(`SOFT_CONVEX_FACE: face ${f} is not an array of vertex indices`);
      n += 1 + faces[f].length;
    }
    const d = new Float64Array(n);
    d[0] = vertices.length; d[1] = faces.length;
    let o = 2;
    for (let i = 0; i < vertices.length; i++) {
      const v = vertices[i];
      if (!v || typeof v.x !== 'number' || typeof v.y !== 'number' || typeof v.z !== 'number') throw new Error(`SOFT_CONVEX_FACE: vertex ${i} is not a Vec3`);
      d[o++] = v.x; d[o++] = v.y; d[o++] = v.z;
    }
    for (let f = 0; f < faces.length; f++) {
      const face = faces[f];
      d[o++] = face.length;
      for (let k = 0; k < face.length; k++) {
        if (!Number.isInteger(face[k])) throw new Error(`SOFT_CONVEX_FACE: face ${f}: ${face[k]} is not a vertex index`);
        d[o++] = face[k];
      }
    }
    return d;
  }
  // Outward unit normal of each face (Newell's sum over the face).
  computeNormals() {
    this.faceNormals.length = this.faces.length;
    for (let i = 0; i < this.faces.length; i++) this.faceNormals[i] = this.getFaceNormal(i, this.faceNormals[i] || new Vec3());
  }
  getFaceNormal(i, target = new Vec3()) {
    const f = this.faces[i], v = this.vertices;
    let x = 0, y = 0, z = 0;
    for (let k = 0; k < f.length; k++) {
      const p = v[f[k]], q = v[f[(k + 1) % f.length]];
      x += (p.y - q.y) * (p.z + q.z); y += (p.z - q.z) * (p.x + q.x); z += (p.x - q.x) * (p.y + q.y);
    }
    target.set(x, y, z); target.normalize();
    return target;
  }
  // Edge directions, each once (parallel edges share one).
  computeEdges() {
    const edges = this.uniqueEdges, v = this.vertices;
    edges.length = 0;
    for (let i = 0; i < this.faces.length; i++) {
      const f = this.faces[i];
      for (let k = 0; k < f.length; k++) {
        const e = v[f[(k + 1) % f.length]].vsub(v[f[k]]);
        e.normalize();
        let found = false;
        for (let j = 0; j < edges.length; j++) if (edges[j].almostEquals(e) || edges[j].almostEquals(e.negate())) { found = true; break; }
        if (!found) edges.push(e);
      }
    }
  }
  updateBoundingSphereRadius() { let r2 = 0; for (const v of this.vertices) r2 = Math.max(r2, v.lengthSquared()); this.boundingSphereRadius = Math.sqrt(r2); }
  // The solid's volume (cannon-es returns the bounding sphere's).
  volume() { return this._props ? this._props.volume : 0; }
  // The diagonal of the solid's inertia tensor about its centre of mass (cannon-es: the bounding box's); the engine also uses
  // the products of inertia.
  calculateLocalInertia(mass, target = new Vec3()) {
    const m = this._props;
    if (!m) return target.set(0, 0, 0);
    const d = mass / m.volume;
    return target.set(d * m.ixx, d * m.iyy, d * m.izz);
  }
  getAveragePointLocal(target = new Vec3()) {
    target.set(0, 0, 0);
    for (const v of this.vertices) target.vadd(v, target);
    if (this.vertices.length) target.scale(1 / this.vertices.length, target);
    return target;
  }
  computeLocalAABB(aabbmin, aabbmax) {
    aabbmin.set(Infinity, Infinity, Infinity); aabbmax.set(-Infinity, -Infinity, -Infinity);
    for (const v of this.vertices) {
      aabbmin.set(Math.min(aabbmin.x, v.x), Math.min(aabbmin.y, v.y), Math.min(aabbmin.z, v.z));
      aabbmax.set(Math.max(aabbmax.x, v.x), Math.max(aabbmax.y, v.y), Math.max(aabbmax.z, v.z));
    }
  }
  computeWorldVertices(position, quat) {
    const n = this.vertices.length;
    while (this.worldVertices.length < n) this.worldVertices.push(new Vec3());
    this.worldVertices.length = n;
    for (let i = 0; i < n; i++) { quat.vmult(this.vertices[i], this.worldVertices[i]); position.vadd(this.worldVertices[i], this.worldVertices[i]); }
    this.worldVerticesNeedsUpdate = false;
  }
  computeWorldFaceNormals(quat) {
    const n = this.faceNormals.length;
    while (this.worldFaceNormals.length < n) this.worldFaceNormals.push(new Vec3());
    this.worldFaceNormals.length = n;
    for (let i = 0; i < n; i++) quat.vmult(this.faceNormals[i], this.worldFaceNormals[i]);
    this.worldFaceNormalsNeedsUpdate = false;
  }
  calculateWorldAABB(pos, quat, min, max) {
    min.set(Infinity, Infinity, Infinity); max.set(-Infinity, -Infinity, -Infinity);
    const t = new Vec3();
    for (const v of this.vertices) {
      quat.vmult(v, t); t.vadd(pos, t);
      min.set(Math.min(min.x, t.x), Math.min(min.y, t.y), Math.min(min.z, t.z));
      max.set(Math.max(max.x, t.x), Math.max(max.y, t.y), Math.max(max.z, t.z));
    }
  }
  // Whether a point (in the vertices' frame) is inside or on the polyhedron.
  pointIsInside(p) {
    for (let i = 0; i < this.faces.length; i++) {
      const n = this.faceNormals[i], v = this.vertices[this.faces[i][0]];
      if (n.x * (p.x - v.x) + n.y * (p.y - v.y) + n.z * (p.z - v.z) > 0) return false;
    }
    return true;
  }
  transformAllPoints(offset, quat) {
    if (this._hull) unsupported('CONVEX_CHANGE', 'ConvexPolyhedron.transformAllPoints: the engine built its shape from the vertices when it was made; make a new ConvexPolyhedron from the moved vertices');
  }
}
for (const name of ['clipAgainstHull', 'findSeparatingAxis', 'testSepAxis', 'clipFaceAgainstHull', 'clipFaceAgainstPlane', 'getPlaneConstantOfFace', 'project'])
  ConvexPolyhedron.prototype[name] = convexInternal(name);

// SoftStep cylinder: a prism of numSegments sides along local Y (a frustum when the radii differ), the body position at
// the centre of the height. Ring vertex k is at (r sin(2πk/N), ±height/2, r cos(2πk/N)) like THREE.CylinderGeometry.
export class Cylinder extends ConvexPolyhedron {
  constructor(radiusTop = 1, radiusBottom = 1, height = 1, numSegments = 8) {
    if (radiusTop < 0) throw new Error('The cylinder radiusTop cannot be negative.');
    if (radiusBottom < 0) throw new Error('The cylinder radiusBottom cannot be negative.');
    const n = numSegments, vertices = [], faces = [], top = [], bottom = [];
    for (let k = 0; k < n; k++) {
      const t = (2 * Math.PI * k) / n, s = Math.sin(t), c = Math.cos(t);
      vertices.push(new Vec3(radiusTop * s, height / 2, radiusTop * c));
    }
    for (let k = 0; k < n; k++) {
      const t = (2 * Math.PI * k) / n, s = Math.sin(t), c = Math.cos(t);
      vertices.push(new Vec3(radiusBottom * s, -height / 2, radiusBottom * c));
    }
    for (let k = 0; k < n; k++) { top.push(k); bottom.push(2 * n - 1 - k); }
    faces.push(top, bottom);
    for (let k = 0; k < n; k++) { const k1 = (k + 1) % n; faces.push([k, n + k, n + k1, k1]); }
    super({vertices, faces}, cylinderToken);
    this.type = SHAPE_TYPES.CYLINDER;
    this.radiusTop = radiusTop; this.radiusBottom = radiusBottom; this.height = height; this.numSegments = numSegments;
    this.updateBoundingSphereRadius();
  }
  // Moments of the prism itself (SoftStep uses the same closed forms).
  _mass() {
    const n = this.numSegments, t = (2 * Math.PI) / n, rt = this.radiusTop, rb = this.radiusBottom, h = this.height, hh = h / 2;
    const k = 0.5 * n * Math.sin(t), c = (n * Math.sin(t) * (2 + Math.cos(t))) / 12, a = rb, b = rt - rb;
    const r2 = (h * (rb * rb + rb * rt + rt * rt)) / 3, r4 = (h * (rb ** 4 + rb ** 3 * rt + rb * rb * rt * rt + rb * rt ** 3 + rt ** 4)) / 5;
    const r2y2 = h * hh * hh * ((a * a) / 3 + (a * b) / 3 + (2 * b * b) / 15);
    return {volume: k * r2, iy: c * r4, ixz: 0.5 * c * r4 + k * r2y2};
  }
  volume() { return this._mass().volume; }
  calculateLocalInertia(mass, target = new Vec3()) {
    const m = this._mass(), d = mass / m.volume;
    return target.set(d * m.ixz, d * m.iy, d * m.ixz);
  }
}
// J24d: static triangle meshes and height fields, as cannon-es (Trimesh(vertices, indices), Heightfield(data, {elementSize})).
// Only on static bodies (JS_PHYSICS_UNSUPPORTED_DYNAMIC_MESH otherwise). The engine builds its shape when the body is added
// (SOFT_MESH_<NAME>: too many vertices or triangles, an index that is no vertex, no triangle with an area;
// spec/js-physics-cannon-v1.md) and again after setScale / setHeightValueAtIndex / update. Every body, box to convex
// polyhedron, collides with each triangle; a body sliding over the join of two triangles does not catch on it.
const meshInternal = (cls, name) => function () { unsupported('MESH_INTERNAL', `${cls}.${name}: part of cannon-es' own collision code; SoftStep collides meshes itself`); };
const isMesh = (s) => s instanceof Trimesh || s instanceof Heightfield;
export class Trimesh extends Shape {
  constructor(vertices, indices) {
    super({type: SHAPE_TYPES.TRIMESH});
    this.vertices = new Float32Array(vertices);
    // cannon-es keeps the indices in an Int16Array (indices above 32767 wrap); the engine keeps them as given (Int32Array)
    this.indices = new Int32Array(indices);
    this.normals = new Float32Array(this.indices.length);
    this.aabb = new AABB();
    this.edges = null;
    this.scale = new Vec3(1, 1, 1);
    this.tree = null;
    this._version = 0; this._mesh = null; this._meshVersion = -1;
    this.updateEdges(); this.updateNormals(); this.updateAABB(); this.updateBoundingSphereRadius();
    meshShape(this);   // the engine checks it now (SOFT_MESH_<NAME>)
  }
  updateTree() {}
  getTrianglesInAABB(aabb, result) {
    result.length = 0;
    const a = new Vec3(), b = new Vec3(), c = new Vec3(), lo = aabb.lowerBound, hi = aabb.upperBound;
    for (let i = 0; i < this.indices.length / 3; i++) {
      this.getTriangleVertices(i, a, b, c);
      if (Math.max(a.x, b.x, c.x) < lo.x || Math.min(a.x, b.x, c.x) > hi.x || Math.max(a.y, b.y, c.y) < lo.y || Math.min(a.y, b.y, c.y) > hi.y
        || Math.max(a.z, b.z, c.z) < lo.z || Math.min(a.z, b.z, c.z) > hi.z) continue;
      result.push(i);
    }
    return result;
  }
  setScale(scale) {
    const s = this.scale;
    if (s.x !== scale.x || s.y !== scale.y || s.z !== scale.z) this._version++;
    s.copy(scale);
    this.updateNormals(); this.updateAABB(); this.updateBoundingSphereRadius();
  }
  updateNormals() {
    const n = new Vec3(), a = new Vec3(), b = new Vec3(), c = new Vec3();
    for (let i = 0; i < this.indices.length / 3; i++) {
      this.getTriangleVertices(i, a, b, c);
      Trimesh.computeNormal(a, b, c, n);
      this.normals[3 * i] = n.x; this.normals[3 * i + 1] = n.y; this.normals[3 * i + 2] = n.z;
    }
  }
  updateEdges() {
    const seen = new Map(), list = [];
    for (let i = 0; i < this.indices.length / 3; i++)
      for (let k = 0; k < 3; k++) {
        const p = this.indices[3 * i + k], q = this.indices[3 * i + (k + 1) % 3], lo = Math.min(p, q), hi = Math.max(p, q), key = lo + '_' + hi;
        if (!seen.has(key)) { seen.set(key, true); list.push(lo, hi); }
      }
    this.edges = new Int32Array(list);
  }
  getEdgeVertex(edgeIndex, firstOrSecond, vertexStore) { return this.getVertex(this.edges[edgeIndex * 2 + (firstOrSecond ? 1 : 0)], vertexStore); }
  getEdgeVector(edgeIndex, vectorStore) {
    const a = new Vec3(), b = new Vec3();
    this.getEdgeVertex(edgeIndex, 0, a); this.getEdgeVertex(edgeIndex, 1, b);
    return b.vsub(a, vectorStore);
  }
  static computeNormal(va, vb, vc, target) {
    const ab = vb.vsub(va), cb = vc.vsub(vb);
    cb.cross(ab, target);
    if (!target.isZero()) target.normalize();
    return target;
  }
  getVertex(i, out) {
    const v = this.vertices, s = this.scale;
    return out.set(v[3 * i] * s.x, v[3 * i + 1] * s.y, v[3 * i + 2] * s.z);
  }
  getWorldVertex(i, pos, quat, out) { this.getVertex(i, out); quat.vmult(out, out); pos.vadd(out, out); return out; }
  getTriangleVertices(i, a, b, c) {
    const x = this.indices;
    this.getVertex(x[3 * i], a); this.getVertex(x[3 * i + 1], b); this.getVertex(x[3 * i + 2], c);
  }
  getNormal(i, target) { return target.set(this.normals[3 * i], this.normals[3 * i + 1], this.normals[3 * i + 2]); }
  calculateLocalInertia(mass, target) {
    this.computeLocalAABB(tmpAABB);
    const x = tmpAABB.upperBound.x - tmpAABB.lowerBound.x, y = tmpAABB.upperBound.y - tmpAABB.lowerBound.y, z = tmpAABB.upperBound.z - tmpAABB.lowerBound.z;
    return target.set((1 / 12) * mass * (2 * y * 2 * y + 2 * z * 2 * z), (1 / 12) * mass * (2 * x * 2 * x + 2 * z * 2 * z), (1 / 12) * mass * (2 * y * 2 * y + 2 * x * 2 * x));
  }
  computeLocalAABB(aabb) {
    const lo = aabb.lowerBound, hi = aabb.upperBound, v = new Vec3();
    lo.set(Infinity, Infinity, Infinity); hi.set(-Infinity, -Infinity, -Infinity);
    for (let i = 0; i < this.vertices.length / 3; i++) {
      this.getVertex(i, v);
      lo.set(Math.min(lo.x, v.x), Math.min(lo.y, v.y), Math.min(lo.z, v.z)); hi.set(Math.max(hi.x, v.x), Math.max(hi.y, v.y), Math.max(hi.z, v.z));
    }
  }
  updateAABB() { this.computeLocalAABB(this.aabb); }
  updateBoundingSphereRadius() {
    let r2 = 0; const v = new Vec3();
    for (let i = 0; i < this.vertices.length / 3; i++) { this.getVertex(i, v); r2 = Math.max(r2, v.lengthSquared()); }
    this.boundingSphereRadius = Math.sqrt(r2);
  }
  calculateWorldAABB(pos, quat, min, max) {
    min.set(Infinity, Infinity, Infinity); max.set(-Infinity, -Infinity, -Infinity);
    const v = new Vec3();
    for (let i = 0; i < this.vertices.length / 3; i++) {
      this.getWorldVertex(i, pos, quat, v);
      min.set(Math.min(min.x, v.x), Math.min(min.y, v.y), Math.min(min.z, v.z)); max.set(Math.max(max.x, v.x), Math.max(max.y, v.y), Math.max(max.z, v.z));
    }
  }
  volume() { return 4 * Math.PI * this.boundingSphereRadius / 3; }
  static createTorus(radius = 1, tube = 0.5, radialSegments = 8, tubularSegments = 6, arc = Math.PI * 2) {
    const vertices = [], indices = [];
    for (let j = 0; j <= radialSegments; j++)
      for (let i = 0; i <= tubularSegments; i++) {
        const u = (i / tubularSegments) * arc, v = (j / radialSegments) * Math.PI * 2;
        vertices.push((radius + tube * Math.cos(v)) * Math.cos(u), (radius + tube * Math.cos(v)) * Math.sin(u), tube * Math.sin(v));
      }
    for (let j = 1; j <= radialSegments; j++)
      for (let i = 1; i <= tubularSegments; i++) {
        const a = (tubularSegments + 1) * j + i - 1, b = (tubularSegments + 1) * (j - 1) + i - 1, c = (tubularSegments + 1) * (j - 1) + i, d = (tubularSegments + 1) * j + i;
        indices.push(a, b, d, b, c, d);
      }
    return new Trimesh(vertices, indices);
  }
  // the engine's packed form: [0, vertices, indices, x y z (scaled)..., indices...]
  _pack() {
    const nv = this.vertices.length / 3, ni = this.indices.length, d = new Float64Array(3 + 3 * nv + ni), s = this.scale;
    d[0] = 0; d[1] = nv; d[2] = ni;
    for (let i = 0; i < nv; i++) { d[3 + 3 * i] = this.vertices[3 * i] * s.x; d[4 + 3 * i] = this.vertices[3 * i + 1] * s.y; d[5 + 3 * i] = this.vertices[3 * i + 2] * s.z; }
    d.set(this.indices, 3 + 3 * nv);
    return d;
  }
}
for (const name of ['getLocalVertex', 'getLocalNormal']) Trimesh.prototype[name] = meshInternal('Trimesh', name);
const tmpAABB = new AABB();

// cannon-es: points (xi, yi) at (xi * elementSize, yi * elementSize, data[xi][yi]) in the body frame, the surface facing +z;
// each cell split from (xi + 1, yi) to (xi, yi + 1). The engine's columns reach 1 m (at least elementSize) below the lowest
// point (cannon-es: to minValue).
export class Heightfield extends Shape {
  constructor(data, options = {}) {
    super({type: SHAPE_TYPES.HEIGHTFIELD});
    this.data = data;
    this.maxValue = options.maxValue !== undefined ? options.maxValue : null;
    this.minValue = options.minValue !== undefined ? options.minValue : null;
    this.elementSize = options.elementSize !== undefined ? options.elementSize : 1;
    this.cacheEnabled = true;
    this.pillarConvex = null; this.pillarOffset = new Vec3();
    this._version = 0; this._mesh = null; this._meshVersion = -1;
    if (this.minValue === null) this.updateMinValue();
    if (this.maxValue === null) this.updateMaxValue();
    this.updateBoundingSphereRadius();
    meshShape(this);   // the engine checks it now (SOFT_MESH_<NAME>)
  }
  update() { this._version++; }
  updateMinValue() { let m = Infinity; for (const row of this.data) for (const v of row) if (v < m) m = v; this.minValue = m; }
  updateMaxValue() { let m = -Infinity; for (const row of this.data) for (const v of row) if (v > m) m = v; this.maxValue = m; }
  setHeightValueAtIndex(xi, yi, value) { this.data[xi][yi] = value; this._version++; }
  getRectMinMax(iMinX, iMinY, iMaxX, iMaxY, result = []) {
    let max = this.minValue;
    for (let i = iMinX; i <= iMaxX; i++) for (let j = iMinY; j <= iMaxY; j++) if (this.data[i][j] > max) max = this.data[i][j];
    result[0] = this.minValue; result[1] = max;
    return result;
  }
  getIndexOfPosition(x, y, result, clamp) {
    const w = this.elementSize, data = this.data;
    let xi = Math.floor(x / w), yi = Math.floor(y / w);
    result[0] = xi; result[1] = yi;
    if (clamp) {
      if (xi < 0) xi = 0; if (yi < 0) yi = 0;
      if (xi >= data.length - 1) xi = data.length - 1;
      if (yi >= data[0].length - 1) yi = data[0].length - 1;
      result[0] = xi; result[1] = yi;
    }
    return !(xi < 0 || yi < 0 || xi >= data.length - 1 || yi >= data[0].length - 1);
  }
  // The height of the surface above a point of the local x-y plane (on the triangle that holds it).
  getHeightAt(localPosition) {
    const idx = [];
    this.getIndexOfPosition(localPosition.x, localPosition.y, idx, true);
    const w = this.elementSize, d = this.data;
    const xi = Math.min(idx[0], d.length - 2), yi = Math.min(idx[1], d[0].length - 2);
    const fx = Math.min(Math.max(localPosition.x / w - xi, 0), 1), fy = Math.min(Math.max(localPosition.y / w - yi, 0), 1);
    if (fx + fy <= 1) return d[xi][yi] + fx * (d[xi + 1][yi] - d[xi][yi]) + fy * (d[xi][yi + 1] - d[xi][yi]);
    return d[xi + 1][yi + 1] + (1 - fx) * (d[xi][yi + 1] - d[xi + 1][yi + 1]) + (1 - fy) * (d[xi + 1][yi] - d[xi + 1][yi + 1]);
  }
  calculateLocalInertia(mass, target = new Vec3()) { return target.set(0, 0, 0); }
  volume() { return Number.MAX_VALUE; }
  updateBoundingSphereRadius() {
    const d = this.data, s = this.elementSize;
    this.boundingSphereRadius = new Vec3(d.length * s, (d[0] ? d[0].length : 0) * s, Math.max(Math.abs(this.maxValue), Math.abs(this.minValue))).length();
  }
  calculateWorldAABB(pos, quat, min, max) {
    const d = this.data, s = this.elementSize, v = new Vec3();
    min.set(Infinity, Infinity, Infinity); max.set(-Infinity, -Infinity, -Infinity);
    for (const x of [0, (d.length - 1) * s]) for (const y of [0, (d[0].length - 1) * s]) for (const z of [this.minValue, this.maxValue]) {
      quat.vmult(v.set(x, y, z), v); pos.vadd(v, v);
      min.set(Math.min(min.x, v.x), Math.min(min.y, v.y), Math.min(min.z, v.z)); max.set(Math.max(max.x, v.x), Math.max(max.y, v.y), Math.max(max.z, v.z));
    }
  }
  setHeightsFromImage() { unsupported('HEIGHTFIELD_IMAGE', 'Heightfield.setHeightsFromImage: read the image into data[x][y] and make a new Heightfield'); }
  // the engine's packed form: [1, points along x, points along y, element size, heights x-major...]
  _pack() {
    const d = this.data;
    if (!Array.isArray(d) || d.length < 2 || !d[0] || d[0].length < 2) throw new Error('SOFT_MESH_VERTEX_COUNT: Heightfield data needs at least 2 × 2 heights (data[x][y])');
    const nx = d.length, ny = d[0].length, out = new Float64Array(4 + nx * ny);
    out[0] = 1; out[1] = nx; out[2] = ny; out[3] = this.elementSize;
    for (let x = 0; x < nx; x++) {
      if (!d[x] || d[x].length !== ny) throw new Error(`SOFT_MESH_VERTEX_COUNT: Heightfield data[${x}] has ${d[x] ? d[x].length : 0} heights, data[0] ${ny} (every row the same length)`);
      for (let y = 0; y < ny; y++) out[4 + x * ny + y] = d[x][y];
    }
    return out;
  }
}
for (const name of ['getConvexTrianglePillar', 'getTriangleAt', 'getNormalAt', 'getAabbAtIndex', 'getTriangle', 'getCacheConvexTrianglePillar', 'setCachedConvexTrianglePillar', 'clearCachedConvexTrianglePillar'])
  Heightfield.prototype[name] = meshInternal('Heightfield', name);
// The engine shape of a mesh, made again after its vertices, scale or heights changed (shared by the bodies that use it).
const meshShape = (s) => {
  if (s._mesh === null || s._meshVersion !== s._version) { s._mesh = native.mesh(s._pack()); s._meshVersion = s._version; }
  return s._mesh;
};
export const Particle = stub('Particle', 'PARTICLE', shapeText);
// J24d: constraints are SoftStep joints (spec/js-physics-cannon-v1.md「拘束」). The page keeps the cannon-es objects; before
// every tick World._joints sends the joints whose values changed (native.joint), and the engine solves them inside its
// substeps (soft rows, spec/physics-softstep-world-v1.md §19). The joint id is the constraint id + 1.
const JOINT_POINT = 1, JOINT_HINGE = 2, JOINT_DISTANCE = 3, JOINT_LOCK = 4, JOINT_CONE = 5, JOINT_VALUES = 29;
// One row of a constraint as cannon-es shows it: maxForce / minForce (one limit per joint in the engine: every row of a
// constraint must have the same, minForce = -maxForce), enabled, and multiplier: the row's force in the last tick.
class JointEquation {
  constructor(c, row, maxForce) { this._c = c; this._row = row; this._max = maxForce; this._min = -maxForce; this._on = true; }
  get maxForce() { return this._max; }
  set maxForce(v) { this._max = v; }
  get minForce() { return this._min; }
  set minForce(v) { this._min = v; }
  get enabled() { return this._on; }
  set enabled(v) { this._on = !!v; }
  get multiplier() { return this._c._force(this._row); }
  get stiffness() { unsupported('EQUATION', 'equation.stiffness: SoftStep joints have one softness of their own (spec §19.2)'); }
  set stiffness(v) { unsupported('EQUATION', 'equation.stiffness: SoftStep joints have one softness of their own (spec §19.2)'); }
  get relaxation() { unsupported('EQUATION', 'equation.relaxation: SoftStep joints have one softness of their own (spec §19.2)'); }
  set relaxation(v) { unsupported('EQUATION', 'equation.relaxation: SoftStep joints have one softness of their own (spec §19.2)'); }
  setSpookParams() { unsupported('EQUATION', 'equation.setSpookParams: SoftStep joints have one softness of their own (spec §19.2)'); }
}
export class Constraint {
  constructor(bodyA, bodyB, options = {}) {
    if (new.target === Constraint) unsupported('CONSTRAINT', 'new Constraint(): a constraint of your own equations (SoftStep has PointToPoint, Hinge, Distance, Lock and ConeTwist joints)');
    if (!(bodyA instanceof Body) || !(bodyB instanceof Body)) throw new Error('JS_PHYSICS_JOINT_BODY: a constraint needs two bodies');
    if (bodyA === bodyB) throw new Error('JS_PHYSICS_JOINT_BODY: a constraint between a body and itself');
    this.id = Constraint.idCounter++;
    this.bodyA = bodyA; this.bodyB = bodyB;
    this.collideConnected = options.collideConnected !== undefined ? !!options.collideConnected : true;
    this.equations = [];
    this._kind = 0; this._world = null; this._live = false;
    this._last = new Float64Array(JOINT_VALUES); this._last[0] = NaN;
    if (options.wakeUpBodies !== false) { bodyA.wakeUp(); bodyB.wakeUp(); }
  }
  update() {}
  enable() { for (const e of this.equations) e.enabled = true; }
  disable() { for (const e of this.equations) e.enabled = false; }
  _rows(n, maxForce) { for (let i = 0; i < n; i++) this.equations.push(new JointEquation(this, i, maxForce)); }
  _maxForce() {
    const eq = this.equations, max = eq[0].maxForce;
    for (const e of eq) {
      if (e.maxForce !== max || e.minForce !== -max) unsupported('EQUATION', `constraint ${this.id}: rows with different maxForce or minForce != -maxForce (a SoftStep joint has one force limit for all its rows)`);
      if (e.enabled !== eq[0].enabled) unsupported('EQUATION', `constraint ${this.id}: some rows enabled and some not (a SoftStep joint is enabled or disabled as a whole)`);
    }
    return max;
  }
  // The joint's values (JsPhysicsWorld.Joint) for the bodies' slots now.
  _pack(o) {
    const A = this.bodyA, B = this.bodyB;
    o[0] = this.id + 1; o[1] = this._kind; o[2] = A._slot; o[3] = B._slot;
    o[4] = o[5] = o[6] = o[7] = o[8] = o[9] = 0;
    o[10] = 1; o[11] = 0; o[12] = 0; o[13] = 1; o[14] = 0; o[15] = 0;
    o[16] = 0; o[17] = 0; o[18] = 0; o[19] = 1; o[20] = 0;
    o[21] = this._maxForce(); o[22] = this.collideConnected ? 1 : 0; o[23] = this.equations[0].enabled ? 1 : 0;
    o[24] = 0; o[25] = 0; o[26] = 1e6; o[27] = 0; o[28] = 0;
    this._values(o);
  }
  _force(row) {
    const w = this._world;
    if (!w || !w._n || !this._live) return 0;
    const f = w._jointForce(this);
    return row < f.length ? f[row] : 0;
  }
}
Constraint.idCounter = 0;
const setV = (o, i, v) => { o[i] = v.x; o[i + 1] = v.y; o[i + 2] = v.z; };
export class PointToPointConstraint extends Constraint {
  constructor(bodyA, pivotA = new Vec3(), bodyB, pivotB = new Vec3(), maxForce = 1e6) {
    super(bodyA, bodyB);
    this._kind = JOINT_POINT;
    this.pivotA = pivotA.clone(); this.pivotB = pivotB.clone();
    this._rows(3, maxForce);
  }
  _values(o) { setV(o, 4, this.pivotA); setV(o, 7, this.pivotB); }
  _forces(f, g) { f[0] = g[0]; f[1] = g[1]; f[2] = g[2]; }
}
export class HingeConstraint extends PointToPointConstraint {
  constructor(bodyA, bodyB, options = {}) {
    const maxForce = typeof options.maxForce !== 'undefined' ? options.maxForce : 1e6;
    super(bodyA, options.pivotA ? options.pivotA.clone() : new Vec3(), bodyB, options.pivotB ? options.pivotB.clone() : new Vec3(), maxForce);
    this.collideConnected = options.collideConnected !== undefined ? !!options.collideConnected : true;
    this._kind = JOINT_HINGE;
    this.axisA = options.axisA ? options.axisA.clone() : new Vec3(1, 0, 0); this.axisA.normalize();
    this.axisB = options.axisB ? options.axisB.clone() : new Vec3(1, 0, 0); this.axisB.normalize();
    this._rows(2, maxForce);
    for (let i = 3; i < 5; i++) this.equations[i]._row = i;
    // the motor row: off at the start (cannon-es: enableMotor), its own force limit
    this.motorEquation = new JointEquation(this, 5, maxForce); this.motorEquation._on = false; this.motorEquation.targetVelocity = 0;
  }
  enableMotor() { this.motorEquation.enabled = true; }
  disableMotor() { this.motorEquation.enabled = false; }
  setMotorSpeed(speed) { this.motorEquation.targetVelocity = speed; }
  setMotorMaxForce(maxForce) { this.motorEquation.maxForce = maxForce; this.motorEquation.minForce = -maxForce; }
  _values(o) {
    super._values(o); setV(o, 10, this.axisA); setV(o, 13, this.axisB);
    const m = this.motorEquation;
    if (m.minForce !== -m.maxForce) unsupported('EQUATION', `hinge ${this.id}: motor minForce != -maxForce (one limit both ways in SoftStep)`);
    o[24] = m.enabled ? 1 : 0; o[25] = m.targetVelocity; o[26] = m.maxForce;
  }
  _forces(f, g) { f[0] = g[0]; f[1] = g[1]; f[2] = g[2]; f[3] = g[3]; f[4] = g[4]; f[5] = g[6]; }
}
export class LockConstraint extends PointToPointConstraint {
  constructor(bodyA, bodyB, options = {}) {
    const maxForce = typeof options.maxForce !== 'undefined' ? options.maxForce : 1e6;
    // the point: halfway between the two bodies now, in each body's frame; the rotation of B in A's frame now
    const mid = bodyA.position.vadd(bodyB.position).scale(0.5);
    super(bodyA, bodyA.pointToLocalFrame(mid), bodyB, bodyB.pointToLocalFrame(mid), maxForce);
    this.collideConnected = options.collideConnected !== undefined ? !!options.collideConnected : true;
    this._kind = JOINT_LOCK;
    this._relative = bodyA.quaternion.conjugate().mult(bodyB.quaternion); this._relative.normalize();
    this._rows(3, maxForce);
    for (let i = 3; i < 6; i++) this.equations[i]._row = i;
  }
  _values(o) { super._values(o); const r = this._relative; o[16] = r.x; o[17] = r.y; o[18] = r.z; o[19] = r.w; }
  _forces(f, g) { for (let i = 0; i < 6; i++) f[i] = g[i]; }
}
export class DistanceConstraint extends Constraint {
  constructor(bodyA, bodyB, distance, maxForce = 1e6) {
    super(bodyA, bodyB);
    this._kind = JOINT_DISTANCE;
    this.distance = typeof distance === 'undefined' ? bodyA.position.distanceTo(bodyB.position) : distance;
    this._rows(1, maxForce);
  }
  _values(o) { o[20] = this.distance; }
  _forces(f, g) { f[0] = g[0]; }
}
// A point joint with limits, as for a shoulder or a hip: the axis of B leans at most angle from the axis of A, and B turns at
// most twistAngle about it, either way. No turn is where the tangents (Vec3.tangents) of the two axes meet.
const coneT = [new Vec3(), new Vec3(), new Vec3(), new Vec3(), new Vec3(), new Vec3()];
export class ConeTwistConstraint extends PointToPointConstraint {
  constructor(bodyA, bodyB, options = {}) {
    const maxForce = typeof options.maxForce !== 'undefined' ? options.maxForce : 1e6;
    super(bodyA, options.pivotA ? options.pivotA.clone() : new Vec3(), bodyB, options.pivotB ? options.pivotB.clone() : new Vec3(), maxForce);
    this.collideConnected = !!options.collideConnected;   // cannon-es: off unless asked for
    this._kind = JOINT_CONE;
    this.axisA = options.axisA ? options.axisA.clone() : new Vec3();
    this.axisB = options.axisB ? options.axisB.clone() : new Vec3();
    this.angle = options.angle !== undefined ? options.angle : 0;
    this.twistAngle = options.twistAngle !== undefined ? options.twistAngle : 0;
    this._rows(2, maxForce);
    this.equations[3]._row = 3; this.equations[4]._row = 4;
    this.coneEquation = this.equations[3]; this.twistEquation = this.equations[4];
    const own = (e, name, key) => Object.defineProperty(e, name, {get: () => this[key], set: (v) => { this[key] = v; }});
    own(this.coneEquation, 'angle', 'angle'); own(this.twistEquation, 'maxAngle', 'twistAngle');
    this._axes = new Float64Array(6).fill(NaN); this._relative = new Quaternion();
  }
  // B's rotation in A's frame with the axes and their tangents together.
  _rest() {
    const a = this.axisA, b = this.axisB, k = this._axes;
    if (k[0] === a.x && k[1] === a.y && k[2] === a.z && k[3] === b.x && k[4] === b.y && k[5] === b.z) return this._relative;
    setV(k, 0, a); setV(k, 3, b);
    const [ua, a1, a2, ub, b1, b2] = coneT;
    a.unit(ua); b.unit(ub); ua.tangents(a1, a2); ub.tangents(b1, b2);
    const m = (i, j) => ua[i] * ub[j] + a1[i] * b1[j] + a2[i] * b2[j];
    const xx = m('x', 'x'), yy = m('y', 'y'), zz = m('z', 'z'), q = this._relative;
    const w2 = 1 + xx + yy + zz, x2 = 1 + xx - yy - zz, y2 = 1 - xx + yy - zz, z2 = 1 - xx - yy + zz, most = Math.max(w2, x2, y2, z2);
    if (most === w2) q.set(m('z', 'y') - m('y', 'z'), m('x', 'z') - m('z', 'x'), m('y', 'x') - m('x', 'y'), w2);
    else if (most === x2) q.set(x2, m('x', 'y') + m('y', 'x'), m('x', 'z') + m('z', 'x'), m('z', 'y') - m('y', 'z'));
    else if (most === y2) q.set(m('x', 'y') + m('y', 'x'), y2, m('y', 'z') + m('z', 'y'), m('x', 'z') - m('z', 'x'));
    else q.set(m('x', 'z') + m('z', 'x'), m('y', 'z') + m('z', 'y'), z2, m('y', 'x') - m('x', 'y'));
    q.normalize();
    return q;
  }
  _values(o) {
    super._values(o);
    const q = this._rest(), a = coneT[0], b = coneT[3], within = (x) => Math.min(Math.PI, Math.max(0, x));
    this.axisA.unit(a); this.axisB.unit(b); setV(o, 10, a); setV(o, 13, b);
    o[16] = q.x; o[17] = q.y; o[18] = q.z; o[19] = q.w;
    o[27] = within(this.angle); o[28] = within(this.twistAngle);
  }
  _forces(f, g) { f[0] = g[0]; f[1] = g[1]; f[2] = g[2]; f[3] = Math.sqrt(g[3] * g[3] + g[4] * g[4]); f[4] = g[5]; }
}
// Not a constraint: the page calls spring.applyForce() (usually on world postStep / preStep); it becomes the bodies'
// forces of the next tick (engine ApplyForce). Hooke's law along the anchors plus damping of the speed along them.
export class Spring {
  constructor(bodyA, bodyB, options = {}) {
    this.bodyA = bodyA; this.bodyB = bodyB;
    this.restLength = typeof options.restLength === 'number' ? options.restLength : 1;
    this.stiffness = options.stiffness || 100;
    this.damping = options.damping || 1;
    this.localAnchorA = new Vec3(); this.localAnchorB = new Vec3();
    if (options.localAnchorA) this.localAnchorA.copy(options.localAnchorA);
    if (options.localAnchorB) this.localAnchorB.copy(options.localAnchorB);
    if (options.worldAnchorA) this.setWorldAnchorA(options.worldAnchorA);
    if (options.worldAnchorB) this.setWorldAnchorB(options.worldAnchorB);
  }
  setWorldAnchorA(worldAnchorA) { this.bodyA.pointToLocalFrame(worldAnchorA, this.localAnchorA); }
  setWorldAnchorB(worldAnchorB) { this.bodyB.pointToLocalFrame(worldAnchorB, this.localAnchorB); }
  getWorldAnchorA(result) { this.bodyA.pointToWorldFrame(this.localAnchorA, result); }
  getWorldAnchorB(result) { this.bodyB.pointToWorldFrame(this.localAnchorB, result); }
  applyForce() {
    const A = this.bodyA, B = this.bodyB;
    const pa = A.pointToWorldFrame(this.localAnchorA), pb = B.pointToWorldFrame(this.localAnchorB);
    const ra = pa.vsub(A.position), rb = pb.vsub(B.position);   // arms from the body positions (applyForce's relative points)
    const d = pb.vsub(pa), len = d.length();
    const n = len > 0 ? d.scale(1 / len) : new Vec3(0, 0, 0);
    const va = A.getVelocityAtWorldPoint(pa, new Vec3()), vb = B.getVelocityAtWorldPoint(pb, new Vec3());
    const speed = vb.vsub(va).dot(n);   // > 0: the anchors move apart
    const f = n.scale(-this.stiffness * (len - this.restLength) - this.damping * speed);   // the force on B
    B.applyForce(f, rb);
    A.applyForce(f.negate(), ra);
  }
}
export const SPHSystem = stub('SPHSystem', 'SPH_SYSTEM', 'is not in the engine physics');
export const Trimesh_ = undefined;
const innerText = 'is an internal part of cannon-es that the engine physics does not have (SoftStep solves contacts itself)';
export const Equation = stub('Equation', 'EQUATION', innerText);
export const FrictionEquation = stub('FrictionEquation', 'FRICTION_EQUATION', innerText);
export const RotationalEquation = stub('RotationalEquation', 'ROTATIONAL_EQUATION', innerText);
export const RotationalMotorEquation = stub('RotationalMotorEquation', 'ROTATIONAL_MOTOR_EQUATION', innerText);
export const ConeEquation = stub('ConeEquation', 'CONE_EQUATION', innerText);
export const JacobianElement = stub('JacobianElement', 'JACOBIAN_ELEMENT', innerText);
export const Narrowphase = stub('Narrowphase', 'NARROWPHASE', innerText);
export const ObjectCollisionMatrix = stub('ObjectCollisionMatrix', 'COLLISION_MATRIX', innerText);
export const ArrayCollisionMatrix = stub('ArrayCollisionMatrix', 'COLLISION_MATRIX', innerText);
export const OverlapKeeper = stub('OverlapKeeper', 'OVERLAP_KEEPER', innerText);
export const Pool = stub('Pool', 'POOL', innerText);
export const Vec3Pool = stub('Vec3Pool', 'POOL', innerText);

export class Material {
  constructor(options = {}) {
    let name = '';
    if (typeof options === 'string') { name = options; options = {}; }
    this.name = name;
    this.id = Material.idCounter++;
    this.friction = typeof options.friction !== 'undefined' ? options.friction : -1;
    this.restitution = typeof options.restitution !== 'undefined' ? options.restitution : -1;
  }
}
Material.idCounter = 0;

export class ContactMaterial {
  constructor(m1, m2, options = {}) {
    this.id = ContactMaterial.idCounter++;
    this.materials = [m1, m2];
    this.friction = options.friction ?? 0.3;
    this.restitution = options.restitution ?? 0.3;
    this.contactEquationStiffness = options.contactEquationStiffness ?? 1e7;
    this.contactEquationRelaxation = options.contactEquationRelaxation ?? 3;
    this.frictionEquationStiffness = options.frictionEquationStiffness ?? 1e7;
    this.frictionEquationRelaxation = options.frictionEquationRelaxation ?? 3;
  }
}
ContactMaterial.idCounter = 0;

// Broad phases and solvers are accepted (world.broadphase = new SAPBroadphase(world), world.solver.iterations = 10) and
// do nothing: SoftStep has its own (listed in the spec).
export class Broadphase { constructor() { this.world = null; this.useBoundingBoxes = false; this.dirty = true; } setWorld(w) { this.world = w; } }
export class NaiveBroadphase extends Broadphase {}
export class SAPBroadphase extends Broadphase { constructor(world) { super(); this.axisIndex = 0; if (world) this.setWorld(world); } autoDetectAxis() {} }
export class GridBroadphase extends Broadphase { constructor() { super(); } }
export class Solver { constructor() { this.equations = []; this.iterations = 10; this.tolerance = 1e-7; } addEquation() {} removeEquation() {} removeAllEquations() {} }
export class GSSolver extends Solver {}
export class SplitSolver extends Solver { constructor(subsolver) { super(); this.subsolver = subsolver; } }

// ---------------------------------------------------------------- bodies

export const BODY_TYPES = {DYNAMIC: 1, STATIC: 2, KINEMATIC: 4};
export const BODY_SLEEP_STATES = {AWAKE: 0, SLEEPY: 1, SLEEPING: 2};

const tmpA = new Vec3(), tmpB = new Vec3(), tmpC = new Vec3(), tmpQ = new Quaternion(), tmpQ2 = new Quaternion();

const placed = (offset, turn) => (offset !== undefined && (offset.x !== 0 || offset.y !== 0 || offset.z !== 0)) || (turn !== undefined && (turn.x !== 0 || turn.y !== 0 || turn.z !== 0));
const shapeKind = (s) => (s instanceof Sphere ? 1 : s instanceof Plane ? 2 : s instanceof Cylinder ? 3 : s instanceof ConvexPolyhedron ? 4 : isMesh(s) ? 5 : 0);
// What the solver has of a shape's size, into o at i.
const shapeSize = (s, o, i) => {
  if (s instanceof Sphere) { o[i] = s.radius; o[i + 1] = 0; o[i + 2] = 0; }
  else if (s instanceof Box) setV(o, i, s.halfExtents);
  else if (s instanceof Cylinder) { o[i] = s.radiusTop; o[i + 1] = s.height / 2; o[i + 2] = s.radiusBottom; }
  else { o[i] = 0; o[i + 1] = 0; o[i + 2] = 0; }
};
// The box around a shape at a place, joined to lo..hi.
const boxA = new Vec3(), boxB = new Vec3(), boxC = new Vec3();
const joinBox = (s, p, q, lo, hi) => {
  let ex, ey, ez;
  if (s instanceof Sphere) ex = ey = ez = s.radius;
  else if (s instanceof Box || s instanceof Cylinder) {
    const r = s instanceof Cylinder ? Math.max(s.radiusTop, s.radiusBottom) : 0, h = s.halfExtents;
    if (r === 0) { boxA.set(h.x, 0, 0); boxB.set(0, h.y, 0); boxC.set(0, 0, h.z); } else { boxA.set(r, 0, 0); boxB.set(0, s.height / 2, 0); boxC.set(0, 0, r); }
    q.vmult(boxA, boxA); q.vmult(boxB, boxB); q.vmult(boxC, boxC);
    ex = Math.abs(boxA.x) + Math.abs(boxB.x) + Math.abs(boxC.x); ey = Math.abs(boxA.y) + Math.abs(boxB.y) + Math.abs(boxC.y); ez = Math.abs(boxA.z) + Math.abs(boxB.z) + Math.abs(boxC.z);
  } else if (s instanceof ConvexPolyhedron || isMesh(s)) {
    s.calculateWorldAABB(p, q, boxA, boxB);
    lo.set(Math.min(lo.x, boxA.x), Math.min(lo.y, boxA.y), Math.min(lo.z, boxA.z)); hi.set(Math.max(hi.x, boxB.x), Math.max(hi.y, boxB.y), Math.max(hi.z, boxB.z));
    return;
  } else ex = ey = ez = Number.MAX_VALUE;
  lo.set(Math.min(lo.x, p.x - ex), Math.min(lo.y, p.y - ey), Math.min(lo.z, p.z - ez)); hi.set(Math.max(hi.x, p.x + ex), Math.max(hi.y, p.y + ey), Math.max(hi.z, p.z + ez));
};

export class Body extends EventTarget {
  constructor(options = {}) {
    super();
    this.id = Body.idCounter++;
    this.index = -1;
    this.world = null;
    this.vlambda = new Vec3(); this.wlambda = new Vec3();
    this.collisionFilterGroup = typeof options.collisionFilterGroup === 'number' ? options.collisionFilterGroup : 1;
    this.collisionFilterMask = typeof options.collisionFilterMask === 'number' ? options.collisionFilterMask : -1;
    this.collisionResponse = typeof options.collisionResponse === 'boolean' ? options.collisionResponse : true;
    this.position = new Vec3(); this.previousPosition = new Vec3(); this.interpolatedPosition = new Vec3(); this.initPosition = new Vec3();
    if (options.position) { this.position.copy(options.position); this.previousPosition.copy(options.position); this.interpolatedPosition.copy(options.position); this.initPosition.copy(options.position); }
    this.velocity = new Vec3(); if (options.velocity) this.velocity.copy(options.velocity);
    this.initVelocity = new Vec3();
    this.force = new Vec3();
    const mass = typeof options.mass === 'number' ? options.mass : 0;
    this.mass = mass;
    this.invMass = mass > 0 ? 1 / mass : 0;
    this.material = options.material || null;
    this.linearDamping = typeof options.linearDamping === 'number' ? options.linearDamping : 0.01;
    this.type = mass <= 0 ? Body.STATIC : Body.DYNAMIC;
    if (typeof options.type === typeof Body.STATIC) this.type = options.type;
    this.allowSleep = typeof options.allowSleep !== 'undefined' ? options.allowSleep : true;
    this.sleepState = Body.AWAKE;
    this.sleepSpeedLimit = typeof options.sleepSpeedLimit !== 'undefined' ? options.sleepSpeedLimit : 0.1;
    this.sleepTimeLimit = typeof options.sleepTimeLimit !== 'undefined' ? options.sleepTimeLimit : 1;
    // a fraction first, so V8 keeps this field as a double from the start: addBody stores world.time here, and the first
    // body added at a fractional time would otherwise change the field of every Body (all the engine's loops over 10k
    // bodies were thrown away and ran unoptimised for that step: 10-20 ms at the first ball shot during play)
    this.timeLastSleepy = 0.5; this.timeLastSleepy = 0;
    this.wakeUpAfterNarrowphase = false;
    this.torque = new Vec3();
    this.quaternion = new Quaternion(); this.initQuaternion = new Quaternion(); this.previousQuaternion = new Quaternion(); this.interpolatedQuaternion = new Quaternion();
    if (options.quaternion) { this.quaternion.copy(options.quaternion); this.initQuaternion.copy(options.quaternion); this.previousQuaternion.copy(options.quaternion); this.interpolatedQuaternion.copy(options.quaternion); }
    this.angularVelocity = new Vec3(); if (options.angularVelocity) this.angularVelocity.copy(options.angularVelocity);
    this.initAngularVelocity = new Vec3();
    this.shapes = []; this.shapeOffsets = []; this.shapeOrientations = [];
    this.inertia = new Vec3(); this.invInertia = new Vec3(); this.invInertiaWorld = new Mat3(); this.invMassSolve = 0; this.invInertiaSolve = new Vec3(); this.invInertiaWorldSolve = new Mat3();
    this.fixedRotation = typeof options.fixedRotation !== 'undefined' ? options.fixedRotation : false;
    this.angularDamping = typeof options.angularDamping !== 'undefined' ? options.angularDamping : 0.01;
    this.linearFactor = new Vec3(1, 1, 1); if (options.linearFactor) this.linearFactor.copy(options.linearFactor);
    this.angularFactor = new Vec3(1, 1, 1); if (options.angularFactor) this.angularFactor.copy(options.angularFactor);
    this.aabb = new AABB(); this.aabbNeedsUpdate = true;
    this.boundingRadius = 0;
    this.wlambda = new Vec3();
    this.isTrigger = Boolean(options.isTrigger);
    if (options.shape) this.addShape(options.shape);
    this.updateMassProperties();
    // the engine's part: the native slot and what was sent last (changes are found by comparing with the shared state)
    this._slot = -1; this._sent = null; this._class = 0;
  }

  addShape(shape, offset, orientation) {
    if (!(shape instanceof Box || shape instanceof Sphere || shape instanceof Plane || shape instanceof ConvexPolyhedron || isMesh(shape)))
      unsupported('SHAPE', `addShape: ${shape && shape.constructor ? shape.constructor.name : typeof shape} (SoftStep has Box, Sphere, Cylinder, ConvexPolyhedron, Plane, Trimesh and Heightfield)`);
    this.shapes.push(shape); this.shapeOffsets.push(offset ? offset.clone() : new Vec3()); this.shapeOrientations.push(orientation ? orientation.clone() : new Quaternion());
    this.shapeOrientations[this.shapes.length - 1].normalize();
    shape.body = this;
    this.updateMassProperties(); this.updateBoundingRadius(); this.aabbNeedsUpdate = true;
    if (this.world) this.world._reAdd(this);
    return this;
  }
  removeShape(shape) {
    const i = this.shapes.indexOf(shape);
    if (i === -1) return this;
    this.shapes.splice(i, 1); this.shapeOffsets.splice(i, 1); this.shapeOrientations.splice(i, 1);
    shape.body = null;
    this.updateMassProperties(); this.updateBoundingRadius();
    if (this.world) this.world._reAdd(this);
    return this;
  }
  updateBoundingRadius() { this.boundingRadius = this.shapes.reduce((r, s, i) => Math.max(r, this.shapeOffsets[i].length() + s.boundingSphereRadius), 0); }
  updateAABB() {
    const lo = this.aabb.lowerBound, hi = this.aabb.upperBound, n = this.shapes.length;
    if (n === 0) { lo.copy(this.position); hi.copy(this.position); return; }
    lo.set(Infinity, Infinity, Infinity); hi.set(-Infinity, -Infinity, -Infinity);
    for (let i = 0; i < n; i++) {
      this.quaternion.vmult(this.shapeOffsets[i], tmpA); this.position.vadd(tmpA, tmpA);
      this.quaternion.mult(this.shapeOrientations[i], tmpQ2);
      joinBox(this.shapes[i], tmpA, tmpQ2, lo, hi);
    }
    this.aabbNeedsUpdate = false;
  }
  // More than one shape, or one that is not at the body's place: the engine's compound (a plane or a mesh alone only moves).
  _compound() { const s = this.shapes; return s.length > 1 || (s.length === 1 && placed(this.shapeOffsets[0], this.shapeOrientations[0]) && !(s[0] instanceof Plane || isMesh(s[0]))); }
  updateMassProperties() {
    this.invMass = this.mass > 0 ? 1 / this.mass : 0;
    const s = this.shapes[0];
    if (this._compound()) {
      // the box around all shapes, as cannon-es (the engine computes the same)
      tmpA.set(Infinity, Infinity, Infinity); tmpB.set(-Infinity, -Infinity, -Infinity);
      for (let i = 0; i < this.shapes.length; i++) joinBox(this.shapes[i], this.shapeOffsets[i], this.shapeOrientations[i], tmpA, tmpB);
      const x = tmpB.x - tmpA.x, y = tmpB.y - tmpA.y, z = tmpB.z - tmpA.z, m = this.mass / 12;
      this.inertia.set(m * (y * y + z * z), m * (x * x + z * z), m * (x * x + y * y));
    } else if (s) s.calculateLocalInertia(this.mass, this.inertia); else this.inertia.set(0, 0, 0);
    const fixed = this.fixedRotation;
    this.invInertia.set(this.inertia.x > 0 && !fixed ? 1 / this.inertia.x : 0, this.inertia.y > 0 && !fixed ? 1 / this.inertia.y : 0, this.inertia.z > 0 && !fixed ? 1 / this.inertia.z : 0);
    if (this.world) this.world._reAdd(this);
  }
  pointToLocalFrame(worldPoint, result = new Vec3()) { worldPoint.vsub(this.position, result); this.quaternion.conjugate(tmpQ).vmult(result, result); return result; }
  vectorToLocalFrame(worldVector, result = new Vec3()) { this.quaternion.conjugate(tmpQ).vmult(worldVector, result); return result; }
  pointToWorldFrame(localPoint, result = new Vec3()) { this.quaternion.vmult(localPoint, result); result.vadd(this.position, result); return result; }
  vectorToWorldFrame(localVector, result = new Vec3()) { this.quaternion.vmult(localVector, result); return result; }
  // A point relative to the body position (a convex polyhedron's vertex origin) as the arm about the centre of mass.
  _arm(relativePoint) {
    const s = this.shapes[0];
    if (!s || !s._com || this._compound()) return relativePoint;   // a compound turns about the body's position
    const c = this.quaternion.vmult(s._com, tmpC);
    return tmpC.set(relativePoint.x - c.x, relativePoint.y - c.y, relativePoint.z - c.z);
  }
  getVelocityAtWorldPoint(worldPoint, result) {
    const r = this._arm(worldPoint.vsub(this.position, tmpB));
    this.angularVelocity.cross(r, result);
    this.velocity.vadd(result, result);
    return result;
  }
  wakeUp() {
    const prior = this.sleepState;
    this.sleepState = Body.AWAKE;
    this.wakeUpAfterNarrowphase = false;
    if (this.world) this.world._wake(this);
    if (prior === Body.SLEEPING) this.dispatchEvent(Body.wakeupEvent);
  }
  sleep() { unsupported('BODY_SLEEP', 'body.sleep(): SoftStep puts whole islands to sleep by itself (world.allowSleep); a body cannot be sent to sleep'); }
  sleepTick() {}
  applyForce(force, relativePoint = new Vec3()) {
    if (this.type !== Body.DYNAMIC) return;
    if (this.sleepState === Body.SLEEPING) this.wakeUp();
    const t = this._arm(relativePoint).cross(force, tmpA);
    this.force.vadd(force, this.force); this.torque.vadd(t, this.torque);
  }
  applyLocalForce(localForce, localPoint = new Vec3()) {
    if (this.type !== Body.DYNAMIC) return;
    const f = this.vectorToWorldFrame(localForce, new Vec3()), p = this.vectorToWorldFrame(localPoint, new Vec3());
    this.applyForce(f, p);
  }
  applyTorque(torque) {
    if (this.type !== Body.DYNAMIC) return;
    if (this.sleepState === Body.SLEEPING) this.wakeUp();
    this.torque.vadd(torque, this.torque);
  }
  applyImpulse(impulse, relativePoint = new Vec3()) {
    if (this.type !== Body.DYNAMIC) return;
    if (this.sleepState === Body.SLEEPING) this.wakeUp();
    const im = this.invMass;
    this.velocity.x += impulse.x * im; this.velocity.y += impulse.y * im; this.velocity.z += impulse.z * im;
    // angular: the world inverse inertia (R diag(invInertia) R^T) times r x impulse; a convex polyhedron's full tensor
    const w = this._turned(this._arm(relativePoint).cross(impulse, tmpA));
    this.angularVelocity.x += w.x; this.angularVelocity.y += w.y; this.angularVelocity.z += w.z;
  }
  // The world inverse inertia times an angular impulse (into a shared vector).
  _turned(r) {
    const local = this.quaternion.conjugate(tmpQ).vmult(r, tmpB);
    const k = this.shapes[0] && !this._compound() && this.shapes[0]._invUnit;
    if (k && this.invMass > 0 && !this.fixedRotation) {
      const f = this.shapes[0]._props.volume * this.invMass, x = local.x, y = local.y, z = local.z;
      local.x = f * (k[0] * x + k[1] * y + k[2] * z); local.y = f * (k[3] * x + k[4] * y + k[5] * z); local.z = f * (k[6] * x + k[7] * y + k[8] * z);
    } else { local.x *= this.invInertia.x; local.y *= this.invInertia.y; local.z *= this.invInertia.z; }
    return this.quaternion.vmult(local, tmpA);
  }
  // The speed along a direction that a unit impulse along it at a world point gives that point.
  _pushed(point, direction) {
    const r = this._arm(point.vsub(this.position, tmpB)), x = r.x, y = r.y, z = r.z;
    const w = this._turned(r.cross(direction, tmpA));
    return this.invMass + direction.x * (w.y * z - w.z * y) + direction.y * (w.z * x - w.x * z) + direction.z * (w.x * y - w.y * x);
  }
  applyLocalImpulse(localImpulse, localPoint = new Vec3()) {
    if (this.type !== Body.DYNAMIC) return;
    const i = this.vectorToWorldFrame(localImpulse, new Vec3()), p = this.vectorToWorldFrame(localPoint, new Vec3());
    this.applyImpulse(i, p);
  }
  integrate() { unsupported('BODY_INTEGRATE', 'body.integrate(): the engine integrates inside world.step()'); }
}
Body.idCounter = 0;
Body.COLLIDE_EVENT_NAME = 'collide';
Body.DYNAMIC = BODY_TYPES.DYNAMIC; Body.STATIC = BODY_TYPES.STATIC; Body.KINEMATIC = BODY_TYPES.KINEMATIC;
Body.AWAKE = BODY_SLEEP_STATES.AWAKE; Body.SLEEPY = BODY_SLEEP_STATES.SLEEPY; Body.SLEEPING = BODY_SLEEP_STATES.SLEEPING;
Body.wakeupEvent = {type: 'wakeup'};
Body.sleepyEvent = {type: 'sleepy'};
Body.sleepEvent = {type: 'sleep'};

// The contact of a 'collide' event (cannon-es: a ContactEquation): bi, bj, the normal ni from bi towards bj, the contact
// point relative to each body (ri, rj) and the approach speed along the normal before the step.
export class ContactEquation {
  constructor(bi, bj, si = 0, sj = 0) { this.bi = bi; this.bj = bj; this.si = bi && bi.shapes[si]; this.sj = bj && bj.shapes[sj]; this.ni = new Vec3(); this.ri = new Vec3(); this.rj = new Vec3(); this.restitution = 0; this.enabled = true; this._impact = 0; }
  getImpactVelocityAlongNormal() { return this._impact; }
}

// ---------------------------------------------------------------- rays

export const RAY_MODES = {CLOSEST: 1, ANY: 2, ALL: 4};

export class RaycastResult {
  constructor() {
    this.rayFromWorld = new Vec3(); this.rayToWorld = new Vec3(); this.hitNormalWorld = new Vec3(); this.hitPointWorld = new Vec3();
    this.hasHit = false; this.shape = null; this.body = null; this.hitFaceIndex = -1; this.distance = -1; this.shouldStop = false;
  }
  reset() {
    this.rayFromWorld.setZero(); this.rayToWorld.setZero(); this.hitNormalWorld.setZero(); this.hitPointWorld.setZero();
    this.hasHit = false; this.shape = null; this.body = null; this.hitFaceIndex = -1; this.distance = -1; this.shouldStop = false;
  }
  abort() { this.shouldStop = true; }
  set(rayFromWorld, rayToWorld, hitNormalWorld, hitPointWorld, shape, body, distance) {
    this.rayFromWorld.copy(rayFromWorld); this.rayToWorld.copy(rayToWorld); this.hitNormalWorld.copy(hitNormalWorld); this.hitPointWorld.copy(hitPointWorld);
    this.shape = shape; this.body = body; this.distance = distance;
  }
}

export class Ray {
  constructor(from = new Vec3(), to = new Vec3()) {
    this.from = from.clone(); this.to = to.clone(); this.direction = new Vec3(); this.precision = 0.0001; this.checkCollisionResponse = true;
    this.skipBackfaces = false; this.collisionFilterMask = -1; this.collisionFilterGroup = -1; this.mode = Ray.ANY; this.result = new RaycastResult();
    this.hasHit = false; this.callback = () => {};
  }
  intersectWorld(world, options = {}) {
    this.mode = options.mode ?? Ray.ANY;
    this.result = options.result ?? new RaycastResult();
    this.skipBackfaces = !!options.skipBackfaces;
    this.collisionFilterMask = options.collisionFilterMask ?? -1;
    this.collisionFilterGroup = options.collisionFilterGroup ?? -1;
    this.checkCollisionResponse = options.checkCollisionResponse ?? true;
    if (options.from) this.from.copy(options.from);
    if (options.to) this.to.copy(options.to);
    this.callback = options.callback ?? (() => {});
    this.hasHit = world._raycast(this.from, this.to, this, this.mode, this.result, this.callback);
    return this.hasHit;
  }
}
Ray.CLOSEST = RAY_MODES.CLOSEST; Ray.ANY = RAY_MODES.ANY; Ray.ALL = RAY_MODES.ALL;

// ---------------------------------------------------------------- vehicles

// A position and a rotation (a wheel's worldTransform).
export class Transform {
  constructor(options = {}) {
    this.position = new Vec3(); this.quaternion = new Quaternion();
    if (options.position) this.position.copy(options.position);
    if (options.quaternion) this.quaternion.copy(options.quaternion);
  }
  pointToLocal(worldPoint, result) { return Transform.pointToLocalFrame(this.position, this.quaternion, worldPoint, result); }
  pointToWorld(localPoint, result) { return Transform.pointToWorldFrame(this.position, this.quaternion, localPoint, result); }
  vectorToWorldFrame(localVector, result = new Vec3()) { this.quaternion.vmult(localVector, result); return result; }
  static pointToLocalFrame(position, quaternion, worldPoint, result = new Vec3()) { worldPoint.vsub(position, result); quaternion.conjugate(tmpQ).vmult(result, result); return result; }
  static pointToWorldFrame(position, quaternion, localPoint, result = new Vec3()) { quaternion.vmult(localPoint, result); result.vadd(position, result); return result; }
  static vectorToWorldFrame(quaternion, localVector, result = new Vec3()) { quaternion.vmult(localVector, result); return result; }
  static vectorToLocalFrame(position, quaternion, worldVector, result = new Vec3()) { quaternion.conjugate(tmpQ).vmult(worldVector, result); return result; }
}

// One wheel of a RaycastVehicle: the author's settings and what the last update found.
export class WheelInfo {
  constructor(options = {}) {
    const v = (x) => (x ? new Vec3(x.x, x.y, x.z) : new Vec3()), n = (x, d) => (x === undefined ? d : x);
    this.chassisConnectionPointLocal = v(options.chassisConnectionPointLocal); this.chassisConnectionPointWorld = v(options.chassisConnectionPointWorld);
    this.directionLocal = v(options.directionLocal); this.directionWorld = v(options.directionWorld);
    this.axleLocal = v(options.axleLocal); this.axleWorld = v(options.axleWorld);
    this.maxSuspensionTravel = n(options.maxSuspensionTravel, 1);
    this.customSlidingRotationalSpeed = n(options.customSlidingRotationalSpeed, -0.1);
    this.useCustomSlidingRotationalSpeed = n(options.useCustomSlidingRotationalSpeed, false);
    this.sliding = false;
    this.suspensionRestLength = n(options.suspensionRestLength, 1); this.suspensionMaxLength = n(options.suspensionMaxLength, 2);
    this.radius = n(options.radius, 1);
    this.suspensionStiffness = n(options.suspensionStiffness, 100);
    this.dampingCompression = n(options.dampingCompression, 10); this.dampingRelaxation = n(options.dampingRelaxation, 10);
    this.frictionSlip = n(options.frictionSlip, 10.5);
    this.forwardAcceleration = n(options.forwardAcceleration, 1); this.sideAcceleration = n(options.sideAcceleration, 1);
    this.steering = 0; this.rotation = 0; this.deltaRotation = 0;
    this.rollInfluence = n(options.rollInfluence, 0.01);
    this.maxSuspensionForce = n(options.maxSuspensionForce, Number.MAX_VALUE);
    this.isFrontWheel = n(options.isFrontWheel, true);
    this.clippedInvContactDotSuspension = 1; this.suspensionRelativeVelocity = 0; this.suspensionForce = 0; this.suspensionLength = 0;
    this.slipInfo = 0; this.skidInfo = 0; this.sideImpulse = 0; this.forwardImpulse = 0;
    this.engineForce = 0; this.brake = 0;
    this.raycastResult = new RaycastResult();
    this.worldTransform = new Transform();
    this.isInContact = false;
    this._forward = new Vec3(); this._axle = new Vec3();
  }
  // What the ray of this update means for the spring: how fast it closes, and how much the ground leans from its direction.
  updateWheel(chassis) {
    const hit = this.raycastResult;
    this.clippedInvContactDotSuspension = 1; this.suspensionRelativeVelocity = 0;
    if (!this.isInContact) { this.suspensionLength = this.suspensionRestLength; this.directionWorld.negate(hit.hitNormalWorld); return; }
    const lean = hit.hitNormalWorld.dot(hit.directionWorld || this.directionWorld);
    if (lean >= -0.1) { this.clippedInvContactDotSuspension = 10; return; }   // nearly along the ground: no speed is read from it
    chassis.getVelocityAtWorldPoint(hit.hitPointWorld, vehV);
    this.clippedInvContactDotSuspension = -1 / lean;
    this.suspensionRelativeVelocity = hit.hitNormalWorld.dot(vehV) * this.clippedInvContactDotSuspension;
  }
}

const vehV = new Vec3(), vehW = new Vec3(), vehF = new Vec3(), vehR = new Vec3(), vehA = new Vec3(), vehB = new Vec3(), vehQ = new Quaternion(), vehQ2 = new Quaternion();
const AXES = [new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1)], AXIS_NAME = ['x', 'y', 'z'];
const RAY = 7, RAY_HIT = 6;

// A car on rays (the model of Bullet's btRaycastVehicle, which cannon-es follows too): the wheels are not bodies; each is a ray
// from the chassis with a spring, and tyre friction where it meets the ground. The rays of every vehicle of a world are cast
// in one call per step (World._wheelHits), however many cars there are.
export class RaycastVehicle {
  constructor(options = {}) {
    if (!(options.chassisBody instanceof Body)) throw new Error('RaycastVehicle: options.chassisBody must be a Body');
    this.chassisBody = options.chassisBody;
    this.wheelInfos = [];
    this.sliding = false;
    this.world = null;
    this.indexRightAxis = options.indexRightAxis !== undefined ? options.indexRightAxis : 2;
    this.indexForwardAxis = options.indexForwardAxis !== undefined ? options.indexForwardAxis : 0;
    this.indexUpAxis = options.indexUpAxis !== undefined ? options.indexUpAxis : 1;
    this.constraints = [];
    this.currentVehicleSpeedKmHour = 0;
    this.numWheelsOnGround = 0;
    this.preStepCallback = () => { this.updateVehicle(this.world.dt); };
    this._rays = new Float64Array(0); this._hits = new Float64Array(0); this._tick = -1;   // see World._wheelHits
    this._rest = null;   // where the wheels stood when the chassis went to sleep
  }
  addWheel(options = {}) { this.wheelInfos.push(new WheelInfo(options)); return this.wheelInfos.length - 1; }
  setSteeringValue(value, wheelIndex) { this.wheelInfos[wheelIndex].steering = value; }
  applyEngineForce(value, wheelIndex) { this.wheelInfos[wheelIndex].engineForce = value; }
  setBrake(brake, wheelIndex) { this.wheelInfos[wheelIndex].brake = brake; }
  addToWorld(world) {
    world.addBody(this.chassisBody);
    if (this.world === world) return;
    this.world = world;
    world._vehicles.push(this);
    world.addEventListener('preStep', this.preStepCallback);
  }
  removeFromWorld(world) {
    world.removeEventListener('preStep', this.preStepCallback);
    world.removeBody(this.chassisBody);
    const i = world._vehicles.indexOf(this);
    if (i !== -1) world._vehicles.splice(i, 1);
    this.world = null;
  }
  getVehicleAxisWorld(axisIndex, result) { result.set(axisIndex === 0 ? 1 : 0, axisIndex === 1 ? 1 : 0, axisIndex === 2 ? 1 : 0); this.chassisBody.vectorToWorldFrame(result, result); return result; }
  getWheelTransformWorld(wheelIndex) { return this.wheelInfos[wheelIndex].worldTransform; }

  updateVehicle(timeStep) {
    const chassis = this.chassisBody, wheels = this.wheelInfos, n = wheels.length;
    for (let i = 0; i < n; i++) this.updateWheelTransform(i);
    this.currentVehicleSpeedKmHour = 3.6 * chassis.velocity.length();
    if (this.getVehicleAxisWorld(this.indexForwardAxis, vehV).dot(chassis.velocity) < 0) this.currentVehicleSpeedKmHour *= -1;
    if (n === 0) return;
    this._cast();
    if (this._sleeps()) return;
    this.updateSuspension(timeStep);
    for (let i = 0; i < n; i++) {
      const w = wheels[i], hit = w.raycastResult;
      if (w.suspensionForce > w.maxSuspensionForce) w.suspensionForce = w.maxSuspensionForce;
      if (w.suspensionForce > 0) chassis.applyForce(hit.hitNormalWorld.scale(w.suspensionForce, vehF), hit.hitPointWorld.vsub(chassis.position, vehR));
    }
    this.updateFriction(timeStep);
    // the turn each wheel makes for the way it rolled: about the axle, so that its lowest point stays on the ground
    const sign = this.indexUpAxis === 1 ? -1 : 1;
    for (let i = 0; i < n; i++) {
      const w = wheels[i];
      if (w.isInContact) {
        chassis.getVelocityAtWorldPoint(w.chassisConnectionPointWorld, vehV);
        const f = this.getVehicleAxisWorld(this.indexForwardAxis, vehF), g = w.raycastResult.hitNormalWorld;
        f.addScaledVector(-f.dot(g), g, f);
        w.deltaRotation = (sign * f.dot(vehV) * timeStep) / w.radius;
      }
      if ((w.sliding || !w.isInContact) && w.engineForce !== 0 && w.useCustomSlidingRotationalSpeed)
        w.deltaRotation = Math.sign(w.engineForce) * w.customSlidingRotationalSpeed * timeStep;
      if (Math.abs(w.brake) > Math.abs(w.engineForce)) w.deltaRotation = 0;   // the brakes hold the wheel
      w.rotation += w.deltaRotation;
      w.deltaRotation *= 0.99;   // in the air it goes on turning, a little slower each step
    }
  }

  // A parked car: while the chassis sleeps and nothing asks it to move, its springs are left alone. It wakes when a wheel's
  // ground changes (cannon-es: a car pushes its own chassis each step and so never sleeps).
  _sleeps() {
    const wheels = this.wheelInfos, chassis = this.chassisBody;
    if (chassis.sleepState !== Body.SLEEPING) { this._rest = null; return false; }
    let same = true;
    if (this._rest === null) this._rest = wheels.map((w) => ({body: w.raycastResult.body, length: w.suspensionLength, steering: w.steering}));
    for (let i = 0; i < wheels.length && same; i++) {
      const w = wheels[i], r = this._rest[i];
      same = w.engineForce === 0 && r !== undefined && r.body === w.raycastResult.body && r.steering === w.steering && Math.abs(r.length - w.suspensionLength) < 1e-3;
    }
    if (same) return true;
    this._rest = null;
    chassis.wakeUp();
    return false;
  }

  updateSuspension() {
    const mass = this.chassisBody.mass;
    this.numWheelsOnGround = 0;
    for (const w of this.wheelInfos) {
      if (!w.isInContact) { w.suspensionForce = 0; continue; }
      this.numWheelsOnGround++;
      const v = w.suspensionRelativeVelocity;
      const f = w.suspensionStiffness * (w.suspensionRestLength - w.suspensionLength) * w.clippedInvContactDotSuspension - (v < 0 ? w.dampingCompression : w.dampingRelaxation) * v;
      w.suspensionForce = Math.max(0, f * mass);
    }
  }

  // The rays of all wheels: this step's, already cast with those of the world's other vehicles, or now.
  _cast() {
    const world = this.world || this.chassisBody.world, wheels = this.wheelInfos;
    if (!world) unsupported('VEHICLE_WORLD', 'updateVehicle: the chassis is in no world (vehicle.addToWorld(world))');
    world._wheelHits(this);
    for (let i = 0; i < wheels.length; i++) this._found(world, wheels[i], i);
  }
  // Each wheel's ray from the pose the chassis has now, into this._rays; false when that changes nothing.
  _aim() {
    const wheels = this.wheelInfos, n = wheels.length * 6;
    let changed = false;
    if (this._rays.length !== n) { this._rays = new Float64Array(n); this._hits = new Float64Array(wheels.length * RAY_HIT); changed = true; }
    const r = this._rays;
    for (let i = 0, o = 0; i < wheels.length; i++, o += 6) {
      const w = wheels[i];
      this.updateWheelTransformWorld(w);
      const p = w.chassisConnectionPointWorld, d = w.directionWorld, len = w.suspensionRestLength + w.radius;
      const x = p.x + d.x * len, y = p.y + d.y * len, z = p.z + d.z * len;
      if (r[o] !== p.x || r[o + 1] !== p.y || r[o + 2] !== p.z || r[o + 3] !== x || r[o + 4] !== y || r[o + 5] !== z) {
        r[o] = p.x; r[o + 1] = p.y; r[o + 2] = p.z; r[o + 3] = x; r[o + 4] = y; r[o + 5] = z;
        changed = true;
      }
    }
    return changed;
  }
  _found(world, w, i) {
    const r = this._rays, h = this._hits, o = i * 6, k = i * RAY_HIT, hit = w.raycastResult, len = w.suspensionRestLength + w.radius;
    const body = h[k] >= 0 ? world._slots[h[k]] : undefined;
    hit.reset();
    hit.rayFromWorld.set(r[o], r[o + 1], r[o + 2]); hit.rayToWorld.set(r[o + 3], r[o + 4], r[o + 5]);
    hit.directionWorld = w.directionWorld;
    w.isInContact = body !== undefined;
    if (body !== undefined) {
      const f = h[k + 1];
      hit.hasHit = true; hit.body = body; hit.groundObject = body; hit.shape = body.shapes[h[k + 5]];
      hit.hitNormalWorld.set(h[k + 2], h[k + 3], h[k + 4]);
      hit.hitPointWorld.set(r[o] + (r[o + 3] - r[o]) * f, r[o + 1] + (r[o + 4] - r[o + 1]) * f, r[o + 2] + (r[o + 5] - r[o + 2]) * f);
      hit.distance = f * len;
      w.suspensionLength = Math.min(w.suspensionRestLength + w.maxSuspensionTravel, Math.max(w.suspensionRestLength - w.maxSuspensionTravel, hit.distance - w.radius));
    } else hit.groundObject = null;
    w.updateWheel(this.chassisBody);
    return body !== undefined ? hit.distance : -1;
  }
  // One wheel's ray now: the distance to the ground, or -1.
  castRay(wheel) {
    const i = this.wheelInfos.indexOf(wheel), world = this.world || this.chassisBody.world;
    if (i === -1 || !world) return -1;
    this._tick = -1;
    world._wheelHits(this);
    return this._found(world, wheel, i);
  }

  updateWheelTransformWorld(wheel) {
    wheel.isInContact = false;
    const c = this.chassisBody;
    c.pointToWorldFrame(wheel.chassisConnectionPointLocal, wheel.chassisConnectionPointWorld);
    c.vectorToWorldFrame(wheel.directionLocal, wheel.directionWorld);
    c.vectorToWorldFrame(wheel.axleLocal, wheel.axleWorld);
  }
  // Where the wheel is drawn: on its spring, steered about the suspension and turned about the axle.
  updateWheelTransform(wheelIndex) {
    const w = this.wheelInfos[wheelIndex], t = w.worldTransform, contact = w.isInContact;
    this.updateWheelTransformWorld(w);
    w.isInContact = contact;
    vehQ.setFromAxisAngle(w.directionLocal.negate(vehV), w.steering);
    vehQ2.setFromAxisAngle(w.axleLocal, w.rotation);
    vehQ.mult(vehQ2, vehQ);
    this.chassisBody.quaternion.mult(vehQ, t.quaternion);
    t.quaternion.normalize();
    w.chassisConnectionPointWorld.addScaledVector(w.suspensionLength, w.directionWorld, t.position);
  }
  resetSuspension() {
    for (const w of this.wheelInfos) { w.suspensionLength = w.suspensionRestLength; w.suspensionRelativeVelocity = 0; w.raycastResult.hitNormalWorld.copy(w.directionWorld).negate(w.raycastResult.hitNormalWorld); w.clippedInvContactDotSuspension = 1; }
  }

  // Tyres: a side impulse against the speed along the axle, and along the wheel the engine's push or the brake; together no
  // more than the load on the wheel times frictionSlip.
  updateFriction(timeStep) {
    const wheels = this.wheelInfos, chassis = this.chassisBody, world = this.world || chassis.world, n = this.numWheelsOnGround;
    this.sliding = false;
    // what gravity adds in this step: a car that stands across a slope, or with its brakes on, stays where it is
    const g = world.gravity, gravity = chassis.invMass > 0 && n > 0 ? timeStep * chassis.mass / n : 0;
    for (const w of wheels) {
      w.sideImpulse = 0; w.forwardImpulse = 0; w.skidInfo = 1; w.sliding = false;
      if (!w.isInContact) continue;
      const hit = w.raycastResult, up = hit.hitNormalWorld, ground = hit.body, axle = w._axle, forward = w._forward;
      w.worldTransform.quaternion.vmult(AXES[this.indexRightAxis], axle);
      axle.addScaledVector(-axle.dot(up), up, axle); axle.normalize();
      up.cross(axle, forward); forward.normalize();
      chassis.getVelocityAtWorldPoint(hit.hitPointWorld, vehV);
      ground.getVelocityAtWorldPoint(hit.hitPointWorld, vehW);
      vehV.vsub(vehW, vehV);
      const groundInv = ground.type === Body.DYNAMIC ? ground.invMass : 0;
      w.sideImpulse = (-0.2 * axle.dot(vehV)) / (chassis.invMass + groundInv) - g.dot(axle) * gravity;
      if (w.brake) {
        const stop = -forward.dot(vehV) / (n * (chassis._pushed(hit.hitPointWorld, forward) + (groundInv > 0 ? ground._pushed(hit.hitPointWorld, forward) : 0))) - g.dot(forward) * gravity;
        w.forwardImpulse = Math.min(w.brake, Math.max(-w.brake, stop));
      }
      w.forwardImpulse += w.engineForce * timeStep;
      const most = w.suspensionForce * timeStep * w.frictionSlip;
      const along = (w.forwardImpulse * 0.5) / w.forwardAcceleration, across = w.sideImpulse / w.sideAcceleration, both = Math.sqrt(along * along + across * across);
      if (both > most) { this.sliding = true; w.sliding = true; w.skidInfo = most / both; }
      w.slipInfo = w.skidInfo;
    }
    const step = 1 / timeStep, up = AXIS_NAME[this.indexUpAxis];
    for (const w of wheels) {
      if (!w.isInContact) continue;
      if (w.skidInfo < 1) { w.forwardImpulse *= w.skidInfo; w.sideImpulse *= w.skidInfo; }
      const hit = w.raycastResult, ground = hit.body;
      hit.hitPointWorld.vsub(chassis.position, vehR);
      if (w.forwardImpulse !== 0) chassis.applyForce(w._forward.scale(w.forwardImpulse * step, vehF), vehR);
      if (w.sideImpulse !== 0) {
        // the side push is moved up towards the centre of mass, so that a quick turn does not roll the car over
        chassis.vectorToLocalFrame(vehR, vehR); vehR[up] *= w.rollInfluence; chassis.vectorToWorldFrame(vehR, vehR);
        w._axle.scale(w.sideImpulse * step, vehF);
        chassis.applyForce(vehF, vehR);
        if (ground.type === Body.DYNAMIC) ground.applyForce(vehF.negate(vehF), hit.hitPointWorld.vsub(ground.position, vehR));
      }
    }
  }
}

// A car of bodies: each wheel is a body on a hinge of the chassis (steered by turning the hinge's axis on the chassis).
export class RigidVehicle {
  constructor(options = {}) {
    this.wheelBodies = [];
    this.coordinateSystem = options.coordinateSystem !== undefined ? options.coordinateSystem.clone() : new Vec3(1, 2, 3);
    this.chassisBody = options.chassisBody || new Body({mass: 1, shape: new Box(new Vec3(5, 0.5, 2))});
    this.constraints = [];
    this.wheelAxes = [];
    this.wheelForces = [];
    this.world = null;
    this._onStep = () => this._update();
  }
  addWheel(options = {}) {
    const body = options.body || new Body({mass: 1, shape: new Sphere(1.2)});
    const position = options.position ? options.position.clone() : new Vec3(), axis = options.axis ? options.axis.clone() : new Vec3(0, 0, 1);
    axis.normalize();
    this.chassisBody.pointToWorldFrame(position, body.position);
    this.wheelBodies.push(body); this.wheelForces.push(0); this.wheelAxes.push(axis);
    this.constraints.push(new HingeConstraint(this.chassisBody, body, {pivotA: position, axisA: axis, pivotB: new Vec3(), axisB: axis, collideConnected: false}));
    return this.wheelBodies.length - 1;
  }
  // A turn of the axle about the chassis' own up axis (y).
  setSteeringValue(value, wheelIndex) {
    const a = this.wheelAxes[wheelIndex], c = Math.cos(value), s = Math.sin(value);
    this.constraints[wheelIndex].axisA.set(c * a.x + s * a.z, a.y, -s * a.x + c * a.z);
  }
  setMotorSpeed(value, wheelIndex) { const h = this.constraints[wheelIndex]; h.enableMotor(); h.setMotorSpeed(value); }
  disableMotor(wheelIndex) { this.constraints[wheelIndex].disableMotor(); }
  setWheelForce(value, wheelIndex) { this.wheelForces[wheelIndex] = value; }
  applyWheelForce(value, wheelIndex) {
    const b = this.wheelBodies[wheelIndex];
    if (value !== 0) b.applyTorque(b.vectorToWorldFrame(this.wheelAxes[wheelIndex], vehF).scale(value, vehF));
  }
  addToWorld(world) {
    for (const b of this.wheelBodies) world.addBody(b);
    world.addBody(this.chassisBody);
    for (const c of this.constraints) world.addConstraint(c);
    if (this.world !== world) world.addEventListener('preStep', this._onStep);
    this.world = world;
  }
  _update() { for (let i = 0; i < this.wheelForces.length; i++) this.applyWheelForce(this.wheelForces[i], i); }
  removeFromWorld(world) {
    world.removeEventListener('preStep', this._onStep);
    for (const c of this.constraints) world.removeConstraint(c);
    for (const b of this.wheelBodies) world.removeBody(b);
    world.removeBody(this.chassisBody);
    this.world = null;
  }
  getWheelSpeed(wheelIndex) { return this.wheelBodies[wheelIndex].angularVelocity.dot(this.chassisBody.vectorToWorldFrame(this.wheelAxes[wheelIndex], vehF)); }
}

// ---------------------------------------------------------------- the world

const unitQ = q => {
  const l = Math.sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
  return l > 0 ? [q.x / l, q.y / l, q.z / l, q.w / l] : [0, 0, 0, 1];
};

const PARTS_AT = 40, PART_STRIDE = 16;   // JsPhysicsWorld.Compound
// The shapes of a body as they were sent, and whether they are other now: 0 no, 1 only a material, 2 the shapes.
const partSize = new Float64Array(3);
const partsOf = (b) => b.shapes.map((s, i) => {
  const size = new Float64Array(3), p = b.shapeOffsets[i], q = b.shapeOrientations[i];
  shapeSize(s, size, 0);
  return {s, size, x: p.x, y: p.y, z: p.z, qx: q.x, qy: q.y, qz: q.z, qw: q.w, material: s.material, response: s.collisionResponse};
});
const partsChange = (b, parts) => {
  const n = parts.length;
  if (b.shapes.length !== n) return 2;
  let change = 0;
  for (let i = 0; i < n; i++) {
    const s = b.shapes[i], c = parts[i], p = b.shapeOffsets[i], q = b.shapeOrientations[i];
    shapeSize(s, partSize, 0);
    if (s !== c.s || p.x !== c.x || p.y !== c.y || p.z !== c.z || q.x !== c.qx || q.y !== c.qy || q.z !== c.qz || q.w !== c.qw || s.collisionResponse !== c.response
      || partSize[0] !== c.size[0] || partSize[1] !== c.size[1] || partSize[2] !== c.size[2]) return 2;
    if (s.material !== c.material) change = 1;
  }
  return change;
};

export class World extends EventTarget {
  constructor(options = {}) {
    super();
    this.dt = -1;
    this.allowSleep = !!options.allowSleep;
    this.contacts = [];
    this.frictionEquations = [];
    this.quatNormalizeSkip = options.quatNormalizeSkip !== undefined ? options.quatNormalizeSkip : 0;
    this.quatNormalizeFast = options.quatNormalizeFast !== undefined ? options.quatNormalizeFast : false;
    this.time = 0;
    this.stepnumber = 0;
    this.default_dt = 1 / 60;
    this.nextId = 0;
    this.gravity = new Vec3(); if (options.gravity) this.gravity.copy(options.gravity);
    this.frictionGravity = new Vec3(); if (options.frictionGravity) this.frictionGravity.copy(options.frictionGravity);
    this.broadphase = options.broadphase !== undefined ? options.broadphase : new NaiveBroadphase();
    this.bodies = [];
    this.hasActiveBodies = false;
    this.solver = options.solver !== undefined ? options.solver : new GSSolver();
    this.constraints = [];
    this.narrowphase = null;
    this.collisionMatrix = null; this.collisionMatrixPrevious = null; this.bodyOverlapKeeper = null; this.shapeOverlapKeeper = null;
    this.contactmaterials = [];
    this.contactMaterialTable = new Map();
    this.defaultMaterial = new Material('default');
    this.defaultContactMaterial = new ContactMaterial(this.defaultMaterial, this.defaultMaterial, {friction: 0.3, restitution: 0});
    this.doProfiling = false;
    this.profile = {solve: 0, makeContactConstraints: 0, broadphase: 0, integrate: 0, narrowphase: 0};
    this.accumulator = 0;
    this.subsystems = [];
    this.addBodyEvent = {type: 'addBody', body: null};
    this.removeBodyEvent = {type: 'removeBody', body: null};
    this.idToBodyMap = {};
    this.lastCallTime = undefined;
    if (this.broadphase && this.broadphase.setWorld) this.broadphase.setWorld(this);
    this._n = null;            // the native world (made at the first step or ray: gravity, sleep and the time step are known)
    this._b = null;            // its buffers
    this._version = -1;
    this._slots = [];          // body of each slot
    this._commands = 0;
    this._tickDt = 0;
    this._classes = null;      // material -> class
    this._matDirty = true;
    this._matList = [];
    this._resync = [];
    this._vehicles = [];       // RaycastVehicles whose rays are cast together
    this._tick = 0; this._wheelTick = -1;
    this._jsMs = null;         // engineProfile(world, true): the page thread's time in world.step by part
  }

  getContactMaterial(m1, m2) { return this.contactMaterialTable.get(m1.id < m2.id ? `${m1.id},${m2.id}` : `${m2.id},${m1.id}`); }
  addContactMaterial(cmat) {
    this.contactmaterials.push(cmat);
    this._matDirty = true;
    const [a, b] = cmat.materials;
    this.contactMaterialTable.set(a.id < b.id ? `${a.id},${b.id}` : `${b.id},${a.id}`, cmat);
    return this;
  }
  removeContactMaterial(cmat) {
    const i = this.contactmaterials.indexOf(cmat);
    if (i === -1) return;
    this.contactmaterials.splice(i, 1);
    this._matDirty = true;
    const [a, b] = cmat.materials;
    this.contactMaterialTable.delete(a.id < b.id ? `${a.id},${b.id}` : `${b.id},${a.id}`);
  }
  collisionMatrixTick() {}
  // J24d: a constraint becomes a SoftStep joint at the next step (_joints), once both bodies are in the world.
  addConstraint(c) {
    if (!(c instanceof Constraint)) unsupported('CONSTRAINT', 'world.addConstraint: not a PointToPoint, Hinge, Distance, Lock or ConeTwist constraint');
    if (this.constraints.includes(c)) return;
    if (c._world && c._world !== this) throw new Error(`JS_PHYSICS_JOINT_WORLD: constraint ${c.id} is in another world`);
    c._world = this; c._last[0] = NaN;
    this.constraints.push(c);
  }
  removeConstraint(c) {
    const i = this.constraints.indexOf(c);
    if (i === -1) return;
    this.constraints.splice(i, 1);
    if (c._live && this._n) this._n.unjoint(c.id + 1);
    c._live = false; c._world = null; c._last[0] = NaN;
  }
  // Before a tick: each constraint's values (pivots, axes, forces, motor, enabled) compared with what was sent; the changed
  // ones are sent (a body added again in the engine lost its joints: _reAdd marks them). A constraint whose body is not
  // in the world (removed, or not added yet) has no joint until it is.
  _joints() {
    const cs = this.constraints;
    if (cs.length === 0) return;
    const v = this._jointValues || (this._jointValues = new Float64Array(JOINT_VALUES));
    for (let i = 0; i < cs.length; i++) {
      const c = cs[i], A = c.bodyA, B = c.bodyB;
      if (A.world !== this || B.world !== this || A._slot < 0 || B._slot < 0) {
        if (c._live) { this._n.unjoint(c.id + 1); c._live = false; }
        c._last[0] = NaN;
        continue;
      }
      c._pack(v);
      const last = c._last;
      let same = true;
      for (let k = 0; k < JOINT_VALUES; k++) if (v[k] !== last[k]) { same = false; break; }
      if (same) continue;
      if (c._live && (v[2] !== last[2] || v[3] !== last[3])) { this._n.unjoint(c.id + 1); c._live = false; }
      const need = (this._commands + 1) * COMMAND_STRIDE + JOINT_VALUES;
      if (this._buffers().io.length < need) this._n.reserve(need * 2);
      const io = this._buffers().io, o = this._commands * COMMAND_STRIDE;   // after the commands of this tick
      for (let k = 0; k < JOINT_VALUES; k++) io[o + k] = v[k];
      this._n.joint(o);
      last.set(v);
      c._live = true;
    }
  }
  _dropJoints(b) {
    for (const c of this.constraints) if (c.bodyA === b || c.bodyB === b) { c._live = false; c._last[0] = NaN; }
  }
  // The force of each row of a constraint in the last tick (cannon-es equation.multiplier), in its equations' order.
  _jointForce(c) {
    const io = this._buffers().io, o = this._commands * COMMAND_STRIDE;
    if (io.length < o + 7) { this._n.reserve((o + 7) * 2); }
    const b = this._buffers().io;
    this._n.jointForce(c.id + 1, o);
    const g = [b[o], b[o + 1], b[o + 2], b[o + 3], b[o + 4], b[o + 5], b[o + 6]], f = [];
    c._forces(f, g);
    return f;
  }
  rayTest(from, to, result) {
    if (result instanceof RaycastResult) this.raycastClosest(from, to, {skipBackfaces: true}, result);
    else this.raycastAll(from, to, {skipBackfaces: true}, result);
  }
  raycastAll(from, to, options = {}, callback) { options.mode = Ray.ALL; options.from = from; options.to = to; options.callback = callback; return new Ray().intersectWorld(this, options); }
  raycastAny(from, to, options = {}, result) { options.mode = Ray.ANY; options.from = from; options.to = to; options.result = result; return new Ray().intersectWorld(this, options); }
  raycastClosest(from, to, options = {}, result) { options.mode = Ray.CLOSEST; options.from = from; options.to = to; options.result = result; return new Ray().intersectWorld(this, options); }

  addBody(body) {
    if (this.bodies.includes(body)) return;
    body.index = this.bodies.length;
    this.bodies.push(body);
    body.world = this;
    body.initPosition.copy(body.position); body.initVelocity.copy(body.velocity);
    body.timeLastSleepy = this.time;
    if (body instanceof Body) { body.initAngularVelocity.copy(body.angularVelocity); body.initQuaternion.copy(body.quaternion); }
    this.idToBodyMap[body.id] = body;
    // a material the table does not have yet: the table is made again at the next step (with 10k bodies that pass takes
    // milliseconds, so a body of known materials, as a new ball usually is, does not ask for it)
    if (!this._knownMaterials(body)) this._matDirty = true;
    if (this._n && body.shapes.length) this._native(body);   // a body without a shape yet is added at the next step
    this.addBodyEvent.body = body;
    this.dispatchEvent(this.addBodyEvent);
  }
  removeBody(body) {
    const i = this.bodies.indexOf(body);
    if (i === -1) return;
    if (body._slot >= 0 && this._n) { this._n.remove(body._slot, true); this._departed?.add(body._slot); this._slots[body._slot] = undefined; }
    if (this.constraints.length) this._dropJoints(body);   // J24d: the engine drops the body's joints with it
    body._slot = -1; body._sent = null;
    body.world = null;
    this.bodies.splice(i, 1);
    for (let k = i; k < this.bodies.length; k++) this.bodies[k].index = k;
    delete this.idToBodyMap[body.id];
    this.removeBodyEvent.body = body;
    this.dispatchEvent(this.removeBodyEvent);
  }
  getBodyById(id) { return this.idToBodyMap[id]; }
  getShapeById(id) { for (const b of this.bodies) for (const s of b.shapes) if (s.id === id) return s; return null; }
  clearForces() { for (const b of this.bodies) { b.force.set(0, 0, 0); b.torque.set(0, 0, 0); } }

  fixedStep(dt = 1 / 60, maxSubSteps = 10) {
    // In a deterministic engine run (capture, self-test) the page's frames are 1/60 s apart: one step per call.
    if (native.deterministic) { this.step(dt); return; }
    const time = performance.now() / 1000;
    if (!this.lastCallTime) this.step(dt, undefined, maxSubSteps);
    else this.step(dt, time - this.lastCallTime, maxSubSteps);
    this.lastCallTime = time;
  }

  step(dt, timeSinceLastCalled, maxSubSteps = 10) {
    this._ensure(dt);
    if (Math.abs(dt - this._tickDt) > 1e-9 * Math.max(1, this._tickDt)) {
      if (timeSinceLastCalled === undefined && this._variableOk(dt)) {
        // world.step(delta) with the frame's time: run it as fixed steps of the world's tick
        note('JS_PHYSICS_VARIABLE_STEP', `world.step(${dt}) with a varying time: SoftStep has a fixed tick (1/${Math.round(1 / this._tickDt)} s); the time is accumulated into fixed steps`);
        timeSinceLastCalled = dt; dt = this._tickDt; maxSubSteps = 10;
      } else unsupported('TIME_STEP_CHANGE', `world.step: the fixed time step changed from ${this._tickDt} to ${dt} (SoftStep's tick rate is fixed when the world starts)`);
    }
    if (timeSinceLastCalled === undefined) {
      this._internalStep(dt);
      this.time += dt;
      return;
    }
    this.accumulator += timeSinceLastCalled;
    let substeps = 0;
    while (this.accumulator >= dt && substeps < maxSubSteps) {
      this._internalStep(dt);
      this.accumulator -= dt;
      substeps++;
    }
    const t = (this.accumulator % dt) / dt;
    this.accumulator = this.accumulator % dt;
    if (this._jsMs) { const i0 = now(); this._interpolate(t); this._jsMs[5] += now() - i0; }
    else this._interpolate(t);
    this.time += timeSinceLastCalled;
  }

  _interpolate(t) {
    const bodies = this.bodies;
    for (let i = 0; i < bodies.length; i++) {
      const b = bodies[i];
      b.previousPosition.lerp(b.position, t, b.interpolatedPosition);
      b.previousQuaternion.slerp(b.quaternion, t, b.interpolatedQuaternion);
      b.interpolatedQuaternion.normalize();
    }
  }

  _variableOk(dt) { return dt > 0 && dt < 1; }

  // The native world: made once, with the tick rate of the first step's time step.
  _ensure(dt, query = false) {
    if (this._n && (query || !this._provisional)) return;
    if (!(dt > 0)) throw new Error(`world.step: the time step must be positive (got ${dt})`);
    let rate = Math.round(1 / dt);
    if (rate < 1 || rate > 1024) unsupported('TIME_STEP', `world.step(${dt}): SoftStep ticks at 1..1024 Hz`);
    if (Math.abs(1 / rate - dt) > 0.02 * dt) {
      if (this._variableOk(dt)) { note('JS_PHYSICS_VARIABLE_STEP', `world.step(${dt}): the first step sets the tick to 1/60 s`); rate = 60; }
      else unsupported('TIME_STEP', `world.step(${dt}): the time step must be 1/n s (n = 1..1024)`);
    }
    // A ray may need a native world before the game chooses its tick rate.
    this._provisional = query;
    if (this._n) {
      if (this._tickDt === 1 / rate) return;
      this._n.discard(); this._slots.length = 0; this._commands = 0; this._matDirty = true;
      for (const b of this.bodies) { b._slot = -1; b._sent = null; }
    }
    // sleep: SoftStep sleeps islands with one speed and time per world; the first bodies' limits (cannon-es defaults 0.1 m/s, 1 s)
    const first = this.bodies.find(b => b.type === Body.DYNAMIC);
    this._n = native.createWorld({gx: this.gravity.x, gy: this.gravity.y, gz: this.gravity.z, tickRate: rate, allowSleep: this.allowSleep,
      sleepSpeed: first ? first.sleepSpeedLimit : 0.1, sleepTime: first ? first.sleepTimeLimit : 1});
    this._tickDt = 1 / rate;
    this._sleep = this.allowSleep;
    this._gravity = [this.gravity.x, this.gravity.y, this.gravity.z].map(Math.fround);
    this._fetch();
    this._materials();
    for (const b of this.bodies) this._native(b);
  }

  _fetch() {
    const r = this._n.buffers();   // ArrayBuffers over the C# arrays (no copies)
    this._b = {state: new Float32Array(r.state), prev: new Float32Array(r.prev), io: new Float64Array(r.io), events: new Float32Array(r.events), meta: new Int32Array(r.meta)};
    this._version = this._b.meta[0];
  }
  _buffers() { if (this._b.meta[0] !== this._version) this._fetch(); return this._b; }

  // Material classes and the pair table (cannon-es rules): two materials that both have a value (>= 0) multiply it;
  // otherwise the contact material of the two materials, else the world's default contact material.
  _materials() {
    if (!this._matDirty && !this._materialValuesChanged()) return;
    this._matDirty = false;
    const mats = [null], seen = new Set();
    const add = m => { if (m && !seen.has(m)) { seen.add(m); mats.push(m); } };
    const bodies = this.bodies;
    for (let i = 0; i < bodies.length; i++) {
      const b = bodies[i], shapes = b.shapes;
      add(b.material);
      for (let k = 0; k < shapes.length; k++) add(shapes[k].material);
    }
    const n = mats.length;
    if (n > 63) unsupported('MATERIAL_COUNT', `${n - 1} materials in one world (at most 63)`);
    for (const m of mats) if (m) { m._f = m.friction; m._r = m.restitution; }
    for (const c of this.contactmaterials) { c._f = c.friction; c._r = c.restitution; }
    const d = this.defaultContactMaterial; d._f = d.friction; d._r = d.restitution;
    this._matList = mats;
    this._classes = new Map(mats.map((m, i) => [m, i]));
    const cmOf = (a, b) => (a && b && this.getContactMaterial(a, b)) || this.defaultContactMaterial;
    this._drain();
    const io = this._buffers().io.length >= 2 * n * n ? this._b.io : (this._n.reserve(2 * n * n), this._buffers().io);
    const clamp = (x, lo, hi) => Math.min(hi, Math.max(lo, x));
    for (let a = 0; a < n; a++) for (let b = 0; b < n; b++) {
      const ma = mats[a], mb = mats[b], cm = cmOf(ma, mb);
      let f = cm.friction, r = cm.restitution;
      if (ma && mb && ma.friction >= 0 && mb.friction >= 0) f = ma.friction * mb.friction;
      if (ma && mb && ma.restitution >= 0 && mb.restitution >= 0) r = ma.restitution * mb.restitution;
      io[a * n + b] = clamp(f, 0, 10); io[n * n + a * n + b] = clamp(r, 0, 1);
    }
    this._n.setPairs(n);
    // bodies whose class is no longer theirs are added again
    for (let i = 0; i < bodies.length; i++) { const b = bodies[i]; if (b._slot >= 0 && b._class !== this._classOf(b)) this._reAdd(b); }
  }
  _knownMaterials(b) {
    const c = this._classes;
    if (!c || (b.material && !c.has(b.material))) return false;
    for (let k = 0; k < b.shapes.length; k++) if (b.shapes[k].material && !c.has(b.shapes[k].material)) return false;
    return true;
  }
  // A material or contact material whose friction or restitution the page changed since the table was made.
  _materialValuesChanged() {
    for (const m of this._matList) if (m && (m.friction !== m._f || m.restitution !== m._r)) return true;
    const cms = this.contactmaterials;
    for (let i = 0; i < cms.length; i++) if (cms[i].friction !== cms[i]._f || cms[i].restitution !== cms[i]._r) return true;
    const d = this.defaultContactMaterial;
    return d.friction !== d._f || d.restitution !== d._r;
  }
  // The class of a body's contacts; with several shapes each has its own, and this is all of them (a change adds the body again).
  _classOf(b) {
    if (b.shapes.length > 1) { let k = ''; for (const s of b.shapes) k += (this._classes.get(s.material || b.material) ?? 0) + ' '; return k; }
    return this._shapeClass(b);
  }
  _shapeClass(b) { const m = (b.shapes[0] && b.shapes[0].material) || b.material; return this._classes.get(m) ?? 0; }

  // A trigger: isTrigger, or no collision response on the body or its shape (SoftStep sensors: overlaps give events, never
  // forces). The collision filter is the body's (group, mask as int32); a shape's own filter stops (one shape per body).
  // One shape of several without a response is a sensor on its own (the others push).
  _sensor(b) { const s = b.shapes[0]; return b.isTrigger || !b.collisionResponse || (s !== undefined && s.collisionResponse === false && !b._compound()); }
  _shapeFilter(s) {
    if (s && ((s.collisionFilterGroup | 0) !== 1 || (s.collisionFilterMask | 0) !== -1))
      unsupported('SHAPE_COLLISION_FILTER', `shape.collisionFilterGroup/Mask (${s.collisionFilterGroup}/${s.collisionFilterMask}): set the filter on the Body (a SoftStep body has one filter for all its shapes)`);
  }
  _check(b) {
    if (b.linearFactor.x !== 1 || b.linearFactor.y !== 1 || b.linearFactor.z !== 1) unsupported('LINEAR_FACTOR', 'linearFactor other than (1, 1, 1)');
    const af = b.angularFactor;
    if (!((af.x === 1 && af.y === 1 && af.z === 1) || (af.x === 0 && af.y === 0 && af.z === 0))) unsupported('ANGULAR_FACTOR', 'angularFactor other than (1, 1, 1) or (0, 0, 0) (= fixedRotation)');
    if (b.shapes.length === 0) unsupported('NO_SHAPE', 'a body without a shape (add a Box, Sphere or Plane)');
    for (const s of b.shapes) this._checkShape(b, s);
  }
  _checkShape(b, s) {
    if (b.shapes.length > 1 && (s instanceof Plane || isMesh(s))) unsupported('COMPOUND_SHAPE', `a ${s.constructor.name} among the ${b.shapes.length} shapes of one body (give it a static Body of its own: planes and meshes are static)`);
    if (s instanceof Plane && b.type !== Body.STATIC) unsupported('DYNAMIC_PLANE', 'a Plane on a body with mass (SoftStep planes are static)');
    if (isMesh(s) && b.type !== Body.STATIC) unsupported('DYNAMIC_MESH', `a ${s.constructor.name} on a body that is not static (SoftStep meshes are static: mass 0 or type STATIC)`);
    if (isMesh(s) && this._sensor(b)) unsupported('MESH_TRIGGER', `a ${s.constructor.name} as a trigger (isTrigger or collisionResponse false): SoftStep meshes always push`);
    if (s instanceof Cylinder) {
      if (!(s.radiusTop >= 0.005 && s.radiusBottom >= 0.005)) unsupported('CONE', `a Cylinder with radiusTop ${s.radiusTop}, radiusBottom ${s.radiusBottom}: SoftStep cylinders need both radii 0.005..100 m (no cone)`);
      if (!(Number.isInteger(s.numSegments) && s.numSegments >= 3 && s.numSegments <= 32)) unsupported('CYLINDER_SEGMENTS', `Cylinder numSegments ${s.numSegments}: SoftStep cylinders have 3..32 segments`);
    }
    this._shapeFilter(s);
  }

  // Adds a body to the native world (io: see JsPhysicsWorld.Add).
  _native(b) {
    this._check(b);
    this._drain();   // the add's values start at io[0]
    if (b.type === Body.DYNAMIC && b.allowSleep === false && this.allowSleep) note('JS_PHYSICS_BODY_ALLOW_SLEEP', 'body.allowSleep = false: the body is woken every step (its island stays awake)');
    const s = b.shapes[0], st = b.type === Body.STATIC, parts = b._compound() ? b.shapes.length : 0;
    if (this._buffers().io.length < PARTS_AT + parts * PART_STRIDE) this._n.reserve(PARTS_AT + parts * PART_STRIDE);
    const io = this._buffers().io;
    const q = unitQ(b.quaternion);
    const mesh = isMesh(s);
    io[0] = parts ? 6 : shapeKind(s);
    io[1] = st ? 1 : b.type === Body.KINEMATIC ? 2 : 0;
    io[2] = b.fixedRotation || (b.angularFactor.x === 0 && b.angularFactor.y === 0 && b.angularFactor.z === 0) ? 1 : 0;
    shapeSize(s, io, 3);
    io[26] = s instanceof Cylinder ? s.numSegments : 0;
    io[27] = parts;
    const shapes = parts ? b.shapes : mesh ? meshShape(s).shape : s._hull?.shape;
    const so = b.shapeOffsets[0], sq = b.shapeOrientations[0];
    setV(io, 28, so); setV(io, 31, sq); io[34] = sq.w;   // where a plane or a mesh is in its body
    for (let i = 0; i < parts; i++) {
      const o = PARTS_AT + i * PART_STRIDE, p = b.shapes[i], q = b.shapeOrientations[i];
      io[o] = shapeKind(p); shapeSize(p, io, o + 1); io[o + 4] = p instanceof Cylinder ? p.numSegments : 0; io[o + 5] = 0;
      setV(io, o + 6, b.shapeOffsets[i]); setV(io, o + 9, q); io[o + 12] = q.w;
      io[o + 13] = this._classes.get(p.material || b.material) ?? 0; io[o + 14] = p.collisionResponse === false ? 1 : 0;
    }
    io[6] = b.mass; b._class = this._classOf(b); io[7] = this._shapeClass(b);
    io[8] = b.position.x; io[9] = b.position.y; io[10] = b.position.z;
    io[11] = q[0]; io[12] = q[1]; io[13] = q[2]; io[14] = q[3];
    io[15] = b.velocity.x; io[16] = b.velocity.y; io[17] = b.velocity.z;
    io[18] = b.angularVelocity.x; io[19] = b.angularVelocity.y; io[20] = b.angularVelocity.z;
    const f = this._factors(b);
    io[21] = f[0]; io[22] = f[1];
    const fg = b.collisionFilterGroup | 0, fm = b.collisionFilterMask | 0, sensor = this._sensor(b);
    io[23] = fg; io[24] = fm; io[25] = sensor ? 1 : 0;
    const a0 = this._jsMs ? now() : 0, slot = this._n.add(shapes);
    if (this._jsMs) this._jsMs[4] += now() - a0;
    b._slot = slot; this._slots[slot] = b;
    b._sent = {type: b.type, mass: b.mass, fixed: io[2], shape: s, hx: io[3], hy: io[4], hz: io[5], parts: parts || placed(so, sq) ? partsOf(b) : null, ld: b.linearDamping, ad: b.angularDamping,
      material: b.material, shapeMaterial: s.material, box: s instanceof Box, plane: s instanceof Plane || mesh, mesh, version: s._version, fg, fm, sensor};
    this._read(b, this._buffers().state, slot * STRIDE);
    if (b.type !== Body.STATIC || s instanceof Plane || mesh) b.previousPosition.copy(b.position);
  }
  _reAdd(b) {
    if (!this._n || b._slot < 0) return;
    this._n.remove(b._slot, false); this._slots[b._slot] = undefined; b._slot = -1;
    if (this.constraints.length) this._dropJoints(b);   // J24d: sent again by _joints before the tick
    this._native(b);
  }
  _wake(b) { if (this._n && b._slot >= 0) this._command(5, b._slot); }
  // Calls that write io from its start (an add, the material pairs, a ray's hits) first apply the commands queued for
  // the next tick, which are kept there: they would be overwritten (until J24d, a body added again in _flush, or an
  // addBody or a ray after wakeUp, lost or garbled the commands queued before it).
  _drain() { if (this._commands) { this._n.apply(this._commands); this._commands = 0; } }
  // cannon-es damping: v *= (1 - damping)^dt per step (V8's Math.pow: the same on every machine with this engine)
  _factors(b) { const dt = this._tickDt; return [Math.fround(Math.pow(1 - b.linearDamping, dt)), Math.fround(Math.pow(1 - b.angularDamping, dt))]; }

  _command(op, slot, a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0) {
    const need = (this._commands + 1) * COMMAND_STRIDE;
    if (this._buffers().io.length < need) this._n.reserve(need * 2);
    const io = this._buffers().io, o = this._commands * COMMAND_STRIDE;
    io[o] = op; io[o + 1] = slot; io[o + 2] = a0; io[o + 3] = a1; io[o + 4] = a2; io[o + 5] = a3; io[o + 6] = a4; io[o + 7] = a5; io[o + 8] = a6;
    this._commands++;
  }

  // Before a tick: what the page changed since the last one (compared with the shared state) becomes commands.
  _flush() {
    const g = this.gravity;
    if (Math.fround(g.x) !== this._gravity[0] || Math.fround(g.y) !== this._gravity[1] || Math.fround(g.z) !== this._gravity[2]) {
      this._gravity = [Math.fround(g.x), Math.fround(g.y), Math.fround(g.z)];
      this._n.setGravity(g.x, g.y, g.z);
    }
    if (this.allowSleep !== this._sleep) unsupported('ALLOW_SLEEP_CHANGE', 'world.allowSleep changed after the first step (set it before)');
    this._materials();
    // one pass over the bodies (at 10k bodies this loop is bound by memory: every field it reads is read once)
    const bodies = this.bodies, sleep = this.allowSleep;
    let st = this._buffers().state;
    for (let i = 0; i < bodies.length; i++) {
      if (this._b.meta[0] !== this._version) st = this._buffers().state;   // an add in this loop grew the buffers
      const b = bodies[i], sent = b._sent;
      if (b._slot < 0) { this._native(b); continue; }
      const s0 = b.shapes[0];
      if (sent.parts !== null) {   // several shapes, or one at an offset
        const change = partsChange(b, sent.parts);
        if (change === 2) { this._matDirty = true; this._materials(); if (b._sent === sent) this._reAdd(b); continue; }
        if (change === 1) { this._matDirty = true; this._materials(); if (b._sent !== sent) continue; sent.parts = partsOf(b); }
      }
      if (b.material !== sent.material || (s0 && s0.material !== sent.shapeMaterial)) {
        sent.material = b.material; sent.shapeMaterial = s0 && s0.material; this._matDirty = true;
        this._materials();   // adds again the bodies whose material class changed (this one too)
        if (b._sent !== sent) continue;
      }
      if (b.type !== sent.type || b.mass !== sent.mass || s0 !== sent.shape
        || (sent.box ? s0.halfExtents.x !== sent.hx || s0.halfExtents.y !== sent.hy || s0.halfExtents.z !== sent.hz : s0.radius !== undefined && s0.radius !== sent.hx)
        || (sent.mesh && s0._version !== sent.version)) { this._reAdd(b); continue; }
      // collision filter and trigger flags: next tick (a plane is added again)
      const fg = b.collisionFilterGroup | 0, fm = b.collisionFilterMask | 0, sensor = b.isTrigger || !b.collisionResponse || (s0.collisionResponse === false && (sent.parts === null || !b._compound()));
      if (fg !== sent.fg || fm !== sent.fm || sensor !== sent.sensor) {
        if (sent.plane) { this._reAdd(b); continue; }
        sent.fg = fg; sent.fm = fm; sent.sensor = sensor;
        this._command(8, b._slot, fg, fm, sensor ? 1 : 0);
      }
      if (s0.collisionFilterGroup !== 1 || s0.collisionFilterMask !== -1) this._shapeFilter(s0);
      const o = b._slot * STRIDE, p = b.position, q = b.quaternion;
      const moved = p.x !== st[o] || p.y !== st[o + 1] || p.z !== st[o + 2] || q.x !== st[o + 3] || q.y !== st[o + 4] || q.z !== st[o + 5] || q.w !== st[o + 6];
      if (b.type === Body.STATIC) {
        if (moved) {
          if (sent.plane) { this._reAdd(b); continue; }
          const u = unitQ(q);
          this._command(7, b._slot, p.x, p.y, p.z, u[0], u[1], u[2], u[3]);
          this._resync.push(b);
        }
        continue;
      }
      if (moved) {
        const u = unitQ(q);
        this._command(1, b._slot, p.x, p.y, p.z, u[0], u[1], u[2], u[3]);
        this._resync.push(b);
      }
      const v = b.velocity, w = b.angularVelocity;
      if (v.x !== st[o + 7] || v.y !== st[o + 8] || v.z !== st[o + 9] || w.x !== st[o + 10] || w.y !== st[o + 11] || w.z !== st[o + 12]) {
        this._command(2, b._slot, v.x, v.y, v.z, w.x, w.y, w.z);
        this._resync.push(b);
      }
      if (b.type !== Body.DYNAMIC) continue;   // kinematic: pose and velocity only (no forces, damping or sleep)
      const f = b.force, t = b.torque;
      if (f.x !== 0 || f.y !== 0 || f.z !== 0 || t.x !== 0 || t.y !== 0 || t.z !== 0) this._command(3, b._slot, f.x, f.y, f.z, t.x, t.y, t.z);
      if (b.linearDamping !== sent.ld || b.angularDamping !== sent.ad) {
        sent.ld = b.linearDamping; sent.ad = b.angularDamping;
        const damp = this._factors(b);
        this._command(6, b._slot, damp[0], damp[1]);
      }
      if (sleep && b.allowSleep === false && st[o + 13] !== 0) this._command(5, b._slot);
    }
  }
  _read(b, st, o, poseOnly = false) {
    b.position.x = st[o]; b.position.y = st[o + 1]; b.position.z = st[o + 2];
    b.quaternion.x = st[o + 3]; b.quaternion.y = st[o + 4]; b.quaternion.z = st[o + 5]; b.quaternion.w = st[o + 6];
    if (poseOnly) return;
    b.velocity.x = st[o + 7]; b.velocity.y = st[o + 8]; b.velocity.z = st[o + 9];
    b.angularVelocity.x = st[o + 10]; b.angularVelocity.y = st[o + 11]; b.angularVelocity.z = st[o + 12];
  }

  _internalStep(dt) {
    const ms = this._jsMs, t0 = ms ? now() : 0;
    this.dt = dt;
    this._tick++;
    this.dispatchEvent(World_preStep);
    for (const b of this.bodies) if (b.preStep) b.preStep.call(b);
    this._flush();
    this._joints();
    const t1 = ms ? now() : 0;
    const events = this._n.tick(this._commands);
    if (events) this._departed = new Set();
    const t2 = ms ? now() : 0;
    this._commands = 0;
    const B = this._buffers(), st = B.state, pv = B.prev;
    // bodies the page moved or set: take the stored (float32, unit quaternion) values, so the next step sees no change
    for (const b of this._resync) if (b._slot >= 0) this._read(b, st, b._slot * STRIDE);
    this._resync.length = 0;
    let active = false;
    for (let i = 0; i < this.bodies.length; i++) {
      const b = this.bodies[i];
      if (b.type === Body.STATIC) continue;
      const o = b._slot * STRIDE, asleep = st[o + 13] !== 0;
      if (asleep && b.sleepState === Body.SLEEPING) continue;   // unchanged
      b.previousPosition.x = pv[o]; b.previousPosition.y = pv[o + 1]; b.previousPosition.z = pv[o + 2];
      b.previousQuaternion.x = pv[o + 3]; b.previousQuaternion.y = pv[o + 4]; b.previousQuaternion.z = pv[o + 5]; b.previousQuaternion.w = pv[o + 6];
      this._read(b, st, o);
      b.aabbNeedsUpdate = true;
      if (!asleep) active = true;
      if (asleep !== (b.sleepState === Body.SLEEPING)) {
        b.sleepState = asleep ? Body.SLEEPING : Body.AWAKE;
        b.dispatchEvent(asleep ? Body.sleepEvent : Body.wakeupEvent);
      }
    }
    this.hasActiveBodies = active;
    const t3 = ms ? now() : 0;
    if (events) { try { this._events(events); } finally { this._departed = null; } }
    this.stepnumber++;
    this.clearForces();
    this.dispatchEvent(World_postStep);
    for (const b of this.bodies) if (b.postStep) b.postStep.call(b);
    if (ms) { const t4 = now(); ms[0] += t1 - t0; ms[1] += t2 - t1; ms[2] += t3 - t2; ms[3] += t4 - t3; }
  }

  _events(count) {
    const ev = this._buffers().events;
    // objects only for what someone listens to (a settling stack has hundreds of begin / end events a tick)
    const wb = this.hasAnyEventListener('beginContact'), wbs = this.hasAnyEventListener('beginShapeContact');
    const we = this.hasAnyEventListener('endContact'), wes = this.hasAnyEventListener('endShapeContact');
    for (let e = 0; e < count; e++) {
      const o = e * EVENT_STRIDE;
      const a = ev[o + 1], b = ev[o + 2];
      const bi = this._departed.has(a) ? undefined : this._slots[a], bj = this._departed.has(b) ? undefined : this._slots[b];
      if (ev[o] === 1) {
        if (!bi || !bj || bi.world !== this || bj.world !== this) continue;
        const ci = bi.hasAnyEventListener('collide'), cj = bj.hasAnyEventListener('collide');
        if (ci || cj) {
          const c = new ContactEquation(bi, bj, ev[o + 10], ev[o + 11]);
          c.ni.set(ev[o + 3], ev[o + 4], ev[o + 5]);
          c.ri.set(ev[o + 6] - bi.position.x, ev[o + 7] - bi.position.y, ev[o + 8] - bi.position.z);
          c.rj.set(ev[o + 6] - bj.position.x, ev[o + 7] - bj.position.y, ev[o + 8] - bj.position.z);
          c._impact = ev[o + 9];
          if (ci) bi.dispatchEvent({type: 'collide', body: bj, contact: c});
          if (cj) bj.dispatchEvent({type: 'collide', body: bi, contact: c});
        }
        if (wb) this.dispatchEvent({type: 'beginContact', bodyA: bi, bodyB: bj});
        if (wbs) this.dispatchEvent({type: 'beginShapeContact', bodyA: bi, bodyB: bj, shapeA: bi.shapes[ev[o + 10]], shapeB: bj.shapes[ev[o + 11]]});
      } else {
        if (we) this.dispatchEvent({type: 'endContact', bodyA: bi, bodyB: bj});
        if (wes) this.dispatchEvent({type: 'endShapeContact', bodyA: bi ?? null, bodyB: bj ?? null, shapeA: bi?.shapes[ev[o + 10]] ?? null, shapeB: bj?.shapes[ev[o + 11]] ?? null});
      }
    }
  }

  // Rays: SoftStep tests every body and plane; the page's filters and modes are applied here.
  _raycast(from, to, ray, mode, result, callback) {
    this._ensure(this._tickDt || 1 / 60, true);
    this._flushPoses();
    const n = this._n.raycast(from.x, from.y, from.z, to.x, to.y, to.z);
    const io = this._buffers().io;
    const len = Math.sqrt((to.x - from.x) ** 2 + (to.y - from.y) ** 2 + (to.z - from.z) ** 2);
    let hit = false;
    result.reset();
    for (let i = 0; i < n; i++) {
      const b = this._slots[io[i * 6]];
      if (!b) continue;
      const shape = b.shapes[io[i * 6 + 5]];
      if (ray.checkCollisionResponse && (!b.collisionResponse || shape.collisionResponse === false)) continue;
      if ((ray.collisionFilterGroup & b.collisionFilterMask) === 0 || (b.collisionFilterGroup & ray.collisionFilterMask) === 0) continue;
      const f = io[i * 6 + 1];
      const point = new Vec3(from.x + (to.x - from.x) * f, from.y + (to.y - from.y) * f, from.z + (to.z - from.z) * f);
      const normal = new Vec3(io[i * 6 + 2], io[i * 6 + 3], io[i * 6 + 4]);
      result.set(from, to, normal, point, shape, b, f * len);
      result.hasHit = true;
      hit = true;
      if (mode === Ray.ALL) { callback(result); if (result.shouldStop) break; result.hasHit = false; continue; }
      break;   // nearest first: CLOSEST and ANY take the first that passes the filters
    }
    if (mode === Ray.ALL && hit) result.hasHit = true;
    return hit;
  }
  // The rays of a vehicle's wheels (vehicle._rays, answered in vehicle._hits). The first vehicle of a step has those of all
  // vehicles cast in one call; a vehicle that moved since, or asks again, has its own cast now.
  _wheelHits(vehicle) {
    this._ensure(this._tickDt || 1 / 60, true);
    let list = null;
    if (this._wheelTick !== this._tick && this._vehicles.includes(vehicle)) {
      this._wheelTick = this._tick;
      list = this._vehicles;
      for (const v of list) { v._aim(); v._tick = this._tick; }
    } else if (vehicle._aim() || vehicle._tick !== this._tick) list = [vehicle];
    vehicle._tick = -1;
    if (list === null) return;
    this._flushPoses();
    let n = 0;
    for (const v of list) n += v.wheelInfos.length;
    if (this._buffers().io.length < n * RAY) this._n.reserve(n * RAY);
    let io = this._buffers().io, o = 0;
    for (const v of list) for (let i = 0, r = v._rays; i < r.length; i += 6, o += RAY) {
      for (let k = 0; k < 6; k++) io[o + k] = r[i + k];
      io[o + 6] = v.chassisBody._slot;
    }
    this._n.wheelRays(n);
    io = this._buffers().io; o = 0;
    for (const v of list) for (let i = 0, h = v._hits; i < h.length; i += RAY_HIT, o += RAY) for (let k = 0; k < RAY_HIT; k++) h[i + k] = io[o + k];
  }
  // Poses the page set since the last step reach SoftStep before a ray (without stepping).
  _flushPoses() {
    if (!this._n) return;
    this._drain();   // the ray's hits are written from io[0]
    for (const b of this.bodies) {
      if (b._slot < 0) continue;
      if (b._sent.mesh && b.shapes[0]._version !== b._sent.version) { this._reAdd(b); continue; }   // a mesh reshaped (setHeightValueAtIndex, setScale)
      const st = this._b.state, o = b._slot * STRIDE, p = b.position, q = b.quaternion;
      if (p.x !== st[o] || p.y !== st[o + 1] || p.z !== st[o + 2] || q.x !== st[o + 3] || q.y !== st[o + 4] || q.z !== st[o + 5] || q.w !== st[o + 6]) {
        const u = unitQ(q);
        if (b.shapes[0] instanceof Plane || isMesh(b.shapes[0])) { this._reAdd(b); continue; }
        this._commands = 0;
        this._command(b.type === Body.STATIC ? 7 : 1, b._slot, p.x, p.y, p.z, u[0], u[1], u[2], u[3]);
        this._n.apply(1);
        this._commands = 0;
        this._read(b, this._buffers().state, o, true);
      }
    }
  }
}
const World_preStep = {type: 'preStep'};
const World_postStep = {type: 'postStep'};

// Not in cannon-es: what the engine knows about a world (state hash of all bodies, SoftStep time per tick, threads).
// Engine only (not in cannon-es): on = true sums the page thread's time in world.step by part from now on, as
// engineInfo(world).jsMs (ms): flush = preStep and the page's changes to commands (new bodies included), tick = the native
// step and the state written back, read = the state into the bodies, events = contact events, clearForces and postStep,
// add = the native adds (in flush), interpolate = the interpolated positions (step with a frame time). Off by default:
// the clock calls allocate.
export function engineProfile(world, on = true) { world._jsMs = on ? new Float64Array(6) : null; }

export function engineInfo(world) {
  if (!world._n) return {ticks: 0};
  const j = world._jsMs;
  return {hash: world._n.hash(), stepMs: world._n.stepMs(), threads: native.threads, describe: JSON.parse(world._n.describe()),
    ...(j ? {jsMs: {flush: j[0], tick: j[1], read: j[2], events: j[3], add: j[4], interpolate: j[5]}} : {})};
}
