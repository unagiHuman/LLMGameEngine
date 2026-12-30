// Made by eng/make-pose-cs.mjs from js/pose-solve.js. Change that file, not this one.
using System.Runtime.CompilerServices;

namespace Engine.Js.Game;

internal sealed class JsPoseSolve(int count)
{
    private const int FEET = 128, FOOT = 24, BONES = 224, BONE = 32;
    private readonly int count = count;
    public readonly double[] A = new double[BONES + count * BONE];
    private readonly record struct V(double x, double y, double z);
    private readonly record struct Q(double x, double y, double z, double w);
    private readonly V[] goal = new V[4];
    private readonly Q[] paw = new Q[4];
    private readonly double[] pitch = new double[4];
    private readonly V[] P = new V[count];
    private readonly V[] P0 = new V[count];
    private readonly V[] scales = new V[count];
    private readonly V[] point = new V[count];
    private readonly Q[] Rot = new Q[count];
    private readonly Q[] Q0 = new Q[count];
    private readonly Q[] turn = new Q[count];
    private readonly Q[] by = new Q[count];
    private readonly double[] bend = new double[count];
    private readonly double[] along = new double[count];
    private readonly double[] flat = new double[count];
    private readonly double[] angle = new double[count];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double clamp(double x, double a, double b) { return Math.Min(b, Math.Max(a, x)); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double mix(double a, double b, double t) { return a + (b - a) * t; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double smooth(double t) { return t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double near(double dt, double t) { return 1 - Math.Exp(-dt / t); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double wave(double t) { return Math.Cos(2 * Math.PI * t); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V plus(V a, V b) { return new V(a.x + b.x, a.y + b.y, a.z + b.z); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V sub(V a, V b) { return new V(a.x - b.x, a.y - b.y, a.z - b.z); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V mul(V a, V b) { return new V(a.x * b.x, a.y * b.y, a.z * b.z); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V scale(V a, double k) { return new V(a.x * k, a.y * k, a.z * k); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V mid(V a, V b) { return scale(plus(a, b), .5); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double dot(V a, V b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double lengthOf(V a) { return Math.Sqrt(dot(a, a)); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V unitV(V a) { var n = lengthOf(a); return scale(a, n > 0 ? 1 / n : 1); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V cross(V a, V b) { return new V(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static V rotate(V v, Q q) {
        double tx = 2 * (q.y * v.z - q.z * v.y), ty = 2 * (q.z * v.x - q.x * v.z), tz = 2 * (q.x * v.y - q.y * v.x);
        return new V(v.x + q.w * tx + q.y * tz - q.z * ty, v.y + q.w * ty + q.z * tx - q.x * tz, v.z + q.w * tz + q.x * ty - q.y * tx);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q product(Q a, Q b) {
        return new Q(a.x * b.w + a.w * b.x + a.y * b.z - a.z * b.y, a.y * b.w + a.w * b.y + a.z * b.x - a.x * b.z,
            a.z * b.w + a.w * b.z + a.x * b.y - a.y * b.x, a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q inverse(Q q) { return new Q(-q.x, -q.y, -q.z, q.w); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q axis(V a, double t) { var s = Math.Sin(t / 2); return new Q(a.x * s, a.y * s, a.z * s, Math.Cos(t / 2)); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q rx(double t) { return new Q(Math.Sin(t / 2), 0, 0, Math.Cos(t / 2)); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q ry(double t) { return new Q(0, Math.Sin(t / 2), 0, Math.Cos(t / 2)); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q rz(double t) { return new Q(0, 0, Math.Sin(t / 2), Math.Cos(t / 2)); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q normal(Q q) {
        var n = Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        if (n == 0) return new Q(0, 0, 0, 1);
        var k = 1 / n;
        return new Q(q.x * k, q.y * k, q.z * k, q.w * k);
    }
    private static Q between(V a, V b) {
        var w = dot(a, b) + 1;
        if (w < 2.220446049250313e-16) return normal(Math.Abs(a.x) > Math.Abs(a.z) ? new Q(-a.y, a.x, 0, 0) : new Q(0, -a.z, a.y, 0));
        var c = cross(a, b);
        return normal(new Q(c.x, c.y, c.z, w));
    }
    private static Q basis(V x, V down) {
        var y = scale(down, -1);
        var z = cross(x, y);
        var trace = x.x + y.y + z.z;
        if (trace > 0) {
            var s = .5 / Math.Sqrt(trace + 1);
            return new Q((y.z - z.y) * s, (z.x - x.z) * s, (x.y - y.x) * s, .25 / s);
        }
        if (x.x > y.y && x.x > z.z) {
            var s = 2 * Math.Sqrt(1 + x.x - y.y - z.z);
            return new Q(.25 * s, (y.x + x.y) / s, (z.x + x.z) / s, (y.z - z.y) / s);
        }
        if (y.y > z.z) {
            var s = 2 * Math.Sqrt(1 + y.y - x.x - z.z);
            return new Q((y.x + x.y) / s, .25 * s, (z.y + y.z) / s, (z.x - x.z) / s);
        }
        var k = 2 * Math.Sqrt(1 + z.z - x.x - y.y);
        return new Q((z.x + x.z) / k, (z.y + y.z) / k, .25 * k, (x.y - y.x) / k);
    }
    // -- shared
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private V v(int i) { return new V(this.A[i], this.A[i + 1], this.A[i + 2]); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Q q(int i) { return new Q(this.A[i], this.A[i + 1], this.A[i + 2], this.A[i + 3]); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void putV(int i, V v) { this.A[i] = v.x; this.A[i + 1] = v.y; this.A[i + 2] = v.z; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void putQ(int i, Q q) { this.A[i] = q.x; this.A[i + 1] = q.y; this.A[i + 2] = q.z; this.A[i + 3] = q.w; }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private double ease(int i, double value, double time) { return this.A[i] += (value - this.A[i]) * (this.A[1] != 0 ? 1 : near(this.A[0], time)); }

    // Body: chest, head and arms counter the motion of the legs.
    public void body() {
        var A = this.A;
        double dt = A[0], size = A[2], yaw = A[3], t = A[4], go = A[5], phase = A[6], duty = A[7], speed = A[8], spin = A[9];
        double vx = A[10], vz = A[11], y = A[13], leg = A[68], L = leg * size, lively = A[18], bounce = A[19], armSwing = A[20], leaning = A[21], crouch = A[22];
        var first = A[1] != 0;
        double run = this.ease(32, A[16], .09), sin = Math.Sin(yaw), cos = Math.Cos(yaw), forward = vx * sin + vz * cos;
        double froude = speed / Math.Sqrt(9.81 * L), fast = clamp(froude, 0, 2.2);
        if (dt > 0) {
            double x = (vx - A[35]) * (1 / dt), z = (vz - A[36]) * (1 / dt);
            if (first || Math.Sqrt(x * x + z * z) > 60) x = z = 0;
            A[33] = mix(A[33], x, near(dt, .16)); A[34] = mix(A[34], z, near(dt, .16)); A[35] = vx; A[36] = vz;
        }
        double ax = clamp((A[33] * cos - A[34] * sin) / 9.81, -.5, .5), az = clamp((A[33] * sin + A[34] * cos) / 9.81, -.5, .5);
        var to = clamp((A[FEET + 11] - A[FEET + FOOT + 11]) / 2, -.75, .75);
        var swing = A[37] = first ? to : A[37] + clamp(to - A[37], -8 * dt, 8 * dt);
        if (Math.Abs(swing) > .08) A[38] = Math.Sign(swing);
        double air = Math.Sin(t * 2 * Math.PI * (.24 + .25 * Math.Min(1, fast))), still = (1 - go) * lively, shift = Math.Sin(t * .55) * .6 + Math.Sin(t * .23 + 1) * .4;
        var lean = leaning * (.035 * Math.Min(1, fast * 2) * go + run * (.07 + .07 * fast)) * (forward < 0 ? -.5 : 1);
        var roll = go * (1 - .3 * run) * wave(phase - duty / 2) * .055;
        double hb = lean * .55 + clamp(az * .55, -.18, .28) * leaning + crouch * .24, cb = lean * .35 + crouch * .3, sb = lean * .25 + crouch * .22;
        double hl = clamp(ax * .5, -.3, .3) * leaning + roll - still * shift * .03, sl = -roll * .9 + still * shift * .022;
        double ht = -swing * mix(.28, .4, run), st = swing * mix(.2, .3, run), ct = swing * mix(.34, .5, run) * armSwing, nt = -(ht + st + ct) * .45, nb = -(hb + sb + cb) * .42;
        var hips = product(product(ry(ht), rx(hb)), rz(-hl));
        var head = product(product(ry(nt * 1.1 + (clamp(spin * .06, -.3, .3) + still * Math.Sin(t * .37) * .06)), rx(nb * .95)), rz((hl + sl) * .8));
        for (var i = 0; i < this.count; i++) {
            var j = BONES + i * BONE;
            var role = (int)(A[j + 1]);
            if (role == 0 || (role >= 10 && role <= 13)) continue;
            double side = A[j + 16], share = A[j + 17], f = -side * swing * armSwing;
            var q = hips;
            if (role == 2) q = product(product(ry(st * share), rx(sb * share)), rz(-sl * share));
            if (role == 3) q = product(ry(ct), rx(cb - .014 * lively * air));
            if (role == 4) q = product(ry(nt * share), rx(nb * share));
            if (role == 5) q = head;
            if (role == 6) q = product(rz(side * (.012 * lively * air + .03 * run)), ry(-side * (f * .12)));
            if (role == 7) {
                var a = f * mix(1.05, 1.5, run) + mix(.02, -.12, run) * go + crouch * .35 - hb * .5;
                var b = .1 + .07 * run + .03 * crouch + clamp(-side * ax, 0, .4) * .5;
                q = product(product(rx(-a), rz(side * (b - Math.PI / 2))), rx(side * (-.15 * run)));
            }
            if (role == 8) q = ry(-side * (.2 + go * .12 + run * 1.2 + Math.Max(0, f) * mix(.5, .7, run) + crouch * .7));
            if (role == 9) q = rz(-side * .06);
            if (role == 14) q = rz(-side * 1.35 * mix(.22, .6, run));
            if (role == 15) q = ry(-side * .45 * mix(.22, .6, run));
            var above = (int)(A[j + 18]);
            this.by[i] = above < 0 ? q : product(this.by[above], q);
        }

        // Vertical spring and the small sideways shift above the supporting foot.
        double low = Math.Min(A[FEET + 10] - y, A[FEET + FOOT + 10] - y), mean = (A[FEET + 12] - y + (A[FEET + FOOT + 12] - y)) / 2;
        var want = y + clamp(mix(low, mean, .35 + .4 * run), -.45 * L, .3 * L);
        if (first || Math.Abs(want - A[39]) > 1.3 * L) {
            A[39] = first ? want : mix(A[39] + (y - A[41]), want, near(dt, .05)); A[40] = 0;
        } else {
            double part = near(dt, .075), next = A[39] + A[17] + A[40] * dt, miss = want - next;
            A[39] = next + miss * part * (2 - part); if (dt > 0) A[40] += miss * part * part / dt;
        }
        A[41] = y;
        double w = wave(2 * (phase - duty / 2)), bob = go * bounce * mix(.012 * w, -.04 * (.7 + .3 * fast) * w, run);
        var xh = A[69] + leg * (go * (1 - run * .7) * .028 * wave(phase - duty / 2) + still * shift * .03);
        var yh = A[70] + (A[39] - y) / size + leg * (-.012 - .012 * go - .035 * run - .4 * crouch + bob);
        var zh = A[71] - leg * (crouch * .1 + run * .03) + leg * .06 * clamp(az, -.4, .4);
        var middle = new V(xh, yh, zh);
        this.putV(43, plus(rotate(this.v(72), hips), middle));
        this.humanLegs(hips, middle, Math.Min(1, froude * 2.2) * go * (forward < -.1 * L ? .35 : 1), run);
    }

    private V ankle(double p, Q foot, V toe) {
        var z = p >= 0 ? -this.A[76] : this.A[77];
        var v = rotate(new V(0, this.A[75], z), rx(p));
        return plus(rotate(new V(v.x, v.y, v.z - z), foot), toe);
    }

    private void humanLegs(Q hips, V middle, double amp, double run) {
        var A = this.A;
        var frame = this.q(64);
        var back = inverse(this.q(24));
        var front = new V(0, 0, 1);
        var drop = 0.0;
        for (var i = 0; i < 2; i++) {
            var j = FEET + FOOT * i;
            var air = A[j + 7] != 0;
            double s = A[j + 8], u = A[j + 9], land = -mix(.3, .06, run) * amp;
            var p = 0.0;
            if (air) {
                p = s < .55 ? mix(A[j + 13], run * .35 * amp, smooth(s / .55)) : mix(run * .35 * amp, land, smooth((s - .55) / .45));
                A[j + 14] = land;
            } else {
                p = A[15] != 0 ? mix(.72, .95, run) * amp * Math.Pow(smooth((u - .5) / .5), 1.3) : 0;
                if (u < .16 && A[j + 14] != 0) p += A[j + 14] * (1 - smooth(u / .16)); else A[j + 14] = 0;
            }
            var foot = product(back, product(between(new V(0, 1, 0), this.v(j + 3)), ry(A[j + 6])));
            var toe = this.v(j);
            var hip = plus(rotate(this.v(j + 15), hips), middle);
            var full = (A[j + 18] + A[j + 19]) * .9985;
            A[28 + i] = p;
            var goal = this.ankle(p, foot, toe);
            if (!air && lengthOf(sub(goal, hip)) > full && dot(sub(hip, goal), rotate(front, foot)) > 0) {
                double lo = p, hi = Math.Max(p, 1.15);
                if (lengthOf(sub(this.ankle(hi, foot, toe), hip)) < full) {
                    for (var n = 0; n < 9; n++) {
                        var m = (lo + hi) / 2;
                        if (lengthOf(sub(this.ankle(m, foot, toe), hip)) > full) lo = m; else hi = m;
                    }
                }
                p = hi; goal = this.ankle(p, foot, toe);
            }
            this.goal[i] = goal; this.pitch[i] = p; this.paw[i] = foot;
            A[30 + i] = p;
            this.putV(80 + 10 * i, goal); this.putQ(83 + 10 * i, foot); this.putV(87 + 10 * i, hip);
            if (!air) {
                A[j + 13] = p;
                var flat = Math.Min(double.Hypot(goal.x - hip.x, goal.z - hip.z), full);
                drop = Math.Max(drop, hip.y - goal.y - Math.Sqrt(Math.Max(0, full * full - flat * flat)));
            }
        }
        drop = clamp(drop, 0, .3 * A[68]);
        A[42] = mix(A[42], drop, drop > A[42] ? .5 : .12);
        var center = new V(middle.x, middle.y - A[42], middle.z);
        for (var i = 0; i < 2; i++) {
            var j = FEET + FOOT * i;
            var hip = plus(rotate(this.v(j + 15), hips), center);
            double upper = A[j + 18], lower = A[j + 19];
            var delta = sub(this.goal[i], hip);
            var far = clamp(lengthOf(delta), Math.Abs(upper - lower) + .02 * upper, (upper + lower) * .9996);
            var d = unitV(delta);
            var face = plus(scale(rotate(front, this.paw[i]), .55), scale(rotate(front, hips), .45));
            var pole = unitV(plus(face, scale(d, -dot(face, d))));
            var x = clamp((upper * upper + far * far - lower * lower) / (2 * upper * far), -1, 1);
            var thigh = plus(scale(d, x), scale(pole, Math.Sqrt(1 - x * x)));
            var shin = unitV(plus(scale(d, far), scale(thigh, -upper)));
            var side = unitV(cross(pole, d));
            this.by[(int)(A[j + 20])] = basis(side, thigh);
            this.by[(int)(A[j + 21])] = basis(side, shin);
            var foot = product(this.paw[i], rx(this.pitch[i]));
            if (A[j + 22] >= 0) this.by[(int)(A[j + 22])] = foot;
            if (A[j + 23] >= 0) this.by[(int)(A[j + 23])] = product(foot, rx(-Math.Max(0, this.pitch[i])));
        }
        // Back to bone space. Only the pelvis moves relative to its parent.
        for (var i = 0; i < this.count; i++) {
            var j = BONES + BONE * i;
            var parent = (int)(A[j]);
            var q = parent >= 0 ? this.Rot[parent] : new Q(0, 0, 0, 1);
            var local = this.q(j + 5);
            if (A[j + 1] != 0) {
                local = normal(product(inverse(q), product(product(frame, this.by[i]), this.q(j + 12))));
                this.putQ(j + 24, local);
                if (A[j + 1] == 1) {
                    var p = parent >= 0 ? this.P[parent] : new V(0, 0, 0);
                    var s = parent >= 0 ? this.scales[parent] : new V(1, 1, 1);
                    var v = rotate(sub(rotate(center, frame), p), inverse(q));
                    this.putV(j + 28, new V(v.x / s.x, v.y / s.y, v.z / s.z));
                }
            }
            this.Rot[i] = product(q, local);
            if (i < A[78]) {
                var p = parent >= 0 ? this.P[parent] : new V(0, 0, 0);
                var s = parent >= 0 ? this.scales[parent] : new V(1, 1, 1);
                this.P[i] = plus(p, rotate(mul(this.v(j + 2), s), q));
                this.scales[i] = mul(s, this.v(j + 9));
            }
        }
    }

    // Animal: read the unposed tree each step. An animator or the caller may
    // have changed any local transform since the previous pose.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void rest() {
        var A = this.A;
        var back = inverse(this.q(64));
        for (var i = 0; i < this.count; i++) {
            var j = BONES + i * BONE;
            var up = (int)(A[j]);
            var q = up < 0 ? back : this.Q0[up];
            var s = up < 0 ? 1 : this.scales[up].x;
            var p = rotate(scale(this.v(j + 2), s), q);
            this.P0[i] = up < 0 ? p : plus(p, this.P0[up]);
            this.Q0[i] = product(q, this.q(j + 5));
            this.scales[i] = new V(s * A[j + 9], 0, 0);
            this.P[i] = this.P0[i]; this.Rot[i] = this.Q0[i];
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private V origin(int i) {
        var j = BONES + i * BONE;
        var up = (int)(this.A[j]);
        if (up < 0) return this.P0[i];
        return plus(rotate(scale(this.v(j + 2), this.scales[up].x), this.Rot[up]), this.P[up]);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void setBone(int i) {
        var j = BONES + i * BONE;
        var up = (int)(this.A[j]);
        this.P[i] = this.origin(i);
        this.Rot[i] = up < 0 ? this.Q0[i] : product(this.Rot[up], this.q(j + 5));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int joint(int k) { return (int)(this.A[BONES + k * BONE + 22]); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private V roots(int f) {
        return mid(this.origin(this.joint((int)(this.A[f + 21]))), this.origin(this.joint((int)(this.A[f + FOOT + 21]))));
    }

    public void animal() {
        var A = this.A;
        double dt = A[0], size = A[2], yaw = A[3], t = A[4], go = A[5], phase = A[6], duty = A[7], speed = A[8], spin = A[9];
        var first = A[1] != 0;
        double y = A[13], R = A[68], floor = A[69], F = A[20], trot = A[21], fast = A[22], ran = Math.Max(trot, fast);
        this.rest();
        var front = this.roots(FEET);
        var back = this.roots(FEET + 2 * FOOT);
        var zero = mid(front, back);
        var zmid = (A[FEET + 17] + A[FEET + 2 * FOOT + 17]) / 2;
        double mean = 0.0, sx = 0.0, sz = 0.0, xx = 1e-9, zz = 1e-9, bare = 0.0, pull = 0.0;
        var amp = go * Math.Min(1, F * 2.4);
        for (var i = 0; i < 4; i++) {
            var j = FEET + i * FOOT;
            this.goal[i] = this.v(j);
            A[j + 10] = (A[j + 10] - y) / size;
            mean += A[j + 10] / 4;
            double deltaYaw = A[j + 6] - yaw, s = A[j + 8], u = A[j + 9];
            this.paw[i] = product(between(new V(0, 1, 0), this.v(j + 3)), ry(clamp(Math.Atan2(Math.Sin(deltaYaw), Math.Cos(deltaYaw)), -.7, .7)));
            this.putQ(80 + 4 * i, this.paw[i]);
            if (A[j + 7] != 0) {
                bare++;
                var hang = mix(.75, 1.25, ran) * amp;
                this.pitch[i] = s < .4 ? mix(A[j + 13], hang, smooth(s / .4)) : mix(hang, -.12 * amp, smooth((s - .4) / .5));
                A[j + 11] = Math.Sin(Math.PI * Math.Pow(s, .8)) * mix(.35, .8, ran) * amp;
                A[j + 14] = -.12 * amp;
            } else {
                pull += i < 2 ? 1 : -1;
                var p = A[15] != 0 ? mix(.5, .95, ran) * amp * Math.Pow(smooth((u - .55) / .45), 1.4) : 0;
                if (u < .15) p += A[j + 14] * (1 - u / .15);
                this.pitch[i] = A[j + 13] = p; A[j + 11] = 0;
            }
        }
        for (var i = 0; i < 4; i++) {
            var j = FEET + i * FOOT;
            A[j + 12] = this.pitch[i];
            double x = A[j + 15], z = A[j + 17] - zmid, h = A[j + 10] - mean;
            sx += x * h; sz += z * h; xx += x * x; zz += z * z;
        }
        if (!first && dt > 0) A[32] += clamp((A[33] - y) / size, -.3 * R, .3 * R);
        A[33] = y;
        double high = this.ease(32, mean, .09), pitch = this.ease(34, -Math.Atan(clamp(sz / zz, -.9, .9)), .11);
        var roll = this.ease(35, Math.Atan(clamp(sx / xx, -.5, .5)) * .7 + clamp(-Math.Atan(speed * spin / 9.81), -.4, .4) * .45, .13);
        var gather = this.ease(36, clamp((this.ahead(2) + this.ahead(3) - this.ahead(0) - this.ahead(1)) / 2, -1, 1), .03);
        double load = this.ease(37, clamp(pull, -1, 1) * fast, .07), hop = this.ease(38, (bare == 4 ? 1 : bare == 3 ? .1 : -.35) * ran, .055), turn = this.ease(39, clamp(spin * .22, -.55, .55), .14);
        double life = (1 - go) * A[18], sway = (Math.Sin(t * .47) * .6 + Math.Sin(t * .21 + 1) * .4) * life;
        double crouch = R * (.02 * go + .05 * ran), lift = high + hop * .055 * R * A[19];
        front = new V(front.x + sway * .035 * R, front.y + (lift - crouch), front.z);
        back = new V(back.x - sway * .02 * R, back.y + (lift - crouch), back.z);
        var middle = mid(front, back);
        var tilt = product(rz(roll), rx(pitch + load * .075 * A[19]));
        front = plus(rotate(sub(front, middle), tilt), middle);
        back = plus(rotate(sub(back, middle), tilt), middle);

        // Height over the front and back pairs. Lower the trunk where a leg cannot reach.
        var half = Math.Min(.8 * R, speed * duty / (A[16] != 0 ? A[16] : 1) / 2 / size);
        for (var k = 0; k < 2; k++) {
            var f = FEET + 2 * k * FOOT;
            var span = Math.Max(R, .985 * Math.Min(A[f + 18], A[f + FOOT + 18]));
            var hold = this.ease(40 + k, go * .8 * clamp(R - Math.Sqrt(Math.Max(.2 * R * R, span * span - half * half)), 0, .25 * R), .15);
            var at = k == 0 ? front : back;
            var root = new V(at.x, at.y - hold, at.z);
            var most = 0.0;
            for (var i = k * 2; i < k * 2 + 2; i++) {
                var j = FEET + FOOT * i;
                var sure = A[j + 7] != 0 ? smooth((A[j + 8] - .55) / .45) : 1;
                if (sure == 0) continue;
                var r = plus(rotate(this.v(BONES + (int)(A[j + 21]) * BONE + 16), tilt), root);
                double h = A[j + 16] - floor, dx = this.goal[i].x - r.x, dz = this.goal[i].z - r.z, far = A[j + 19];
                var reach = Math.Sqrt(Math.Max(.05 * far * far, far * far - dx * dx - dz * dz));
                most = Math.Max(most, (r.y - (this.goal[i].y + h) - reach) * sure);
            }
            var sag = this.ease(42 + k, clamp(most, 0, .4 * R), most > A[42 + k] ? .02 : .1);
            var lowered = new V(root.x, root.y - sag, root.z);
            if (k == 0) front = lowered; else back = lowered;
        }
        this.spine(front, back, zero, tilt, gather * mix(.14, .52, fast), turn, sway);
        this.faceAndTail(life);
        for (var i = 0; i < 4; i++) this.animalLeg(i, tilt);
        var frame = this.q(64);
        for (var i = 0; i < this.count; i++) {
            var j = BONES + i * BONE;
            if (A[j + 1] == 0) continue;
            var up = (int)(A[j]);
            var q = up < 0 ? frame : inverse(this.Rot[up]);
            this.putQ(j + 24, product(q, this.Rot[i]));
            if (A[j + 1] == 1) this.putV(j + 28, up < 0 ? rotate(this.P[i], frame) : scale(rotate(sub(this.P[i], this.P[up]), q), 1 / this.scales[up].x));
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private double ahead(int i) { return (this.goal[i].z - this.A[FEET + FOOT * i + 17]) / this.A[68]; }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void spine(V front, V back, V zero, Q tilt, double arch, double turn, double sway) {
        var A = this.A;
        var hind = new V(-arch * .62, -turn * .5, sway * .03);
        var fore = new V(arch * .5, turn * .5, -sway * .02);
        var root = A[70] == 0 && A[71] > 0 ? hind : A[71] == 0 && A[70] > 0 ? fore : new V(0, 0, 0);
        for (var i = 0; i < this.count; i++) {
            var role = A[BONES + i * BONE + 1];
            if (role < 1 || role > 3) continue;
            var r = root;
            if (role != 1) {
                var d = sub(role == 2 ? hind : fore, root);
                var n = role == 2 ? A[70] : A[71];
                r = new V(d.x / n, d.y / n, d.z / n);
            }
            this.turn[i] = product(product(product(product(tilt, ry(r.y)), rx(r.x)), rz(r.z)), inverse(tilt));
        }
        var fix = tilt;
        var one = mid(front, back);
        for (var pass = 0; pass < 2; pass++) {
            for (var i = 0; i < this.count; i++) {
                var role = A[BONES + i * BONE + 1];
                if (role < 1 || role > 3) continue;
                this.setBone(i);
                if (role == 1) {
                    this.P[i] = plus(rotate(sub(this.P[i], zero), fix), one);
                    this.Rot[i] = product(fix, this.Rot[i]);
                }
                this.Rot[i] = product(this.turn[i], this.Rot[i]);
            }
            if (pass == 0) {
                var f = this.roots(FEET);
                var b = this.roots(FEET + 2 * FOOT);
                var more = between(unitV(sub(f, b)), unitV(sub(front, back)));
                fix = product(more, fix);
                one = sub(one, rotate(sub(mid(f, b), one), more));
                for (var i = 0; i < this.count; i++) {
                    var role = A[BONES + i * BONE + 1];
                    if (role >= 1 && role <= 3) this.turn[i] = product(product(more, this.turn[i]), inverse(more));
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void faceAndTail(double life) {
        var A = this.A;
        double dt = A[0], t = A[4], go = A[5], phase = A[6], spin = A[9], trot = A[21], fast = A[22], wag = A[23];
        var chest = (int)(A[72]);
        var q = product(this.Rot[chest], inverse(this.Q0[chest]));
        var lean = Math.Atan2(2 * (q.w * q.x + q.y * q.z), 1 - 2 * (q.x * q.x + q.y * q.y));
        var idle = Math.Sin(t * .53) * Math.Sin(t * .19 + 2);
        var yaw = life * .38 * smooth((Math.Abs(idle) - .35) * 3) * Math.Sign(idle) + clamp(spin * .2, -.4, .4);
        var nod = go * (1 - trot) * .07 * Math.Cos(4 * Math.PI * (phase + .1));
        var all = -lean * .85 + nod + fast * (.16 - .12 * A[36]) - .02 * Math.Sin(t * 1.5) * life;
        double neck = A[73], tail = A[74];
        if (tail > 0) A[44] += dt * mix(9, 17, wag);
        double flick = life * .22 * Math.Sin(t * 2.6) * smooth(Math.Sin(t * .41) * 2 - .4), step = go * (1 - fast) * .09 * Math.Sin(2 * Math.PI * phase);
        var aside = clamp(spin * .3, -.8, .8) + flick + step + wag * .55 * Math.Sin(A[44]);
        var up = fast * (.42 + .25 * A[36]) + trot * (1 - fast) * .2 + wag * .25;
        var first = true;
        for (var i = 0; i < this.count; i++) {
            var j = BONES + BONE * i;
            var role = A[j + 1];
            if (role < 4 || role > 6) continue;
            this.setBone(i);
            if (role == 6) {
                aside = this.ease(j + 12, aside, first ? .035 : .06);
                up = this.ease(j + 13, up, first ? .035 : .06);
                first = false;
                this.Rot[i] = product(product(ry(-aside * 1.5 / Math.Sqrt(tail) / (tail > 2 ? 1.3 : 1)), rx(up * 1.6 / tail)), this.Rot[i]);
            } else {
                var share = neck == 1 ? 1 : role == 5 ? .3 : .7 / (neck - 1);
                var x = role == 5 ? all * .35 : all * .65 / Math.Max(1, neck - 1);
                this.Rot[i] = product(product(ry(yaw * share), rx(x)), this.Rot[i]);
                if (role == 5) {
                    // Looking and eating use the mouth in head space.
                    this.putV(45, this.P[i]); this.putQ(96, this.Rot[i]);
                    this.putQ(100, this.Q0[i]); this.putV(104, this.P0[i]);
                }
            }
        }
    }

    // Fold the chain around the tilted axis, then aim the whole leg at its goal.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void animalLeg(int i, Q tilt) {
        var A = this.A;
        var f = FEET + FOOT * i;
        var start = (int)(A[f + 21]);
        var n = (int)(A[f + 22]) - 1;
        for (var j = 0; j <= n; j++) {
            var bone = this.joint(start + j);
            this.setBone(bone);
            this.point[j] = this.P[bone];
        }
        var end = this.joint(start + n);
        double h = this.P0[end].y - A[69], toe = .8 * h, pitch = this.pitch[i];
        var v = rotate(new V(0, h, -toe), rx(pitch));
        var goal = plus(rotate(new V(v.x, v.y, v.z + toe), this.paw[i]), this.goal[i]);
        var ax = rotate(new V(1, 0, 0), tilt);
        var hip = this.point[0];
        this.angle[0] = 0;
        if (n > 1) this.fold(start, n, lengthOf(sub(hip, goal)), ax, A[f + 11]);
        var p = hip;
        for (var j = 0; j < n; j++) {
            this.turn[j] = axis(ax, this.angle[j]);
            p = plus(p, rotate(sub(this.point[j + 1], this.point[j]), this.turn[j]));
        }
        var swing = between(unitV(sub(p, hip)), unitV(sub(goal, hip)));
        for (var j = 0; j < n; j++) {
            var bone = this.joint(start + j);
            var q = product(swing, this.turn[j]);
            this.Rot[bone] = product(q, this.Rot[bone]);
        }
        this.Rot[end] = product(this.paw[i], pitch != 0 ? product(rx(pitch), this.Q0[end]) : this.Q0[end]);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void fold(int start, int n, double want, V ax, double extra) {
        var u = unitV(plus(new V(0, 0, 1), scale(ax, -ax.z)));
        var v = cross(ax, u);
        double side = 0.0, was = 0.0;
        for (var i = 0; i < n; i++) {
            var d = sub(this.point[i + 1], this.point[i]);
            side += dot(d, ax);
            double x = dot(d, u), y = dot(d, v), a = Math.Atan2(y, x);
            this.along[i] = a; this.flat[i] = double.Hypot(x, y);
            var b = a - was;
            double rotations = b / (2 * Math.PI), whole = Math.Floor(rotations);
            b -= (rotations - whole < .5 ? whole : whole + 1) * 2 * Math.PI;
            this.bend[i] = b; was = a;
        }
        // The first segment has zero turn throughout the search.
        double x0 = Math.Cos(this.along[0]) * this.flat[0], y0 = Math.Sin(this.along[0]) * this.flat[0];
        double lo = -1.0, hi = 9.0;
        if (this.far(start, n, lo, side, extra, x0, y0) <= want || this.far(start, n, hi, side, extra, x0, y0) >= want) return;
        for (var i = 0; i < 18; i++) {
            var k = (lo + hi) / 2;
            if (this.far(start, n, k, side, extra, x0, y0) > want) lo = k; else hi = k;
        }
        this.far(start, n, (lo + hi) / 2, side, extra, x0, y0);
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private double far(int start, int n, double k, double side, double extra, double x0, double y0) {
        double x = x0, y = y0, t = 0.0;
        for (var i = 1; i < n; i++) {
            double sign = this.A[BONES + (start + i) * BONE + 23], bend = this.bend[i];
            var w = k < 0 ? k * bend : k * sign * (.3 + Math.Min(1, Math.Abs(bend)));
            var to = bend + w + (i == n - 1 ? extra : 0) * sign;
            if (to * sign > 2.65) to = 2.65 * sign;
            this.angle[i] = t += to - bend;
            var a = this.along[i] + t;
            x += Math.Cos(a) * this.flat[i]; y += Math.Sin(a) * this.flat[i];
        }
        return Math.Sqrt(x * x + y * y + side * side);
    }
}
