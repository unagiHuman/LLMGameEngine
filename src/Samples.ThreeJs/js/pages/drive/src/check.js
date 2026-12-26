// Checks of several shapes per body, cone-twist joints and vehicles (index.html?check=1; eng/verify-js-vehicle.mjs reads the lines).
import * as CANNON from 'cannon-es';
const V = (x, y, z) => new CANNON.Vec3(x, y, z), near = (a, b, t) => Math.abs(a - b) <= t;
let bad = 0;
const check = (name, ok, detail = '') => { if (!ok) bad++; console.log(`[check] ${ok ? 'PASS' : 'FAIL'} ${name} ${detail}`); };
const code = (f) => { try { f(); return 'no error'; } catch (e) { return String(e.message).split(':')[0]; } };
const world = (o = {}) => new CANNON.World({gravity: V(0, -9.82, 0), ...o});
const ground = (w, o = {}) => { const g = new CANNON.Body({mass: 0, shape: new CANNON.Plane(), ...o}); g.quaternion.setFromEuler(-Math.PI / 2, 0, 0); w.addBody(g); return g; };
const run = (w, n, f) => { for (let i = 0; i < n; i++) { f && f(i); w.step(1 / 60); } };
const box = (x, y, z) => new CANNON.Box(V(x, y, z));
const up = (b) => b.vectorToWorldFrame(V(0, 1, 0)).y;
const table = (o = {}) => { const b = new CANNON.Body({mass: 20, ...o}); b.addShape(box(1, 0.05, 0.6), V(0, 0.4, 0)); for (const [x, z] of [[-0.9, -0.5], [0.9, -0.5], [-0.9, 0.5], [0.9, 0.5]]) b.addShape(box(0.05, 0.4, 0.05), V(x, -0.05, z)); return b; };

