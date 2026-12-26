using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

// Spec §19.6: the angular rows of a cone-twist joint. a, b: the world axes of A and B. Swing: the angle between them, about
// u = a × b. Twist: the turn about the axis once B is leaned back onto A by the smallest rotation; its rate is
// (ωB − ωA)·(a + b)/(1 + a·b). A row pushes back only (its impulse has one sign); below the limit it lets the bodies come up to
// the limit within the substep. A limit of 0 is kept both ways instead (swing: the two rows of a hinge).
public sealed partial class SoftWorld
{
    private const float ConeLocked = 1e-3f;   // rad: a limit below this is a kept angle

    // The violation of a limit: about angle − limit (its sine, held at ±1 beyond a right angle; exact near the limit).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Beyond(float sin, float cos, float limitSin, float limitCos)
    {
        float s = sin * limitCos - cos * limitSin, c = cos * limitCos + sin * limitSin;
        return c >= 0f ? s : s >= 0f ? 1f : -1f;
    }

    // False: the axes are parallel or opposite (no swing direction).
    private static bool SwingRow(SoftJointInstance ji, in SoftSolverPose PA, in SoftSolverPose PB, out SoftVector3 u, out float over)
    {
        SoftVector3 a = Rotate(PA, ji.AxisA), b = Rotate(PB, ji.AxisB), x = SoftVector3.Cross(a, b);
        float sin = x.Length(), cos = SoftVector3.Dot(a, b);
        over = Beyond(sin, cos, ji.SwingSin, ji.SwingCos);
        if (sin < 1e-5f)
        {
            // Opposite axes: any direction leads back.
            u = cos < 0f ? Rotate(PA, ji.P) : default;
            return cos < 0f;
        }
        u = x * (1f / sin);
        return true;
    }

    // J: the twist rate is (ωB − ωA)·J. twist: sine and cosine of the turn. False: the axes are nearly opposite.
    private static bool TwistRow(SoftJointInstance ji, in SoftSolverPose PA, in SoftSolverPose PB, out SoftVector3 j, out float sin, out float cos)
    {
        SoftVector3 a = Rotate(PA, ji.AxisA), b = Rotate(PB, ji.AxisB), t = Rotate(PB, ji.TwistB);
        float d = 1f + SoftVector3.Dot(a, b);
        j = default; sin = 0f; cos = 1f;
        if (d < 0.02f) return false;
        SoftVector3 s = a + b;
        t = t - s * (SoftVector3.Dot(a, t) / d);
        cos = SoftVector3.Dot(t, Rotate(PA, ji.P));
        sin = SoftVector3.Dot(t, Rotate(PA, ji.Q));
        j = s * (1f / d);
        return true;
    }

    private void WarmStartCone(SoftJointInstance ji, int o, ref SoftSolverBody A, ref SoftSolverBody B, in SoftSolverPose PA, in SoftSolverPose PB)
    {
        float[] acc = jointWork;
        SoftVector3 l = default;
        if (ji.J.SwingLimit < ConeLocked)
        {
            HingeAxes(ji, PA, PB, out _, out SoftVector3 u1, out SoftVector3 u2, out _, out _);
            l = u1 * acc[o + 3] + u2 * acc[o + 4];
        }
        else if (acc[o + 3] != 0f)
        {
            if (SwingRow(ji, PA, PB, out SoftVector3 u, out _)) l = u * acc[o + 3]; else acc[o + 3] = 0f;
        }
        if (acc[o + 5] != 0f)
        {
            if (TwistRow(ji, PA, PB, out SoftVector3 j, out _, out _)) l = l + j * acc[o + 5]; else acc[o + 5] = 0f;
        }
        AddAngular(ref A, ref B, l.X, l.Y, l.Z);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveCone(SoftJointInstance ji, int o, float h, bool useBias, float lim, ref SoftSolverBody A, ref SoftSolverBody B, in SoftSolverPose PA, in SoftSolverPose PB)
    {
        float[] acc = jointWork;
        float bias = useBias ? jointBias : 0f, ms = useBias ? jointMass : 1f, isc = useBias ? jointImpulseScale : 0f;
        if (ji.J.TwistLimit < SoftMath.Pi && TwistRow(ji, PA, PB, out SoftVector3 j, out float ts, out float tc))
        {
            if (ji.J.TwistLimit < ConeLocked) Row(acc, o + 5, j, tc >= 0f ? ts : ts >= 0f ? 1f : -1f, -lim, lim, false, ref A, ref B);
            else if (ts >= 0f) Row(acc, o + 5, j, Beyond(ts, tc, ji.TwistSin, ji.TwistCos), -lim, 0f, true, ref A, ref B);
            else Row(acc, o + 5, j, -Beyond(-ts, tc, ji.TwistSin, ji.TwistCos), 0f, lim, true, ref A, ref B);
        }
        if (ji.J.SwingLimit < ConeLocked)
        {
            HingeAxes(ji, PA, PB, out _, out SoftVector3 u1, out SoftVector3 u2, out float c1, out float c2);
            Row(acc, o + 3, u1, c1, -lim, lim, false, ref A, ref B);
            Row(acc, o + 4, u2, c2, -lim, lim, false, ref A, ref B);
        }
        else if (ji.J.SwingLimit < SoftMath.Pi && SwingRow(ji, PA, PB, out SoftVector3 u, out float over))
            Row(acc, o + 3, u, over, -lim, 0f, true, ref A, ref B);

        // One row: the rate (ωB − ωA)·n and the error c with its accumulated impulse within lo..hi. limit: c is the distance past
        // a limit in the direction the impulse opposes; before it the rate may close the distance in this substep.
        void Row(float[] sum, int slot, SoftVector3 n, float c, float lo, float hi, bool limit, ref SoftSolverBody a, ref SoftSolverBody b)
        {
            float k = AngularK(a, b, n, n);
            if (!(k > 0f)) return;
            float rate = (b.Wx - a.Wx) * n.X + (b.Wy - a.Wy) * n.Y + (b.Wz - a.Wz) * n.Z;
            bool before = limit && (hi == 0f ? c <= 0f : c >= 0f);
            float l = before ? -(rate + c / h) / k : -ms * (rate + bias * c) / k - isc * sum[slot];
            float total = SoftMath.Clamp(sum[slot] + l, lo, hi);
            l = total - sum[slot];
            sum[slot] = total;
            AddAngular(ref a, ref b, n.X * l, n.Y * l, n.Z * l);
        }
    }
}
