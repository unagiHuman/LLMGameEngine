using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Engine.Physics.Grains;

public sealed partial class RiceGrainWorld
{
    private bool sphereGridSimdEnabled = true;
    // Owned only by a successful grid.Build immediately surrounding collection.
    // Key's [-1024,1023] cell range and Cell=39321 imply each coordinate has
    // |raw|<2^26. Differences fit Int32 and every three-square sum fits Int64.
    private GrainVector[]? sphereGridPreparedPositions;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long SphereGridDistanceCutoff(long roundedDistance)
        => checked(checked(roundedDistance * S + S / 2) - (roundedDistance & 1));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SphereGridMask4(GrainVector p, GrainVector a, GrainVector b, GrainVector c, GrainVector d, long reach)
    {
        var x = Avx2.Subtract(Vector256.Create(a.XRaw, b.XRaw, c.XRaw, d.XRaw), Vector256.Create(p.XRaw));
        var y = Avx2.Subtract(Vector256.Create(a.YRaw, b.YRaw, c.YRaw, d.YRaw), Vector256.Create(p.YRaw));
        var z = Avx2.Subtract(Vector256.Create(a.ZRaw, b.ZRaw, c.ZRaw, d.ZRaw), Vector256.Create(p.ZRaw));
        var high = Vector256.Create(reach); var low = Vector256.Create(-reach);
        var reject = Avx2.Or(Avx2.CompareGreaterThan(x, high), Avx2.CompareGreaterThan(low, x));
        reject = Avx2.Or(reject, Avx2.Or(Avx2.CompareGreaterThan(y, high), Avx2.CompareGreaterThan(low, y)));
        reject = Avx2.Or(reject, Avx2.Or(Avx2.CompareGreaterThan(z, high), Avx2.CompareGreaterThan(low, z)));
        // Multiply signed even Int32 lanes to four exact Int64 squares. The
        // high half of each Int64 is ignored, including sign-extension bits.
        var square = Avx2.Add(Avx2.Add(Avx2.Multiply(x.AsInt32(), x.AsInt32()),
            Avx2.Multiply(y.AsInt32(), y.AsInt32())), Avx2.Multiply(z.AsInt32(), z.AsInt32()));
        long rounded = GrainScalar.Round(checked(reach * reach));
        reject = Avx2.Or(reject, Avx2.CompareGreaterThan(square, Vector256.Create(SphereGridDistanceCutoff(rounded))));
        // Sign-bit extraction only; no floating arithmetic/conversion.
        return ~(uint)Avx.MoveMask(reject.AsDouble()) & 15u;
    }

    private void AppendSphereGridChain4(GrainVector[] positions, int i, int first, long reach)
    {
        int j = first;
        for (; j >= 0;)
        {
            // A short tail retains the old loop. These link reads are pure and
            // cannot fail for the freshly built grid certified by the receipt.
            int b = grid.Next[j]; if (b < 0) break;
            int c = grid.Next[b]; if (c < 0) break;
            int d = grid.Next[c]; if (d < 0) break;
            int next = grid.Next[d];
            uint hits = SphereGridMask4(positions[i], positions[j], positions[b], positions[c], positions[d], reach);
            while (hits != 0)
            {
                int lane = BitOperations.TrailingZeroCount(hits); hits &= hits - 1;
                int partner = lane switch { 0 => j, 1 => b, 2 => c, _ => d };
                // Capacity and append stay in original ascending chain order.
                if (pairCount == pairs.Length) throw new RigidBodyException("RICE_PAIR_COUNT");
                pairs[pairCount++] = (i, partner);
            }
            j = next;
        }
        for (; j >= 0; j = grid.Next[j])
        AppendSphereGridPair(positions, i, j, reach);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void BuildSphereGridPairsSimd(GrainVector[] positions)
    {
        long reach = Cell;
        for (int i = 0; i < Count; i++)
        {
            var cell = grid.CellOf(positions[i]);
            if (cell.X is >= -1023 and <= 1022 && cell.Y is >= -1023 and <= 1022 && cell.Z is >= -1023 and <= 1022)
            {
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
                    while (firstCandidate >= 0 && firstCandidate <= i) firstCandidate = grid.Next[firstCandidate];
                    sphereGridHeads[slot] = firstCandidate;
                    AppendSphereGridChain4(positions, i, firstCandidate, reach);
                }
            }
            else
            {
                // Preserve boundary Head failures interleaved with pair math.
                for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                for (int j = grid.Head(cell.X + dx, cell.Y + dy, cell.Z + dz); j >= 0; j = grid.Next[j])
                AppendSphereGridPair(positions, i, j, reach);
            }
        }
    }
}
