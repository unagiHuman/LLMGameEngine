using System.Numerics;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private static int NextSegmentWidth(int clock)
    {
        int remaining = (int)S / 4 - clock % ((int)S / 4);
        return 1 << BitOperations.Log2((uint)remaining);
    }

    private int SuggestedSegmentWidth(int clock, long start)
    {
        int width = NextSegmentWidth(clock);
        var pose = PoseAt(Tick * S + clock, start);
        while (width > S / 32 && !SegmentMotionFits(F(width / 64), pose, Tick * S + clock, start)) width /= 2;
        return width;
    }

    // The same endpoint displacement limit is checked after support impulses,
    // before committing any position/axis integration. Failed attempts replay
    // only this microstep with a smaller dyadic interval.
    private bool SegmentMotionFits(GrainScalar dt, GrainBowlPose pose, long clock, long start, bool relativeBowl = false)
    {
        long bowlSpeed = LengthCeiling(pose.LinearVelocity), angleRate = 0;
        var startPose = PoseAt(clock, start);
        long translation = LengthCeiling(PoseAt(clock + dt.Raw * 64, start).Position - startPose.Position);
        if (start >= 0 && clock >= start * S && clock < (start + 32) * S)
        {
            int segment = (int)((clock - start * S) / (4 * S));
            angleRate = 32 * Math.Abs(TossTilt[segment + 1] - TossTilt[segment]);
        }
        for (int i = 0; i < Count; i++)
        {
            var omega = CollisionShape == RiceCollisionShape.Sphere ? default : Response(candidateMomentum[i], candidateAxis[i]);
            long linear = LengthCeiling(candidateVelocity[i]);
            // Bound the wall velocity at this grain's contact neighborhood.
            // Both pivot translation and grain drift are linear over this
            // keyframe segment; the rotation derivative is bounded above.
            // The sphere-center offset cancels along its radial normal.
            long lever = checked(LengthCeiling(candidatePosition[i] - startPose.Position)
                + Half + Radius + 8 + MultiplyCeiling(linear, dt.Raw) + translation);
            long wall = checked(bowlSpeed + MultiplyCeiling(angleRate, lever));
            long movement = checked(linear + wall);
            if (relativeBowl)
            {
                // The keyframe has a constant, exactly represented COM derivative.
                // Keep the absolute bound for grains/floor and use relative translation
                // for the bowl, with the same conservative rotational lever.
                long relative = LengthCeiling(candidateVelocity[i] - startPose.LinearVelocity);
                movement = Math.Max(linear, checked(relative + MultiplyCeiling(angleRate, lever)));
            }
            long speed = CollisionShape == RiceCollisionShape.Sphere ? movement : checked(movement + LengthCeiling(GrainVector.Cross(omega, candidateAxis[i]) * F(Half)));
            // PoseAt interpolates u to half an LSB, rounds u*u, then each
            // rational rotation coefficient. Reserve 8 raw units per cm for
            // the difference of two rounded transforms at the contact point.
            long poseRounding = angleRate == 0 ? 0 : 8 * ((lever + S - 1) / S);
            if (relativeBowl && translation != 0) poseRounding += 4;
            if (MultiplyCeiling(speed, dt.Raw) + poseRounding > Radius / 2 - 4) return false;
        }
        return true;
    }

    private static long LengthCeiling(GrainVector v)
    {
        ulong square = Squared(v); long root = GrainVector.Root(square);
        return (ulong)(root * root) < square ? root + 1 : root;
    }

    private static long MultiplyCeiling(long a, long b) => checked(a * b + S - 1) / S;
}
