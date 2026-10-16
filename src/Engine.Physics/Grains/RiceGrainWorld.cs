using Engine.Core.Numerics.Prototypes;
using Engine.Core.Timing;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Diagnostics;

namespace Engine.Physics.Grains;

public enum RiceSolverMode { Legacy, CachedContacts, PersistentContacts, LocalContacts, SphereContacts, SphereCcd, SphereAdaptive }
public enum RiceCollisionShape { Capsule, Sphere }
public enum RiceBowlMotionProfile { Continuous, TickAligned50 }
public enum RiceAdaptiveSolverProfile { Compatible = 0, Refined = 1 }

public readonly record struct RiceGrainState(PhysicsVector3 Position, PhysicsVector3 Axis,
    PhysicsVector3 Velocity, PhysicsVector3 AngularVelocity);
public readonly record struct RiceBowlPose(PhysicsVector3 Position, PhysicsQuaternion Orientation,
    PhysicsVector3 LinearVelocity, PhysicsVector3 AngularVelocity);
public readonly record struct RiceGrainStatistics(int Substeps, int Contacts, int CandidatePairs,
    long MaximumPairPenetrationRaw, long MaximumBowlPenetrationRaw, int EscapedGrains, int AirborneGrains,
    int PositionIterations = 2, int RetryCount = 0)
{
    public int PairTests { get; init; }
    public int VelocitySolves { get; init; }
    public int GeometryChecks { get; init; }
    public int RefinementPasses { get; init; }
    public int SegmentRetries { get; init; }
    public int ManifoldRefreshes { get; init; }
    public int WarmStartedContacts { get; init; }
    public int ReusedManifolds { get; init; }
    public int PersistentContacts { get; init; }
    public int LocalGroups { get; init; }
    public int BodyIntegrations { get; init; }
    public int PredictionRestarts { get; init; }
    public int CandidateExpansions { get; init; }
    public int PairPreparationEntries { get; init; }
    public int SeparationProofReuses { get; init; }
    public int PreparationCacheResets { get; init; }
    public int BowlGeometryReuses { get; init; }
    public int JobPhases { get; init; }
    public int JobBatches { get; init; }
    public int PositionRepairs { get; init; }
    public RiceGrainStatistics(int substeps, int contacts, int candidatePairs, long maximumPairPenetrationRaw,
        long maximumBowlPenetrationRaw, int escapedGrains, int airborneGrains, int positionIterations, int retryCount,
        int pairTests, int velocitySolves, int geometryChecks, int refinementPasses, int segmentRetries)
        : this(substeps, contacts, candidatePairs, maximumPairPenetrationRaw, maximumBowlPenetrationRaw,
            escapedGrains, airborneGrains, positionIterations, retryCount)
    { PairTests = pairTests; VelocitySolves = velocitySolves; GeometryChecks = geometryChecks;
        RefinementPasses = refinementPasses; SegmentRetries = segmentRetries; }
}
public readonly record struct RiceGrainTimings(long Frequency, long Integration, long Preparation,
    long Velocity, long Position, long Geometry, long Total)
{
    // Disjoint parts of Preparation, not additional costs to add to Total.
    public long CandidateCoverage { get; init; }
    public long ContactDiscovery { get; init; }
    public long ContactRows { get; init; }
    // Finer, nested measurements. FinalRepair spans Preparation/Position/Geometry;
    // none of these fields should be added to Total or their parent phases.
    public long CoverageBuild { get; init; }
    public long CoverageUpdate { get; init; }
    public long CurrentDiscovery { get; init; }
    public long FutureDiscovery { get; init; }
    public long MotionGuard { get; init; }
    public long FinalRepair { get; init; }
    public long CoverageTreeBuild { get; init; }
    public long CoverageTreeRefit { get; init; }
    public long CoverageTreeQuery { get; init; }
    public long PredictionIntegration { get; init; }
    public long AdvanceIntegration { get; init; }
}

