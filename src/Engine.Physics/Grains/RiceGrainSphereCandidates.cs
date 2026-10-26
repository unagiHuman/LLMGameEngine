namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private int[] sphereGridHeads = [];

    private void BuildSphereGridPairs(GrainVector[] positions)
    {
        if (sphereGridSimdEnabled && SolverMode == RiceSolverMode.SphereAdaptive && System.Runtime.Intrinsics.X86.Avx2.IsSupported
            && ReferenceEquals(positions, sphereGridPreparedPositions) && positions.Length == Count)
        { BuildSphereGridPairsSimd(positions); return; }
        long reach = Cell;
        for (int i = 0; i < Count; i++)
        {
            var cell = grid.CellOf(positions[i]);
            if (cell.X is >= -1023 and <= 1022 && cell.Y is >= -1023 and <= 1022 && cell.Z is >= -1023 and <= 1022)
            {
                // Build inserts descending IDs, so the cell head is its first
                // body in this ascending traversal. That body fills all 27
                // heads once; following bodies advance only the rejected prefix.
                int first = grid.Head(cell.X, cell.Y, cell.Z), offset = first * 27;
                if (first == i)
                {
                    int n = 0;
                    for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                        sphereGridHeads[offset + n++] = grid.Head(cell.X + dx, cell.Y + dy, cell.Z + dz);
                }
                for (int n = 0; n < 27; n++)
                {
                    int slot = offset + n, firstCandidate = sphereGridHeads[slot];
                    // Cell links and this traversal both have ascending IDs.
                    // Preserve the first eligible link, not the enumeration end:
                    // later bodies still need every partner with a larger ID.
                    while (firstCandidate >= 0 && firstCandidate <= i) firstCandidate = grid.Next[firstCandidate];
                    sphereGridHeads[slot] = firstCandidate;
                    for (int j = firstCandidate; j >= 0; j = grid.Next[j])
                        AppendSphereGridPair(positions, i, j, reach);
                }
            }
            else
            {
                // A boundary cell may throw during a later Head lookup. Keep
                // the original interleaving with pair arithmetic/capacity there.
                for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                for (int j = grid.Head(cell.X + dx, cell.Y + dy, cell.Z + dz); j >= 0; j = grid.Next[j])
                    AppendSphereGridPair(positions, i, j, reach);
            }
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void AppendSphereGridPair(GrainVector[] positions, int i, int j, long reach)
    {
        if (j <= i) return;
        var delta = positions[j] - positions[i];
        if (Math.Abs(delta.XRaw) > reach || Math.Abs(delta.YRaw) > reach || Math.Abs(delta.ZRaw) > reach) return;
        if (GrainVector.Dot(delta, delta).Raw > (F(reach) * F(reach)).Raw) return;
        if (pairCount == pairs.Length) throw new RigidBodyException("RICE_PAIR_COUNT");
        pairs[pairCount++] = (i, j);
    }
}