{ // several shapes
  const w = world({allowSleep: true}); ground(w);
  const t = table({position: V(0, 0.6, 0)}), ball = new CANNON.Body({mass: 1, shape: new CANNON.Sphere(0.2), position: V(0, 0.2, 0)}), cup = new CANNON.Body({mass: 0.3, shape: box(0.1, 0.1, 0.1), position: V(0.6, 1.2, 0.2)});
  const seen = new Set(); w.addEventListener('beginShapeContact', (e) => { for (const [b, s] of [[e.bodyA, e.shapeA], [e.bodyB, e.shapeB]]) if (b === t) seen.add(t.shapes.indexOf(s)); });
  let hit = null; cup.addEventListener('collide', (e) => { hit ??= e.contact.bi === t ? e.contact.si : e.contact.sj; });
  w.addBody(t); w.addBody(ball); w.addBody(cup); run(w, 300);
  check('a table stands on its legs, a ball under it, a cup on it', near(t.position.y, 0.45, 0.01) && near(cup.position.y, 1.0, 0.01) && near(ball.position.y, 0.2, 0.01) && t.sleepState === 2, `${t.position.y.toFixed(4)} ${cup.position.y.toFixed(4)}`);
  check('collide names the shape', hit === t.shapes[0]); check('shape contacts name a leg', [...seen].some((i) => i > 0), [...seen].join());
  const r = new CANNON.RaycastResult(); w.raycastClosest(V(0.9, 0.3, 3), V(0.9, 0.3, -3), {}, r);
  check('a ray names the leg', r.body === t && r.shape === t.shapes[4], `${t.shapes.indexOf(r.shape)}`);
  let all = 0; w.raycastAll(V(0.9, 0.3, 3), V(0.9, 0.3, -3), {}, () => { all++; }); check('a ray through two legs', all === 2, `${all}`);
  t.updateAABB(); check('box around the shapes', near(t.aabb.upperBound.x, 1, 0.01) && near(t.aabb.lowerBound.y, 0, 0.02) && near(t.aabb.upperBound.y, 0.9, 0.02), `${t.aabb.lowerBound} ${t.aabb.upperBound}`);
  const m = 20 / 12; check('inertia of the box around them', near(t.inertia.x, m * (0.9 ** 2 + 1.2 ** 2), 1e-6) && near(t.inertia.y, m * (4 + 1.44), 1e-6), `${t.inertia}`);
  t.removeShape(t.shapes[1]); t.removeShape(t.shapes[1]); run(w, 200); check('it falls over without two legs', up(t) < 0.98, up(t).toFixed(3));
  t.shapeOffsets[0].y = 5; w.step(1 / 60); const far = t.pointToWorldFrame(V(0, 5, 0)); check('a changed offset is seen', w.raycastClosest(V(far.x, 20, far.z), V(far.x, far.y, far.z), {}, r) && r.body === t);
}
{ // offsets and orientations of one shape
  const w = world(); ground(w);
  const b = new CANNON.Body({mass: 1, position: V(0, 2, 0)}); b.addShape(box(0.5, 0.5, 0.5), V(0, 0.3, 0)); w.addBody(b); run(w, 200);
  check('one shape at an offset', near(b.position.y, 0.2, 0.01), b.position.y.toFixed(3));
  const q = new CANNON.Quaternion(); q.setFromEuler(0, 0, Math.PI / 2);
  const c = new CANNON.Body({mass: 1, position: V(5, 2, 0)}); c.addShape(new CANNON.Cylinder(0.3, 0.3, 2, 16), V(), q); w.addBody(c); run(w, 200);
  check('a cylinder on its side', near(c.position.y, 0.3, 0.02), c.position.y.toFixed(3));
  const p = new CANNON.Body({mass: 0, position: V(0, 1, 0)}); const flat = new CANNON.Quaternion(); flat.setFromEuler(-Math.PI / 2, 0, 0); p.addShape(new CANNON.Plane(), V(0, 0.5, 0), flat);
  const w2 = world(); w2.addBody(p); const s = new CANNON.Body({mass: 1, shape: new CANNON.Sphere(0.5), position: V(0, 4, 0)}); w2.addBody(s); run(w2, 200);
  check('a plane turned in its body', near(s.position.y, 2, 0.01) && p.position.y === 1, s.position.y.toFixed(3));
  const h = new CANNON.Body({mass: 0}); h.addShape(new CANNON.Heightfield([[0, 0, 0], [0, 0, 0], [0, 0, 0]], {elementSize: 2}), V(-2, 1, 2), flat); const w3 = world(); w3.addBody(h); const s3 = new CANNON.Body({mass: 1, shape: new CANNON.Sphere(0.5), position: V(0.3, 4, 0.3)}); w3.addBody(s3); run(w3, 200);
  check('a height field at an offset', near(s3.position.y, 1.5, 0.01), s3.position.y.toFixed(3));
  const vs = [V(0, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0), V(0, 0, 1), V(1, 0, 1), V(1, 1, 1), V(0, 1, 1)], fs = [[3, 2, 1, 0], [4, 5, 6, 7], [0, 1, 5, 4], [2, 3, 7, 6], [0, 4, 7, 3], [1, 2, 6, 5]];
  const k = new CANNON.Body({mass: 1, position: V(10, 3, 0)}); k.addShape(new CANNON.ConvexPolyhedron({vertices: vs, faces: fs}), V(-0.5, -0.5, -0.5)); w.addBody(k); run(w, 200);
  check('a convex polyhedron moved to its middle', near(k.position.y, 0.5, 0.01) && near(k.position.x, 10, 0.01), `${k.position}`);
}
{ // sensors, materials and stops
  const w = world(); const b = new CANNON.Body({mass: 1, position: V(0, 3, 0)}); b.addShape(box(0.5, 0.5, 0.5)); const probe = new CANNON.Sphere(1.5); probe.collisionResponse = false; b.addShape(probe);
  ground(w); let hits = 0; b.addEventListener('collide', () => hits++); w.addBody(b); run(w, 200);
  check('a shape without a response only tells', near(b.position.y, 0.5, 0.01) && hits > 0, `${b.position.y.toFixed(3)} ${hits}`);
  const ice = new CANNON.Material({friction: 0}), rough = new CANNON.Material({friction: 1}), w2 = world(); ground(w2, {material: rough});
  const x = new CANNON.Body({mass: 1, position: V(0, 0.5, 0), velocity: V(3, 0, 0)}), f = box(0.5, 0.25, 0.5), t = box(0.5, 0.25, 0.5); f.material = ice; t.material = rough; x.addShape(t, V(0, 0.25, 0)); x.addShape(f, V(0, -0.25, 0)); w2.addBody(x); run(w2, 60);
  const slid = x.velocity.x; f.material = rough; run(w2, 60); check('each shape has its own material', slid > 2.9 && x.velocity.x < 0.1, `${slid.toFixed(2)} then ${x.velocity.x.toFixed(2)}`);
  check('a plane among shapes stops', code(() => { const b2 = new CANNON.Body({mass: 0}); b2.addShape(new CANNON.Plane()); b2.addShape(new CANNON.Sphere(1)); const w4 = world(); w4.addBody(b2); w4.step(1 / 60); }) === 'JS_PHYSICS_UNSUPPORTED_COMPOUND_SHAPE');
}
{ // cone and twist
  const lean = (angle, twist, torque) => {
    const w = world({gravity: V(0, 0, 0)}), a = new CANNON.Body({mass: 0, shape: box(0.2, 0.2, 0.2)}), b = new CANNON.Body({mass: 1, shape: box(0.2, 0.2, 0.5), position: V(0, 0, 1)});
    const c = new CANNON.ConeTwistConstraint(a, b, {pivotA: V(0, 0, 0.3), pivotB: V(0, 0, -0.7), axisA: V(0, 0, 1), axisB: V(0, 0, 1), angle, twistAngle: twist});
    w.addBody(a); w.addBody(b); w.addConstraint(c); run(w, 240, () => b.applyTorque(torque));
    const z = b.vectorToWorldFrame(V(0, 0, 1)), x = b.vectorToWorldFrame(V(1, 0, 0)); return {lean: Math.acos(Math.min(1, z.z)), turn: Math.atan2(x.y, x.x), c, b, w, z};
  };
  const l = lean(0.6, 0.3, V(5, 0, 0)), t = lean(0.6, 0.3, V(0, 0, 0.5)), rigid = lean(0, 0, V(3, 0, 3));
  check('the axis leans to its limit', near(l.lean, 0.6, 0.03), l.lean.toFixed(3)); check('the turn stops at its limit', near(t.turn, 0.3, 0.03), t.turn.toFixed(3));
  check('no angle: held', rigid.lean < 0.02 && Math.abs(rigid.turn) < 0.02, `${rigid.lean.toFixed(4)} ${rigid.turn.toFixed(4)}`);
  check('its equations tell the force', l.c.coneEquation.multiplier > 1 && l.c.equations.length === 5, `${l.c.coneEquation.multiplier.toFixed(2)}`);
  l.c.angle = 1.2; run(l.w, 240, () => l.b.applyTorque(V(5, 0, 0))); l.b.vectorToWorldFrame(V(0, 0, 1), l.z); check('a changed angle holds', near(Math.acos(l.z.z), 1.2, 0.04), Math.acos(l.z.z).toFixed(3));
  const w = world({gravity: V(0, 0, 0)}), a = new CANNON.Body({mass: 0, shape: box(0.2, 0.2, 0.2)}), b = new CANNON.Body({mass: 1, shape: box(0.2, 0.2, 0.2), position: V(1, 0, 0)});
  b.quaternion.setFromVectors(V(0, 1, 0), V(1, 0, 0)); const c = new CANNON.ConeTwistConstraint(a, b, {pivotA: V(0.5, 0, 0), pivotB: V(0, -0.5, 0), axisA: V(1, 0, 0), axisB: V(0, 1, 0), angle: 0, twistAngle: Math.PI});
  w.addBody(a); w.addBody(b); w.addConstraint(c); run(w, 120); const y = b.vectorToWorldFrame(V(0, 1, 0)); check('axes of different names meet', near(y.x, 1, 1e-3) && near(b.position.x, 1, 5e-3), `${y} ${b.position}`);
}
const car = (w, o = {}) => {
  const chassis = new CANNON.Body({mass: 150, position: o.at ?? V(0, 1.5, 0), allowSleep: o.sleep ?? true}); if (o.turn) chassis.quaternion.copy(o.turn); chassis.addShape(box(2, 0.5, 1));
  const v = new CANNON.RaycastVehicle({chassisBody: chassis});
  const opt = {radius: 0.5, directionLocal: V(0, -1, 0), suspensionStiffness: 30, suspensionRestLength: 0.3, frictionSlip: 1.4, dampingRelaxation: 2.3, dampingCompression: 4.4, maxSuspensionForce: 100000, rollInfluence: 0.01, axleLocal: V(0, 0, 1), maxSuspensionTravel: 0.3, customSlidingRotationalSpeed: -30, useCustomSlidingRotationalSpeed: true};
  for (const [x, z] of [[-1, 1], [-1, -1], [1, 1], [1, -1]]) v.addWheel({...opt, chassisConnectionPointLocal: V(x, 0, z)});
  v.addToWorld(w); return v;
};
const free = () => { const w = world(); w.defaultContactMaterial.friction = 0; return w; };
{ // a car on rays, written as the cannon-es example
  const w = free(); ground(w); const v = car(w), c = v.chassisBody; run(w, 240);
  // the springs carry it: mass g = 4 mass 30 (0.3 - length)
  const sag = 9.82 / 120, stand = 0.5 + 0.3 - sag; check('it stands on its springs', near(c.position.y, stand, 0.01) && c.velocity.length() < 1e-3 && v.numWheelsOnGround === 4, `${c.position.y.toFixed(4)} of ${stand.toFixed(4)}`);
  check('wheels touch the ground', v.wheelInfos.every((_, i) => { v.updateWheelTransform(i); return near(v.wheelInfos[i].worldTransform.position.y, 0.5, 0.005); }));
  v.applyEngineForce(-300, 2); v.applyEngineForce(-300, 3); run(w, 120);
  check('it drives: force over mass', near(c.velocity.x, -600 / 150 * 2, 0.1) && near(c.position.z, 0, 0.02), `${c.velocity.x.toFixed(3)} m/s, ${v.currentVehicleSpeedKmHour.toFixed(1)} km/h`);
  const w0 = v.wheelInfos[0].rotation; run(w, 1); check('wheels roll with it', near((v.wheelInfos[0].rotation - w0) * 60 * 0.5, -c.velocity.x, 0.1) || near((v.wheelInfos[0].rotation - w0) * 60 * 0.5, c.velocity.x, 0.1), `${((v.wheelInfos[0].rotation - w0) * 30).toFixed(2)}`);
  { // the point of the wheel that is lowest now goes back as the car goes on
    const wh = v.wheelInfos[0], turn = wh.worldTransform.quaternion; v.updateWheelTransform(0); const on = turn.conjugate().vmult(V(0, -0.5, 0)); wh.rotation += wh.deltaRotation; v.updateWheelTransform(0); const moved = turn.vmult(on);
    check('they turn the right way', near(moved.x, -c.velocity.x / 60, 0.01), `${moved.x.toFixed(3)} for ${(c.velocity.x / 60).toFixed(3)}`); }
  v.applyEngineForce(0, 2); v.applyEngineForce(0, 3); const s0 = c.velocity.x; run(w, 60); check('it rolls on', near(c.velocity.x, s0, 0.15), `${s0.toFixed(2)} ${c.velocity.x.toFixed(2)}`);
  for (let i = 0; i < 4; i++) v.setBrake(1e6, i); let most = 0; run(w, 180, () => { for (const i of v.wheelInfos) if (i.suspensionForce > 1) most = Math.max(most, Math.hypot(i.forwardImpulse / 2, i.sideImpulse) * 60 / i.suspensionForce); });
  check('brakes stop it with the grip of the tyres', c.velocity.length() < 0.01 && most <= 1.4 + 1e-6 && most > 1.39, `${most.toFixed(4)} of 1.4`);
  for (let i = 0; i < 4; i++) v.setBrake(0, i); v.applyEngineForce(-300, 2); v.applyEngineForce(-300, 3); v.setSteeringValue(0.3, 0); v.setSteeringValue(0.3, 1); const f0 = c.vectorToWorldFrame(V(-1, 0, 0)); run(w, 90); const f1 = c.vectorToWorldFrame(V(-1, 0, 0));
  check('it turns with its wheels', f0.cross(f1).y > 0.2 && up(c) > 0.98, `${Math.asin(f0.cross(f1).y).toFixed(2)} rad`);
  v.removeFromWorld(w); check('removed', w.bodies.length === 1 && w._vehicles.length === 0); run(w, 5);
}
{ // slopes, parking and sleep
  const q = new CANNON.Quaternion(); q.setFromEuler(0, 0, 0.2); const flat = new CANNON.Quaternion(); flat.setFromEuler(-Math.PI / 2, 0, 0);
  const hold = (turn, brake) => { const w = free(); const g = new CANNON.Body({mass: 0, shape: new CANNON.Plane()}); g.quaternion.copy(turn.mult(flat)); w.addBody(g); const at = turn.vmult(V(0, 1, 0)); const v = car(w, {at, turn}); if (brake) for (let i = 0; i < 4; i++) v.setBrake(1e6, i); run(w, 240); const p = v.chassisBody.position.clone(); run(w, 240); return p.distanceTo(v.chassisBody.position); };
  const side = new CANNON.Quaternion(); side.setFromEuler(0.2, 0, 0);
  const a = hold(q, true), b = hold(side, false), roll = hold(q, false); check('brakes hold it on a slope', a < 0.002, a.toExponential(2)); check('it does not slip sideways on a slope', b < 0.002, b.toExponential(2)); check('without brakes it rolls down', roll > 10, roll.toFixed(1));
  const w = new CANNON.World({gravity: V(0, -9.82, 0), allowSleep: true}); w.defaultContactMaterial.friction = 0; ground(w); const v = car(w); run(w, 400);
  check('a parked car sleeps', v.chassisBody.sleepState === 2); v.applyEngineForce(-200, 2); v.applyEngineForce(-200, 3); run(w, 60); check('and wakes to drive', v.chassisBody.velocity.x < -1, v.chassisBody.velocity.x.toFixed(2));
  const w2 = new CANNON.World({gravity: V(0, -9.82, 0), allowSleep: true}); w2.defaultContactMaterial.friction = 0; ground(w2); const deck = new CANNON.Body({mass: 0, shape: box(5, 0.5, 5), position: V(0, 0.5, 0)}); w2.addBody(deck); const v2 = car(w2, {at: V(0, 2.5, 0)}); run(w2, 400); const slept = v2.chassisBody.sleepState === 2; w2.removeBody(deck); run(w2, 200);
  check('it falls when its floor goes', slept && near(v2.chassisBody.position.y, 0.718, 0.02), v2.chassisBody.position.y.toFixed(3));
}
{ // ground: a height field and wheels as bodies without a filter group, as in the example
  const w = free(), data = []; for (let i = 0; i < 40; i++) { data.push([]); for (let j = 0; j < 40; j++) data[i].push(Math.sin(i / 3) * 0.6 + Math.cos(j / 4) * 0.4); }
  const h = new CANNON.Body({mass: 0, shape: new CANNON.Heightfield(data, {elementSize: 1.5})}); h.position.set(-30, 0, 30); h.quaternion.setFromEuler(-Math.PI / 2, 0, 0); w.addBody(h);
  const v = car(w, {at: V(20, 4, 0)}), q = new CANNON.Quaternion(); q.setFromEuler(-Math.PI / 2, 0, 0);
  const wheels = v.wheelInfos.map((i) => { const b = new CANNON.Body({mass: 0, type: CANNON.Body.KINEMATIC}); b.collisionFilterGroup = 0; b.addShape(new CANNON.Cylinder(i.radius, i.radius, i.radius / 2, 20), V(), q); w.addBody(b); return b; });
  w.addEventListener('postStep', () => { for (let i = 0; i < 4; i++) { v.updateWheelTransform(i); wheels[i].position.copy(v.wheelInfos[i].worldTransform.position); wheels[i].quaternion.copy(v.wheelInfos[i].worldTransform.quaternion); } });
  let worst = 1; for (const i of [2, 3]) v.applyEngineForce(-300, i); run(w, 300, () => { worst = Math.min(worst, up(v.chassisBody)); if (Math.hypot(v.chassisBody.velocity.x, v.chassisBody.velocity.z) > 8) for (const i of [2, 3]) v.applyEngineForce(0, i); });
  check('it crosses hills', v.chassisBody.position.x < 0 && worst > 0.6, `x ${v.chassisBody.position.x.toFixed(1)} upright ${worst.toFixed(2)}`);
}
{ // a car whose wheels are bodies
  const w = world(); w.defaultContactMaterial.friction = 0.8; ground(w); const c = new CANNON.Body({mass: 5, shape: box(2, 0.25, 1), position: V(0, 1.2, 0)}), v = new CANNON.RigidVehicle({chassisBody: c});
  for (const [x, z] of [[-1.5, 1.4], [-1.5, -1.4], [1.5, 1.4], [1.5, -1.4]]) v.addWheel({body: new CANNON.Body({mass: 1, shape: new CANNON.Sphere(0.6), angularDamping: 0.4}), position: V(x, -0.3, z), axis: V(0, 0, 1), direction: V(0, -1, 0)});
  v.addToWorld(w); run(w, 60); v.setWheelForce(4, 2); v.setWheelForce(4, 3); run(w, 180);
  check('a car of bodies drives', Math.abs(c.velocity.x) > 1 && near(v.getWheelSpeed(2) * 0.6, -c.velocity.x, 0.3), `${c.velocity.x.toFixed(2)} wheel ${(v.getWheelSpeed(2) * 0.6).toFixed(2)}`);
  const f0 = c.vectorToWorldFrame(V(1, 0, 0)); v.setSteeringValue(0.4, 0); v.setSteeringValue(0.4, 1); run(w, 120); const f1 = c.vectorToWorldFrame(V(1, 0, 0)); check('and turns', Math.abs(f0.cross(f1).y) > 0.2 && up(c) > 0.95, f0.cross(f1).y.toFixed(2));
  v.setWheelForce(0, 2); v.setWheelForce(0, 3); for (let i = 0; i < 4; i++) v.setMotorSpeed(0, i); run(w, 180); check('a motor at no speed holds the wheels', c.velocity.length() < 0.3, c.velocity.length().toFixed(2));
  v.removeFromWorld(w); check('all of it leaves the world', w.bodies.length === 1 && w.constraints.length === 0);
}
{ // the same again gives the same
  const go = () => { const w = free(); ground(w); const v = car(w), t = table({position: V(-8, 0.5, 0)}); w.addBody(t); for (const i of [2, 3]) v.applyEngineForce(-400, i); v.setSteeringValue(0.05, 0); run(w, 240); return CANNON.engineInfo(w).hash; };
  const a = go(), b = go(); check('the same twice', a === b, a);
}
{ // cost
  for (const [n, crowd] of [[1, 0], [100, 0], [100, 2000]]) {
    const w = free(); ground(w); const vs = []; for (let i = 0; i < n; i++) { const v = car(w, {at: V((i % 10) * 6, 0.9, Math.floor(i / 10) * 5)}); for (const k of [2, 3]) v.applyEngineForce(-50, k); vs.push(v); }
    for (let i = 0; i < crowd; i++) w.addBody(new CANNON.Body({mass: 1, shape: box(0.3, 0.3, 0.3), position: V(200 + (i % 50), 0.3, Math.floor(i / 50))}));
    run(w, 60); CANNON.engineProfile(w, true); const t0 = performance.now(); run(w, 120); const t = (performance.now() - t0) / 120, j = CANNON.engineInfo(w).jsMs; console.log(`[cost] ${n} cars, ${crowd} boxes: ${t.toFixed(3)} ms a step (page before ${(j.flush / 120).toFixed(3)}, solver ${(j.tick / 120).toFixed(3)})`);
  }
}
console.log(`[check] summary ${bad} failed`);
