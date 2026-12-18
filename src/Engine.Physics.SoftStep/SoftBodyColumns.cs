namespace Engine.Physics.SoftStep;

/// <summary>
/// Structure-of-arrays body storage. Bodies keep insertion order (dense index = rank);
/// removal compacts and keeps the order, so the order is a function of the saved list.
/// Slot <see cref="Count"/> is the static "world" body used by planes: zero velocity,
/// zero inverse mass and inertia, identity rotation.
/// </summary>
internal sealed class SoftBodyColumns
{
    // Float column indices.
    internal const int HalfX = 0, HalfY = 1, HalfZ = 2, Mass = 3, InvMass = 4, InvIx = 5, InvIy = 6, InvIz = 7, Friction = 8, Restitution = 9;
    internal const int Px = 10, Py = 11, Pz = 12, Qx = 13, Qy = 14, Qz = 15, Qw = 16, Vx = 17, Vy = 18, Vz = 19, Wx = 20, Wy = 21, Wz = 22;
    internal const int Fx = 23, Fy = 24, Fz = 25, Tx = 26, Ty = 27, Tz = 28;
    internal const int FatMinX = 29, FatMinY = 30, FatMinZ = 31, FatMaxX = 32, FatMaxY = 33, FatMaxZ = 34;
    internal const int RollingResistance = 35;
    internal const int FloatColumns = 36;

    internal int Count;
    internal uint[] Id;
    internal byte[] Kind;
    internal byte[] Static;
    internal readonly float[][] F = new float[FloatColumns][];

    internal SoftBodyColumns(int capacity)
    {
        capacity = Math2.Max(capacity, 8);
        Id = new uint[capacity];
        Kind = new byte[capacity];
        Static = new byte[capacity];
        for (int c = 0; c < FloatColumns; c++) F[c] = new float[capacity];
    }

    internal int Capacity => Id.Length;

    /// <summary>Makes room for <paramref name="count"/> bodies plus the world slot.</summary>
    internal void Reserve(int count)
    {
        int need = count + 1;
        if (need <= Id.Length) return;
        int capacity = Math2.Max(need, Id.Length * 2);
        Array.Resize(ref Id, capacity);
        Array.Resize(ref Kind, capacity);
        Array.Resize(ref Static, capacity);
        for (int c = 0; c < FloatColumns; c++) Array.Resize(ref F[c], capacity);
    }

    /// <summary>Copies the first Count + 1 slots of <paramref name="source"/>.</summary>
    internal void CopyFrom(SoftBodyColumns source)
    {
        Reserve(source.Count);
        int n = source.Count + 1;
        Count = source.Count;
        Array.Copy(source.Id, Id, n);
        Array.Copy(source.Kind, Kind, n);
        Array.Copy(source.Static, Static, n);
        for (int c = 0; c < FloatColumns; c++) Array.Copy(source.F[c], F[c], n);
    }

    /// <summary>Resets the world slot at index Count.</summary>
    internal void ClearWorldSlot()
    {
        int w = Count;
        Id[w] = 0;
        Kind[w] = 0;
        Static[w] = 1;
        for (int c = 0; c < FloatColumns; c++) F[c][w] = 0f;
        F[Qw][w] = 1f;
    }

    /// <summary>Removes the body at <paramref name="index"/> and shifts the later bodies down by one.</summary>
    internal void RemoveAt(int index)
    {
        int tail = Count - index;   // includes the world slot
        Array.Copy(Id, index + 1, Id, index, tail);
        Array.Copy(Kind, index + 1, Kind, index, tail);
        Array.Copy(Static, index + 1, Static, index, tail);
        for (int c = 0; c < FloatColumns; c++) Array.Copy(F[c], index + 1, F[c], index, tail);
        Count--;
        ClearWorldSlot();
    }
}

/// <summary>Integer helpers (the float ones are in SoftMath).</summary>
internal static class Math2
{
    internal static int Max(int a, int b) => a > b ? a : b;
    internal static int Min(int a, int b) => a < b ? a : b;
}