/// <summary>Explicit granular prototype. One unit is one centimetre; the fixed Tick rate is recorded by the world.
/// The prescribed open spherical bowl has infinite mass. No general rigid-world contract is changed.</summary>
public sealed partial class RiceGrainWorld
{
    public const string ContractId = "physics-rice-capsule-bowl-q16-v2-experimental";
    public const string CachedContactsContractId = "physics-rice-cached-contacts-q16-v3-experimental";
    public const string PersistentContactsContractId = "physics-rice-persistent-contacts-q16-v4-experimental";
    public const string LocalContactsContractId = "physics-rice-local-contacts-q16-v5-experimental";
    public const string SphereContactsContractId = "physics-rice-sphere-contacts-q16-v7-experimental";
    public const string SphereAdaptiveContractId = "physics-rice-sphere-adaptive-q16-v9-experimental";
    public const string SphereCcdContractId = "physics-rice-sphere-ccd-q16-v8-experimental";
    public const string Fixed50ContractId = "physics-rice-sphere-adaptive-q16-fixed50-v10-experimental";
    public const string TickAligned50ContractId = "physics-rice-sphere-adaptive-q16-aligned50-v11-experimental";
    public const string Refined50ContractId = "physics-rice-sphere-adaptive-q16-refined50-v12-experimental";
    /// <summary>Immutable logical update rate. New adaptive sphere worlds default to engine 50 Hz; explicit legacy modes retain 64 Hz.</summary>
    public int FixedTicksPerSecond { get; }
    /// <summary>Nominal fixed interval for host scheduling; simulation never consumes render-frame elapsed time.</summary>
    public double FixedDeltaSeconds => 1.0 / FixedTicksPerSecond;
    /// <summary>Immutable authoring profile for the prescribed bowl motion.</summary>
    public RiceBowlMotionProfile BowlMotionProfile { get; }
    /// <summary>Immutable numerical contract. Existing constructors retain the compatible solver.</summary>
    public RiceAdaptiveSolverProfile AdaptiveSolverProfile { get; }
    public RiceSolverMode SolverMode { get; }
    public RiceCollisionShape CollisionShape { get; }
    public string SimulationContract => AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined ? Refined50ContractId : FixedTicksPerSecond == 50
        ? BowlMotionProfile == RiceBowlMotionProfile.TickAligned50 ? TickAligned50ContractId : Fixed50ContractId
        : CollisionShape == RiceCollisionShape.Sphere ? SolverMode switch
    {
        RiceSolverMode.PersistentContacts => "physics-rice-sphere-persistent-q16-v6-experimental",
        RiceSolverMode.LocalContacts => "physics-rice-sphere-local-q16-v6-experimental",
        RiceSolverMode.SphereContacts => SphereContactsContractId,
        RiceSolverMode.SphereCcd => SphereCcdContractId,
        RiceSolverMode.SphereAdaptive => SphereAdaptiveContractId,
        _ => throw new RigidBodyException("RICE_SHAPE_SOLVER")
    } : SolverMode switch
    {
        RiceSolverMode.Legacy => ContractId,
        RiceSolverMode.CachedContacts => CachedContactsContractId,
        RiceSolverMode.PersistentContacts => PersistentContactsContractId,
        RiceSolverMode.LocalContacts => LocalContactsContractId,
        _ => throw new RigidBodyException("RICE_SOLVER")
    };
    private const long S = GrainScalar.Scale, CapsuleRadius = S / 10, CapsuleHalf = 3 * S / 20;
    // Nearest integer cube to 2*R^3 = 2*r^3 + 3*r^2*h: equal volume to the quantized capsule.
    private const long SphereRadius = 9707;
    private readonly long Radius, Half;
    private const long BowlRadius = 10 * S, BowlDepth = 3 * S, Cell = 3 * S / 5;
    private const long MaximumDepth = CapsuleRadius / 4;
    public const long MaximumPenetrationRaw = (Fix64.Scale / 10) / 4;
    private readonly GrainScalar inverseAxial, inverseTransverse;
    private readonly GrainVector[] position, axis, velocity, momentum;
    private readonly GrainVector[] candidatePosition, candidateAxis, candidateVelocity, candidateMomentum, previousPosition, previousAxis;
    private readonly GrainGrid grid;
    private readonly (int A, int B)[] pairs = new (int, int)[65536];
    private static readonly long[] TossX = [0, -S / 2, -S, S / 2, S, S / 2, 0, 0, 0];
    private static readonly long[] TossY = [0, S / 2, 2 * S, 3 * S / 2, S, S / 2, 0, 0, 0];
    private static readonly long[] TossTilt = [0, -S / 20, -S / 10, -S / 20, S / 20, S / 20, 0, 0, 0];
    private int pairCount, contactCount;
    private int pairRevision, pairKernelRevision = -1;
    private int velocitySolveCount;
    private readonly GrainVector[] pairOrigin;
    private readonly GrainContactPlane[] contactPlanes;
    private const int PairVelocityCapacity = 2 * 65536;
    private readonly GrainNormalVelocityRow[] normalVelocity;
    private readonly GrainVelocityAxis[] tangentVelocity0, tangentVelocity1;
    private readonly bool[] frictionPrepared;
    private readonly GrainContactPlane[] bowlPlanes;
    private int bowlPlaneCount;
    private readonly GrainVector[] halfAxes;
    private readonly GrainVector[] solverOmega;
    private readonly GrainVector[] preparedAxes;
    private readonly GrainVector[] preparedPositions;
    private readonly GrainPairKernel[] pairKernels = new GrainPairKernel[65536];
    private readonly long[] axisNorm20, axisNormRaw;
    private bool[] positionDirty, nextPositionDirty;
    private int planeCount;
    private long tossStart = -1;
    private bool stepping;
    private readonly GrainVector[] segmentVelocity, segmentMomentum;
    public int Count => position.Length;
    public long Tick { get; private set; }
    public long RadiusRaw => Radius << 16;
    public long HalfSegmentRaw => Half << 16;
    public long BowlRadiusRaw => BowlRadius << 16;
    public long BowlDepthRaw => BowlDepth << 16;
    private GrainBowlPose acceptedBowl = new(default, S, 0, default, default);
    public RiceBowlPose Bowl => acceptedBowl.Export();
    public RiceGrainStatistics LastStatistics { get; private set; }
    public bool CollectTimings { get; set; }
    public RiceGrainTimings LastTimings { get; private set; }
    private long profilingIntegration, profilingPreparation, profilingVelocity, profilingPosition, profilingGeometry;
    private long ProfileStamp() => CollectTimings ? Stopwatch.GetTimestamp() : 0;
    private long ProfileElapsed(long stamp) => CollectTimings ? Stopwatch.GetTimestamp() - stamp : 0;
    public RiceGrainState[] Grains
    {
        get
        {
            var result = new RiceGrainState[Count];
            for (int i = 0; i < Count; i++) result[i] = new(position[i].Export(), axis[i].Export(), velocity[i].Export(), Response(momentum[i], axis[i]).Export());
            return result;
        }
    }

