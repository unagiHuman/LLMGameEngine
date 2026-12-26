namespace Engine.Physics.SoftStep;

// S4: body removal in one pass (spec §11.4). RemoveBodies(ids) leaves the same state as RemoveBody
// for each id in turn, in O(bodies + pairs + k log k) instead of O(k (bodies + pairs)). The id
// lookup is kept sorted by insertion and compaction instead of a sort per change.
public sealed partial class SoftWorld
{
    private uint[] removeIds = new uint[16];
    private byte[] removeMark = new byte[16];
    private int[] removeShift = new int[16];

    /// <summary>Removes a body at the tick boundary; its pairs and remembered impulses go with it.</summary>
    public void RemoveBody(uint id) => RemoveBodies([id]);

    /// <summary>
    /// Removes the bodies at the tick boundary, with the same result as <see cref="RemoveBody"/> for each id in
    /// turn. Every id must exist and appear once; otherwise nothing changes.
    /// </summary>
    public void RemoveBodies(ReadOnlySpan<uint> ids)
    {
        if (ids.Length == 0) return;
        var b = bodies;
        int n = b.Count;
        if (removeIds.Length < ids.Length) removeIds = new uint[ids.Length * 2];
        ids.CopyTo(removeIds);
        SoftSort.Sort(removeIds, ids.Length);   // no allocation under NativeAOT (Array.Sort: 48 B)
        if (removeMark.Length < n + 1) { removeMark = new byte[(n + 1) * 2]; removeShift = new int[(n + 1) * 2]; }
        Array.Clear(removeMark, 0, n + 1);
        for (int k = 0; k < ids.Length; k++)
        {
            uint id = removeIds[k];
            if (k > 0 && removeIds[k - 1] == id) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} appears twice in one removal.");
            int index = Find(id);
            if (index < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
            removeMark[index] = 1;
        }
        int count = ids.Length;

        // Wake (spec §10.1): the removed bodies' own islands, the sleeping islands of the bodies they
        // touched, and for a removed static body every sleeping island its box reaches.
        int keyIds = AddRemovedParts(count);   // the pairs name a compound body by its shapes
        wakeCount = 0;
        for (int i = 0; i < n; i++)
            if (removeMark[i] != 0 && b.Asleep[i] != 0) MarkWake(b.Island[i]);
        var c = contacts;
        for (int k = 0; k < c.Count; k++)
        {
            if (c.PointCount[k] == 0) continue;
            ulong key = c.Keys[k];
            uint hiId = (uint)(key >> 32), loId = (uint)key;
            bool hiGone = Array.BinarySearch(removeIds, 0, keyIds, hiId) >= 0, loGone = Array.BinarySearch(removeIds, 0, keyIds, loId) >= 0;
            if (hiGone == loGone) continue;
            int o = FindOwner(hiGone ? loId : hiId);
            if (o >= 0 && b.Asleep[o] != 0) MarkWake(b.Island[o]);
        }
        var f = b.F;
        for (int i = 0; i < n; i++)
        {
            if (removeMark[i] == 0 || b.Static[i] == 0 || !settings.SleepEnabled) continue;
            for (int j = 0; j < n; j++)
            {
                if (b.Asleep[j] == 0 || removeMark[j] != 0) continue;
                if (f[SoftBodyColumns.FatMinX][j] > f[SoftBodyColumns.FatMaxX][i] || f[SoftBodyColumns.FatMaxX][j] < f[SoftBodyColumns.FatMinX][i]
                    || f[SoftBodyColumns.FatMinY][j] > f[SoftBodyColumns.FatMaxY][i] || f[SoftBodyColumns.FatMaxY][j] < f[SoftBodyColumns.FatMinY][i]
                    || f[SoftBodyColumns.FatMinZ][j] > f[SoftBodyColumns.FatMaxZ][i] || f[SoftBodyColumns.FatMaxZ][j] < f[SoftBodyColumns.FatMinZ][i]) continue;
                MarkWake(b.Island[j]);
            }
        }

        RemoveJointsOf(removeIds, count);   // J24d: their joints go (a sleeping partner wakes)

        // Compact the columns (the world slot is cleared again), the pairs, the order and the lookup.
        int shift = 0;
        for (int i = 0; i < n; i++) { removeShift[i] = shift; if (removeMark[i] != 0) shift++; }
        b.RemoveMarked(removeMark);
        c.RemoveIds(removeIds, keyIds);
        DropPartRanges(count);
        int w = 0;
        for (int r = 0; r < n; r++)
        {
            int o = order[r];
            if (removeMark[o] != 0) continue;
            order[w++] = o - removeShift[o];
        }
        w = 0;
        for (int r = 0; r < n; r++)
        {
            int o = lookupIndex[r];
            if (removeMark[o] != 0) continue;
            lookupIds[w] = lookupIds[r];
            lookupIndex[w++] = o - removeShift[o];
        }
        WakeIslands(bodies, wakeIslands.AsSpan(0, wakeCount));
        wakeCount = 0;
    }

    // Inserts the new body (index i, id) into the sorted lookup.
    private void InsertLookup(uint id, int i)
    {
        int n = bodies.Count - 1;   // entries before this body
        if (lookupIds.Length < n + 1) { Array.Resize(ref lookupIds, (n + 1) * 2); Array.Resize(ref lookupIndex, (n + 1) * 2); }
        int lo = 0, hi = n;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (lookupIds[mid] < id) lo = mid + 1; else hi = mid;
        }
        Array.Copy(lookupIds, lo, lookupIds, lo + 1, n - lo);
        Array.Copy(lookupIndex, lo, lookupIndex, lo + 1, n - lo);
        lookupIds[lo] = id;
        lookupIndex[lo] = i;
    }
}
