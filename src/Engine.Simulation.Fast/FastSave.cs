using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Simulation.Fast;

public sealed partial class FastWorld
{
    private static readonly byte[] Magic = "ECSFAST1"u8.ToArray();

    /// <summary>
    /// Everything that decides the next tick: magic ECSFAST1, the contract id, the SHA-256 of the declaration (tables,
    /// columns, initial values, ranges, systems, their lists and chunk sizes), the tick, and per table the count, the
    /// slot generations and rows, the free list, the row order and every column's bits for the live rows (little endian).
    /// Load of these bytes continues with the same bits. Not part of it: thread count, statistics, the log, Previous().
    /// </summary>
    public byte[] Save()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (inStep) throw new FastWorldException("ECS_FAST_IN_STEP", "Save inside Step");
        var contract = Encoding.UTF8.GetBytes(ContractId);
        long size = Magic.Length + 2 + contract.Length + 32 + 8 + 4;
        foreach (var t in tables) size += 12 + 8L * t.SlotHigh + 4L * t.FreeTop + 4L * t.Count * (1 + t.Columns.Length);
        if (size > Array.MaxLength) throw new FastWorldException("ECS_FAST_SAVE_SIZE", $"{size} bytes do not fit one array");
        var b = new byte[size];
        int o = 0;
        Magic.CopyTo(b, o); o += Magic.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), (ushort)contract.Length); o += 2;
        contract.CopyTo(b, o); o += contract.Length;
        fingerprint.CopyTo(b, o); o += 32;
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(o), Tick); o += 8;
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o), tables.Length); o += 4;
        foreach (var t in tables)
        {
            W(b, ref o, t.Count); W(b, ref o, t.SlotHigh); W(b, ref o, t.FreeTop);
            for (int i = 0; i < t.SlotHigh; i++) W(b, ref o, (int)t.Generation[i]);
            for (int i = 0; i < t.SlotHigh; i++) W(b, ref o, t.SlotRow[i]);
            for (int i = 0; i < t.FreeTop; i++) W(b, ref o, t.Free[i]);
            for (int i = 0; i < t.Count; i++) W(b, ref o, t.RowSlot[i]);
            foreach (var c in t.Columns) { var cur = c.Cur; for (int i = 0; i < t.Count; i++) W(b, ref o, cur[i]); }
        }
        return b;
    }

    private static void W(byte[] b, ref int o, int v) { BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o), v); o += 4; }

    /// <summary>Replaces the whole state with a Save of a world of the same declaration. Every check runs before
    /// anything changes (ECS_FAST_SAVE_*): a rejected Load keeps the old state. The log restarts (readers rebuild) and
    /// Previous() equals Current() until the next Step.</summary>
    public void Load(ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (inStep) throw new FastWorldException("ECS_FAST_IN_STEP", "Load inside Step");
        int o = 0;
        if (data.Length < Magic.Length + 2 || !data[..Magic.Length].SequenceEqual(Magic)) throw new FastWorldException("ECS_FAST_SAVE_MAGIC", "not a fast ECS save (magic ECSFAST1)");
        o = Magic.Length;
        int clen = BinaryPrimitives.ReadUInt16LittleEndian(data[o..]); o += 2;
        if (data.Length < o + clen + 32 + 12) throw Corrupt("header");
        string contract = Encoding.UTF8.GetString(data.Slice(o, clen)); o += clen;
        if (contract != ContractId) throw new FastWorldException("ECS_FAST_SAVE_CONTRACT", $"save contract '{contract}', this world '{ContractId}'");
        if (!data.Slice(o, 32).SequenceEqual(fingerprint)) throw new FastWorldException("ECS_FAST_SAVE_DEFINITION", "the save was made by a world of another declaration (tables, columns, systems or chunk sizes differ)");
        o += 32;
        long tick = BinaryPrimitives.ReadInt64LittleEndian(data[o..]); o += 8;
        if (tick < 0) throw Corrupt("tick");
        if (BinaryPrimitives.ReadInt32LittleEndian(data[o..]) != tables.Length) throw Corrupt("table count"); o += 4;
        // Parse and check every table first.
        var parsed = new (int Count, int SlotHigh, int FreeTop, int Offset)[tables.Length];
        for (int ti = 0; ti < tables.Length; ti++)
        {
            var t = tables[ti];
            if (data.Length < o + 12) throw Corrupt("table header");
            int count = R(data, ref o), high = R(data, ref o), free = R(data, ref o);
            int cap = t.Decl.Capacity;
            if ((uint)count > (uint)cap || (uint)high > (uint)cap || count > high || (uint)free > (uint)high || count + free != high)
                throw Corrupt($"table '{t.Decl.Name}' sizes {count}/{high}/{free} (capacity {cap})");
            long need = 8L * high + 4L * free + 4L * count * (1 + t.Columns.Length);
            if (data.Length - o < need) throw Corrupt($"table '{t.Decl.Name}' is cut");
            parsed[ti] = (count, high, free, o);
            int g = o, sr = o + 4 * high, fr = sr + 4 * high, rs = fr + 4 * free, cols = rs + 4 * count;
            var seen = new byte[high];
            for (int i = 0; i < high; i++)
            {
                if (BinaryPrimitives.ReadInt32LittleEndian(data[(g + 4 * i)..]) == 0) throw Corrupt($"table '{t.Decl.Name}' slot {i} generation 0");
                int row = BinaryPrimitives.ReadInt32LittleEndian(data[(sr + 4 * i)..]);
                if ((uint)row > (uint)count) throw Corrupt($"table '{t.Decl.Name}' slot {i} row {row - 1}");
            }
            for (int i = 0; i < free; i++)
            {
                int s = BinaryPrimitives.ReadInt32LittleEndian(data[(fr + 4 * i)..]);
                if ((uint)s >= (uint)high || seen[s] != 0 || BinaryPrimitives.ReadInt32LittleEndian(data[(sr + 4 * s)..]) != 0) throw Corrupt($"table '{t.Decl.Name}' free slot {s}");
                seen[s] = 1;
            }
            for (int i = 0; i < count; i++)
            {
                int s = BinaryPrimitives.ReadInt32LittleEndian(data[(rs + 4 * i)..]);
                if ((uint)s >= (uint)high || seen[s] != 0 || BinaryPrimitives.ReadInt32LittleEndian(data[(sr + 4 * s)..]) != i + 1) throw Corrupt($"table '{t.Decl.Name}' row {i} slot {s}");
                seen[s] = 2;
            }
            for (int c = 0; c < t.Columns.Length; c++)
            {
                var d = t.Columns[c].Decl;
                if (d.Kind != FastValueKind.Float32) continue;
                for (int i = 0; i < count; i++)
                {
                    int bits = BinaryPrimitives.ReadInt32LittleEndian(data[(cols + 4 * (c * count + i))..]);
                    if ((bits & 0x7F800000) == 0x7F800000) throw new FastWorldException("ECS_FAST_SAVE_NONFINITE", $"'{t.Decl.Name}.{d.Name}' row {i}");
                    float v = BitConverter.Int32BitsToSingle(bits);
                    if (d.HasRange && !(v >= d.Min && v <= d.Max)) throw new FastWorldException("ECS_FAST_SAVE_RANGE", $"'{t.Decl.Name}.{d.Name}' row {i}");
                }
            }
            o += (int)need;
        }
        if (o != data.Length) throw Corrupt($"{data.Length - o} bytes after the last table");
        // Apply.
        for (int ti = 0; ti < tables.Length; ti++)
        {
            var t = tables[ti]; var p = parsed[ti]; int q = p.Offset;
            Array.Clear(t.Generation); Array.Clear(t.SlotRow);
            for (int i = 0; i < p.SlotHigh; i++) t.Generation[i] = (uint)R(data, ref q);
            for (int i = 0; i < p.SlotHigh; i++) t.SlotRow[i] = R(data, ref q);
            for (int i = 0; i < p.FreeTop; i++) t.Free[i] = R(data, ref q);
            for (int i = 0; i < p.Count; i++) t.RowSlot[i] = R(data, ref q);
            foreach (var c in t.Columns)
            {
                c.CurIsA = true; c.PreviousTick = -1;
                for (int i = 0; i < p.Count; i++) { int v = R(data, ref q); c.A[i] = v; c.B[i] = v; }
            }
            t.Count = p.Count; t.SlotHigh = p.SlotHigh; t.FreeTop = p.FreeTop; t.LogWritten = 0;
        }
        Tick = tick;
    }

    private static int R(ReadOnlySpan<byte> d, ref int o) { int v = BinaryPrimitives.ReadInt32LittleEndian(d[o..]); o += 4; return v; }
    private static FastWorldException Corrupt(string what) => new("ECS_FAST_SAVE_CORRUPT", what);

    private static byte[] Fingerprint(FastWorldBuilder b) => SHA256.HashData(Encoding.UTF8.GetBytes(Declaration(b)));

    /// <summary>The canonical text of a declaration (what the Save fingerprint hashes).</summary>
    private static string Declaration(FastWorldBuilder b)
    {
        var s = new StringBuilder(ContractId).Append('\n');
        foreach (var t in b.Tables)
        {
            s.Append("table ").Append(t.Name).Append('\n');
            foreach (var c in t.Columns)
            {
                s.Append(" column ").Append(c.Name).Append(' ').Append((int)c.Kind).Append(' ').Append(c.InitialBits.ToString("x8", CultureInfo.InvariantCulture));
                if (c.HasRange) s.Append(" range ").Append(BitConverter.SingleToInt32Bits(c.Min).ToString("x8", CultureInfo.InvariantCulture)).Append(' ').Append(BitConverter.SingleToInt32Bits(c.Max).ToString("x8", CultureInfo.InvariantCulture));
                s.Append('\n');
            }
        }
        foreach (var y in b.Systems)
        {
            s.Append("system ").Append(y.Name).Append(" table ").Append(y.Table).Append(" chunk ").Append(y.ChunkRows).Append(" reads");
            foreach (var r in y.Reads) s.Append(' ').Append(r.Table).Append('/').Append(r.Index);
            s.Append(" writes");
            foreach (var w in y.Writes) s.Append(' ').Append(w.Table).Append('/').Append(w.Index);
            s.Append('\n');
        }
        return s.ToString();
    }

    /// <summary>The declaration and state as JSON (diagnostics: tables with counts and columns, systems with their
    /// lists, threads, tick, contract, last statistics).</summary>
    public string Describe()
    {
        var c = CultureInfo.InvariantCulture;
        var s = new StringBuilder("{\"contract\":\"").Append(ContractId).Append("\",\"tick\":").Append(Tick.ToString(c)).Append(",\"threads\":").Append(Threads.ToString(c))
            .Append(",\"fingerprint\":\"").Append(Convert.ToHexStringLower(fingerprint)).Append("\",\"tables\":[");
        for (int ti = 0; ti < tables.Length; ti++)
        {
            var t = tables[ti];
            s.Append(ti == 0 ? "" : ",").Append("{\"name\":\"").Append(t.Decl.Name).Append("\",\"count\":").Append(t.Count.ToString(c)).Append(",\"capacity\":").Append(t.Decl.Capacity.ToString(c)).Append(",\"columns\":[");
            for (int ci = 0; ci < t.Columns.Length; ci++)
            {
                var d = t.Columns[ci].Decl;
                s.Append(ci == 0 ? "" : ",").Append("{\"name\":\"").Append(d.Name).Append("\",\"kind\":\"").Append(d.Kind.ToString()).Append("\",\"writer\":")
                    .Append(t.Columns[ci].Writer < 0 ? "null" : "\"" + systems[t.Columns[ci].Writer].Decl.Name + "\"");
                if (d.HasRange) s.Append(",\"min\":").Append(d.Min.ToString("R", c)).Append(",\"max\":").Append(d.Max.ToString("R", c));
                s.Append('}');
            }
            s.Append("]}");
        }
        s.Append("],\"systems\":[");
        for (int k = 0; k < systems.Length; k++)
        {
            var d = systems[k].Decl;
            s.Append(k == 0 ? "" : ",").Append("{\"name\":\"").Append(d.Name).Append("\",\"table\":\"").Append(tables[d.Table].Decl.Name).Append("\",\"chunkRows\":").Append(d.ChunkRows.ToString(c))
                .Append(",\"reads\":[").Append(string.Join(",", d.Reads.Select(r => "\"" + tables[r.Table].Decl.Name + "." + tables[r.Table].Columns[r.Index].Decl.Name + "\"")))
                .Append("],\"writes\":[").Append(string.Join(",", d.Writes.Select(r => "\"" + tables[r.Table].Decl.Name + "." + tables[r.Table].Columns[r.Index].Decl.Name + "\""))).Append("]}");
        }
        var st = LastStatistics;
        s.Append("],\"last\":{\"tick\":").Append(st.Tick.ToString(c)).Append(",\"chunks\":").Append(st.Chunks.ToString(c)).Append(",\"clamped\":").Append(st.Clamped.ToString(c))
            .Append(",\"createsDropped\":").Append(st.CreatesDropped.ToString(c)).Append(",\"destroysIgnored\":").Append(st.DestroysIgnored.ToString(c)).Append("}}");
        return s.ToString();
    }
}
