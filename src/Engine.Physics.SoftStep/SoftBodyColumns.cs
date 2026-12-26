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
    // Sleep (S3, spec §10): 1 while the body's island sleeps; ticks the body has been quiet;
    // the island id (smallest body id of the island) while asleep, else 0.
    internal byte[] Asleep;
    internal int[] Quiet;
    internal uint[] Island;
    // J24: material class of the body for the pair table (SoftWorld.SetPairMaterials); 0 without one. Not saved.
    internal byte[] Material;
    // J24b: collision filter (group, mask) and the sensor flag. Saved in PHYSOFT2.
    internal uint[] Group;
    internal uint[] Mask;
    internal byte[] Sensor;
    // J24b: side count of a cylinder (3..32; 0 for other shapes).
    internal byte[] Segments;
    // J24c: the shape of a convex polyhedron (null for other shapes). Saved in PHYSOFT3.
    internal SoftConvexShape?[] Convex;
    // Spec §20: the shapes of a compound body (null for others) and the pair-key id of its first shape. Saved in PHYSOFT6.
    internal SoftCompoundShape?[] Compound;
    internal uint[] PartFirst;
    internal readonly float[][] F = new float[FloatColumns][];

    internal SoftBodyColumns(int capacity)
    {
        capacity = Math2.Max(capacity, 8);
        Id = new uint[capacity];
        Kind = new byte[capacity];
        Static = new byte[capacity];
        Asleep = new byte[capacity];
        Quiet = new int[capacity];
        Island = new uint[capacity];
        Material = new byte[capacity];
        Group = new uint[capacity];
        Mask = new uint[capacity];
        Sensor = new byte[capacity];
        Segments = new byte[capacity];
        Convex = new SoftConvexShape?[capacity];
        Compound = new SoftCompoundShape?[capacity];
        PartFirst = new uint[capacity];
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
        Array.Resize(ref Asleep, capacity);
        Array.Resize(ref Quiet, capacity);
        Array.Resize(ref Island, capacity);
        Array.Resize(ref Material, capacity);
        Array.Resize(ref Group, capacity);
        Array.Resize(ref Mask, capacity);
        Array.Resize(ref Sensor, capacity);
        Array.Resize(ref Segments, capacity);
        Array.Resize(ref Convex, capacity);
        Array.Resize(ref Compound, capacity);
        Array.Resize(ref PartFirst, capacity);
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
        Array.Copy(source.Asleep, Asleep, n);
        Array.Copy(source.Quiet, Quiet, n);
        Array.Copy(source.Island, Island, n);
        Array.Copy(source.Material, Material, n);
        Array.Copy(source.Group, Group, n);
        Array.Copy(source.Mask, Mask, n);
        Array.Copy(source.Sensor, Sensor, n);
        Array.Copy(source.Segments, Segments, n);
        Array.Copy(source.Convex, Convex, n);
        Array.Copy(source.Compound, Compound, n);
        Array.Copy(source.PartFirst, PartFirst, n);
        for (int c = 0; c < FloatColumns; c++) Array.Copy(source.F[c], F[c], n);
    }

    /// <summary>Resets the world slot at index Count.</summary>
    internal void ClearWorldSlot()
    {
        int w = Count;
        Id[w] = 0;
        Kind[w] = 0;
        Static[w] = 1;
        Asleep[w] = 0;
        Quiet[w] = 0;
        Island[w] = 0;
        Material[w] = 0;
        Group[w] = 1u;
        Mask[w] = uint.MaxValue;
        Sensor[w] = 0;
        Segments[w] = 0;
        Convex[w] = null;
        Compound[w] = null;
        PartFirst[w] = 0;
        for (int c = 0; c < FloatColumns; c++) F[c][w] = 0f;
        F[Qw][w] = 1f;
    }

    // Removes the marked bodies (mark[i] != 0), keeping the order of the rest.
    internal void RemoveMarked(byte[] mark)
    {
        int n = Count, w = 0;
        for (int r = 0; r < n; r++)
        {
            if (mark[r] != 0) continue;
            if (w != r)
            {
                Id[w] = Id[r]; Kind[w] = Kind[r]; Static[w] = Static[r]; Asleep[w] = Asleep[r]; Quiet[w] = Quiet[r]; Island[w] = Island[r]; Material[w] = Material[r];
                Group[w] = Group[r]; Mask[w] = Mask[r]; Sensor[w] = Sensor[r]; Segments[w] = Segments[r]; Convex[w] = Convex[r]; Compound[w] = Compound[r]; PartFirst[w] = PartFirst[r];
                for (int c = 0; c < FloatColumns; c++) F[c][w] = F[c][r];
            }
            w++;
        }
        Count = w;
        ClearWorldSlot();
    }

    /// <summary>Removes the body at <paramref name="index"/> and shifts the later bodies down by one.</summary>
    internal void RemoveAt(int index)
    {
        int tail = Count - index;   // includes the world slot
        Array.Copy(Id, index + 1, Id, index, tail);
        Array.Copy(Kind, index + 1, Kind, index, tail);
        Array.Copy(Static, index + 1, Static, index, tail);
        Array.Copy(Asleep, index + 1, Asleep, index, tail);
        Array.Copy(Quiet, index + 1, Quiet, index, tail);
        Array.Copy(Island, index + 1, Island, index, tail);
        Array.Copy(Material, index + 1, Material, index, tail);
        Array.Copy(Group, index + 1, Group, index, tail);
        Array.Copy(Mask, index + 1, Mask, index, tail);
        Array.Copy(Sensor, index + 1, Sensor, index, tail);
        Array.Copy(Segments, index + 1, Segments, index, tail);
        Array.Copy(Convex, index + 1, Convex, index, tail);
        Array.Copy(Compound, index + 1, Compound, index, tail);
        Array.Copy(PartFirst, index + 1, PartFirst, index, tail);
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
