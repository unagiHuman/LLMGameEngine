using System.Runtime.InteropServices;

namespace Engine.Physics.SoftStep;

// S4: what the contact solver reads and writes of one body, in one cache line. The velocity is
// copied in from the columns before each solver stage and back after it (the bits are the same),
// so a constraint touches two lines and workers on different bodies do not share lines.
[StructLayout(LayoutKind.Sequential, Size = 64)]
internal struct SoftSolverBody
{
    internal float Vx, Vy, Vz, Wx, Wy, Wz;
    internal float InvMass;
    internal float I00, I01, I02, I11, I12, I22;   // world inverse inertia (symmetric)
    internal int Dynamic;                            // 0: static or asleep (never written)
}

// S6: the rotation (current during the substeps) and the delta position of one body, in one cache line: the copy the
// contact solver reads for the depth and the friction anchors (the same bits as the scratch columns).
[StructLayout(LayoutKind.Sequential, Size = 64)]
internal struct SoftSolverPose
{
    internal float R00, R01, R02, R10, R11, R12, R20, R21, R22;
    internal float Dx, Dy, Dz;
}

/// <summary>One manifold prepared for the substeps of one tick (not saved).</summary>
internal struct SoftSolverManifold
{
    internal int A, B;             // dense body indices; planes use the world slot as A
    internal int First, Count;     // points in the point array
    internal float Nx, Ny, Nz, T1x, T1y, T1z, T2x, T2y, T2z;
    internal float Friction, Restitution, BiasRate, MassScale, ImpulseScale;
    // Depth update: 0 = fixed world normal; 1 = the normal turns with A; 2 = with B.
    internal int Reference;
    internal float NLx, NLy, NLz;       // normal in the reference body space (Reference 1, 2)
    internal float BaseX, BaseY, BaseZ; // xB - xA at the start of the tick (Reference 1, 2)
    internal int Pair;             // index in the new contact set
    internal int Anchored;         // 1: friction holds the points at anchors (no sphere in the pair)
    internal float Rolling, RollRadius, RollMass1, RollMass2, RollImpulse1, RollImpulse2;   // rolling resistance (pairs with a sphere)
    internal float SpinMass, SpinImpulse;   // J24c: the same resistance against spinning about the normal (within the tick)
    internal float CAx, CAy, CAz, CBx, CBy, CBz, CentroidMass;   // mean anchor of the points and its normal mass
}

/// <summary>One contact point prepared for the substeps of one tick (not saved).</summary>
internal struct SoftSolverPoint
{
    internal float RAx, RAy, RAz, RBx, RBy, RBz;   // anchors at the start of the tick (Jacobian)
    internal float LAx, LAy, LAz, LBx, LBy, LBz;   // the same anchors in body space (depth update)
    internal float AdjustedSeparation;             // s0 - dot(n, rB - rA) (Reference 0)
    internal float InitialSeparation;              // s0 from the narrow phase
    internal float NormalMass, TangentMass1, TangentMass2;
    internal float NormalImpulse, TangentImpulse1, TangentImpulse2;
    internal float MaxNormalImpulse, RelativeVelocity;
    internal float CurrentSeparation;              // depth in the running pass
    internal float FAx, FAy, FAz, FBx, FBy, FBz;   // friction anchors in the body spaces
    internal int Slipped;                          // the friction reached the cone in a relax pass
    internal uint Feature;
}

/// <summary>Per-tick body data derived from the state at the start of the tick (not saved).</summary>
internal sealed class SoftBodyScratch
{
    // World inverse inertia (symmetric), rotation matrix (current during substeps), delta position.
    internal float[] I00 = [], I01 = [], I02 = [], I11 = [], I12 = [], I22 = [];
    internal float[] R00 = [], R01 = [], R02 = [], R10 = [], R11 = [], R12 = [], R20 = [], R21 = [], R22 = [];
    internal float[] Dx = [], Dy = [], Dz = [];
    internal float[] Radius = [];
    // S6: |v| + |ω| r after the positions of the current substep (0 for the world slot): a bound of each body's share of
    // a pair's motion, so the refresh skips slow pairs without reading both bodies' velocities.
    internal float[] Motion = [];
    internal SoftShapeInfo[] Shape = [];
    // 1 for static and sleeping bodies (and the world slot): not integrated, not solved.
    internal byte[] Frozen = [];
    // J24: 1 for a kinematic body that moves this tick (it is also frozen: not solved, no gravity, no island; but its
    // pose is integrated, its box refitted, and it meets sleeping bodies so that it wakes them).
    internal byte[] Kin = [];

    internal void Reserve(int capacity)
    {
        if (I00.Length >= capacity) return;
        I00 = new float[capacity]; I01 = new float[capacity]; I02 = new float[capacity];
        I11 = new float[capacity]; I12 = new float[capacity]; I22 = new float[capacity];
        R00 = new float[capacity]; R01 = new float[capacity]; R02 = new float[capacity];
        R10 = new float[capacity]; R11 = new float[capacity]; R12 = new float[capacity];
        R20 = new float[capacity]; R21 = new float[capacity]; R22 = new float[capacity];
        Dx = new float[capacity]; Dy = new float[capacity]; Dz = new float[capacity];
        Radius = new float[capacity];
        Motion = new float[capacity];
        Shape = new SoftShapeInfo[capacity];
        Frozen = new byte[capacity];
        Kin = new byte[capacity];
    }
}
