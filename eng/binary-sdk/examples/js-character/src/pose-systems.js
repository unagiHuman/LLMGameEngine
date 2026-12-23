// The systems of pose.js: feet on the ground, the look of head and chest, the lean of the body. An ECS table in plain typed
// arrays: a row per person and a row per leg, a column per value, and systems that loop over the rows. Each round of a loop writes only its
// own row, so `dev-game offload add ts/pose-systems.ts:PoseSystems.solve` can run them as C# on the engine's ECS threads.
// Written in ts/pose-systems.ts; src/pose-systems.js is made from it by tsc.
// Places are in metres in the model's own space (origin between the feet, not turned by its yaw) unless they say world.
// A product of two quaternions, and a turned vector, one component at a time: nothing is allocated.
const mx = (ax, ay, az, aw, bx, by, bz, bw) => aw * bx + ax * bw + ay * bz - az * by;
const my = (ax, ay, az, aw, bx, by, bz, bw) => aw * by - ax * bz + ay * bw + az * bx;
const mz = (ax, ay, az, aw, bx, by, bz, bw) => aw * bz + ax * by - ay * bx + az * bw;
const mw = (ax, ay, az, aw, bx, by, bz, bw) => aw * bw - ax * bx - ay * by - az * bz;
const tx = (qx, qy, qz, qw, x, y, z) => x + 2 * (qw * (qy * z - qz * y) + qy * (qx * y - qy * x) - qz * (qz * x - qx * z));
const ty = (qx, qy, qz, qw, x, y, z) => y + 2 * (qw * (qz * x - qx * z) + qz * (qy * z - qz * y) - qx * (qx * y - qy * x));
const tz = (qx, qy, qz, qw, x, y, z) => z + 2 * (qw * (qx * y - qy * x) + qx * (qz * x - qx * z) - qy * (qy * z - qz * y));
const clamp = (v, low, high) => Math.min(high, Math.max(low, v));
export class PoseSystems {
    capacity;
    count = 0; // people in use: rows 0..count-1; their legs are rows 2i and 2i + 1
    // People, from the game. 1 number a row, or as many as it says.
    place; // 3, world: the feet
    turn; // 2: sine and cosine of the yaw
    face; // 2: x and z of the direction the model looks in, in its own space
    speed; // 2, world: x and z, relative to the platform stood on
    grounded; // 1 or 0
    rise; // m/s: of the platform stood on
    look; // 4, world: the point to look at, and 1 or 0
    eyes; // m: height
    base; // 8: place, turn and scale of what the hips hang on
    hips; // 7: the clip's place and turn
    spine; // 24: turns: hips to chest's parent, chest, chest to neck's parent, neck, neck to head's parent, head
    share; // 3: the parts of the look that chest, neck and head take
    // Legs, from the game.
    owner; // the person's row
    bones; // 10: thigh from hips, shin from thigh, foot from shin, the ankle's height when standing
    clip; // 12: the clip's turns of thigh, shin and foot
    hit; // 5, world: the ground's height under the foot, its normal, and 1 (0: none)
    want; // m: how far forward the foot should be put, to have its whole sole on one step
    // What the systems keep and hand on.
    body; // 7: the hips in the clip
    moved; // 7: the hips now
    on; // 0..1: how much the legs follow the ground
    drop; // m: how far the hips are lowered
    need; // m: how far the legs need them lowered, now and a moment ago
    high;
    climb; // world: the height that the body has, and its speed upwards
    lagX;
    lagZ;
    lookYaw;
    lookPitch;
    ankle; // 7: the ankle's place in the clip, the foot's turn
    foot; // 6, world: x and z of the ankle, of the toes, and of where the toes will be in a moment
    lastX;
    lastZ;
    lastY;
    slopeX;
    slopeZ; // of the last hit: rise per metre along x and z
    shift; // m: how far forward it is put
    late; // m: what is left of the last jump of the ground's height
    offset; // m: the ground under the foot above the person's place
    tiltX;
    tiltZ;
    was; // grounded in the last frame
    // For the bones: their own (local) values.
    hipsOut; // 7
    spineOut; // 12: chest, neck, head
    legOut; // 12: thigh, shin, foot
    constructor(capacity) {
        this.capacity = capacity;
        const people = (size = 1) => new Float32Array(capacity * size), legs = (size = 1) => new Float32Array(capacity * 2 * size);
        this.place = people(3);
        this.turn = people(2);
        this.face = people(2);
        this.speed = people(2);
        this.grounded = people();
        this.rise = people();
        this.look = people(4);
        this.eyes = people();
        this.base = people(8);
        this.hips = people(7);
        this.spine = people(24);
        this.share = people(3);
        this.owner = new Int32Array(capacity * 2).map((_, k) => k >> 1);
        this.bones = legs(10);
        this.clip = legs(12);
        this.hit = legs(5);
        this.want = legs();
        this.shift = legs();
        this.body = people(7);
        this.moved = people(7);
        this.on = people();
        this.drop = people();
        this.need = people();
        this.high = people();
        this.climb = people();
        this.lagX = people();
        this.lagZ = people();
        this.lookYaw = people();
        this.lookPitch = people();
        this.ankle = legs(7);
        this.foot = legs(6);
        this.lastX = legs();
        this.lastZ = legs();
        this.lastY = legs();
        this.slopeX = legs();
        this.slopeZ = legs();
        this.late = legs();
        this.offset = legs();
        this.tiltX = legs();
        this.tiltZ = legs();
        this.was = legs();
        this.hipsOut = people(7);
        this.spineOut = people(12);
        this.legOut = legs(12);
    }
    /** Where the clip puts hips and feet: pose.js then looks for the ground there. */
    reach(dt, settings) {
        const { base, hips, body, bones, clip, owner, ankle, foot, place, turn, face, was, lastX, lastZ, shift } = this;
        const count = this.count, legs = this.count * 2, toe = settings.toe, ahead = dt > 0 ? settings.ahead / dt : 0;
        for (let i = 0, b = 0, h = 0; i < count; i++, b += 8, h += 7) {
            const qx = base[b + 3], qy = base[b + 4], qz = base[b + 5], qw = base[b + 6], s = base[b + 7];
            const x = hips[h] * s, y = hips[h + 1] * s, z = hips[h + 2] * s, ax = hips[h + 3], ay = hips[h + 4], az = hips[h + 5], aw = hips[h + 6];
            body[h] = base[b] + tx(qx, qy, qz, qw, x, y, z);
            body[h + 1] = base[b + 1] + ty(qx, qy, qz, qw, x, y, z);
            body[h + 2] = base[b + 2] + tz(qx, qy, qz, qw, x, y, z);
            body[h + 3] = mx(qx, qy, qz, qw, ax, ay, az, aw);
            body[h + 4] = my(qx, qy, qz, qw, ax, ay, az, aw);
            body[h + 5] = mz(qx, qy, qz, qw, ax, ay, az, aw);
            body[h + 6] = mw(qx, qy, qz, qw, ax, ay, az, aw);
        }
        for (let k = 0, b = 0, c = 0, a = 0, f = 0; k < legs; k++, b += 10, c += 12, a += 7, f += 6) {
            const i = owner[k], h = i * 7;
            let qx = body[h + 3], qy = body[h + 4], qz = body[h + 5], qw = body[h + 6], x = body[h], y = body[h + 1], z = body[h + 2];
            for (let n = 0; n < 3; n++) { // thigh, shin, foot: go there, then turn
                const vx = bones[b + n * 3], vy = bones[b + n * 3 + 1], vz = bones[b + n * 3 + 2];
                x += tx(qx, qy, qz, qw, vx, vy, vz);
                y += ty(qx, qy, qz, qw, vx, vy, vz);
                z += tz(qx, qy, qz, qw, vx, vy, vz);
                const bx = clip[c + n * 4], by = clip[c + n * 4 + 1], bz = clip[c + n * 4 + 2], bw = clip[c + n * 4 + 3];
                const nx = mx(qx, qy, qz, qw, bx, by, bz, bw), ny = my(qx, qy, qz, qw, bx, by, bz, bw), nz = mz(qx, qy, qz, qw, bx, by, bz, bw), nw = mw(qx, qy, qz, qw, bx, by, bz, bw);
                qx = nx;
                qy = ny;
                qz = nz;
                qw = nw;
            }
            x += face[i * 2] * shift[k];
            z += face[i * 2 + 1] * shift[k];
            ankle[a] = x;
            ankle[a + 1] = y;
            ankle[a + 2] = z;
            ankle[a + 3] = qx;
            ankle[a + 4] = qy;
            ankle[a + 5] = qz;
            ankle[a + 6] = qw;
            const sin = turn[i * 2], cos = turn[i * 2 + 1], ex = x + face[i * 2] * toe, ez = z + face[i * 2 + 1] * toe;
            const ax = place[i * 3] + cos * x + sin * z, az = place[i * 3 + 2] - sin * x + cos * z, px = place[i * 3] + cos * ex + sin * ez, pz = place[i * 3 + 2] - sin * ex + cos * ez;
            const go = was[k] * ahead; // a foot that stands goes nowhere
            foot[f] = ax;
            foot[f + 1] = az;
            foot[f + 2] = px;
            foot[f + 3] = pz;
            foot[f + 4] = px + clamp((ax - lastX[k]) * go, -0.4, 0.4);
            foot[f + 5] = pz + clamp((az - lastZ[k]) * go, -0.4, 0.4);
        }
    }
    /** From the ground found (hit) to the bones: hipsOut, spineOut, legOut. */
    solve(dt, settings) {
        const { base, body, moved, bones, clip, owner, ankle, foot, place, turn, face, speed, grounded, rise, look, eyes, spine, share, hit, want, shift } = this;
        const { on, drop, need, high, climb, lagX, lagZ, lookYaw, lookPitch, lastX, lastZ, lastY, slopeX, slopeZ, late, offset, tiltX, tiltZ, was, hipsOut, spineOut, legOut } = this;
        const count = this.count, legs = this.count * 2;
        const { maxDrop, leanMost, leanGain, leanTime, lookSide, lookUp, lookBehind } = settings;
        const settled = Math.exp(-dt / settings.settle), shiftPart = 1 - Math.exp(-dt / settings.shiftTime), bodyPart = 1 - Math.exp(-dt / settings.bodySettle), upPart = 1 - Math.exp(-dt / settings.stayLow);
        const leanPart = 1 - Math.exp(-dt / leanTime), lookPart = 1 - Math.exp(-dt / settings.lookTime);
        // The ground under each foot. A slope is followed exactly; where the height jumps (a step), the jump is caught up with quickly.
        for (let k = 0, h = 0, f = 0; k < legs; k++, h += 5, f += 6) {
            const i = owner[k], root = place[i * 3 + 1], x = foot[f], z = foot[f + 1];
            shift[k] += (want[k] * grounded[i] - shift[k]) * shiftPart;
            if (grounded[i] === 0) {
                was[k] = 0;
                continue;
            }
            let y = root, sx = 0, sz = 0;
            if (hit[h + 4] !== 0) {
                y = hit[h];
                sx = -hit[h + 1] / hit[h + 2];
                sz = -hit[h + 3] / hit[h + 2];
            }
            const dx = x - lastX[k], dz = z - lastZ[k];
            if (was[k] === 0)
                late[k] = on[i] * (offset[k] + root - y); // just landed
            else if (dx * dx + dz * dz > 1)
                late[k] = 0; // put somewhere else
            else
                late[k] = (late[k] + lastY[k] + rise[i] * dt + slopeX[k] * dx + slopeZ[k] * dz - y) * settled;
            was[k] = 1;
            lastX[k] = x;
            lastZ[k] = z;
            lastY[k] = y;
            slopeX[k] = sx;
            slopeZ[k] = sz;
            tiltX[k] = sx + (tiltX[k] - sx) * settled;
            tiltZ[k] = sz + (tiltZ[k] - sz) * settled;
            offset[k] = clamp(y + late[k] - root, -0.6, 0.6);
        }
        // Hips and spine.
        for (let i = 0, h = 0, b = 0, s = 0, o = 0; i < count; i++, h += 7, b += 8, s += 24, o += 12) {
            const follow = on[i] + (grounded[i] - on[i]) * bodyPart;
            on[i] = follow;
            // Down until the lower foot reaches its ground; a foot that the clip lifts has that much more room.
            const l = i * 2, one = offset[l] + Math.max(0, ankle[l * 7 + 1] - bones[l * 10 + 9]), two = offset[l + 1] + Math.max(0, ankle[l * 7 + 8] - bones[l * 10 + 19]);
            // It stays low for a while: on a slope and on stairs it does not go up and down with every step.
            const low = clamp(Math.min(one, two), -maxDrop, 0), needed = low < need[i] ? low : need[i] + (low - need[i]) * upPart;
            need[i] = needed;
            // Its height in the world goes on as it went and is drawn to that: even on stairs, and not late on a slope or a lift.
            const root = place[i * 3 + 1], wanted = root + needed;
            if (grounded[i] === 0 || Math.abs(wanted - high[i]) > 0.6 || follow < 0.2) {
                high[i] = root + drop[i];
                climb[i] = 0;
            }
            else {
                const next = high[i] + climb[i] * dt, miss = wanted - next;
                high[i] = next + miss * bodyPart * (2 - bodyPart);
                if (dt > 0)
                    climb[i] += miss * bodyPart * bodyPart / dt;
                drop[i] = clamp(high[i] - root, -maxDrop, 0);
            }
            // Lean into a start, a stop and a curve: along the acceleration (the speed against the speed a moment ago).
            const vx = speed[i * 2], vz = speed[i * 2 + 1], sin = turn[i * 2], cos = turn[i * 2 + 1];
            const lx = lagX[i] + (vx - lagX[i]) * leanPart, lz = lagZ[i] + (vz - lagZ[i]) * leanPart;
            lagX[i] = lx;
            lagZ[i] = lz;
            const wx = (vx - lx) / leanTime, wz = (vz - lz) / leanTime, gx = cos * wx - sin * wz, gz = sin * wx + cos * wz, much = Math.sqrt(gx * gx + gz * gz);
            const angle = Math.min(leanMost, leanGain * much / 9.81) * follow, part = much > 1e-6 ? Math.sin(angle / 2) / much : 0;
            const ax = gz * part, az = -gx * part, aw = Math.cos(angle / 2); // a turn about (ax, 0, az)
            const px = body[h], py = body[h + 1], pz = body[h + 2], qx = body[h + 3], qy = body[h + 4], qz = body[h + 5], qw = body[h + 6];
            const x = tx(ax, 0, az, aw, px, py, pz), y = ty(ax, 0, az, aw, px, py, pz) + drop[i] * follow, z = tz(ax, 0, az, aw, px, py, pz);
            let ux = mx(ax, 0, az, aw, qx, qy, qz, qw), uy = my(ax, 0, az, aw, qx, qy, qz, qw), uz = mz(ax, 0, az, aw, qx, qy, qz, qw), uw = mw(ax, 0, az, aw, qx, qy, qz, qw);
            moved[h] = x;
            moved[h + 1] = y;
            moved[h + 2] = z;
            moved[h + 3] = ux;
            moved[h + 4] = uy;
            moved[h + 5] = uz;
            moved[h + 6] = uw;
            const cx = -base[b + 3], cy = -base[b + 4], cz = -base[b + 5], cw = base[b + 6], size = base[b + 7], ox = x - base[b], oy = y - base[b + 1], oz = z - base[b + 2];
            hipsOut[h] = tx(cx, cy, cz, cw, ox, oy, oz) / size;
            hipsOut[h + 1] = ty(cx, cy, cz, cw, ox, oy, oz) / size;
            hipsOut[h + 2] = tz(cx, cy, cz, cw, ox, oy, oz) / size;
            hipsOut[h + 3] = mx(cx, cy, cz, cw, ux, uy, uz, uw);
            hipsOut[h + 4] = my(cx, cy, cz, cw, ux, uy, uz, uw);
            hipsOut[h + 5] = mz(cx, cy, cz, cw, ux, uy, uz, uw);
            hipsOut[h + 6] = mw(cx, cy, cz, cw, ux, uy, uz, uw);
            // The look: sideways (left is positive) and down, as far as a neck goes; not at what is behind.
            let yaw = 0, pitch = 0;
            const fx = face[i * 2], fz = face[i * 2 + 1];
            if (look[i * 4 + 3] !== 0) {
                const dx = look[i * 4] - place[i * 3], dy = look[i * 4 + 1] - place[i * 3 + 1] - eyes[i], dz = look[i * 4 + 2] - place[i * 3 + 2];
                const ex = cos * dx - sin * dz, ez = sin * dx + cos * dz, ahead = ex * fx + ez * fz, side = ex * fz - ez * fx;
                const to = Math.atan2(side, ahead);
                if (Math.abs(to) < lookBehind) {
                    yaw = clamp(to, -lookSide, lookSide);
                    pitch = clamp(Math.atan2(-dy, Math.sqrt(dx * dx + dz * dz)), -lookUp, lookUp);
                }
            }
            const turned = lookYaw[i] + (yaw - lookYaw[i]) * lookPart, nod = lookPitch[i] + (pitch - lookPitch[i]) * lookPart;
            lookYaw[i] = turned;
            lookPitch[i] = nod;
            for (let n = 0; n < 3; n++) { // chest, neck, head: (ux, uy, uz, uw) goes up along the spine
                const e = s + n * 8, r = share[i * 3 + n], half = turned * r / 2, dip = nod * r / 2;
                const bx = spine[e], by = spine[e + 1], bz = spine[e + 2], bw = spine[e + 3], kx = spine[e + 4], ky = spine[e + 5], kz = spine[e + 6], kw = spine[e + 7];
                const jx = mx(ux, uy, uz, uw, bx, by, bz, bw), jy = my(ux, uy, uz, uw, bx, by, bz, bw), jz = mz(ux, uy, uz, uw, bx, by, bz, bw), jw = mw(ux, uy, uz, uw, bx, by, bz, bw);
                const vx0 = mx(jx, jy, jz, jw, kx, ky, kz, kw), vy0 = my(jx, jy, jz, jw, kx, ky, kz, kw), vz0 = mz(jx, jy, jz, jw, kx, ky, kz, kw), vw0 = mw(jx, jy, jz, jw, kx, ky, kz, kw);
                const s1 = Math.sin(half), c1 = Math.cos(half), s2 = Math.sin(dip), c2 = Math.cos(dip), rx = fz * s2, rz = -fx * s2;
                const gx0 = c1 * rx + s1 * rz, gy0 = s1 * c2, gz0 = c1 * rz - s1 * rx, gw0 = c1 * c2;
                // The neck also takes back half of the lean: the head stays more upright than the body.
                const undo = n === 1 && r > 0 ? 0.5 : 0, ix = -ax * undo, iz = -az * undo, iw = Math.sqrt(1 - ix * ix - iz * iz);
                const tx0 = mx(gx0, gy0, gz0, gw0, ix, 0, iz, iw), ty0 = my(gx0, gy0, gz0, gw0, ix, 0, iz, iw), tz0 = mz(gx0, gy0, gz0, gw0, ix, 0, iz, iw), tw0 = mw(gx0, gy0, gz0, gw0, ix, 0, iz, iw);
                ux = mx(tx0, ty0, tz0, tw0, vx0, vy0, vz0, vw0);
                uy = my(tx0, ty0, tz0, tw0, vx0, vy0, vz0, vw0);
                uz = mz(tx0, ty0, tz0, tw0, vx0, vy0, vz0, vw0);
                uw = mw(tx0, ty0, tz0, tw0, vx0, vy0, vz0, vw0);
                const hx = mx(-jx, -jy, -jz, jw, ux, uy, uz, uw), hy = my(-jx, -jy, -jz, jw, ux, uy, uz, uw), hz = mz(-jx, -jy, -jz, jw, ux, uy, uz, uw), hw = mw(-jx, -jy, -jz, jw, ux, uy, uz, uw);
                if (n === 0) {
                    spineOut[o] = hx;
                    spineOut[o + 1] = hy;
                    spineOut[o + 2] = hz;
                    spineOut[o + 3] = hw;
                }
                else if (n === 1) {
                    spineOut[o + 4] = hx;
                    spineOut[o + 5] = hy;
                    spineOut[o + 6] = hz;
                    spineOut[o + 7] = hw;
                }
                else {
                    spineOut[o + 8] = hx;
                    spineOut[o + 9] = hy;
                    spineOut[o + 10] = hz;
                    spineOut[o + 11] = hw;
                }
            }
        }
        // Each leg from the moved hips to its ankle: the knee bends to the side it has in the clip.
        for (let k = 0, b = 0, c = 0, a = 0; k < legs; k++, b += 10, c += 12, a += 7) {
            const i = owner[k], h = i * 7, follow = on[i], qx = moved[h + 3], qy = moved[h + 4], qz = moved[h + 5], qw = moved[h + 6];
            const b0 = bones[b], b1 = bones[b + 1], b2 = bones[b + 2], b3 = bones[b + 3], b4 = bones[b + 4], b5 = bones[b + 5], b6 = bones[b + 6], b7 = bones[b + 7], b8 = bones[b + 8], sole = bones[b + 9];
            const c0 = clip[c], c1 = clip[c + 1], c2 = clip[c + 2], c3 = clip[c + 3], c4 = clip[c + 4], c5 = clip[c + 5], c6 = clip[c + 6], c7 = clip[c + 7];
            const c8 = clip[c + 8], c9 = clip[c + 9], c10 = clip[c + 10], c11 = clip[c + 11];
            const hx = moved[h] + tx(qx, qy, qz, qw, b0, b1, b2), hy = moved[h + 1] + ty(qx, qy, qz, qw, b0, b1, b2), hz = moved[h + 2] + tz(qx, qy, qz, qw, b0, b1, b2);
            const ux = mx(qx, qy, qz, qw, c0, c1, c2, c3), uy = my(qx, qy, qz, qw, c0, c1, c2, c3), uz = mz(qx, qy, qz, qw, c0, c1, c2, c3), uw = mw(qx, qy, qz, qw, c0, c1, c2, c3);
            const kx = tx(ux, uy, uz, uw, b3, b4, b5), ky = ty(ux, uy, uz, uw, b3, b4, b5), kz = tz(ux, uy, uz, uw, b3, b4, b5); // hip to knee
            const lx = mx(ux, uy, uz, uw, c4, c5, c6, c7), ly = my(ux, uy, uz, uw, c4, c5, c6, c7), lz = mz(ux, uy, uz, uw, c4, c5, c6, c7), lw = mw(ux, uy, uz, uw, c4, c5, c6, c7);
            const nx = tx(lx, ly, lz, lw, b6, b7, b8), ny = ty(lx, ly, lz, lw, b6, b7, b8), nz = tz(lx, ly, lz, lw, b6, b7, b8); // knee to ankle
            // The foot lies on the slope while it is down, and has the clip's own turn while it is up.
            const sin = turn[i * 2], cos = turn[i * 2 + 1], down = clamp(1 - (ankle[a + 1] - sole - 0.02) / 0.12, 0, 1) * follow;
            const sx = (cos * tiltX[k] - sin * tiltZ[k]) * down, sz = (sin * tiltX[k] + cos * tiltZ[k]) * down, steep = Math.sqrt(1 + sx * sx + sz * sz);
            // Where the ankle goes, from the hip. In the air it stays where the moved hips take it. On the way up to a step the clip's
            // own lift counts less: the step is lift enough.
            const lift = Math.max(0, ankle[a + 1] - sole), ax = ankle[a], ay = ankle[a + 1] - lift * clamp(offset[k] / 0.4, 0, 0.6) + offset[k] + sole * (steep - 1), az = ankle[a + 2];
            let dx = kx + nx + (ax - hx - kx - nx) * follow, dy = ky + ny + (ay - hy - ky - ny) * follow, dz = kz + nz + (az - hz - kz - nz) * follow;
            const thigh = Math.sqrt(kx * kx + ky * ky + kz * kz), shin = Math.sqrt(nx * nx + ny * ny + nz * nz), way = Math.sqrt(dx * dx + dy * dy + dz * dz) + 1e-9;
            const far = clamp(way, Math.abs(thigh - shin) + 0.01, (thigh + shin) * 0.9995);
            dx /= way;
            dy /= way;
            dz /= way;
            const along = (thigh * thigh - shin * shin + far * far) / (2 * far), out = Math.sqrt(Math.max(0, thigh * thigh - along * along));
            // The knee's side: where it is off the clip's own line from hip to ankle (forward, if that leg is straight), turned with the line.
            const cx = kx + nx, cy = ky + ny, cz = kz + nz, whole = Math.sqrt(cx * cx + cy * cy + cz * cz) + 1e-9, qa = cx / whole, qb = cy / whole, qc = cz / whole;
            const dot = kx * qa + ky * qb + kz * qc, off0 = kx - qa * dot, off1 = ky - qb * dot, off2 = kz - qc * dot;
            const fx = face[i * 2], fz = face[i * 2 + 1], some = Math.max(0, 0.02 - Math.sqrt(off0 * off0 + off1 * off1 + off2 * off2)), forward = fx * qa + fz * qc;
            const s0 = off0 + (fx - qa * forward) * some, s1 = off1 - qb * forward * some, s2 = off2 + (fz - qc * forward) * some;
            const part = (s0 * dx + s1 * dy + s2 * dz) / Math.max(1e-3, 1 + qa * dx + qb * dy + qc * dz);
            const ox = s0 - part * (qa + dx), oy = s1 - part * (qb + dy), oz = s2 - part * (qc + dz), long = Math.sqrt(ox * ox + oy * oy + oz * oz) + 1e-9;
            const ex = dx * along + ox / long * out, ey = dy * along + oy / long * out, ez = dz * along + oz / long * out; // hip to the new knee
            // The shortest turn from the old thigh to the new one, then the same for the shin.
            let rx = ky * ez - kz * ey, ry = kz * ex - kx * ez, rz = kx * ey - ky * ex, rw = thigh * thigh + kx * ex + ky * ey + kz * ez, r = Math.sqrt(rx * rx + ry * ry + rz * rz + rw * rw) + 1e-12;
            rx /= r;
            ry /= r;
            rz /= r;
            rw /= r;
            const vx = mx(rx, ry, rz, rw, ux, uy, uz, uw), vy = my(rx, ry, rz, rw, ux, uy, uz, uw), vz = mz(rx, ry, rz, rw, ux, uy, uz, uw), vw = mw(rx, ry, rz, rw, ux, uy, uz, uw);
            const px = tx(rx, ry, rz, rw, nx, ny, nz), py = ty(rx, ry, rz, rw, nx, ny, nz), pz = tz(rx, ry, rz, rw, nx, ny, nz);
            const gx = dx * far - ex, gy = dy * far - ey, gz = dz * far - ez;
            const mx0 = mx(rx, ry, rz, rw, lx, ly, lz, lw), my0 = my(rx, ry, rz, rw, lx, ly, lz, lw), mz0 = mz(rx, ry, rz, rw, lx, ly, lz, lw), mw0 = mw(rx, ry, rz, rw, lx, ly, lz, lw);
            let wx = py * gz - pz * gy, wy = pz * gx - px * gz, wz = px * gy - py * gx, ww = shin * shin + px * gx + py * gy + pz * gz, w = Math.sqrt(wx * wx + wy * wy + wz * wz + ww * ww) + 1e-12;
            wx /= w;
            wy /= w;
            wz /= w;
            ww /= w;
            const jx = mx(wx, wy, wz, ww, mx0, my0, mz0, mw0), jy = my(wx, wy, wz, ww, mx0, my0, mz0, mw0), jz = mz(wx, wy, wz, ww, mx0, my0, mz0, mw0), jw = mw(wx, wy, wz, ww, mx0, my0, mz0, mw0);
            // The foot: on the ground as in the clip, in the air as the moved hips turn it.
            const f0 = mx(lx, ly, lz, lw, c8, c9, c10, c11), f1 = my(lx, ly, lz, lw, c8, c9, c10, c11), f2 = mz(lx, ly, lz, lw, c8, c9, c10, c11), f3 = mw(lx, ly, lz, lw, c8, c9, c10, c11);
            const same = f0 * ankle[a + 3] + f1 * ankle[a + 4] + f2 * ankle[a + 5] + f3 * ankle[a + 6] < 0 ? -follow : follow;
            const g0 = f0 * (1 - follow) + ankle[a + 3] * same, g1 = f1 * (1 - follow) + ankle[a + 4] * same, g2 = f2 * (1 - follow) + ankle[a + 5] * same, g3 = f3 * (1 - follow) + ankle[a + 6] * same;
            const flat = 1 / steep, i1 = -sz * flat, i2 = sx * flat, i3 = 1 + flat; // from up to the ground's normal
            const t0 = mx(i1, 0, i2, i3, g0, g1, g2, g3), t1 = my(i1, 0, i2, i3, g0, g1, g2, g3), t2 = mz(i1, 0, i2, i3, g0, g1, g2, g3), t3 = mw(i1, 0, i2, i3, g0, g1, g2, g3);
            const t = Math.sqrt(t0 * t0 + t1 * t1 + t2 * t2 + t3 * t3) + 1e-12;
            legOut[c] = mx(-qx, -qy, -qz, qw, vx, vy, vz, vw);
            legOut[c + 1] = my(-qx, -qy, -qz, qw, vx, vy, vz, vw);
            legOut[c + 2] = mz(-qx, -qy, -qz, qw, vx, vy, vz, vw);
            legOut[c + 3] = mw(-qx, -qy, -qz, qw, vx, vy, vz, vw);
            legOut[c + 4] = mx(-vx, -vy, -vz, vw, jx, jy, jz, jw);
            legOut[c + 5] = my(-vx, -vy, -vz, vw, jx, jy, jz, jw);
            legOut[c + 6] = mz(-vx, -vy, -vz, vw, jx, jy, jz, jw);
            legOut[c + 7] = mw(-vx, -vy, -vz, vw, jx, jy, jz, jw);
            legOut[c + 8] = mx(-jx, -jy, -jz, jw, t0, t1, t2, t3) / t;
            legOut[c + 9] = my(-jx, -jy, -jz, jw, t0, t1, t2, t3) / t;
            legOut[c + 10] = mz(-jx, -jy, -jz, jw, t0, t1, t2, t3) / t;
            legOut[c + 11] = mw(-jx, -jy, -jz, jw, t0, t1, t2, t3) / t;
        }
    }
}
