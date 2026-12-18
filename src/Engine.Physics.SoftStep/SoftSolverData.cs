namespace Engine.Physics.SoftStep;

/// <summary>One manifold prepared for the substeps of one tick (not saved).</summary>
internal struct SoftSolverManifold
{
    internal int A, B;             // dense body indices; planes use the world slot as A
    internal int First, Count;     // points in the point array
    internal float Nx, Ny, Nz, T1x, T1y, T1z, T2x, T2y, T2z;
    internal float Friction, Restitution, BiasRate, MassScale, ImpulseScale;
    internal int Pair;             // index in the new contact set
}

/// <summary>One contact point prepared for the substeps of one tick (not saved).</summary>
internal struct SoftSolverPoint
{
    internal float RAx, RAy, RAz, RBx, RBy, RBz;   // anchors at the start of the tick (Jacobian)
    internal float LAx, LAy, LAz, LBx, LBy, LBz;   // the same anchors in body space (depth update)
    internal float AdjustedSeparation;             // s0 - dot(n, rB - rA)
    internal float NormalMass, TangentMass1, TangentMass2;
    internal float NormalImpulse, TangentImpulse1, TangentImpulse2;
    internal float MaxNormalImpulse, RelativeVelocity;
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
    internal SoftShapeInfo[] Shape = [];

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
        Shape = new SoftShapeInfo[capacity];
    }
}