    public RiceGrainWorld(int count = 1000) : this(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere) { }

    public RiceGrainWorld(int count, RiceSolverMode solver) : this(count, solver,
        solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive
            ? RiceCollisionShape.Sphere : RiceCollisionShape.Capsule) { }

    public RiceGrainWorld(int count, RiceSolverMode solver, RiceCollisionShape shape) : this(count, solver, shape,
        solver == RiceSolverMode.SphereAdaptive && shape == RiceCollisionShape.Sphere ? FixedStepLoop.DefaultTickHz : 64) { }

    /// <summary>Creates an immutable fixed-rate world. 50 Hz is supported by SphereAdaptive/Sphere only.</summary>
    public RiceGrainWorld(int count, RiceSolverMode solver, RiceCollisionShape shape, int fixedTicksPerSecond)
        : this(count, solver, shape, fixedTicksPerSecond,
            fixedTicksPerSecond == 50 ? RiceBowlMotionProfile.TickAligned50 : RiceBowlMotionProfile.Continuous) { }

    /// <summary>Explicitly selects the preserved continuous profile or the 50 Hz Tick-aligned authoring.</summary>
    public RiceGrainWorld(int count, RiceSolverMode solver, RiceCollisionShape shape, int fixedTicksPerSecond,
        RiceBowlMotionProfile bowlMotionProfile)
        : this(count, solver, shape, fixedTicksPerSecond, bowlMotionProfile, RiceAdaptiveSolverProfile.Compatible) { }

