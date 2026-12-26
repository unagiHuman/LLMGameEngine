using System.Runtime.CompilerServices;
using System.Diagnostics;

namespace Engine.Physics.SoftStep;

/// <summary>Sleep state of one body (spec §10).</summary>
/// <param name="Asleep">True while the body's island sleeps.</param>
/// <param name="Island">Smallest body id of the sleeping island; 0 while awake or static.</param>
/// <param name="QuietTicks">Ticks the body has been quiet (counts up to the sleep time).</param>
public readonly record struct SoftSleepState(bool Asleep, uint Island, int QuietTicks);

// Islands and sleep (S3, spec §10). Islands are the connected groups of awake dynamic bodies
// joined by this tick's manifolds with at least one point (static bodies and planes do not
// join them); they are found again every tick by a union-find over the awake bodies, so an
// island is always exact and needs no deferred splitting. An island whose bodies have all been
// quiet for the sleep time sleeps as a whole: zero velocity, flag and island id (its smallest
// body id) saved. Sleeping bodies keep their place in the broad-phase order and their fat
// boxes; their pairs with other frozen bodies carry the remembered points unchanged.
public sealed partial class SoftWorld
{
    private int statWokenIslands, statSleptIslands;
    private uint[] wakeIslands = new uint[16];
    private int wakeCount;
    private int[] islandParent = new int[16];
    private int[] islandQuiet = new int[16];
    private uint[] islandMinId = new uint[16];
    // Second set of candidate arrays for the merge with carried pairs (swapped in).
    private ulong[] mergeKeys = new ulong[256];
    private int[] mergeA = new int[256], mergeB = new int[256], mergePlane = new int[256];

    /// <summary>Number of dynamic bodies that are awake (after the last accepted tick or author change).</summary>
    public int AwakeBodyCount => CountAwakeDynamic(bodies);

    /// <summary>Sleep state of a body (static bodies are never asleep).</summary>
    public SoftSleepState GetSleepState(uint id)
    {
        int i = Find(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        return new(bodies.Asleep[i] != 0, bodies.Island[i], bodies.Quiet[i]);
    }

    /// <summary>Copies every body's sleep flag (dense order, 1 = asleep); returns the count.</summary>
    public int CopySleepFlags(Span<byte> asleep)
    {
        int n = Math2.Min(bodies.Count, asleep.Length);
        bodies.Asleep.AsSpan(0, n).CopyTo(asleep);
        return n;
    }

    /// <summary>Wakes the island of a sleeping dynamic body (nothing happens when it is awake).</summary>
    public void WakeBody(uint id) => WakeIndex(Dynamic(id));

    /// <summary>Sets the linear and angular velocity now and wakes the body's island.</summary>
    public void SetVelocity(uint id, SoftVelocity velocity)
    {
        int i = Movable(id);
        if (!velocity.Linear.IsFinite() || !velocity.Angular.IsFinite()) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"body {id}: velocity must be finite.");
        CheckSpeed(id, velocity.Linear, velocity.Angular);
        WakeIndex(i);
        var f = bodies.F;
        f[SoftBodyColumns.Vx][i] = velocity.Linear.X; f[SoftBodyColumns.Vy][i] = velocity.Linear.Y; f[SoftBodyColumns.Vz][i] = velocity.Linear.Z;
        f[SoftBodyColumns.Wx][i] = velocity.Angular.X; f[SoftBodyColumns.Wy][i] = velocity.Angular.Y; f[SoftBodyColumns.Wz][i] = velocity.Angular.Z;
    }

