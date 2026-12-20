using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Engine.Physics.SoftStep;

// S7 (spec §15): the contact rows of four manifolds of one colour at once, one Vector128 lane per manifold, from lane
// arrays packed once a tick (a field of the four lanes side by side: one vector load instead of four gathers).
//
// Group g of colour c holds the solve positions colorStart[c] + 4 (g - wideBase[c]) + lane. Within a colour no two
// manifolds share a dynamic body, so the lanes do not see each other, and each lane runs the same IEEE operations in
// the same order as the scalar rows (WarmStartManifold, SolveManifold): the bits are those of SoftSimdMode.Scalar. A
// lane that is not used keeps its values through selects, never through an add of zero (which would turn -0 into +0).
// Manifolds with rolling resistance (a sphere) take the scalar rows on the point arrays; the overflow (which may share
// bodies) and the restitution pass are always scalar.
//
// The lane arrays own the accumulated impulses of their manifolds during the substeps. The point arrays get them back
// before anything else reads them: the mid-tick refresh (for the pair it refreshes, which it then packs again) and the
// last relax pass (for every lane), so the restitution, the stored impulses and the diagnostics read the point arrays.
public sealed partial class SoftWorld
{
    // Manifold fields (constant within the tick unless the refresh rewrites the lane).
    private const int MNx = 0, MNy = 1, MNz = 2, MT1x = 3, MT1y = 4, MT1z = 5, MT2x = 6, MT2y = 7, MT2z = 8,
        MNLx = 9, MNLy = 10, MNLz = 11, MBaseX = 12, MBaseY = 13, MBaseZ = 14,
        MCAx = 15, MCAy = 16, MCAz = 17, MCBx = 18, MCBy = 19, MCBz = 20, MCm = 21, MFric = 22, MBias = 23, MMass = 24, MImp = 25,
        MImA = 26, MIA00 = 27, MIA01 = 28, MIA02 = 29, MIA11 = 30, MIA12 = 31, MIA22 = 32,
        MImB = 33, MIB00 = 34, MIB01 = 35, MIB02 = 36, MIB11 = 37, MIB12 = 38, MIB22 = 39, MFields = 40;
    // Integer fields: point count (0: lane not solved here), body indices, writable sides (-1/0), wide lane (-1/0: has
    // points and no rolling), reference, anchored (-1/0), solve position (-1: no position).
    private const int ICount = 0, IA = 1, IB = 2, IOnA = 3, IOnB = 4, IWide = 5, IRef = 6, IAnch = 7, IPos = 8, IFields = 9;
    // Point fields per slot q (0..3) of the group.
    private const int PRAx = 0, PRAy = 1, PRAz = 2, PRBx = 3, PRBy = 4, PRBz = 5, PLAx = 6, PLAy = 7, PLAz = 8, PLBx = 9, PLBy = 10, PLBz = 11,
        PAdj = 12, PNm = 13, PTm1 = 14, PTm2 = 15, PNi = 16, PTi1 = 17, PTi2 = 18, PMni = 19,
        PFAx = 20, PFAy = 21, PFAz = 22, PFBx = 23, PFBy = 24, PFBz = 25, PFields = 26;

    private float[] wideM = [];
    private int[] wideI = [];
    private float[] wideP = [];
    private int[] wideSlip = [];   // per point slot and lane: -1 when the relax pass hit the friction cone (Slipped)
    private readonly int[] wideBase = new int[MaxColors + 1];
    private int wideGroups;
    private bool wideTick;          // this tick solves the colours through the lane arrays