    /// <summary>Explicitly selects a numerical contract. Refined requires Adaptive/Sphere/50 Hz/Tick-aligned motion.</summary>
    public RiceGrainWorld(int count, RiceSolverMode solver, RiceCollisionShape shape, int fixedTicksPerSecond,
        RiceBowlMotionProfile bowlMotionProfile, RiceAdaptiveSolverProfile adaptiveSolverProfile)
    {
        if (count is < 1 or > 1000) throw new RigidBodyException("RICE_COUNT");
        if (solver is not (RiceSolverMode.Legacy or RiceSolverMode.CachedContacts or RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts or RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive)) throw new RigidBodyException("RICE_SOLVER");
        if (shape is not (RiceCollisionShape.Capsule or RiceCollisionShape.Sphere)) throw new RigidBodyException("RICE_SHAPE");
        if (shape == RiceCollisionShape.Sphere && solver is not (RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts or RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive)
            || (solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive) && shape != RiceCollisionShape.Sphere) throw new RigidBodyException("RICE_SHAPE_SOLVER");
        if (fixedTicksPerSecond is not (50 or 64)) throw new RigidBodyException("RICE_FIXED_RATE");
        if (fixedTicksPerSecond == 50 && (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere))
            throw new RigidBodyException("RICE_FIXED_RATE_SOLVER");
        if (bowlMotionProfile is not (RiceBowlMotionProfile.Continuous or RiceBowlMotionProfile.TickAligned50))
            throw new RigidBodyException("RICE_BOWL_PROFILE");
        if (bowlMotionProfile == RiceBowlMotionProfile.TickAligned50 && fixedTicksPerSecond != 50)
            throw new RigidBodyException("RICE_BOWL_PROFILE_RATE");
        if (adaptiveSolverProfile is not (RiceAdaptiveSolverProfile.Compatible or RiceAdaptiveSolverProfile.Refined))
            throw new RigidBodyException("RICE_ADAPTIVE_PROFILE");
        if (adaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined
            && (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || fixedTicksPerSecond != 50
                || bowlMotionProfile != RiceBowlMotionProfile.TickAligned50))
            throw new RigidBodyException("RICE_ADAPTIVE_PROFILE_CONTRACT");
        FixedTicksPerSecond = fixedTicksPerSecond;
        BowlMotionProfile = bowlMotionProfile;
        AdaptiveSolverProfile = adaptiveSolverProfile;
        SolverMode = solver;
        CollisionShape = shape; Radius = shape == RiceCollisionShape.Sphere ? SphereRadius : CapsuleRadius;
        Half = shape == RiceCollisionShape.Sphere ? 0 : CapsuleHalf;
        position = new GrainVector[count]; axis = new GrainVector[count]; velocity = new GrainVector[count]; momentum = new GrainVector[count];
        candidatePosition = new GrainVector[count]; candidateAxis = new GrainVector[count];
        candidateVelocity = new GrainVector[count]; candidateMomentum = new GrainVector[count];
        pairOrigin = new GrainVector[count]; previousPosition = new GrainVector[count]; previousAxis = new GrainVector[count]; grid = new(count, Cell);
        halfAxes = new GrainVector[count]; solverOmega = new GrainVector[count]; positionDirty = new bool[count]; nextPositionDirty = new bool[count];
        segmentVelocity = new GrainVector[count]; segmentMomentum = new GrainVector[count];
        preparedAxes = new GrainVector[count];
        preparedPositions = new GrainVector[count];
        axisNorm20 = new long[count]; axisNormRaw = new long[count];
        bowlPlanes = new GrainContactPlane[count * 4];
        bool persistent = solver is RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts or RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive;
        contactPlanes = new GrainContactPlane[persistent ? PersistentContactCapacity : PairVelocityCapacity];
        int velocityCapacity = persistent ? PersistentContactCapacity : PairVelocityCapacity + bowlPlanes.Length;
        normalVelocity = solver is RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive ? [] : new GrainNormalVelocityRow[velocityCapacity];
        tangentVelocity0 = SphereCcdFamily ? [] : new GrainVelocityAxis[velocityCapacity];
        tangentVelocity1 = SphereCcdFamily ? [] : new GrainVelocityAxis[velocityCapacity];
        frictionPrepared = new bool[velocityCapacity];
        InitializePersistentStorage();
        if (solver == RiceSolverMode.SphereAdaptive)
        {
            BeginAdaptivePairFrontier(); BeginAdaptiveCoverage();
            adaptiveTrialWarm = new GrainPersistentContact[PersistentContactCapacity];
        }
        // The existing homogeneous capsule formula, evaluated once without the general-world authoring bounds.
        (inverseAxial, inverseTransverse) = InverseInertia(shape);
        int placed = 0;
        for (int layer = 0; placed < count; layer++)
        for (int z = -5; z <= 5 && placed < count; z++)
        for (int x = -11; x <= 11 && placed < count; x++)
        {
            long px = x * (shape == RiceCollisionShape.Sphere ? 31 * S / 100 : 6 * S / 25), pz = z * 11 * S / 20;
            if (px * (Int128)px + pz * (Int128)pz > (Int128)3 * S * 3 * S) continue;
            position[placed] = new(px, (layer + 1) * (shape == RiceCollisionShape.Sphere ? 31 * S / 100 : 23 * S / 100) + 3 * S / 5, pz);
            axis[placed] = GrainVector.UnitZ; placed++;
        }
    }

    private static (GrainScalar Axial, GrainScalar Transverse) InverseInertia(RiceCollisionShape shape)
    {
        BigInteger r = shape == RiceCollisionShape.Sphere ? SphereRadius : CapsuleRadius;
        BigInteger h = shape == RiceCollisionShape.Sphere ? 0 : CapsuleHalf, total = 3 * h + 2 * r;
        long iy = Rne(3 * h * 5 * r * r + 2 * r * 4 * r * r, 10 * total * S);
        long ix = Rne(3 * h * (15 * r * r + 20 * h * h) + 2 * r * (24 * r * r + 60 * h * h + 45 * h * r), 60 * total * S);
        return (GrainScalar.One / F(iy), GrainScalar.One / F(ix));
    }