    // Diagnostics of carried pairs (both sides asleep or static): collide at the accepted poses.
    private void AddFrozenPairDiagnostics(List<SoftContactPoint> list)
    {
        var b = bodies;
        int n = b.Count;
        var c = contacts;
        if (c.Count == 0) return;
        bool any = false;
        for (int i = 0; i < n && !any; i++) any = b.Asleep[i] != 0;
        if (!any) return;
        scratch.Reserve(b.Capacity);
        int solved = solvedPairs == c.Count ? solvedPairs : 0;
        ReserveParts(b);
        SoftManifoldOut m = default;
        for (int k = 0; k < c.Count; k++)
        {
            if (c.PointCount[k] == 0 || (k < solved && slotOf[k] >= 0 && solveManifolds[slotOf[k]].Count > 0)) continue;
            ulong key = c.Keys[k];
            uint high = (uint)(key >> 32), low = (uint)key;
            int plane = PairPlane(high);   // J24d: a mesh triangle too
            int ib = FindOwner(low), ia = plane != -1 ? n : FindOwner(high);
            if (ia < 0 || ib < 0) continue;
            bool frozenA = ia == n || b.Static[ia] != 0 || b.Asleep[ia] != 0, frozenB = b.Static[ib] != 0 || b.Asleep[ib] != 0;
            if (!frozenA || !frozenB) continue;
            if (ia < n) { scratch.Shape[ia] = ShapeAt(b, ia); if (b.Compound[ia] is not null) PlaceParts(b, ia, scratch.Shape[ia].Rotation); }
            scratch.Shape[ib] = ShapeAt(b, ib);
            if (b.Compound[ib] is not null) PlaceParts(b, ib, scratch.Shape[ib].Rotation);
            Collide(ShapeOf(b, ia, high), ShapeOf(b, ib, low), plane, settings.SpeculativeDistance, ref m, -1);
            var f = b.F;
            SoftVector3 pa = ia < n ? new(f[SoftBodyColumns.Px][ia], f[SoftBodyColumns.Py][ia], f[SoftBodyColumns.Pz][ia]) : default;
            for (int q = 0; q < m.Count; q++)
            {
                float impulse = 0f;
                for (int r = 0; r < c.PointCount[k]; r++)
                    if (c.Points[k * 4 + r].Feature == m.Feature[q]) { impulse = c.Points[k * 4 + r].NormalImpulse; break; }
                float sep = m.Separation[q];
                list.Add(new(OwnerId(high, out _), OwnerId(low, out _), m.Feature[q], m.Normal, m.Point[q] - pa, sep, impulse, sep > 0f, sep));
            }
        }
    }

    private static SoftShapeInfo ShapeAt(SoftBodyColumns b, int i)
    {
        var f = b.F;
        float hx = f[SoftBodyColumns.HalfX][i], hy = f[SoftBodyColumns.HalfY][i], hz = f[SoftBodyColumns.HalfZ][i];
        return new SoftShapeInfo
        {
            Kind = (SoftShapeKind)b.Kind[i],
            Center = new(f[SoftBodyColumns.Px][i], f[SoftBodyColumns.Py][i], f[SoftBodyColumns.Pz][i]),
            Rotation = SoftMatrix3.FromRotation(Rotation(b, i)),
            Extent = new(hx, hy, hz),
            Segments = b.Segments[i],
            Convex = b.Convex[i],
        };
    }

