// Made by eng/make-pose-cs.mjs from js/pose-solve.js. Change that file, not this one.
using System.Runtime.CompilerServices;

namespace Engine.Js.Game;

internal sealed class JsPoseSolve(int count)
{
    public const string Mark = "e4541d876607c4fe";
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
    // Retain support through breakover, but wait for a galloping paw to
    // come back from full extension before lowering the chest for touchdown.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double contact(double s, double fast) {
        return s < .2 ? smooth(1 - s / .2) : smooth((s - .55 - .28 * fast) / (.45 - .28 * fast));
    }
    // A deep kneel closes the wrist almost completely. Share the remaining
    // flexion with the elbow before the shoulder, keeping the upper arm down.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double kneel(double angle, double sign, double k, double fromEnd, double weight) {
        var wrist = fromEnd == 1;
        var initial = wrist ? 2.9 : fromEnd == 2 ? 1.5 : 1;
        var slope = wrist ? .12 : fromEnd == 2 ? .83 : 1.05;
        var target = initial + k * (k < 0 ? initial : slope);
        return sign * mix(Math.Min(2.65, angle * sign), Math.Min(wrist ? 3.06 : 2.65, target), weight);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double neckAngle(double bend, double i, double count, double dip) {
        return mix(bend / (count - 1), i == 0 ? bend : 0, .86 * dip);
    }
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
    // Same endpoint, sign and small-angle rules as Quaternion.slerp in r174.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Q blend(Q a, Q b, double t) {
        if (t == 0) return a;
        if (t == 1) return b;
        var c = a.w * b.w + a.x * b.x + a.y * b.y + a.z * b.z;
        if (c < 0) { c = -c; b = new Q(-b.x, -b.y, -b.z, -b.w); }
        if (c >= 1) return a;
        var d = 1 - c * c;
        double s = Math.Sqrt(d), h = Math.Atan2(s, c);
        var small = d <= 2.220446049250313e-16;
        double u = small ? 1 - t : Math.Sin((1 - t) * h) / s, v = small ? t : Math.Sin(t * h) / s;
        var q = new Q(a.x * u + b.x * v, a.y * u + b.y * v, a.z * u + b.z * v, a.w * u + b.w * v);
        return small ? normal(q) : q;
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
        if (A[58] != 0) { this.clip(); return; }
        double dt = A[0], size = A[2], yaw = A[3], t = A[4], go = A[5], phase = A[6], duty = A[7], speed = A[8], spin = A[9];
        double vx = A[10], vz = A[11], y = A[13], leg = A[68], L = leg * size, lively = A[18], bounce = A[19], armSwing = A[20], leaning = A[21], crouch = A[22];
        var first = A[1] != 0;
        var stands = A[12] != 0;
        double run = this.ease(32, stands ? A[16] : A[32], .09), sin = Math.Sin(yaw), cos = Math.Cos(yaw), forward = vx * sin + vz * cos;
        double froude = speed / Math.Sqrt(9.81 * L), fast = clamp(froude, 0, 2.2);
        if (dt > 0) {
            double x = (vx - A[35]) * (1 / dt), z = (vz - A[36]) * (1 / dt);
            if (first || Math.Sqrt(x * x + z * z) > 60) x = z = 0;
            A[33] = mix(A[33], x, near(dt, .16)); A[34] = mix(A[34], z, near(dt, .16)); A[35] = vx; A[36] = vz;
        }
        double ax = clamp((A[33] * cos - A[34] * sin) / 9.81, -.5, .5), az = clamp((A[33] * sin + A[34] * cos) / 9.81, -.5, .5);
        var to = stands ? clamp((A[FEET + 11] - A[FEET + FOOT + 11]) / 2, -.75, .75) : A[37] * Math.Exp(-dt / .25);
        var swing = A[37] = first ? to : A[37] + clamp(to - A[37], -8 * dt, 8 * dt);
        if (stands && Math.Abs(swing) > .08) A[38] = Math.Sign(swing);
        double air = Math.Sin(t * 2 * Math.PI * (.24 + .25 * Math.Min(1, fast))), still = (1 - go) * lively, shift = Math.Sin(t * .55) * .6 + Math.Sin(t * .23 + 1) * .4;
        var lean = leaning * (.035 * Math.Min(1, fast * 2) * go + run * (.07 + .07 * fast)) * (forward < 0 ? -.5 : 1);
        var roll = go * (1 - .3 * run) * wave(phase - duty / 2) * .055;
        double hb = lean * .55 + clamp(az * .55, -.18, .28) * leaning + crouch * .24, cb = lean * .35 + crouch * .3, sb = lean * .25 + crouch * .22;
        double hl = clamp(ax * .5, -.3, .3) * leaning + roll - still * shift * .03, sl = -roll * .9 + still * shift * .022;
        double ht = -swing * mix(.28, .4, run), st = swing * mix(.2, .3, run), ct = swing * mix(.34, .5, run) * armSwing, nt = -(ht + st + ct) * .45, nb = -(hb + sb + cb) * .42;
        var headTurn = nt * 1.1 + (clamp(spin * .06, -.3, .3) + still * Math.Sin(t * .37) * .06);
        double fly = 1 - A[14], sail = 1 - A[23], deep = clamp(A[57], 0, 1);
        var jumping = fly > .001 || sail > .001;
        var down = jumping ? clamp(-A[53] / (.9 * Math.Sqrt(9.81 * L)), 0, 1) : 0;
        var flail = jumping ? Math.Sin(t * 9) * smooth((A[54] - .7) * 2) : 0;
        var arms = jumping ? sail * (1 - A[55]) * (1 - A[56]) : 0;
        var hipBend = jumping ? mix(hb, mix(.05, .16, down), arms) : hb;
        double chest = cb - .014 * lively * air, chestBend = jumping ? mix(chest, .1, arms) : chest;

        // Take out the gait before distributing the gaze, then add the pose.
        var gaze = A[46] > .001 ? A[46] : 0;
        double turn = A[47] - ht - st - ct - nt - headTurn, bend = A[48] - hipBend * .8 - sb * .8 - chestBend * .8 - nb * .8 - nb * .95 * .8;
        var most = .3 + .2 * smooth((Math.Abs(A[47]) - .6) / .6);
        for (var i = 0; i < this.count; i++) {
            var j = BONES + i * BONE;
            var role = (int)(A[j + 1]);
            if (role == 0 || (role >= 10 && role <= 13)) continue;
            double side = A[j + 16], f = -side * swing * armSwing;
            double keep = A[j + 19], x = A[j + 20], y0 = A[j + 21], z = A[j + 22];
            var q = new Q(0, 0, 0, 1);
            if (role <= 5) {
                var a = role == 1 ? ht : role == 2 ? st : role == 3 ? ct : role == 4 ? nt : headTurn;
                var b = role == 1 ? hipBend + deep * .55 : role == 2 ? sb : role == 3 ? chestBend + deep * .25 : role == 4 ? nb : nb * .95 - deep * .5;
                var c = role == 1 ? hl : role == 2 ? sl : role == 5 ? -(hl + sl) * .8 : 0;
                q = this.trunk(j, a, b, c, turn, bend, most, gaze);
            }
            if (role == 6) q = product(rz(side * ((.012 * lively * air + .03 * run) * keep + x)), ry(-side * (f * .12 * keep + y0)));
            if (role == 7) {
                var a = f * mix(1.05, 1.5, run) + mix(.02, -.12, run) * go + crouch * .35 - hb * .5;
                var b = .1 + .07 * run + .03 * crouch + clamp(-side * ax, 0, .4) * .5;
                if (jumping) {
                    a = mix(a, mix(side * A[38] > 0 ? -.4 : .8, .35, down), arms);
                    b = mix(b, mix(.45, .95, down) + flail * side * .3, arms);
                }
                q = product(product(rx(-((a + deep * .7) * keep + x)), rz(side * (b * keep + y0 - Math.PI / 2))), rx(side * (-.15 * run * keep + z)));
            }
            if (role == 8) {
                var b = .2 + go * .12 + run * 1.2 + Math.Max(0, f) * mix(.5, .7, run) + crouch * .7;
                if (jumping) b = mix(b, mix(.9, .6, down), arms);
                q = product(ry(-side * (b * keep + x)), rx(side * y0));
            }
            if (role == 9) q = product(rz(-side * (.06 * keep + x)), ry(-side * y0));
            if (role == 14) q = rz(-side * 1.35 * clamp(mix(.22, .6, run) + z, -.2, 1.15));
            if (role == 15) q = ry(-side * .45 * clamp(mix(.22, .6, run) + z, -.2, 1.15));
            var above = (int)(A[j + 18]);
            this.by[i] = above < 0 ? q : product(this.by[above], q);
        }
        var hips = this.by[(int)(A[78])];

        // Vertical spring and the small sideways shift above the supporting foot.
        double low = Math.Min(A[FEET + 10] - y, A[FEET + FOOT + 10] - y), mean = (A[FEET + 12] - y + (A[FEET + FOOT + 12] - y)) / 2;
        double on = A[14], want = y + (stands ? clamp(mix(low, mean, .35 + .4 * run), -.45 * L, .3 * L) : 0);
        if (first || Math.Abs(want - A[39]) > 1.3 * L || on < .3) {
            A[39] = first || on < .02 ? want : mix(A[39] + (y - A[41]), want, near(dt, .05)); A[40] = 0;
        } else {
            double part = near(dt, .075), next = A[39] + A[17] + A[40] * dt, miss = want - next;
            A[39] = next + miss * part * (2 - part); if (dt > 0) A[40] += miss * part * part / dt;
        }
        A[41] = y;
        double w = wave(2 * (phase - duty / 2)), bob = go * bounce * mix(.012 * w, -.04 * (.7 + .3 * fast) * w, run);
        var xh = A[69] + leg * (go * (1 - run * .7) * .028 * wave(phase - duty / 2) + still * shift * .03) * on;
        var yh = A[70] + (A[39] - y) / size * on + leg * (-.012 - .012 * go - .035 * run - .4 * crouch - 1.15 * A[52] + bob) * on - leg * A[57];
        var zh = A[71] - leg * (crouch * .1 + run * .03) * on + leg * .06 * clamp(az, -.4, .4) * on - leg * deep * .34;
        var middle = new V(xh, yh, zh);
        this.putV(43, plus(rotate(this.v(72), hips), middle));
        this.humanLegs(hips, middle, Math.Min(1, froude * 2.2) * go * (forward < -.1 * L ? .35 : 1), run, jumping ? fly * (1 - A[55]) * (1 - A[56]) : 0, down, flail);
    }

    // Shock and gaze add to the same channels on a clip and on a walk.
    private Q trunk(int j, double twist, double bow, double lean, double turn, double bend, double most, double gaze) {
        var A = this.A;
        double role = A[j + 1], keep = A[j + 19], share = A[j + 17];
        var response = role == 1 ? .15 : role == 2 ? .3 : role == 3 ? .45 : role == 5 ? -.35 : 0;
        double x = A[j + 20] + A[49] * response, y = A[j + 21] + A[50] * response, z = A[j + 22] + A[51] * response;
        if (gaze > 0) {
            if (role == 2) x += turn * most * .4 * gaze;
            if (role == 3) { x += turn * most * .6 * gaze; y += bend * .12 * gaze; }
            if (role == 4) { x += turn * (1 - most) * .4 * gaze; y += bend * .35 * gaze; }
            if (role == 5) { x += turn * (1 - most) * .6 * gaze; y += bend * .5 * gaze; }
        }
        return product(product(ry((twist * keep + x) * share), rx((bow * keep + y) * share)), rz(-(lean * keep + z) * share));
    }

    // Clip overlays keep the animation's local turns. Convert through
    // the same reference frame as Body._read, then add the author's edits.
    private void clip() {
        var A = this.A;
        var back = inverse(this.q(64));
        double gaze = A[46] > .001 ? A[46] : 0, turn = A[47], bend = A[48], most = .3 + .2 * smooth((Math.Abs(turn) - .6) / .6);
        for (var i = 0; i < this.count; i++) {
            var j = BONES + i * BONE;
            var parent = (int)(A[j]);
            var role = (int)(A[j + 1]);
            this.Rot[i] = parent < 0 ? this.q(j + 5) : product(this.Rot[parent], this.q(j + 5));
            if (role == 0) continue;
            this.Q0[i] = product(product(back, this.Rot[i]), inverse(this.q(j + 12)));
            var above = (int)(A[j + 18]);
            var q = above < 0 ? this.Q0[i] : product(inverse(this.Q0[above]), this.Q0[i]);
            double side = A[j + 16], keep = A[j + 19];
            double x = A[j + 20], y = A[j + 21], z = A[j + 22];
            if (role < 13 && keep < 1) q = blend(q, role == 7 ? rz(side * (-Math.PI / 2)) : new Q(0, 0, 0, 1), 1 - keep);
            if (role <= 5) q = product(q, this.trunk(j, 0, 0, 0, turn, bend, most, gaze));
            if (role == 6) q = product(q, product(rz(side * x), ry(-side * y)));
            if (role == 7 || role == 10) q = product(product(rx(-x), product(rz(side * y), q)), role == 7 ? rx(side * z) : ry(side * z));
            if (role == 8) q = product(q, product(ry(-side * x), rx(side * y)));
            if (role == 9) q = product(q, product(rz(-side * x), ry(-side * y)));
            if (role == 11) q = product(q, rx(x));
            if (role == 12) q = product(q, product(ry(side * y), rx(-x)));
            if (role == 14) q = product(q, rz(-side * 1.35 * clamp(z, -.2, 1.15)));
            if (role == 15) q = product(q, ry(-side * .45 * clamp(z, -.2, 1.15)));
            this.by[i] = above < 0 ? q : product(this.by[above], q);
        }
        var hips = (int)(A[78]);
        var p = this.v(BONES + hips * BONE + 2);
        for (var k = (int)(A[BONES + hips * BONE]); k >= 0; k = (int)(A[BONES + k * BONE])) {
            var j = BONES + k * BONE;
            p = plus(rotate(mul(p, this.v(j + 9)), this.q(j + 5)), this.v(j + 2));
        }
        p = rotate(p, back);
        p = new V(p.x, p.y - A[68] * (.5 * A[52]), p.z);
        this.putV(43, plus(rotate(this.v(72), this.by[hips]), p));
        this.writeBody(p);
    }

    private V ankle(double p, Q foot, V toe) {
        var z = p >= 0 ? -this.A[76] : this.A[77];
        var v = rotate(new V(0, this.A[75], z), rx(p));
        return plus(rotate(new V(v.x, v.y, v.z - z), foot), toe);
    }

    private void humanLegs(Q hips, V middle, double amp, double run, double flight, double down, double flail) {
        var A = this.A;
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
        var on = A[14];
        var center = new V(middle.x, middle.y - A[42] * on, middle.z);
        var lift = 0.0;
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
            var thighId = (int)(A[j + 20]);
            var shinId = (int)(A[j + 21]);
            var footId = (int)(A[j + 22]);
            var u = basis(side, thigh);
            var w = basis(side, shin);
            var foot = product(this.paw[i], rx(this.pitch[i]));
            if (on < 1 || A[BONES + BONE * thighId + 23] != 0) {
                // Relative rotations, as in Body._legs. The air pose is blended
                // first. The caller's leg pose is relative to that result.
                var k = i == 0 ? 1.0 : -1.0;
                var lead = k * A[38] > 0;
                var forward = (mix(lead ? .95 : .15, lead ? .45 : .2, down) + flail * k * .25) * flight;
                var knee = (mix(lead ? 1.15 : .8, .4, down) - flail * k * .2) * flight;
                var a = product(rx(-forward), rz(k * (.07 * flight)));
                this.by[thighId] = product(hips, this.legPose(thighId, product(inverse(hips), u), a));
                this.by[shinId] = product(this.by[thighId], this.legPose(shinId, product(inverse(u), w), rx(knee)));
                if (footId >= 0) this.by[footId] = product(this.by[shinId], this.legPose(footId, product(inverse(w), foot), rx(-(mix(-.45, .05, down) * flight))));
            } else {
                this.by[thighId] = u; this.by[shinId] = w;
                if (footId >= 0) this.by[footId] = foot;
            }
            if (A[j + 23] >= 0) this.by[(int)(A[j + 23])] = product(this.by[footId], rx(-Math.Max(0, this.pitch[i]) * on));
            if (A[12] != 0 && on < .995) {
                var ankle = plus(plus(hip, rotate(new V(0, -upper, 0), this.by[thighId])), rotate(new V(0, -lower, 0), this.by[shinId]));
                var orientation = this.by[footId >= 0 ? footId : shinId];
                var height = A[59 + i] - ankle.y;
                lift = Math.Max(lift, height - rotate(new V(0, -A[75], -A[77]), orientation).y);
                lift = Math.Max(lift, height - rotate(new V(0, -A[75], A[76]), orientation).y);
            }
        }
        this.writeBody(new V(center.x, center.y + lift, center.z));
    }

    private Q legPose(int i, Q ground, Q air) {
        var A = this.A;
        var j = BONES + i * BONE;
        double role = A[j + 1], side = A[j + 16], keep = A[j + 19], x = A[j + 20], y = A[j + 21], z = A[j + 22];
        var q = blend(ground, air, 1 - A[14]);
        if (keep < 1) q = blend(q, new Q(0, 0, 0, 1), 1 - keep);
        if (role == 10) return product(product(rx(-x), product(rz(side * y), q)), ry(side * z));
        if (role == 11) return product(q, rx(x));
        return product(q, product(ry(side * y), rx(-x)));
    }

    private void writeBody(V center) {
        var A = this.A;
        var frame = this.q(64);
        // Back to bone space. Only the pelvis moves relative to its parent.
        for (var i = 0; i < this.count; i++) {
            var j = BONES + BONE * i;
            var parent = (int)(A[j]);
            var q = parent >= 0 ? this.Rot[parent] : new Q(0, 0, 0, 1);
            var local = this.q(j + 5);
            if (A[j + 1] != 0) {
                local = normal(product(inverse(q), product(product(frame, this.by[i]), this.q(j + 12))));
                // Owned local inputs are no longer needed. Return the reference
                // frame orientation as well (e.g. parts.head[0].part.by).
                this.putQ(j + 5, this.by[i]);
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
        var walk = A[58] == 0;
        var grounded = A[12] != 0;
        double fly = walk ? 1 - A[14] : 0, sit = A[51], lie = A[52];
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
            if (!walk) {
                this.paw[i] = this.q(80 + 4 * i);
                this.pitch[i] = A[j + 11] = 0;
                mean += A[j + 10] / 4;
                continue;
            }
            A[j + 10] = (A[j + 10] - y) / size;
            mean += A[j + 10] / 4;
            double deltaYaw = A[j + 6] - yaw, s = A[j + 8], u = A[j + 9];
            this.paw[i] = product(between(new V(0, 1, 0), this.v(j + 3)), ry(clamp(Math.Atan2(Math.Sin(deltaYaw), Math.Cos(deltaYaw)), -.7, .7)));
            this.putQ(80 + 4 * i, this.paw[i]);
            if (A[j + 7] != 0) {
                bare++;
                var hang = mix(.75, 1.15, ran) * amp;
                this.pitch[i] = s < .4 ? mix(A[j + 13], hang, smooth(s / .4)) : mix(hang, -.12 * amp, smooth((s - .4) / .5));
                A[j + 11] = Math.Sin(Math.PI * Math.Pow(s, .8)) * mix(.5, 1, ran) * amp;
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
        if (fly > .5) { mean = 0; sx = sz = 0; }
        if (!first && dt > 0 && grounded) A[32] += clamp((A[33] - y) / size, -.3 * R, .3 * R);
        A[33] = y;
        double high = this.ease(32, mean, .09), pitch = this.ease(34, fly > .5 ? clamp(-Math.Atan(A[49] / Math.Max(speed, .8 * A[55])) * .6, -.6, .6) : -Math.Atan(clamp(sz / zz, -.9, .9)), fly > .5 ? .12 : .11);
        var roll = this.ease(35, Math.Atan(clamp(sx / xx, -.5, .5)) * .7 + clamp(-Math.Atan(speed * spin / 9.81), -.4, .4) * .45, .13);
        var gather = this.ease(36, walk ? clamp((this.ahead(2) + this.ahead(3) - this.ahead(0) - this.ahead(1)) / 2, -1, 1) * (1 - .6 * (sit + lie)) * (1 - fly) : 0, .03);
        double load = this.ease(37, clamp(pull, -1, 1) * fast, .07), hop = this.ease(38, walk ? (bare == 4 ? 1 : bare == 3 ? .1 : -.35) * ran : 0, .055), turn = this.ease(39, clamp(spin * .22, -.55, .55), .14);
        double life = (1 - go) * A[18] * (1 - lie), sway = (Math.Sin(t * .47) * .6 + Math.Sin(t * .21 + 1) * .4) * life;
        double crouch = R * (.02 * go + .05 * ran + A[50] * .5), lift = high + hop * (walk ? .026 : .055) * R * A[19];
        if (walk) {
            front = plus(front, scale(new V(A[114], A[116], A[113]), R));
            back = plus(back, scale(new V(A[115], A[117], A[113]), R));
        }
        front = new V(front.x + sway * .035 * R, front.y + (lift - (crouch + lie * (walk && A[25] == 0 ? .68 : .74) * R + A[53])), front.z);
        back = new V(back.x - sway * .02 * R, back.y + (lift - (crouch + A[24] * .76 * R + sit * .7 * R + (walk ? .36 * A[53] : 0))), back.z);
        var middle = mid(front, back);
        var tilt = product(rz(roll), rx(pitch + load * (walk ? .028 : .075) * A[19]));
        front = plus(rotate(sub(front, middle), tilt), middle);
        back = plus(rotate(sub(back, middle), tilt), middle);

        if (sit > .001) {
            double d = front.y - back.y, flat = Math.Sqrt(Math.Max(walk ? .04 * R * R : .04, A[75] * A[75] - d * d));
            back = new V(back.x, back.y, mix(back.z, front.z - flat, sit));
        }

        // Height over the front and back pairs. Lower the trunk where a leg cannot reach.
        var half = Math.Min(.8 * R, speed * duty / (A[16] != 0 ? A[16] : 1) / 2 / size);
        if (!walk || !grounded) A[42] = A[43] = 0;
        else for (var k = 0; k < 2; k++) {
            var f = FEET + 2 * k * FOOT;
            var span = Math.Max(R, .985 * Math.Min(A[f + 18], A[f + FOOT + 18]));
            var hold = this.ease(40 + k, go * .8 * clamp(R - Math.Sqrt(Math.Max(.2 * R * R, span * span - half * half)), 0, .25 * R), .15);
            var at = k == 0 ? front : back;
            var root = new V(at.x, at.y - hold, at.z);
            var most = 0.0;
            for (var i = k * 2; i < k * 2 + 2; i++) {
                var j = FEET + FOOT * i;
                var sure = A[j + 7] != 0 ? contact(A[j + 8], fast) : 1;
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
        this.spine(front, back, zero, tilt, gather * (walk ? A[26] : mix(.14, .52, fast)), turn, sway);
        this.faceAndTail(life);
        for (var i = 0; i < 4; i++) this.animalLeg(i, tilt, middle, fly);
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
        var hind = new V(-arch * .62, -turn * .5 + A[121], sway * .03 + A[119]);
        var fore = new V(arch * .5, turn * .5 + A[120], -sway * .02 + A[118]);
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

    // Search in neck order. Each probe rebuilds the neck from the same
    // solved chest; the final pose is written by faceAndTail.
    private double mouth(double yaw, double all, double lean, double angle, double right) {
        var A = this.A;
        var count = (int)(A[73]);
        var dip = A[54];
        var bone = 0;
        for (var k = 0; k < count; k++) {
            bone = (int)(A[BONES + k * BONE + 19]);
            this.setBone(bone);
            var last = k == count - 1;
            var x = last ? all * .35 * (1 - dip) + (1.12 - .75 * angle - lean) * .9 : neckAngle(all * .65 * (1 - dip) + angle, k, count, A[58] == 0 ? dip : 0);
            var lead = (A[27] - A[28]) * .66 * (1 - A[46]) * (1 - dip);
            var joint = product(ry(yaw * (last ? .3 : .7 / (count - 1)) + (last ? lead : -lead / (count - 1))), rx(x));
            this.Rot[bone] = product(k == 0 && right != 0 ? product(rz(-right), joint) : joint, this.Rot[bone]);
        }
        return rotate(this.v(107), product(this.Rot[bone], inverse(this.Q0[bone]))).y + this.P[bone].y;
    }
    private double graze(double yaw, double all, double lean, double right) {
        var A = this.A;
        double R = A[68], dip = A[54];
        if (A[60] == 0) { A[59] = A[69] + (A[FEET + 10] + A[FEET + FOOT + 10]) / 2; A[60] = 1; }
        double bite = R * .02 * Math.Abs(Math.Sin(A[4] * 5.2)) * A[56], to = A[59] + R * .02 + bite;
        var first = (int)(A[BONES + 19]);
        var last = (int)(A[BONES + ((int)(A[73]) - 1) * BONE + 19]);
        var delta = sub(this.P0[last], this.P0[first]);
        var most = clamp(Math.Atan2(delta.y, delta.z) + (A[58] == 0 ? 1.38 : 1.15) - lean, .2, A[58] == 0 ? 2.7 : 2.4);
        double lo = 0.0, hi = 0.0, low = this.mouth(yaw, all, lean, 0, right);
        while (low > to && hi < most - 1e-6) {
            lo = hi; hi = Math.Min(most, hi + most / 6);
            low = this.mouth(yaw, all, lean, hi, right);
        }
        if (low < to) {
            for (var i = 0; i < 10; i++) {
                var m = (lo + hi) / 2;
                if (this.mouth(yaw, all, lean, m, right) > to) lo = m; else hi = m;
            }
        } else lo = hi;
        double a = (lo + hi) / 2, miss = low > to ? low - to : -(1 - a / most) * .4 * R;
        A[53] += (clamp(A[53] + miss * dip, 0, .55 * R) * (A[56] != 0 ? 1 : dip) - A[53]) * near(A[0], .3);
        return a;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void faceAndTail(double life) {
        var A = this.A;
        double dt = A[0], t = A[4], go = A[5], phase = A[6], spin = A[9], trot = A[21], fast = A[22], wag = A[23];
        var chest = (int)(A[72]);
        var q = product(this.Rot[chest], inverse(this.Q0[chest]));
        var lean = Math.Atan2(2 * (q.w * q.x + q.y * q.z), 1 - 2 * (q.x * q.x + q.y * q.y));
        var idle = Math.Sin(t * .53) * Math.Sin(t * .19 + 2);
        var glance = life * (1 - A[46]) * .38 * smooth((Math.Abs(idle) - .35) * 3) * Math.Sign(idle);
        var walk = A[58] == 0;
        var stable = A[122] * (1 - A[54]);
        var counter = stable * .9 * Math.Atan2(2 * (q.x * q.z + q.w * q.y), 1 - 2 * (q.x * q.x + q.y * q.y));
        var right = stable * .84 * Math.Atan2(2 * (q.x * q.y + q.w * q.z), 1 - 2 * (q.x * q.x + q.z * q.z));
        double dip = A[54], yaw = mix(glance + (walk ? A[27] : clamp(spin * .2, -.4, .4)), A[47], A[46]) * (1 - .9 * dip * A[57]) - counter;
        var nod = A[29];
        var all = -lean * (walk ? .95 : .85) + nod + fast * (walk ? .13 - .035 * A[36] : .16 - .12 * A[36]) + mix(0, A[48], A[46]) * .9 * (1 - A[54]) - .02 * Math.Sin(t * 1.5) * life;
        double neck = A[73], tail = A[74];
        double neckBend = all * .65, headBend = all * .35 + (neck < 2 ? dip * .9 : 0);
        if (dip >= .002 && neck >= 2) {
            var a = this.graze(yaw, all, lean, right);
            neckBend = all * .65 * (1 - dip) + a * dip;
            headBend = all * .35 * (1 - dip) + (1.12 - .75 * a - lean) * .9 * dip;
        }
        if (dip < .002) A[53] *= 1 - near(dt, .2);
        if (tail > 0) A[44] += dt * mix(9, 17, wag);
        double flick = life * .22 * Math.Sin(t * 2.6) * smooth(Math.Sin(t * .41) * 2 - .4), step = go * (1 - fast) * .09 * Math.Sin(2 * Math.PI * phase);
        var aside = clamp(spin * .3, -.8, .8) + flick + step + A[30] + wag * .55 * Math.Sin(A[44]);
        var up = fast * (.42 + .25 * A[36]) + trot * (1 - fast) * .2 + wag * .25 - (walk ? 0 : A[52] * .1);
        var first = true;
        var neckIndex = 0;
        for (var i = 0; i < this.count; i++) {
            var j = BONES + BONE * i;
            var role = A[j + 1];
            if (role < 4 || role > 6) continue;
            this.setBone(i);
            if (role == 6) {
                aside = this.ease(j + 12, aside, first ? .035 : .06);
                up = this.ease(j + 13, up, first ? .035 : .06);
                this.Rot[i] = product(product(ry(-aside * 1.5 / Math.Sqrt(tail) / (tail > 2 ? 1.3 : 1)), rx(up * 1.6 / tail + (first ? A[31] : 0))), this.Rot[i]);
                first = false;
            } else {
                var share = neck == 1 ? 1 : role == 5 ? .3 : .7 / (neck - 1);
                var x = role == 5 ? headBend : neckAngle(neckBend, neckIndex, neck, walk ? dip : 0);
                var lead = neck > 1 ? (A[27] - A[28]) * .66 * (1 - A[46]) * (1 - dip) : 0;
                var joint = product(ry(yaw * share + (role == 5 ? lead : -lead / (neck - 1))), rx(x));
                this.Rot[i] = product(neckIndex == 0 && right != 0 ? product(rz(-right), joint) : joint, this.Rot[i]);
                neckIndex++;
                if (role == 5) {
                    // Looking and eating use the mouth in head space.
                    this.putV(110, this.P[i]); this.putQ(96, this.Rot[i]);
                    this.putQ(100, this.Q0[i]); this.putV(104, this.P0[i]);
                }
            }
        }
    }

    // Fold the chain around the tilted axis, then aim the whole leg at its goal.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void animalLeg(int i, Q tilt, V middle, double fly) {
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
        double h = this.P0[end].y - A[69], toe = A[58] == 0 ? .8 * h : 0;
        var pitch = this.pitch[i];
        var v = rotate(new V(0, h, -toe), rx(pitch));
        var goal = plus(rotate(new V(v.x, v.y, v.z + toe), this.paw[i]), this.goal[i]);
        if (fly > .001) {
            double k = (clamp(A[49] / A[55], -1, 1) + 1) / 2, R = A[68];
            double a = i < 2 ? mix(.42, .3, k) : mix(.1, -.62, k), y = i < 2 ? mix(.02, .42, k) : mix(.34, .1, k);
            var home = new V(A[f + 15], A[f + 16] + y * R, A[f + 17] + a * R);
            var to = plus(rotate(sub(home, this.v(76)), tilt), middle);
            goal = plus(goal, scale(sub(to, goal), fly));
            A[f + 12] = pitch = mix(pitch, i < 2 ? mix(.1, 1.1, k) : mix(.4, .9, k), fly);
        }
        var ax = rotate(new V(1, 0, 0), tilt);
        var hip = this.point[0];
        this.angle[0] = 0;
        var wrist = i < 2 && A[25] != 0 && A[58] == 0 ? smooth((A[52] - .18) / .82) : 0;
        if (n > 1) this.fold(start, n, lengthOf(sub(hip, goal)), ax, A[f + 11], wrist);
        var p = hip;
        for (var j = 0; j < n; j++) {
            this.turn[j] = axis(ax, this.angle[j]);
            p = plus(p, rotate(sub(this.point[j + 1], this.point[j]), this.turn[j]));
        }
        var direction = unitV(sub(goal, hip));
        var swing = between(unitV(sub(p, hip)), direction);
        if (A[58] == 0 && i >= 2 && A[24] > 0) swing = product(axis(direction, (i == 2 ? -.8 : .8) * A[24]), swing);
        for (var j = 0; j < n; j++) {
            var bone = this.joint(start + j);
            var q = product(swing, this.turn[j]);
            this.Rot[bone] = product(q, this.Rot[bone]);
        }
        this.Rot[end] = product(this.paw[i], pitch != 0 ? product(rx(pitch), this.Q0[end]) : this.Q0[end]);
        if (fly > .001) this.Rot[end] = blend(this.Rot[end], product(product(tilt, rx(pitch)), this.Q0[end]), fly);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void fold(int start, int n, double want, V ax, double extra, double tuck) {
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
        if (this.far(start, n, lo, side, extra, x0, y0, tuck) <= want || this.far(start, n, hi, side, extra, x0, y0, tuck) >= want) return;
        for (var i = 0; i < 18; i++) {
            var k = (lo + hi) / 2;
            if (this.far(start, n, k, side, extra, x0, y0, tuck) > want) lo = k; else hi = k;
        }
        this.far(start, n, (lo + hi) / 2, side, extra, x0, y0, tuck);
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private double far(int start, int n, double k, double side, double extra, double x0, double y0, double tuck) {
        double x = x0, y = y0, t = 0.0;
        for (var i = 1; i < n; i++) {
            double sign = this.A[BONES + (start + i) * BONE + 23], bend = this.bend[i];
            var w = k < 0 ? k * bend : k * sign * (.3 + Math.Min(1, Math.Abs(bend)));
            var to = bend + w + (i == n - 1 ? extra : 0) * sign;
            if (tuck != 0) to = kneel(to, sign, k, n - i, tuck);
            else if (to * sign > 2.65) to = 2.65 * sign;
            this.angle[i] = t += to - bend;
            var a = this.along[i] + t;
            x += Math.Cos(a) * this.flat[i]; y += Math.Sin(a) * this.flat[i];
        }
        return Math.Sqrt(x * x + y * y + side * side);
    }
}