    private static readonly Vector128<float> SignBit = Vector128.Create(-0f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Sel(Vector128<float> mask, Vector128<float> a, Vector128<float> b) => Vector128.ConditionalSelect(mask, a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> WMax(Vector128<float> a, Vector128<float> b) => Vector128.ConditionalSelect(Vector128.GreaterThan(a, b), a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Neg(Vector128<float> a) => Vector128.Xor(a, SignBit);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Ld(ref float b, int field) => Vector128.LoadUnsafe(ref b, (nuint)(field * 4));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void St(ref float b, int field, Vector128<float> v) => v.StoreUnsafe(ref b, (nuint)(field * 4));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> LdI(ref int b, int field) => Vector128.LoadUnsafe(ref b, (nuint)(field * 4));

    // After the colours (one worker): the first group of every colour, and room for the lane arrays.
    private void PlanWide()
    {
        wideTick = SimdMode == SoftSimdMode.Vector128;
        int g = 0;
        for (int c = 0; c < colorUsed; c++)
        {
            wideBase[c] = g;
            g += (colorStart[c + 1] - colorStart[c] + 3) >> 2;
        }
        wideBase[colorUsed] = g;
        wideGroups = g;
        if (!wideTick) return;
        if (wideI.Length < (g + 1) * IFields * 4)
        {
            int cap = g + g / 2 + 16;
            wideM = new float[cap * MFields * 4];
            wideI = new int[cap * IFields * 4];
            wideP = new float[cap * 4 * PFields * 4];
            wideSlip = new int[cap * 4 * 4];
        }
        for (int lane = 0; lane < 4; lane++) PackLane(g, lane, -1);   // the empty group that pairs with an odd one
    }

    // The colour of group g.
    private int GroupColor(int g)
    {
        int c = 0;
        while (wideBase[c + 1] <= g) c++;
        return c;
    }

    // The preparation of the groups g0..g1-1: the solve positions of each group (as GatherAndPrepare), then its lanes.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PrepareGroups(float[][] f, int g0, int g1)
    {
        int c = GroupColor(g0);
        for (int g = g0; g < g1; g++)
        {
            while (wideBase[c + 1] <= g) c++;
            int s = colorStart[c] + ((g - wideBase[c]) << 2), e = Math2.Min(s + 4, colorStart[c + 1]);
            GatherAndPrepare(f, s, e);
            if (!wideTick) continue;
            for (int lane = 0; lane < 4; lane++) PackLane(g, lane, s + lane < e ? s + lane : -1);
        }
    }

    // Lane of solve position at, or -1 (the overflow, or the scalar mode).
    private int WideLaneOf(int k, int at)
    {
        if (!wideTick) return -1;
        int c = pairColor[k];
        if (c < 0 || c >= colorUsed) return -1;
        int off = at - colorStart[c];
        return ((wideBase[c] + (off >> 2)) << 2) | (off & 3);
    }

    // Writes lane of group g from solve position at (-1: an unused lane).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PackLane(int g, int lane, int at)
    {
        ref int I = ref wideI[g * IFields * 4 + lane];
        int n = tickN;
        if (at < 0)
        {
            I = 0;
            Unsafe.Add(ref I, IA * 4) = n; Unsafe.Add(ref I, IB * 4) = n;
            Unsafe.Add(ref I, IOnA * 4) = 0; Unsafe.Add(ref I, IOnB * 4) = 0; Unsafe.Add(ref I, IWide * 4) = 0;
            Unsafe.Add(ref I, IRef * 4) = 0; Unsafe.Add(ref I, IAnch * 4) = 0; Unsafe.Add(ref I, IPos * 4) = -1;
            return;
        }
        ref SoftSolverManifold m = ref solveManifolds[at];
        bool wide = m.Count > 0 && !(m.Rolling > 0f);
        I = wide ? m.Count : 0;
        Unsafe.Add(ref I, IPos * 4) = at;
        Unsafe.Add(ref I, IWide * 4) = wide ? -1 : 0;
        int a = wide ? m.A : n, b = wide ? m.B : n;
        Unsafe.Add(ref I, IA * 4) = a; Unsafe.Add(ref I, IB * 4) = b;
        ref SoftSolverBody A = ref solverBodies[a], B = ref solverBodies[b];
        Unsafe.Add(ref I, IOnA * 4) = wide && A.Dynamic != 0 ? -1 : 0;
        Unsafe.Add(ref I, IOnB * 4) = wide && B.Dynamic != 0 ? -1 : 0;
        Unsafe.Add(ref I, IRef * 4) = m.Reference;
        Unsafe.Add(ref I, IAnch * 4) = m.Anchored != 0 ? -1 : 0;
        if (!wide) return;
        ref float M = ref wideM[g * MFields * 4 + lane];
        Unsafe.Add(ref M, MNx * 4) = m.Nx; Unsafe.Add(ref M, MNy * 4) = m.Ny; Unsafe.Add(ref M, MNz * 4) = m.Nz;
        Unsafe.Add(ref M, MT1x * 4) = m.T1x; Unsafe.Add(ref M, MT1y * 4) = m.T1y; Unsafe.Add(ref M, MT1z * 4) = m.T1z;
        Unsafe.Add(ref M, MT2x * 4) = m.T2x; Unsafe.Add(ref M, MT2y * 4) = m.T2y; Unsafe.Add(ref M, MT2z * 4) = m.T2z;
        Unsafe.Add(ref M, MNLx * 4) = m.NLx; Unsafe.Add(ref M, MNLy * 4) = m.NLy; Unsafe.Add(ref M, MNLz * 4) = m.NLz;
        Unsafe.Add(ref M, MBaseX * 4) = m.BaseX; Unsafe.Add(ref M, MBaseY * 4) = m.BaseY; Unsafe.Add(ref M, MBaseZ * 4) = m.BaseZ;
        Unsafe.Add(ref M, MCAx * 4) = m.CAx; Unsafe.Add(ref M, MCAy * 4) = m.CAy; Unsafe.Add(ref M, MCAz * 4) = m.CAz;
        Unsafe.Add(ref M, MCBx * 4) = m.CBx; Unsafe.Add(ref M, MCBy * 4) = m.CBy; Unsafe.Add(ref M, MCBz * 4) = m.CBz;
        Unsafe.Add(ref M, MCm * 4) = m.CentroidMass; Unsafe.Add(ref M, MFric * 4) = m.Friction;
        Unsafe.Add(ref M, MBias * 4) = m.BiasRate; Unsafe.Add(ref M, MMass * 4) = m.MassScale; Unsafe.Add(ref M, MImp * 4) = m.ImpulseScale;
        Unsafe.Add(ref M, MImA * 4) = A.InvMass;
        Unsafe.Add(ref M, MIA00 * 4) = A.I00; Unsafe.Add(ref M, MIA01 * 4) = A.I01; Unsafe.Add(ref M, MIA02 * 4) = A.I02;
        Unsafe.Add(ref M, MIA11 * 4) = A.I11; Unsafe.Add(ref M, MIA12 * 4) = A.I12; Unsafe.Add(ref M, MIA22 * 4) = A.I22;
        Unsafe.Add(ref M, MImB * 4) = B.InvMass;
        Unsafe.Add(ref M, MIB00 * 4) = B.I00; Unsafe.Add(ref M, MIB01 * 4) = B.I01; Unsafe.Add(ref M, MIB02 * 4) = B.I02;
        Unsafe.Add(ref M, MIB11 * 4) = B.I11; Unsafe.Add(ref M, MIB12 * 4) = B.I12; Unsafe.Add(ref M, MIB22 * 4) = B.I22;
        for (int q = 0; q < m.Count; q++)
        {
            ref SoftSolverPoint p = ref solvePoints[m.First + q];
            int slot = (g << 2) + q;
            ref float P = ref wideP[slot * PFields * 4 + lane];
            Unsafe.Add(ref P, PRAx * 4) = p.RAx; Unsafe.Add(ref P, PRAy * 4) = p.RAy; Unsafe.Add(ref P, PRAz * 4) = p.RAz;
            Unsafe.Add(ref P, PRBx * 4) = p.RBx; Unsafe.Add(ref P, PRBy * 4) = p.RBy; Unsafe.Add(ref P, PRBz * 4) = p.RBz;
            Unsafe.Add(ref P, PLAx * 4) = p.LAx; Unsafe.Add(ref P, PLAy * 4) = p.LAy; Unsafe.Add(ref P, PLAz * 4) = p.LAz;
            Unsafe.Add(ref P, PLBx * 4) = p.LBx; Unsafe.Add(ref P, PLBy * 4) = p.LBy; Unsafe.Add(ref P, PLBz * 4) = p.LBz;
            Unsafe.Add(ref P, PAdj * 4) = p.AdjustedSeparation;
            Unsafe.Add(ref P, PNm * 4) = p.NormalMass; Unsafe.Add(ref P, PTm1 * 4) = p.TangentMass1; Unsafe.Add(ref P, PTm2 * 4) = p.TangentMass2;
            Unsafe.Add(ref P, PNi * 4) = p.NormalImpulse; Unsafe.Add(ref P, PTi1 * 4) = p.TangentImpulse1; Unsafe.Add(ref P, PTi2 * 4) = p.TangentImpulse2;
            Unsafe.Add(ref P, PMni * 4) = p.MaxNormalImpulse;
            Unsafe.Add(ref P, PFAx * 4) = p.FAx; Unsafe.Add(ref P, PFAy * 4) = p.FAy; Unsafe.Add(ref P, PFAz * 4) = p.FAz;
            Unsafe.Add(ref P, PFBx * 4) = p.FBx; Unsafe.Add(ref P, PFBy * 4) = p.FBy; Unsafe.Add(ref P, PFBz * 4) = p.FBz;
            wideSlip[slot * 4 + lane] = p.Slipped != 0 ? -1 : 0;
        }
    }

    // The accumulated impulses of lane (group g) back to its point array.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void UnpackLane(int g, int lane)
    {
        ref int I = ref wideI[g * IFields * 4 + lane];
        int count = I;
        if (count == 0) return;
        ref SoftSolverManifold m = ref solveManifolds[Unsafe.Add(ref I, IPos * 4)];
        for (int q = 0; q < count; q++)
        {
            ref SoftSolverPoint p = ref solvePoints[m.First + q];
            int slot = (g << 2) + q;
            ref float P = ref wideP[slot * PFields * 4 + lane];
            p.NormalImpulse = Unsafe.Add(ref P, PNi * 4);
            p.TangentImpulse1 = Unsafe.Add(ref P, PTi1 * 4);
            p.TangentImpulse2 = Unsafe.Add(ref P, PTi2 * 4);
            p.MaxNormalImpulse = Unsafe.Add(ref P, PMni * 4);
            if (wideSlip[slot * 4 + lane] != 0) p.Slipped = 1;
        }
    }

    // One pass over the groups g0..g1-1 of a colour block: the wide lanes, then the scalar ones (rolling). last: the last
    // relax pass of the tick (the impulses go back to the point arrays).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveGroups(int g0, int g1, SolvePass pass, float h, bool last)
    {
        for (int g = g0; g < g1; g++)
        {
            ref int I = ref wideI[g * IFields * 4];
            var counts = LdI(ref I, ICount);
            if (counts != Vector128<int>.Zero)
            {
                if (pass == SolvePass.WarmStart) WarmStartGroup(g, counts);
                else SolveGroup(g, counts, h, pass == SolvePass.Bias);
                if (last) for (int lane = 0; lane < 4; lane++) UnpackLane(g, lane);
            }
            if (LdI(ref I, IWide) == Vector128<int>.AllBitsSet) continue;
            for (int lane = 0; lane < 4; lane++)
            {
                int at = Unsafe.Add(ref I, IPos * 4 + lane);
                if (at >= 0 && Unsafe.Add(ref I, IWide * 4 + lane) == 0) SolvePair(at, pass, h);
            }
        }
    }

    private struct WideBody
    {
        internal Vector128<float> Vx, Vy, Vz, Wx, Wy, Wz;
        internal Vector128<float> Im, I00, I01, I02, I11, I12, I22;
        internal Vector128<float> On;   // all bits: written (dynamic, and the lane is solved)
    }

    private struct WidePose
    {
        internal Vector128<float> R00, R01, R02, R10, R11, R12, R20, R21, R22, Dx, Dy, Dz;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void LoadBodies(ref int I, int indexField, ref float M, int massField, Vector128<int> on, out WideBody A)
    {
        var bs = solverBodies;
        ref SoftSolverBody b0 = ref bs[I.At(indexField, 0)], b1 = ref bs[I.At(indexField, 1)], b2 = ref bs[I.At(indexField, 2)], b3 = ref bs[I.At(indexField, 3)];
        A.Vx = Vector128.Create(b0.Vx, b1.Vx, b2.Vx, b3.Vx); A.Vy = Vector128.Create(b0.Vy, b1.Vy, b2.Vy, b3.Vy); A.Vz = Vector128.Create(b0.Vz, b1.Vz, b2.Vz, b3.Vz);
        A.Wx = Vector128.Create(b0.Wx, b1.Wx, b2.Wx, b3.Wx); A.Wy = Vector128.Create(b0.Wy, b1.Wy, b2.Wy, b3.Wy); A.Wz = Vector128.Create(b0.Wz, b1.Wz, b2.Wz, b3.Wz);
        A.Im = Ld(ref M, massField);
        A.I00 = Ld(ref M, massField + 1); A.I01 = Ld(ref M, massField + 2); A.I02 = Ld(ref M, massField + 3);
        A.I11 = Ld(ref M, massField + 4); A.I12 = Ld(ref M, massField + 5); A.I22 = Ld(ref M, massField + 6);
        A.On = on.AsSingle();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void StoreBodies(ref int I, int indexField, in WideBody A)
    {
        var bs = solverBodies;
        var on = A.On.AsInt32();
        if (on.GetElement(0) != 0) StoreBody(ref bs[I.At(indexField, 0)], A, 0);
        if (on.GetElement(1) != 0) StoreBody(ref bs[I.At(indexField, 1)], A, 1);
        if (on.GetElement(2) != 0) StoreBody(ref bs[I.At(indexField, 2)], A, 2);
        if (on.GetElement(3) != 0) StoreBody(ref bs[I.At(indexField, 3)], A, 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreBody(ref SoftSolverBody b, in WideBody A, int lane)
    {
        b.Vx = A.Vx.GetElement(lane); b.Vy = A.Vy.GetElement(lane); b.Vz = A.Vz.GetElement(lane);
        b.Wx = A.Wx.GetElement(lane); b.Wy = A.Wy.GetElement(lane); b.Wz = A.Wz.GetElement(lane);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void LoadPose(ref int I, int indexField, out WidePose P)
    {
        var poses = solverPoses;
        ref SoftSolverPose p0 = ref poses[I.At(indexField, 0)], p1 = ref poses[I.At(indexField, 1)], p2 = ref poses[I.At(indexField, 2)], p3 = ref poses[I.At(indexField, 3)];
        P.R00 = Vector128.Create(p0.R00, p1.R00, p2.R00, p3.R00); P.R01 = Vector128.Create(p0.R01, p1.R01, p2.R01, p3.R01); P.R02 = Vector128.Create(p0.R02, p1.R02, p2.R02, p3.R02);
        P.R10 = Vector128.Create(p0.R10, p1.R10, p2.R10, p3.R10); P.R11 = Vector128.Create(p0.R11, p1.R11, p2.R11, p3.R11); P.R12 = Vector128.Create(p0.R12, p1.R12, p2.R12, p3.R12);
        P.R20 = Vector128.Create(p0.R20, p1.R20, p2.R20, p3.R20); P.R21 = Vector128.Create(p0.R21, p1.R21, p2.R21, p3.R21); P.R22 = Vector128.Create(p0.R22, p1.R22, p2.R22, p3.R22);
        P.Dx = Vector128.Create(p0.Dx, p1.Dx, p2.Dx, p3.Dx); P.Dy = Vector128.Create(p0.Dy, p1.Dy, p2.Dy, p3.Dy); P.Dz = Vector128.Create(p0.Dz, p1.Dz, p2.Dz, p3.Dz);
    }

    // ApplyPair for the lanes in mask (a side is written only where its On is set).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ApplyWide(ref WideBody A, ref WideBody B, Vector128<float> mask,
        Vector128<float> rax, Vector128<float> ray, Vector128<float> raz, Vector128<float> rbx, Vector128<float> rby, Vector128<float> rbz,
        Vector128<float> px, Vector128<float> py, Vector128<float> pz)
    {
        var ma = mask & A.On;
        if (ma != Vector128<float>.Zero)
        {
            var ima = A.Im;
            A.Vx = Sel(ma, A.Vx - px * ima, A.Vx); A.Vy = Sel(ma, A.Vy - py * ima, A.Vy); A.Vz = Sel(ma, A.Vz - pz * ima, A.Vz);
            var cax = ray * pz - raz * py; var cay = raz * px - rax * pz; var caz = rax * py - ray * px;
            A.Wx = Sel(ma, A.Wx - (A.I00 * cax + A.I01 * cay + A.I02 * caz), A.Wx);
            A.Wy = Sel(ma, A.Wy - (A.I01 * cax + A.I11 * cay + A.I12 * caz), A.Wy);
            A.Wz = Sel(ma, A.Wz - (A.I02 * cax + A.I12 * cay + A.I22 * caz), A.Wz);
        }
        var mb = mask & B.On;
        if (mb != Vector128<float>.Zero)
        {
            var imb = B.Im;
            B.Vx = Sel(mb, B.Vx + px * imb, B.Vx); B.Vy = Sel(mb, B.Vy + py * imb, B.Vy); B.Vz = Sel(mb, B.Vz + pz * imb, B.Vz);
            var cbx = rby * pz - rbz * py; var cby = rbz * px - rbx * pz; var cbz = rbx * py - rby * px;
            B.Wx = Sel(mb, B.Wx + (B.I00 * cbx + B.I01 * cby + B.I02 * cbz), B.Wx);
            B.Wy = Sel(mb, B.Wy + (B.I01 * cbx + B.I11 * cby + B.I12 * cbz), B.Wy);
            B.Wz = Sel(mb, B.Wz + (B.I02 * cbx + B.I12 * cby + B.I22 * cbz), B.Wz);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Most(Vector128<int> counts)
        => Math2.Max(Math2.Max(counts.GetElement(0), counts.GetElement(1)), Math2.Max(counts.GetElement(2), counts.GetElement(3)));

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void WarmStartGroup(int g, Vector128<int> counts)
    {
        ref int I = ref wideI[g * IFields * 4];
        ref float M = ref wideM[g * MFields * 4];
        LoadBodies(ref I, IA, ref M, MImA, LdI(ref I, IOnA), out WideBody A);
        LoadBodies(ref I, IB, ref M, MImB, LdI(ref I, IOnB), out WideBody B);
        var nx = Ld(ref M, MNx); var ny = Ld(ref M, MNy); var nz = Ld(ref M, MNz);
        var t1x = Ld(ref M, MT1x); var t1y = Ld(ref M, MT1y); var t1z = Ld(ref M, MT1z);
        var t2x = Ld(ref M, MT2x); var t2y = Ld(ref M, MT2y); var t2z = Ld(ref M, MT2z);
        int most = Most(counts);
        for (int q = 0; q < most; q++)
        {
            var valid = Vector128.GreaterThan(counts, Vector128.Create(q)).AsSingle();
            ref float P = ref wideP[((g << 2) + q) * PFields * 4];
            var ni = Ld(ref P, PNi); var ti1 = Ld(ref P, PTi1); var ti2 = Ld(ref P, PTi2);
            var px = nx * ni + t1x * ti1 + t2x * ti2;
            var py = ny * ni + t1y * ti1 + t2y * ti2;
            var pz = nz * ni + t1z * ti1 + t2z * ti2;
            ApplyWide(ref A, ref B, valid, Ld(ref P, PRAx), Ld(ref P, PRAy), Ld(ref P, PRAz), Ld(ref P, PRBx), Ld(ref P, PRBy), Ld(ref P, PRBz), px, py, pz);
        }
        StoreBodies(ref I, IA, A);
        StoreBodies(ref I, IB, B);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveGroup(int g, Vector128<int> counts, float h, bool useBias)
    {
        ref int I = ref wideI[g * IFields * 4];
        ref float M = ref wideM[g * MFields * 4];
        var lanes = Vector128.GreaterThan(counts, Vector128<int>.Zero).AsSingle();
        LoadBodies(ref I, IA, ref M, MImA, LdI(ref I, IOnA), out WideBody A);
        LoadBodies(ref I, IB, ref M, MImB, LdI(ref I, IOnB), out WideBody B);
        LoadPose(ref I, IA, out WidePose PA);
        LoadPose(ref I, IB, out WidePose PB);
        var invH = Vector128.Create(1f / h);
        var slop = Vector128.Create(settings.LinearSlop);
        float maxPushS = settings.MaxPushOutSpeed;
        var maxPush = Vector128.Create(maxPushS);
        var negMaxPush = Vector128.Create(-maxPushS);
        var zero = Vector128<float>.Zero;
        var one = Vector128.Create(1f);
        var nx = Ld(ref M, MNx); var ny = Ld(ref M, MNy); var nz = Ld(ref M, MNz);
        var reference = LdI(ref I, IRef);
        var ref0 = Vector128.Equals(reference, Vector128<int>.Zero).AsSingle();
        var ref1 = Vector128.Equals(reference, Vector128.Create(1)).AsSingle();
        var baseX = Ld(ref M, MBaseX); var baseY = Ld(ref M, MBaseY); var baseZ = Ld(ref M, MBaseZ);
        // The turning normal (Reference 1: with A, 2: with B), as the scalar Separation computes it per point.
        Vector128<float> cnx = zero, cny = zero, cnz = zero;
        if (ref0.AsInt32() != Vector128<int>.AllBitsSet)
        {
            var nlx = Ld(ref M, MNLx); var nly = Ld(ref M, MNLy); var nlz = Ld(ref M, MNLz);
            var rr00 = Sel(ref1, PA.R00, PB.R00); var rr01 = Sel(ref1, PA.R01, PB.R01); var rr02 = Sel(ref1, PA.R02, PB.R02);
            var rr10 = Sel(ref1, PA.R10, PB.R10); var rr11 = Sel(ref1, PA.R11, PB.R11); var rr12 = Sel(ref1, PA.R12, PB.R12);
            var rr20 = Sel(ref1, PA.R20, PB.R20); var rr21 = Sel(ref1, PA.R21, PB.R21); var rr22 = Sel(ref1, PA.R22, PB.R22);
            cnx = rr00 * nlx + rr01 * nly + rr02 * nlz;
            cny = rr10 * nlx + rr11 * nly + rr12 * nlz;
            cnz = rr20 * nlx + rr21 * nly + rr22 * nlz;
        }
        int most = Most(counts);
        int slot0 = g << 2;
        Span<Vector128<float>> sep = stackalloc Vector128<float>[4];

        // 1. Depths (constant within the pass) and the gap of the speculative points.
        var gap = zero;
        var rigid = lanes;
        for (int q = 0; q < most; q++)
        {
            var valid = Vector128.GreaterThan(counts, Vector128.Create(q)).AsSingle();
            ref float P = ref wideP[(slot0 + q) * PFields * 4];
            var lax = Ld(ref P, PLAx); var lay = Ld(ref P, PLAy); var laz = Ld(ref P, PLAz);
            var lbx = Ld(ref P, PLBx); var lby = Ld(ref P, PLBy); var lbz = Ld(ref P, PLBz);
            var cax = PA.R00 * lax + PA.R01 * lay + PA.R02 * laz;
            var cay = PA.R10 * lax + PA.R11 * lay + PA.R12 * laz;
            var caz = PA.R20 * lax + PA.R21 * lay + PA.R22 * laz;
            var cbx = PB.R00 * lbx + PB.R01 * lby + PB.R02 * lbz;
            var cby = PB.R10 * lbx + PB.R11 * lby + PB.R12 * lbz;
            var cbz = PB.R20 * lbx + PB.R21 * lby + PB.R22 * lbz;
            var dx = (PB.Dx + cbx) - (PA.Dx + cax);
            var dy = (PB.Dy + cby) - (PA.Dy + cay);
            var dz = (PB.Dz + cbz) - (PA.Dz + caz);
            var s0 = (dx * nx + dy * ny + dz * nz) + Ld(ref P, PAdj);
            var s1 = (baseX + dx) * cnx + (baseY + dy) * cny + (baseZ + dz) * cnz;
            var s = Sel(ref0, s0, s1);
            var pos = Vector128.GreaterThan(s, zero);
            gap = Sel(valid & pos, gap + s, gap);
            if (useBias) rigid = rigid & ~(valid & ~pos);
            sep[q] = s;
        }

        // 2. Rigid rows only (CentroidRow): the relax pass, or every point still apart.
        var countF = Vector128.ConvertToSingle(counts);
        var centroid = rigid & Vector128.GreaterThan(counts, Vector128.Create(1)).AsSingle();
        if (centroid != zero)
        {
            var cAx = Ld(ref M, MCAx); var cAy = Ld(ref M, MCAy); var cAz = Ld(ref M, MCAz);
            var cBx = Ld(ref M, MCBx); var cBy = Ld(ref M, MCBy); var cBz = Ld(ref M, MCBz);
            var target = Neg(gap) * invH / countF;
            var dvx = (B.Vx + (B.Wy * cBz - B.Wz * cBy)) - (A.Vx + (A.Wy * cAz - A.Wz * cAy));
            var dvy = (B.Vy + (B.Wz * cBx - B.Wx * cBz)) - (A.Vy + (A.Wz * cAx - A.Wx * cAz));
            var dvz = (B.Vz + (B.Wx * cBy - B.Wy * cBx)) - (A.Vz + (A.Wx * cAy - A.Wy * cAx));
            var vn = dvx * nx + dvy * ny + dvz * nz;
            var per = Neg(Ld(ref M, MCm)) * (vn - target) / countF;
            var negative = Vector128.LessThan(per, zero);
            if ((negative & centroid) != zero)
            {
                var least = Vector128.Create(float.MaxValue);
                for (int q = 0; q < most; q++)
                {
                    var valid = Vector128.GreaterThan(counts, Vector128.Create(q)).AsSingle();
                    least = Sel(valid, SoftMath.Min(least, Ld(ref wideP[(slot0 + q) * PFields * 4], PNi)), least);
                }
                per = Sel(negative, WMax(per, Neg(least)), per);
            }
            var active = centroid & ~Vector128.Equals(per, zero);
            if (active != zero)
            {
                for (int q = 0; q < most; q++)
                {
                    var valid = Vector128.GreaterThan(counts, Vector128.Create(q)).AsSingle() & active;
                    ref float P = ref wideP[(slot0 + q) * PFields * 4];
                    var ni = Ld(ref P, PNi); var mni = Ld(ref P, PMni);
                    St(ref P, PNi, Sel(valid, ni + per, ni));
                    St(ref P, PMni, Sel(valid, WMax(mni, per), mni));
                }
                var total = per * countF;
                ApplyWide(ref A, ref B, active, cAx, cAy, cAz, cBx, cBy, cBz, nx * total, ny * total, nz * total);
            }
        }

        // 3. Normal rows.
        var biasRate = Ld(ref M, MBias);
        var massScaleB = Ld(ref M, MMass);
        var impulseScaleB = Ld(ref M, MImp);
        for (int q = 0; q < most; q++)
        {
            var valid = Vector128.GreaterThan(counts, Vector128.Create(q)).AsSingle();
            ref float P = ref wideP[(slot0 + q) * PFields * 4];
            var s = sep[q];
            var pos = Vector128.GreaterThan(s, zero);
            Vector128<float> bias, massScale, impulseScale;
            if (useBias)
            {
                bias = Sel(pos, s * invH, WMax(biasRate * SoftMath.Min(zero, s + slop), negMaxPush));
                massScale = Sel(pos, one, massScaleB);
                impulseScale = Sel(pos, zero, impulseScaleB);
            }
            else
            {
                bias = Sel(pos, s * invH, zero);
                massScale = one;
                impulseScale = zero;
            }
            var rax = Ld(ref P, PRAx); var ray = Ld(ref P, PRAy); var raz = Ld(ref P, PRAz);
            var rbx = Ld(ref P, PRBx); var rby = Ld(ref P, PRBy); var rbz = Ld(ref P, PRBz);
            var dvx = (B.Vx + (B.Wy * rbz - B.Wz * rby)) - (A.Vx + (A.Wy * raz - A.Wz * ray));
            var dvy = (B.Vy + (B.Wz * rbx - B.Wx * rbz)) - (A.Vy + (A.Wz * rax - A.Wx * raz));
            var dvz = (B.Vz + (B.Wx * rby - B.Wy * rbx)) - (A.Vz + (A.Wx * ray - A.Wy * rax));
            var vn = dvx * nx + dvy * ny + dvz * nz;
            var ni = Ld(ref P, PNi);
            var impulse = Neg(Ld(ref P, PNm)) * massScale * (vn + bias) - impulseScale * ni;
            var total = WMax(ni + impulse, zero);
            impulse = total - ni;
            var mni = Ld(ref P, PMni);
            St(ref P, PNi, Sel(valid, total, ni));
            St(ref P, PMni, Sel(valid, WMax(mni, impulse), mni));
            ApplyWide(ref A, ref B, valid, rax, ray, raz, rbx, rby, rbz, nx * impulse, ny * impulse, nz * impulse);
        }

        // 4. Friction.
        var mu = Ld(ref M, MFric);
        var friction = lanes & Vector128.GreaterThan(mu, zero);
        if (friction != zero)
        {
            var t1x = Ld(ref M, MT1x); var t1y = Ld(ref M, MT1y); var t1z = Ld(ref M, MT1z);
            var t2x = Ld(ref M, MT2x); var t2y = Ld(ref M, MT2y); var t2z = Ld(ref M, MT2z);
            var anchored = useBias ? LdI(ref I, IAnch).AsSingle() : zero;
            var anchorRate = Vector128.Create(AnchorBiasScale) * biasRate;
            var edx = baseX + (PB.Dx - PA.Dx); var edy = baseY + (PB.Dy - PA.Dy); var edz = baseZ + (PB.Dz - PA.Dz);
            for (int q = 0; q < most; q++)
            {
                var valid = Vector128.GreaterThan(counts, Vector128.Create(q)).AsSingle() & friction;
                ref float P = ref wideP[(slot0 + q) * PFields * 4];
                var rax = Ld(ref P, PRAx); var ray = Ld(ref P, PRAy); var raz = Ld(ref P, PRAz);
                var rbx = Ld(ref P, PRBx); var rby = Ld(ref P, PRBy); var rbz = Ld(ref P, PRBz);
                var dvx = (B.Vx + (B.Wy * rbz - B.Wz * rby)) - (A.Vx + (A.Wy * raz - A.Wz * ray));
                var dvy = (B.Vy + (B.Wz * rbx - B.Wx * rbz)) - (A.Vy + (A.Wz * rax - A.Wx * raz));
                var dvz = (B.Vz + (B.Wx * rby - B.Wy * rbx)) - (A.Vz + (A.Wx * ray - A.Wy * rax));
                var vt1 = dvx * t1x + dvy * t1y + dvz * t1z;
                var vt2 = dvx * t2x + dvy * t2y + dvz * t2z;
                var ti1 = Ld(ref P, PTi1); var ti2 = Ld(ref P, PTi2);
                var tm1 = Ld(ref P, PTm1); var tm2 = Ld(ref P, PTm2);
                var n1 = ti1 - tm1 * vt1;
                var n2 = ti2 - tm2 * vt2;
                if ((anchored & valid) != zero)
                {
                    var fax = Ld(ref P, PFAx); var fay = Ld(ref P, PFAy); var faz = Ld(ref P, PFAz);
                    var fbx = Ld(ref P, PFBx); var fby = Ld(ref P, PFBy); var fbz = Ld(ref P, PFBz);
                    var ax = PA.R00 * fax + PA.R01 * fay + PA.R02 * faz;
                    var ay = PA.R10 * fax + PA.R11 * fay + PA.R12 * faz;
                    var az = PA.R20 * fax + PA.R21 * fay + PA.R22 * faz;
                    var bx = PB.R00 * fbx + PB.R01 * fby + PB.R02 * fbz;
                    var by = PB.R10 * fbx + PB.R11 * fby + PB.R12 * fbz;
                    var bz = PB.R20 * fbx + PB.R21 * fby + PB.R22 * fbz;
                    var ex = edx + (bx - ax);
                    var ey = edy + (by - ay);
                    var ez = edz + (bz - az);
                    var g1 = WMax(SoftMath.Min(anchorRate * (ex * t1x + ey * t1y + ez * t1z), maxPush), negMaxPush);
                    var g2 = WMax(SoftMath.Min(anchorRate * (ex * t2x + ey * t2y + ez * t2z), maxPush), negMaxPush);
                    var u1 = ti1 - tm1 * massScaleB * (vt1 + g1) - impulseScaleB * ti1;
                    var u2 = ti2 - tm2 * massScaleB * (vt2 + g2) - impulseScaleB * ti2;
                    n1 = Sel(anchored, u1, n1);
                    n2 = Sel(anchored, u2, n2);
                }
                var limit = mu * Ld(ref P, PNi);
                var l2 = n1 * n1 + n2 * n2;
                var over = Vector128.GreaterThan(l2, limit * limit);
                if ((over & valid) != zero)
                {
                    var scale = Sel(Vector128.GreaterThan(l2, zero), limit / SoftMath.Sqrt(l2), zero);
                    n1 = Sel(over, n1 * scale, n1);
                    n2 = Sel(over, n2 * scale, n2);
                    if (!useBias)
                    {
                        ref int slip = ref wideSlip[(slot0 + q) * 4];
                        (Vector128.LoadUnsafe(ref slip) | (over & valid).AsInt32()).StoreUnsafe(ref slip);
                    }
                }
                var d1 = n1 - ti1; var d2 = n2 - ti2;
                St(ref P, PTi1, Sel(valid, n1, ti1));
                St(ref P, PTi2, Sel(valid, n2, ti2));
                ApplyWide(ref A, ref B, valid, rax, ray, raz, rbx, rby, rbz, t1x * d1 + t2x * d2, t1y * d1 + t2y * d2, t1z * d1 + t2z * d2);
            }
        }

        StoreBodies(ref I, IA, A);
        StoreBodies(ref I, IB, B);
    }
}

internal static class WideLaneExtensions
{
    // Lane l of integer field f of a group (I: the group's first integer).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int At(this ref int I, int field, int lane) => Unsafe.Add(ref I, field * 4 + lane);
}