    // ------------------------------------------------------------------ tick helpers

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool AnyAwakeDynamic(SoftBodyColumns b)
    {
        for (int i = 0; i < b.Count; i++)
            if ((b.Static[i] | b.Asleep[i]) == 0) return true;
        // J24: a moving kinematic body (it can wake sleeping ones)
        var f = b.F;
        for (int i = 0; i < b.Count; i++)
            if (b.Static[i] == 2 && (f[SoftBodyColumns.Vx][i] != 0f || f[SoftBodyColumns.Vy][i] != 0f || f[SoftBodyColumns.Vz][i] != 0f
                || f[SoftBodyColumns.Wx][i] != 0f || f[SoftBodyColumns.Wy][i] != 0f || f[SoftBodyColumns.Wz][i] != 0f)) return true;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int CountAwakeDynamic(SoftBodyColumns b)
    {
        int awake = 0;
        for (int i = 0; i < b.Count; i++)
            if ((b.Static[i] | b.Asleep[i]) == 0) awake++;
        return awake;
    }

    // All dynamic bodies asleep: the state, contacts and broad-phase boxes stay; the tick advances.
    private SoftStepStatistics StepAllAsleep(long t0)
    {
        solvedPairs = 0;
        tick++;
        LastStatistics = new SoftStepStatistics(tick, bodies.Count, contacts.Count, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0f, 0f, 0f,
            0, 0, 0, 0, 0, Stopwatch.GetTimestamp() - t0, 0, 0, 0, 0, 0);
        return LastStatistics;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MarkWake(uint island)
    {
        for (int k = 0; k < wakeCount; k++) if (wakeIslands[k] == island) return;
        if (wakeCount == wakeIslands.Length) Array.Resize(ref wakeIslands, wakeCount * 2);
        wakeIslands[wakeCount++] = island;
    }

    // Wakes the marked islands in the working copy (within the tick).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void WakeMarked(SoftBodyColumns b, int n)
    {
        SoftSort.Sort(wakeIslands, wakeCount);   // no allocation under NativeAOT (Array.Sort: 48 B)
        statWokenIslands += wakeCount;
        for (int i = 0; i < n; i++)
        {
            if (b.Asleep[i] == 0 || Array.BinarySearch(wakeIslands, 0, wakeCount, b.Island[i]) < 0) continue;
            b.Asleep[i] = 0; b.Quiet[i] = 0; b.Island[i] = 0;
            scratch.Frozen[i] = b.Static[i];
        }
    }

    // Wakes islands of the accepted state (author changes between ticks).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void WakeIslands(SoftBodyColumns b, ReadOnlySpan<uint> islands)
    {
        if (islands.Length == 0) return;
        for (int i = 0; i < b.Count; i++)
        {
            if (b.Asleep[i] == 0) continue;
            uint island = b.Island[i];
            foreach (uint w in islands)
            {
                if (w != island) continue;
                b.Asleep[i] = 0; b.Quiet[i] = 0; b.Island[i] = 0;
                break;
            }
        }
    }

    private void WakeIndex(int i)
    {
        if (bodies.Asleep[i] == 0) return;
        WakeIslands(bodies, [bodies.Island[i]]);
    }

    // Wakes every sleeping island with a body whose fat box overlaps the box (static changes).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void WakeOverlapping(SoftVector3 lo, SoftVector3 hi, int skipIndex)
    {
        var b = bodies;
        var f = b.F;
        List<uint>? islands = null;
        for (int i = 0; i < b.Count; i++)
        {
            if (b.Asleep[i] == 0 || i == skipIndex) continue;
            if (f[SoftBodyColumns.FatMinX][i] > hi.X || f[SoftBodyColumns.FatMaxX][i] < lo.X
                || f[SoftBodyColumns.FatMinY][i] > hi.Y || f[SoftBodyColumns.FatMaxY][i] < lo.Y
                || f[SoftBodyColumns.FatMinZ][i] > hi.Z || f[SoftBodyColumns.FatMaxZ][i] < lo.Z) continue;
            islands ??= [];
            if (!islands.Contains(b.Island[i])) islands.Add(b.Island[i]);
        }
        if (islands is not null) WakeIslands(b, islands.ToArray());
    }

    private int PlaneIndex(uint id)
    {
        for (int p = 0; p < planes.Length; p++) if (planes[p].Id == id) return p;
        return -1;
    }

    // Merges the last tick's pairs whose two sides are frozen (asleep or static; a plane and
    // an asleep body) into the sorted sweep candidates. Both lists are in key order and
    // disjoint (a sweep candidate has an awake body), so the merge is the unique key order.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int MergeCarriedPairs(SoftBodyColumns b, int n, int count)
    {
        var old = contacts;
        if (carriedBlocks == 0) return count;   // no sleeping body (or no previous pair): see SplitCandidates
        // S7: the carried pairs in key order from the blocks that found some (CarriedBlock counts them); none: the
        // candidates stay as they are.
        int carried = 0;
        for (int block = 0; block < carriedBlocks; block++)
        {
            if (carriedCount[block] == 0) continue;
            for (int r = block * CarriedBlock_, e = Math2.Min(r + CarriedBlock_, old.Count); r < e; r++)
                if (carriedA[r] >= 0) carriedList[carried++] = r;
        }
        if (carried == 0) return count;
        int total = count + old.Count;
        if (mergeKeys.Length < total)
        {
            int capacity = total * 2;
            mergeKeys = new ulong[capacity]; mergeA = new int[capacity]; mergeB = new int[capacity]; mergePlane = new int[capacity];
        }
        if (candidateKeys.Length < total)
        {
            // Keep the sweep candidates (sorted keys with their slots) while growing.
            int capacity = total * 2;
            Array.Resize(ref candidateKeys, capacity);
            Array.Resize(ref candidateA, capacity);
            Array.Resize(ref candidateB, capacity);
            Array.Resize(ref candidatePlane, capacity);
            Array.Resize(ref candidateSort, capacity);
        }
        // The merged candidates are in order (candidateSort is the identity after MergePart): each carried pair goes
        // before the first candidate with a larger key, and the runs between them are copied whole.
        int w = 0, k = 0;
        for (int j = 0; j < carried; j++)
        {
            int r = carriedList[j];
            ulong key = old.Keys[r];
            int lo = k, hi = count;
            while (lo < hi) { int mid = (lo + hi) >>> 1; if (candidateKeys[mid] < key) lo = mid + 1; else hi = mid; }
            if (lo < count && candidateKeys[lo] == key) throw new InvalidOperationException("SoftStep carried pair is also a sweep candidate.");
            Run(k, lo - k);
            k = lo;
            mergeKeys[w] = key; mergeA[w] = carriedA[r]; mergeB[w] = carriedB[r]; mergePlane[w] = carriedPlane[r];
            w++;
        }
        Run(k, count - k);
        (candidateKeys, mergeKeys) = (mergeKeys, candidateKeys);
        (candidateA, mergeA) = (mergeA, candidateA);
        (candidateB, mergeB) = (mergeB, candidateB);
        (candidatePlane, mergePlane) = (mergePlane, candidatePlane);
        if (candidateSort.Length < candidateKeys.Length)
        {
            candidateSort = new int[candidateKeys.Length];
            for (int q = 0; q < w; q++) candidateSort[q] = q;
        }
        else for (int q = count; q < w; q++) candidateSort[q] = q;
        return w;

        void Run(int from, int length)
        {
            Array.Copy(candidateKeys, from, mergeKeys, w, length);
            Array.Copy(candidateA, from, mergeA, w, length);
            Array.Copy(candidateB, from, mergeB, w, length);
            Array.Copy(candidatePlane, from, mergePlane, w, length);
            w += length;
        }
    }

    // End of tick: quiet counters, islands of the awake bodies, and islands that fall asleep.
    // Returns the number of awake dynamic bodies.
    // S7 (spec §16): the per-tick sleep values for the workers, and the arrays they write.
    private bool sleepTick;
    private int sleepNeed;
    private float sleepSpeed2;
    private byte[] sleepReady = new byte[16], sleepTaint = new byte[16];
    private int[] sleepEdgeA = new int[256], sleepEdgeB = new int[256], sleepEdgeBlock = new int[16];

    private void BeginSleep(int n)
    {
        sleepTick = settings.SleepEnabled;
        if (!sleepTick) return;
        float s = settings.SleepSpeed;
        sleepSpeed2 = s * s;
        float ticksF = settings.SleepTime * settings.TickRate;
        int need = (int)ticksF;
        if ((float)need < ticksF) need++;
        if (need < 1) need = 1;
        sleepNeed = need;
        if (sleepReady.Length < n + 1) { sleepReady = new byte[(n + 1) * 2]; sleepTaint = new byte[(n + 1) * 2]; }
        sleepReady[n] = 0;   // the world slot
    }

    // The edge lists of this tick's solve positions (ColorPairs, one worker).
    private void ReserveSleepEdges(int solved)
    {
        if (!sleepTick) return;
        int blocks = Blocks(solved, PairBlock);
        if (sleepEdgeA.Length < blocks * PairBlock) { sleepEdgeA = new int[blocks * PairBlock * 2]; sleepEdgeB = new int[blocks * PairBlock * 2]; }
        if (sleepEdgeBlock.Length < blocks) sleepEdgeBlock = new int[blocks * 2];
    }

    // Quiet counters of bodies start..end-1 (after their final velocities): ready = quiet for the sleep time.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void QuietBlock(SoftBodyColumns b, int start, int end)
    {
        var f = b.F;
        byte[] frozen = scratch.Frozen;
        float[] radius = scratch.Radius;
        float s2 = sleepSpeed2;
        int need = sleepNeed;
        for (int i = start; i < end; i++)
        {
            sleepTaint[i] = 0;
            if (frozen[i] != 0) { sleepReady[i] = 0; continue; }
            float vx = f[SoftBodyColumns.Vx][i], vy = f[SoftBodyColumns.Vy][i], vz = f[SoftBodyColumns.Vz][i];
            float wx = f[SoftBodyColumns.Wx][i], wy = f[SoftBodyColumns.Wy][i], wz = f[SoftBodyColumns.Wz][i];
            float r = radius[i];
            bool quiet = vx * vx + vy * vy + vz * vz <= s2 && (wx * wx + wy * wy + wz * wz) * (r * r) <= s2;
            b.Quiet[i] = quiet ? (b.Quiet[i] < need ? b.Quiet[i] + 1 : need) : 0;
            sleepReady[i] = b.Quiet[i] >= need ? (byte)1 : (byte)0;
        }
    }

    // Solve positions blk*PairBlock..end-1: manifolds with points between two moving bodies. Both ready: an edge of
    // this block's list. Otherwise a ready side is marked (its island stays awake). Every mark writes 1.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SleepEdges(int blk, int end)
    {
        byte[] frozen = scratch.Frozen;
        int start = blk * PairBlock, count = 0;
        for (int i = start; i < end; i++)
        {
            ref readonly SoftSolverManifold m = ref solveManifolds[i];
            if (m.Count == 0) continue;
            int a = m.A, c = m.B;
            if (frozen[a] != 0 || frozen[c] != 0) continue;
            byte ra = sleepReady[a], rc = sleepReady[c];
            if ((ra & rc) != 0) { sleepEdgeA[start + count] = a; sleepEdgeB[start + count] = c; count++; }
            else
            {
                if (ra != 0) sleepTaint[a] = 1;
                if (rc != 0) sleepTaint[c] = 1;
            }
        }
        sleepEdgeBlock[blk] = count;
    }

    // S7: an island (bodies joined by this tick's manifolds with points; frozen bodies do not join) sleeps when every
    // body in it is ready. The islands of the ready bodies (joined by their edges) that no body marked are exactly
    // those: a marked one touches a body that is not ready, and an unmarked one has no other contact.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int UpdateSleep(SoftBodyColumns b, int n)
    {
        var f = b.F;
        if (islandParent.Length < n)
        {
            int capacity = n * 2;
            islandParent = new int[capacity]; islandQuiet = new int[capacity]; islandMinId = new uint[capacity];
        }
        byte[] frozen = scratch.Frozen;
        for (int i = 0; i < n; i++)
        {
            islandParent[i] = i;
            islandQuiet[i] = 0;   // here: 1 when a body of the island is marked
            islandMinId[i] = b.Id[i];
        }
        // Union of the edges (the larger root joins the smaller).
        for (int blk = 0, blocks = Blocks(colorStart[MaxColors + 1], PairBlock); blk < blocks; blk++)
        {
            for (int j = blk * PairBlock, e = j + sleepEdgeBlock[blk]; j < e; j++)
            {
                int ra = Root(sleepEdgeA[j]), rb = Root(sleepEdgeB[j]);
                if (ra == rb) continue;
                if (ra < rb) islandParent[rb] = ra; else islandParent[ra] = rb;
            }
        }
        if (jointTick) JointSleepEdges();   // J24d: joints join islands like contacts
        for (int i = 0; i < n; i++)
        {
            if (sleepReady[i] == 0) continue;
            int root = Root(i);
            if (b.Id[i] < islandMinId[root]) islandMinId[root] = b.Id[i];
            if (sleepTaint[i] != 0) islandQuiet[root] = 1;
        }
        int awake = 0;
        for (int i = 0; i < n; i++)
        {
            if (frozen[i] != 0) continue;
            if (sleepReady[i] == 0) { awake++; continue; }
            int root = Root(i);
            if (islandQuiet[root] != 0) { awake++; continue; }
            if (root == i) statSleptIslands++;
            b.Asleep[i] = 1;
            b.Island[i] = islandMinId[root];
            f[SoftBodyColumns.Vx][i] = 0f; f[SoftBodyColumns.Vy][i] = 0f; f[SoftBodyColumns.Vz][i] = 0f;
            f[SoftBodyColumns.Wx][i] = 0f; f[SoftBodyColumns.Wy][i] = 0f; f[SoftBodyColumns.Wz][i] = 0f;
        }
        return awake;

        int Root(int x)
        {
            while (islandParent[x] != x)
            {
                islandParent[x] = islandParent[islandParent[x]];
                x = islandParent[x];
            }
            return x;
        }
    }
}
