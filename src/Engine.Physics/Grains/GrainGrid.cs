namespace Engine.Physics.Grains;

/// <summary>Fixed private hash buckets; stable index order and no per-build allocation.</summary>
internal sealed class GrainGrid(int count, long cellSize)
{
    private readonly long[] keys = new long[8192];
    private readonly int[] heads = new int[8192], stamps = new int[8192];
    internal int[] Next { get; } = new int[count];
    private int generation;
    internal (int X, int Y, int Z) CellOf(GrainVector position) => (Floor(position.XRaw), Floor(position.YRaw), Floor(position.ZRaw));
    private int Floor(long value) => checked((int)(value >= 0 ? value / cellSize : (value + 1) / cellSize - 1));
    private static long Key(int x, int y, int z)
    {
        if (x is < -1024 or > 1023 || y is < -1024 or > 1023 || z is < -1024 or > 1023) throw new RigidBodyException("RICE_GRID_BOUNDS");
        return (x + 1024L) | ((y + 1024L) << 11) | ((z + 1024L) << 22);
    }
    private int Slot(long key)
    {
        int slot = (int)(unchecked((ulong)key * 11400714819323198485UL) >> 51);
        while (stamps[slot] == generation && keys[slot] != key) slot = (slot + 1) & 8191;
        return slot;
    }
    internal void Build(GrainVector[] position)
    {
        if (generation == int.MaxValue) { Array.Clear(stamps); generation = 0; }
        generation++;
        for (int i = position.Length - 1; i >= 0; i--)
        {
            var c = CellOf(position[i]); long key = Key(c.X, c.Y, c.Z); int slot = Slot(key);
            if (stamps[slot] != generation) { stamps[slot] = generation; keys[slot] = key; heads[slot] = -1; }
            Next[i] = heads[slot]; heads[slot] = i;
        }
    }
    internal int Head(int x, int y, int z)
    {
        int slot = Slot(Key(x, y, z)); return stamps[slot] == generation ? heads[slot] : -1;
    }
}