    private static long Rne(BigInteger numerator, BigInteger denominator)
    {
        var q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var r);
        if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
        return checked((long)(numerator.Sign < 0 ? -q : q));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static GrainScalar F(long raw) => GrainScalar.FromRaw(raw);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private GrainVector Response(GrainVector impulse, GrainVector direction)
        => CollisionShape == RiceCollisionShape.Sphere ? impulse * inverseTransverse
            : impulse * inverseTransverse + direction * (GrainVector.Dot(impulse, direction) * (inverseAxial - inverseTransverse));
    private static GrainVector Normalize(GrainVector value)
    {
        if (!value.TryNormalize(out var normalized)) throw new RigidBodyException("RICE_AXIS");
        return normalized;
    }
    private static GrainVector NormalizeTwice(GrainVector value, long length)
    {
        var first = value / F(length);
        ulong square = Squared(first);
        // Root rounds to S exactly in this interval. Dividing by S is an identity.
        if (square > (ulong)(S * S - S) && square <= (ulong)(S * S + S)) return first;
        return Normalize(first);
    }

    private void StepLegacy(bool toss)
    {
        if (stepping) throw new RigidBodyException("RICE_REENTRANT");
        stepping = true;
        try
        {
            if (Tick > long.MaxValue / S - 64) throw new RigidBodyException("RICE_CLOCK");
            long proposedToss = toss && (tossStart < 0 || Tick - tossStart >= 32) ? Tick : tossStart;
            int substeps = SelectSubsteps(proposedToss);
            for (int retry = 0, iterations = 2; ; retry++, iterations *= 2)
            {
                position.CopyTo(candidatePosition, 0); axis.CopyTo(candidateAxis, 0);
                velocity.CopyTo(candidateVelocity, 0); momentum.CopyTo(candidateMomentum, 0);
                contactCount = 0; int maximumPairs = 0;
                GrainBowlPose pose = acceptedBowl;
                var dt = F(S / (64 * substeps));
                for (int part = 0; part < substeps; part++)
                {
                    GrainBowlPose startPose = PoseAt(Tick * S + part * S / substeps, proposedToss);
                    pose = PoseAt(Tick * S + (part + 1) * S / substeps, proposedToss);
                    var middle = PoseAt(Tick * S + (2 * part + 1) * S / (2 * substeps), proposedToss);
                    pose = pose with { LinearVelocity = (pose.Position - startPose.Position) / dt, AngularVelocity = middle.AngularVelocity };
                    candidatePosition.CopyTo(previousPosition, 0); candidateAxis.CopyTo(previousAxis, 0);
                    for (int i = 0; i < Count; i++)
                    {
                        candidateVelocity[i] += new GrainVector(0, -981 * S, 0) * dt;
                        candidatePosition[i] += candidateVelocity[i] * dt;
                        var omega = Response(candidateMomentum[i], candidateAxis[i]);
                        candidateAxis[i] = Normalize(candidateAxis[i] + GrainVector.Cross(omega, candidateAxis[i]) * dt);
                    }
                    BuildPairs(candidatePosition); maximumPairs = Math.Max(maximumPairs, pairCount);
                    for (int iteration = 0; iteration < iterations; iteration++)
                    {
                        if (PairMarginExhausted()) { BuildPairs(candidatePosition); maximumPairs = Math.Max(maximumPairs, pairCount); }
                        for (int p = 0; p < pairCount; p++) SolvePair(pairs[p].A, pairs[p].B);
                        for (int i = 0; i < Count; i++) SolveBowl(i, startPose, pose);
                    }
                }
                BuildPairs(candidatePosition); long maximumPair = 0, maximumBowl = 0;
                for (int p = 0; p < pairCount; p++)
                {
                    Closest(candidatePosition[pairs[p].A], candidateAxis[pairs[p].A], candidatePosition[pairs[p].B], candidateAxis[pairs[p].B], out var a, out var b);
                    maximumPair = Math.Max(maximumPair, 2 * Radius - (b - a).LengthRaw());
                }
                int escaped = 0, airborne = 0;

                for (int i = 0; i < Count; i++)
                {
                    Bound(candidatePosition[i], 64 * S, "RICE_POSITION"); Bound(candidateVelocity[i], 400 * S, "RICE_SPEED");
                    Bound(Response(candidateMomentum[i], candidateAxis[i]), 512 * S, "RICE_ANGULAR_SPEED");
                    if (Math.Abs(GrainVector.Dot(candidateAxis[i], candidateAxis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                    var local = pose.InverseRotate(candidatePosition[i] - pose.Position);
                    var direction = pose.InverseRotate(candidateAxis[i]) * F(Half);
                    long depth = Math.Max(InsideDepth(local + direction), InsideDepth(local - direction));
                    maximumBowl = Math.Max(maximumBowl, depth);
                    maximumBowl = Math.Max(maximumBowl, -4 * S - (candidatePosition[i].YRaw - Math.Abs(candidateAxis[i].YRaw * Half / S) - Radius));
                    if (local.YRaw > BowlDepth || candidateVelocity[i].YRaw > 5 * S && depth == 0) airborne++;
                    if (local.YRaw < BowlDepth && (local - new GrainVector(0, BowlRadius, 0)).LengthRaw() > BowlRadius + Radius) escaped++;
                }
                if (maximumPair > MaximumDepth || maximumBowl > MaximumDepth)
                {
                    if (iterations < 32) continue;
                    throw new RigidBodyException("RICE_CONTACT_RESIDUAL");
                }
                candidatePosition.CopyTo(position, 0); candidateAxis.CopyTo(axis, 0);
                candidateVelocity.CopyTo(velocity, 0); candidateMomentum.CopyTo(momentum, 0);
                tossStart = proposedToss; Tick = checked(Tick + 1); acceptedBowl = PoseAt(Tick * S, proposedToss);
                LastStatistics = new(substeps, contactCount, maximumPairs, maximumPair << 16, maximumBowl << 16, escaped, airborne, iterations, retry);
                break;
            }
        }
        finally { stepping = false; }
    }

    private int SelectSubsteps(long start)
    {
        long speed = 0;
        for (int i = 0; i < Count; i++)
            // Axial spin changes contact slip, but does not move this axisymmetric shape.
            // Only the centreline endpoint displacement belongs in the geometric sweep bound.
            speed = Math.Max(speed, velocity[i].LengthRaw() + (GrainVector.Cross(Response(momentum[i], axis[i]), axis[i]) * F(Half)).LengthRaw());
        var current = PoseAt(Tick * S, start); var next = PoseAt((Tick + 1) * S, start);
        speed += Math.Max(current.LinearVelocity.LengthRaw(), next.LinearVelocity.LengthRaw())
            + Math.Max((current.AngularVelocity * F(BowlRadius)).LengthRaw(), (next.AngularVelocity * F(BowlRadius)).LengthRaw()) + 16 * S;
        int steps = 4;
        while (steps < 32 && speed / (64 * steps) > Radius / 2) steps *= 2;
        if (speed / (64 * steps) > Radius) throw new RigidBodyException("RICE_SWEEP_SPEED");
        return steps;
    }

    private bool PairMarginExhausted()
    {
        var common = SolverMode != RiceSolverMode.Legacy ? candidatePosition[0] - pairOrigin[0] : default;
        for (int i = 0; i < Count; i++)
        {
            var delta = candidatePosition[i] - pairOrigin[i] - common;
            if (checked(delta.XRaw * delta.XRaw + delta.YRaw * delta.YRaw + delta.ZRaw * delta.ZRaw) > (S / 20) * (S / 20)) return true;
        }
        return false;
    }

    private void BuildPairs(GrainVector[] positions)
    {
        grid.Build(positions); positions.CopyTo(pairOrigin, 0); pairCount = 0;
        if (SphereCcdFamily)
        {
            sphereGridPreparedPositions = positions;
            try { BuildSphereGridPairs(positions); }
            finally { sphereGridPreparedPositions = null; }
            pairRevision = unchecked(pairRevision + 1); return;
        }
        long reach = Cell;
        for (int i = 0; i < Count; i++)
        {
            var cell = grid.CellOf(positions[i]);
            for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            for (int j = grid.Head(cell.X + dx, cell.Y + dy, cell.Z + dz); j >= 0; j = grid.Next[j])
            {
                if (j <= i) continue;
                var delta = positions[j] - positions[i];
                if (Math.Abs(delta.XRaw) > reach || Math.Abs(delta.YRaw) > reach || Math.Abs(delta.ZRaw) > reach) continue;
                if (GrainVector.Dot(delta, delta).Raw > (F(reach) * F(reach)).Raw) continue;
                if (pairCount == pairs.Length) throw new RigidBodyException("RICE_PAIR_COUNT");
                pairs[pairCount++] = (i, j);
            }
        }
        pairRevision = unchecked(pairRevision + 1);
    }

    // Equal normalized axes make this bounded closest-segment solve independent of general BigInteger geometry.
    internal static void Closest(GrainVector pa, GrainVector aa, GrainVector pb, GrainVector ab,
        out GrainVector a, out GrainVector b)
    {
        var delta = pa - pb; var c = GrainVector.Dot(aa, ab);
        var d = GrainVector.Dot(aa, delta); var e = GrainVector.Dot(ab, delta);
        var denominator = GrainScalar.One - c * c;
        var s = denominator.Raw > 4 ? (c * e - d) / denominator : GrainScalar.Zero;
        s = F(Math.Clamp(s.Raw, -CapsuleHalf, CapsuleHalf)); var t = c * s + e;
        if (t.Raw < -CapsuleHalf) { t = F(-CapsuleHalf); s = F(Math.Clamp((c * t - d).Raw, -CapsuleHalf, CapsuleHalf)); }
        else if (t.Raw > CapsuleHalf) { t = F(CapsuleHalf); s = F(Math.Clamp((c * t - d).Raw, -CapsuleHalf, CapsuleHalf)); }
        a = pa + aa * s; b = pb + ab * t;
    }

    private void SolvePair(int a, int b, bool solveVelocity = true)
    {
        Closest(candidatePosition[a], candidateAxis[a], candidatePosition[b], candidateAxis[b], out var pa, out var pb);
        var delta = pb - pa;
        if (GrainVector.Dot(delta, delta).Raw > (F(2 * Radius) * F(2 * Radius)).Raw) return;
        long length = delta.LengthRaw(), depth = 2 * Radius - length;
        var basis = Math.Abs(candidateAxis[a].XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitZ;
        var normal = length > 4 ? delta / F(length) : Normalize(GrainVector.Cross(candidateAxis[a], basis));
        var ra = pa + normal * F(Radius) - candidatePosition[a];
        var rb = pb - normal * F(Radius) - candidatePosition[b];
        if (solveVelocity) Resolve(a, b, ra, rb, normal, default);
        if (depth > 0)
        {
            var shift = normal * F(depth / 2 + 1);
            candidatePosition[a] -= shift; candidatePosition[b] += shift;
        }
        contactCount++;
    }

    private void SolveBowl(int i, GrainBowlPose previous, GrainBowlPose pose, bool solveVelocity = true)
    {
        for (int end = -1; end <= (CollisionShape == RiceCollisionShape.Sphere ? -1 : 1); end += 2)
        {
            var offset = candidateAxis[i] * F(end * Half);
            var point = candidatePosition[i] + offset; var local = pose.InverseRotate(point - pose.Position);
            var radial = local - new GrainVector(0, BowlRadius, 0);
            if (local.YRaw <= BowlDepth)
            {
                long length = radial.LengthRaw(), depth = length - (BowlRadius - Radius);
                bool near = length <= BowlRadius + 3 * Radius;
                bool insideBefore = false;
                if (depth >= 0 && !near)
                {
                    var oldLocal = previous.InverseRotate(previousPosition[i] + previousAxis[i] * F(end * Half) - previous.Position);
                    insideBefore = oldLocal.YRaw <= BowlDepth && (oldLocal - new GrainVector(0, BowlRadius, 0)).LengthRaw() <= BowlRadius;
                }
                if (depth >= 0 && (near || insideBefore))
                {
                    var normal = pose.Rotate(radial / F(length));
                    var contactOffset = offset + normal * F(Radius);
                    var surfaceVelocity = pose.LinearVelocity + GrainVector.Cross(pose.AngularVelocity, point + normal * F(Radius) - pose.Position);
                    if (solveVelocity) Resolve(i, -1, contactOffset, default, normal, surfaceVelocity);
                    if (!solveVelocity && SolverMode == RiceSolverMode.CachedContacts) ProjectBowl(i, contactOffset, normal, depth);
                    else candidatePosition[i] -= normal * F(depth + 1);
                    contactCount++;
                }
            }
            // Catch real spills on a stationary tabletop, four centimetres below the bowl bottom.
            long floorDepth = -4 * S - (point.YRaw - Radius);
            if (floorDepth >= 0)
            {
                if (solveVelocity) Resolve(i, -1, offset - GrainVector.UnitY * F(Radius), default, -GrainVector.UnitY, default);
                if (!solveVelocity && SolverMode == RiceSolverMode.CachedContacts)
                    ProjectBowl(i, offset - GrainVector.UnitY * F(Radius), -GrainVector.UnitY, floorDepth);
                else candidatePosition[i] += GrainVector.UnitY * F(floorDepth + 1);
                contactCount++;
            }
        }
    }

    private long InsideDepth(GrainVector local)
    {
        if (local.YRaw > BowlDepth) return 0;
        long length = (local - new GrainVector(0, BowlRadius, 0)).LengthRaw();
        // Exterior grains have escaped through the opening and are not teleported back into the pan.
        return length > BowlRadius + 3 * Radius ? 0 : Math.Max(0, length - (BowlRadius - Radius));
    }

    private void Resolve(int a, int b, GrainVector ra, GrainVector rb, GrainVector normal, GrainVector wallVelocity)
    {
        if (SolverMode == RiceSolverMode.CachedContacts) velocitySolveCount++;
        var va = candidateVelocity[a] + GrainVector.Cross(Response(candidateMomentum[a], candidateAxis[a]), ra);
        var vb = b >= 0 ? candidateVelocity[b] + GrainVector.Cross(Response(candidateMomentum[b], candidateAxis[b]), rb) : wallVelocity;
        var relative = vb - va; var closing = GrainVector.Dot(relative, normal);
        if (closing.Raw >= 0) return;
        var ja = GrainVector.Cross(ra, normal); var responseA = Response(ja, candidateAxis[a]);
        var jb = GrainVector.Cross(rb, normal); var responseB = b >= 0 ? Response(jb, candidateAxis[b]) : default;
        var normalSquare = GrainVector.Dot(normal, normal);
        var k = F(b >= 0 ? 2 * S : S) * normalSquare + GrainVector.Dot(ja, responseA) + GrainVector.Dot(jb, responseB);
        var impulse = -closing / k; Apply(a, b, ra, rb, normal * impulse);
        va = candidateVelocity[a] + GrainVector.Cross(Response(candidateMomentum[a], candidateAxis[a]), ra);
        vb = b >= 0 ? candidateVelocity[b] + GrainVector.Cross(Response(candidateMomentum[b], candidateAxis[b]), rb) : wallVelocity;
        relative = vb - va;
        var tangent = relative - normal * (GrainVector.Dot(relative, normal) / normalSquare); long speed = tangent.LengthRaw();
        if (speed <= 1) return;
        var direction = tangent / F(speed); ja = GrainVector.Cross(ra, direction); jb = GrainVector.Cross(rb, direction);
        k = F(b >= 0 ? 2 * S : S) * GrainVector.Dot(direction, direction) + GrainVector.Dot(ja, Response(ja, candidateAxis[a]))
            + (b >= 0 ? GrainVector.Dot(jb, Response(jb, candidateAxis[b])) : GrainScalar.Zero);
        var friction = F(Math.Min((F(speed) / k).Raw, (impulse * F(3 * S / 10)).Raw));
        Apply(a, b, ra, rb, -direction * friction);
    }
    private void Apply(int a, int b, GrainVector ra, GrainVector rb, GrainVector impulse)
    {
        candidateVelocity[a] -= impulse; candidateMomentum[a] -= GrainVector.Cross(ra, impulse);
        if (b >= 0) { candidateVelocity[b] += impulse; candidateMomentum[b] += GrainVector.Cross(rb, impulse); }
    }
    private static void Bound(GrainVector value, long maximum, string diagnostic)
    {
        if (Math.Abs(value.XRaw) > maximum || Math.Abs(value.YRaw) > maximum || Math.Abs(value.ZRaw) > maximum) throw new RigidBodyException(diagnostic);
    }

    // Author keyframes, expressed exclusively as integer Tick fractions. Their derivative supplies contact speed.
    private static GrainBowlPose PoseAt(long clock, long start)
    {
        if (start < 0 || clock < start * S || clock >= (start + 32) * S) return new(default, S, 0, default, default);
        long t = clock - start * S; int segment = (int)(t / (4 * S));
        var x = TossX; var y = TossY; var tilt = TossTilt;
        var f = F((t - segment * 4 * S) / 4);
        long Interpolate(long a, long b) => checked(a + (F(b - a) * f).Raw);
        var v = new GrainVector((x[segment + 1] - x[segment]) * 16, (y[segment + 1] - y[segment]) * 16, 0);
        // q=(0,0,u,1)/sqrt(1+u²), angle rate=2*u'/(1+u²).
        long u = Interpolate(tilt[segment], tilt[segment + 1]);
        long omega = (F(32 * (tilt[segment + 1] - tilt[segment])) / (GrainScalar.One + F(u) * F(u))).Raw;
        var denominator = GrainScalar.One + F(u) * F(u);
        return new(new(Interpolate(x[segment], x[segment + 1]), Interpolate(y[segment], y[segment + 1]), 0),
            ((GrainScalar.One - F(u) * F(u)) / denominator).Raw, (F(2 * u) / denominator).Raw, v, new(0, 0, omega));
    }
}
