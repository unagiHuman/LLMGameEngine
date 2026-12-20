using System.Runtime.CompilerServices;
namespace Engine.Physics.SoftStep;

/// <summary>Impulse remembered for one contact point (warm start of the next tick).</summary>
internal struct SoftStoredPoint
{
    internal uint Feature;
    internal float NormalImpulse;
    internal SoftVector3 FrictionImpulse;   // world space, projected onto the new tangents
    internal byte HasAnchor;                // 1: the point stuck last tick; the anchors below hold
    internal SoftVector3 AnchorA, AnchorB;  // friction anchor in the body spaces of A and B
}

/// <summary>
/// Persistent pair list in ascending key order: body/body key = (lower id &lt;&lt; 32) | higher id,
/// plane/body key = (plane id &lt;&lt; 32) | body id. Every pair owns four point slots.
/// This is the part of the contact state that changes the next tick, and it is saved.
/// </summary>
internal sealed class SoftContactSet
{
    internal int Count;
    internal ulong[] Keys = new ulong[64];
    internal byte[] PointCount = new byte[64];
    // S4: the colour the pair was solved in (spec §11.1; NoColor: none). The next tick gives the pair this colour
    // again where it is free, so the solve order stays the same while the contacts do not change.
    internal byte[] Color = new byte[64];
    internal const byte NoColor = 255;
    internal SoftStoredPoint[] Points = new SoftStoredPoint[256];

    internal void Reserve(int count)
    {
        if (count <= Keys.Length) return;
        int capacity = Math2.Max(count, Keys.Length * 2);
        Array.Resize(ref Keys, capacity);
        Array.Resize(ref PointCount, capacity);
        Array.Resize(ref Color, capacity);
        Array.Resize(ref Points, capacity * 4);
    }

    internal void CopyFrom(SoftContactSet source)
    {
        Reserve(source.Count);
        Count = source.Count;
        Array.Copy(source.Keys, Keys, Count);
        Array.Copy(source.PointCount, PointCount, Count);
        Array.Copy(source.Color, Color, Count);
        Array.Copy(source.Points, Points, Count * 4);
    }

    // Removes the pairs with a side among the sorted ids[0..count).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void RemoveIds(uint[] ids, int count)
    {
        int w = 0;
        for (int r = 0; r < Count; r++)
        {
            ulong k = Keys[r];
            if (Array.BinarySearch(ids, 0, count, (uint)(k >> 32)) >= 0 || Array.BinarySearch(ids, 0, count, (uint)k) >= 0) continue;
            if (w != r)
            {
                Keys[w] = k;
                PointCount[w] = PointCount[r];
                Color[w] = Color[r];
                Array.Copy(Points, r * 4, Points, w * 4, 4);
            }
            w++;
        }
        Count = w;
    }

    /// <summary>Drops every pair that names <paramref name="id"/> (body removal), keeping the order.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void RemoveId(uint id)
    {
        int w = 0;
        for (int r = 0; r < Count; r++)
        {
            ulong k = Keys[r];
            if ((uint)(k >> 32) == id || (uint)k == id) continue;
            if (w != r)
            {
                Keys[w] = k;
                PointCount[w] = PointCount[r];
                Color[w] = Color[r];
                Array.Copy(Points, r * 4, Points, w * 4, 4);
            }
            w++;
        }
        Count = w;
    }

    /// <summary>J24d: drops every pair whose high id is in lo..hi-1 (a mesh's triangles), keeping the order.</summary>
    internal void RemoveHighRange(uint lo, uint hi)
    {
        int w = 0;
        for (int r = 0; r < Count; r++)
        {
            ulong k = Keys[r];
            uint high = (uint)(k >> 32);
            if (high >= lo && high < hi) continue;
            if (w != r)
            {
                Keys[w] = k;
                PointCount[w] = PointCount[r];
                Color[w] = Color[r];
                Array.Copy(Points, r * 4, Points, w * 4, 4);
            }
            w++;
        }
        Count = w;
    }

    /// <summary>Total remembered points.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal int TotalPoints()
    {
        int n = 0;
        for (int i = 0; i < Count; i++) n += PointCount[i];
        return n;
    }
}
