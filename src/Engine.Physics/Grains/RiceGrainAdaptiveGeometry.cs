using System.Runtime.CompilerServices;

namespace Engine.Physics.Grains;

/// <summary>Derived accepted v9 geometry work. GapEvaluations includes attempted
/// pair gap evaluations; reuse changes no discovery, warm or solver work count.
/// NormalRowBytes is the managed normal row size, including its gap epoch.
/// Bowl work counts position-owned discovery samples and lazily eligible normals.</summary>
public readonly record struct RiceAdaptiveGeometryWork(long GapEvaluations, long GapReuses, int NormalRowBytes,
    long BowlEvaluations = 0, long BowlReuses = 0, long BowlNormalEvaluations = 0, long BowlNormalReuses = 0);

public sealed partial class RiceGrainWorld
{
    private int adaptiveGeometryPositionEpoch;
    private long adaptiveGeometryGapEvaluations, adaptiveGeometryGapReuses;
    private GrainVector[] adaptiveGeometryBowlNormals = [];
    private bool[] adaptiveGeometryBowlNormalValid = [];
    private long adaptiveGeometryBowlEvaluations, adaptiveGeometryBowlReuses;
    private long adaptiveGeometryBowlNormalEvaluations, adaptiveGeometryBowlNormalReuses;

    public RiceAdaptiveGeometryWork LastAdaptiveGeometryWork { get; private set; }

    private void InitializeAdaptiveGeometry()
    {
        if (SolverMode != RiceSolverMode.SphereAdaptive) return;
        adaptiveGeometryBowlNormals = new GrainVector[Count];
        adaptiveGeometryBowlNormalValid = new bool[Count];
    }

    // Every whole trial reseeds contact slots. Advancing instead of zeroing
    // keeps the ordinary invalidation O(1), including accepted warm reloads.
    private void BeginAdaptiveGeometry(bool resetWork = true)
    {
        AdvanceAdaptiveGeometryPosition();
        if (resetWork)
        {
            adaptiveGeometryGapEvaluations = adaptiveGeometryGapReuses = 0;
            adaptiveGeometryBowlEvaluations = adaptiveGeometryBowlReuses = 0;
            adaptiveGeometryBowlNormalEvaluations = adaptiveGeometryBowlNormalReuses = 0;
        }
    }

    // Called after COM integration and before Relax. A failed width trial only
    // restores velocities/warm rows, so it keeps this position epoch unchanged.
    private void AdvanceAdaptiveGeometryPosition()
    {
        if (adaptiveGeometryPositionEpoch == int.MaxValue)
        {
            for (int index = 0; index < sphereNormalRows.Length; index++) sphereNormalRows[index].GapEpoch = 0;
            adaptiveGeometryPositionEpoch = 1;
        }
        else adaptiveGeometryPositionEpoch++;
    }

    private void PublishAdaptiveGeometryWork()
        => LastAdaptiveGeometryWork = new(adaptiveGeometryGapEvaluations, adaptiveGeometryGapReuses,
            Unsafe.SizeOf<GrainSphereNormalRow>(), adaptiveGeometryBowlEvaluations, adaptiveGeometryBowlReuses,
            adaptiveGeometryBowlNormalEvaluations, adaptiveGeometryBowlNormalReuses);

    // Only the physical pose owns inverse rotation and radial distance. The
    // width-dependent wall velocity and future admission still run every time.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool AdaptiveBowlPhysicalPoseMatches(GrainBowlPose pose)
        => sphereBowlSamplesValid && sphereBowlSamplePose.Position == pose.Position
            && sphereBowlSamplePose.CosRaw == pose.CosRaw && sphereBowlSamplePose.SinRaw == pose.SinRaw;

    private GrainVector AdaptiveBowlNormal(int body, GrainVector point, GrainBowlPose pose,
        GrainVector radial, bool reusedGeometry)
    {
        if (adaptiveGeometryBowlNormalValid[body])
        {
            adaptiveGeometryBowlNormalReuses++;
            return adaptiveGeometryBowlNormals[body];
        }
        adaptiveGeometryBowlNormalEvaluations++;
        // A sample may have been ineligible at its first width. Reconstruct
        // radial only at the original eligible branch; its same-input inverse
        // rotation already succeeded when that sample was cached.
        if (reusedGeometry) radial = pose.InverseRotate(point - pose.Position) - new GrainVector(0, BowlRadius, 0);
        var normal = Normalize(pose.Rotate(radial));
        adaptiveGeometryBowlNormals[body] = normal;
        adaptiveGeometryBowlNormalValid[body] = true;
        return normal;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long AdaptiveSpherePairGap(int index, GrainBowlPose pose, ref GrainPersistentContact contact,
        ref GrainSphereNormalRow row, GrainVector armA, GrainVector armB, bool allowDiscoverySample)
    {
        // A pair has no wall velocity. The prepared plane's arms depend only
        // on its exact Direction and pair kind; that existing row reset clears
        // GapEpoch as well. A/B changes explicitly clear it before assignment.
        row.WallVelocity = default;
        bool sameInputs = contact.B >= 0 && row.A == contact.A && row.B == contact.B && row.Direction == contact.Normal;
        if (adaptiveGeometryPositionEpoch != 0 && row.GapEpoch == adaptiveGeometryPositionEpoch && sameInputs)
        {
            adaptiveGeometryGapReuses++;
            return persistentGaps[index];
        }
        adaptiveGeometryGapEvaluations++;
        // Preserve the old checked left-associated endpoint/arm arithmetic and
        // Dot rounding. Cache only after every original operation succeeds.
        long gap = PersistentSphereGap(ref contact, pose, armA, armB, allowDiscoverySample, out row.WallVelocity);
        persistentGaps[index] = gap;
        row.GapEpoch = sameInputs ? adaptiveGeometryPositionEpoch : 0;
        return gap;
    }
}
