#nullable disable
using System.Buffers.Binary;
using System.Numerics;
using Engine.Rendering.AudioGraph;

namespace Engine.Assets.WebAudio;

/// <summary>Ogg Vorbis to float samples (Vorbis I specification: floor 1, residues 0, 1 and 2, channel coupling),
/// in C# so that it is the same on every platform. The first Vorbis stream of the file is decoded. Broken data gives
/// <see cref="AudioDecodeException"/>; a packet that ends early keeps what was read, as the specification says.</summary>
internal sealed class OggVorbis
{
    public static (float[][] Channels, double Rate) Decode(byte[] bytes)
    {
        try { return new OggVorbis().Run(bytes); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or InvalidDataException or DivideByZeroException)
        { throw new AudioDecodeException("JS_AUDIO_DECODE_FAILED: Ogg Vorbis " + (e is InvalidDataException ? e.Message : "the data is broken")); }
    }
    private static InvalidDataException Bad(string what) => new(what);

    // ---- Ogg pages to packets

    private struct Packet { public int Start, Length; public long Granule; public bool PageEnd, Last, FirstPage; }
    private byte[] data = [];                       // the packets' bytes, one after the other
    private readonly List<Packet> packets = [];

    private void ReadPages(byte[] b)
    {
        var body = new MemoryStream(b.Length); int start = 0; bool open = false, found = false; uint serial = 0; int audioPages = 0;
        string other = null;
        for (int at = 0; at + 27 <= b.Length;)
        {
            if (b[at] != 'O' || b[at + 1] != 'g' || b[at + 2] != 'g' || b[at + 3] != 'S') { at++; continue; } // find the next page
            int segments = b[at + 26], header = 27 + segments, size = 0;
            if (at + header > b.Length) break;
            for (int i = 0; i < segments; i++) size += b[at + 27 + i];
            if (at + header + size > b.Length) break; // a page that is cut off is dropped whole, as in Chrome
            byte flags = b[at + 5]; long granule = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(at + 6)); uint id = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at + 14));
            int data = at + header, end = Math.Min(data + size, b.Length); at = data + size;
            if (!found)
            {
                var first = b.AsSpan(data, end - data);
                if (first.Length >= 7 && first[0] == 1 && first[1..7].SequenceEqual("vorbis"u8)) { found = true; serial = id; }
                else { if (first.StartsWith("OpusHead"u8)) other = "OPUS"; else if (first.StartsWith("\u007fFLAC"u8)) other = "FLAC"; continue; }
            }
            if (id != serial) continue;
            if ((flags & 1) == 0 && open) { body.SetLength(start); body.Position = start; open = false; } // the continuation is missing
            bool skip = (flags & 1) != 0 && !open; int firstPacket = packets.Count;
            for (int i = 0; i < segments; i++)
            {
                int n = b[at - size - segments + i], take = Math.Clamp(end - data, 0, n);
                if (!skip) { if (take > 0) body.Write(b, data, take); open = true; }
                data += n;
                if (n == 255) continue;
                if (!skip) { packets.Add(new Packet { Start = start, Length = (int)body.Length - start, Granule = -1 }); start = (int)body.Length; }
                skip = false; open = false;
            }
            if (packets.Count > firstPacket)
            {
                if (packets.Count > 3) audioPages++;
                var p = packets[^1]; p.Granule = granule; p.PageEnd = true; p.Last = (flags & 4) != 0; p.FirstPage = audioPages == 1; packets[^1] = p;
            }
            if ((flags & 4) != 0) break; // the end of this stream
        }
        if (!found)
            throw new AudioDecodeException(other == null ? "JS_AUDIO_DECODE_FAILED: no Vorbis stream in the Ogg file"
                : $"JS_AUDIO_FORMAT_UNSUPPORTED_{other}: Ogg {(other == "OPUS" ? "Opus" : "FLAC")} has no decoder in the engine (Ogg Vorbis, WAV, MP3 and AAC/M4A have)");
        data = body.ToArray();
    }

    // ---- Bits, least significant first. Past the end: zeros, and End is set.

    private int bitAt, bitEnd; private bool End; // (of the packet)
    private void Open(in Packet p) { bitAt = p.Start * 8; bitEnd = (p.Start + p.Length) * 8; End = false; }
    private uint Peek32()
    {
        int i = bitAt >> 3; ulong v = 0;
        if (i + 8 <= data.Length) v = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(i));
        else for (int k = 0; i + k < data.Length; k++) v |= (ulong)data[i + k] << (8 * k);
        uint r = (uint)(v >> (bitAt & 7)); int left = bitEnd - bitAt;
        return left >= 32 ? r : left <= 0 ? 0 : r & ((1u << left) - 1);
    }
    private uint Bits(int n)
    {
        if (n == 0) return 0;
        uint v = Peek32(); bitAt += n; if (bitAt > bitEnd) End = true;
        return n == 32 ? v : v & ((1u << n) - 1);
    }
    private int Int(int n) => (int)Bits(n);
    private bool Flag() => Bits(1) != 0;
    private static int Log(int v) => v <= 0 ? 0 : 32 - BitOperations.LeadingZeroCount((uint)v);

    // ---- Setup

    private sealed class Book
    {
        public int Dims, Entries;
        public float[] Vectors;                 // Entries * Dims, or null (scalars only)
        public int[] Fast;                      // next 10 bits: entry << 6 | length, or -1 - node, or int.MinValue (no code)
        public readonly List<int> Tree = [];    // pairs: child for bit 0, bit 1; >= 0 a node, < 0 the entry -1 - v, 0 none
    }
    private sealed class Floor
    {
        public int[] Partitions, ClassDims, ClassBits, MasterBook, X, Order, Low, High; public int[][] SubBooks; public int Multiplier;
    }
    private sealed class Residue { public int Type, Begin, End, Size, Classes, ClassBook; public int[][] Books; }
    private sealed class Mapping { public int[] Magnitude, Angle, Mux, Floor, Residue; }
    private int channels, rate; private readonly int[] blockSize = new int[2];
    private Book[] books; private Floor[] floors; private Residue[] residues; private Mapping[] mappings; private (bool Long, int Mapping)[] modes;

    private void Header(int index, int type)
    {
        if (index >= packets.Count) throw Bad("a header is missing");
        Open(packets[index]);
        if (Int(8) != type) throw Bad("a header is missing");
        foreach (byte c in "vorbis"u8) if (Int(8) != c) throw Bad("a header is missing");
    }

    private void Setup()
    {
        Header(0, 1);
        if (Bits(32) != 0) throw Bad("the version is not 0");
        channels = Int(8); rate = Int(32); Bits(32); Bits(32); Bits(32);
        blockSize[0] = 1 << Int(4); blockSize[1] = 1 << Int(4);
        if (channels == 0 || rate <= 0 || blockSize[0] < 64 || blockSize[1] > 8192 || blockSize[0] > blockSize[1] || !Flag()) throw Bad("the first header is broken");
        Header(1, 3); Header(2, 5);
        books = new Book[Int(8) + 1]; for (int i = 0; i < books.Length; i++) books[i] = ReadBook();
        for (int n = Int(6) + 1; n > 0; n--) if (Int(16) != 0) throw Bad("a time setup is not 0");
        floors = new Floor[Int(6) + 1]; for (int i = 0; i < floors.Length; i++) floors[i] = ReadFloor();
        residues = new Residue[Int(6) + 1];
        for (int i = 0; i < residues.Length; i++)
        {
            var r = residues[i] = new Residue { Type = Int(16), Begin = Int(24), End = Int(24), Size = Int(24) + 1, Classes = Int(6) + 1, ClassBook = BookIndex(Int(8)) };
            if (r.Type > 2) throw Bad("a residue type is not known");
            var cascade = new int[r.Classes]; r.Books = new int[r.Classes][];
            for (int c = 0; c < cascade.Length; c++) { int low = Int(3); cascade[c] = low | (Flag() ? Int(5) << 3 : 0); }
            for (int c = 0; c < cascade.Length; c++) { r.Books[c] = new int[8]; for (int p = 0; p < 8; p++) r.Books[c][p] = (cascade[c] >> p & 1) != 0 ? VectorBook(Int(8)) : -1; }
        }
        mappings = new Mapping[Int(6) + 1];
        for (int i = 0; i < mappings.Length; i++)
        {
            if (Int(16) != 0) throw Bad("a mapping type is not known");
            int submaps = Flag() ? Int(4) + 1 : 1, steps = Flag() ? Int(8) + 1 : 0, bits = Log(channels - 1);
            var m = mappings[i] = new Mapping { Magnitude = new int[steps], Angle = new int[steps], Mux = new int[channels], Floor = new int[submaps], Residue = new int[submaps] };
            for (int s = 0; s < steps; s++)
            {
                m.Magnitude[s] = Int(bits); m.Angle[s] = Int(bits);
                if (m.Magnitude[s] == m.Angle[s] || m.Magnitude[s] >= channels || m.Angle[s] >= channels) throw Bad("a channel coupling is broken");
            }
            if (Int(2) != 0) throw Bad("a mapping is broken");
            if (submaps > 1) for (int c = 0; c < channels; c++) if ((m.Mux[c] = Int(4)) >= submaps) throw Bad("a mapping is broken");
            for (int s = 0; s < submaps; s++) { Bits(8); m.Floor[s] = Int(8); m.Residue[s] = Int(8); if (m.Floor[s] >= floors.Length || m.Residue[s] >= residues.Length) throw Bad("a mapping is broken"); }
        }
        modes = new (bool, int)[Int(6) + 1];
        for (int i = 0; i < modes.Length; i++) { bool l = Flag(); if (Bits(32) != 0) throw Bad("a mode is broken"); int m = Int(8); if (m >= mappings.Length) throw Bad("a mode is broken"); modes[i] = (l, m); }
        if (!Flag() || End) throw Bad("the setup header is broken");
    }
    private int BookIndex(int i) => i < books.Length ? i : throw Bad("a codebook is missing");
    private int VectorBook(int i) => books[BookIndex(i)].Vectors != null ? i : throw Bad("a codebook has no vectors");

    private Book ReadBook()
    {
        if (Int(24) != 0x564342) throw Bad("a codebook is broken");
        var b = new Book { Dims = Int(16), Entries = Int(24) }; var length = new byte[b.Entries];
        if (Flag())
        {
            for (int at = 0, len = Int(5) + 1; at < b.Entries; len++)
            {
                int n = Int(Log(b.Entries - at)); if (at + n > b.Entries || len > 32) throw Bad("a codebook is broken");
                length.AsSpan(at, n).Fill((byte)len); at += n;
            }
        }
        else
        {
            bool sparse = Flag();
            for (int i = 0; i < b.Entries && !End; i++) if (!sparse || Flag()) length[i] = (byte)(Int(5) + 1);
        }
        int lookup = Int(4); if (lookup > 2) throw Bad("a codebook's lookup is not known");
        if (lookup > 0)
        {
            float min = Float(Bits(32)), delta = Float(Bits(32)); int bits = Int(4) + 1; bool sequence = Flag();
            if (b.Dims == 0 || (long)b.Entries * b.Dims > 1 << 24) throw Bad("a codebook is too large");
            int values = b.Entries * b.Dims;
            if (lookup == 1) { values = (int)Math.Floor(Math.Pow(b.Entries, 1.0 / b.Dims)); while (Power(values + 1, b.Dims) <= b.Entries) values++; while (values > 0 && Power(values, b.Dims) > b.Entries) values--; }
            var m = new int[values]; for (int i = 0; i < values; i++) m[i] = Int(bits);
            b.Vectors = new float[b.Entries * b.Dims];
            for (int e = 0; e < b.Entries; e++)
            {
                if (length[e] == 0) continue;
                float last = 0; long div = 1;
                for (int d = 0; d < b.Dims; d++)
                {
                    float v = m[lookup == 1 ? (int)(e / div % values) : e * b.Dims + d] * delta + min + last;
                    if (sequence) last = v;
                    b.Vectors[e * b.Dims + d] = v; if (lookup == 1) div = Math.Min(div * values, int.MaxValue);
                }
            }
        }
        if (End) throw Bad("the setup header is broken");
        Codes(b, length);
        return b;
    }
    private static double Power(int v, int n) => Math.Pow(v, n);
    private static float Float(uint x) { double m = x & 0x1fffff; if ((x & 0x80000000) != 0) m = -m; return (float)Math.ScaleB(m, (int)((x & 0x7fe00000) >> 21) - 788); }

    // The canonical codes: each entry takes the leftmost free leaf of its length.
    private static void Codes(Book b, byte[] length)
    {
        var t = b.Tree; t.Add(0); t.Add(0);
        var free = new uint[33]; int used = 0, only = 0;
        for (int e = 0; e < length.Length; e++)
        {
            int len = length[e]; if (len == 0) continue;
            uint code = free[len], next = code; used++; only = e;
            if (len < 32 && code >> len != 0) throw Bad("a codebook has too many codes");
            for (int j = len; j > 0; j--) { if ((free[j] & 1) != 0) { if (j == 1) free[1]++; else free[j] = free[j - 1] << 1; break; } free[j]++; }
            for (int j = len + 1; j < 33 && free[j] >> 1 == next; j++) { next = free[j]; free[j] = free[j - 1] << 1; }
            int node = 0;
            for (int bit = len - 1; bit >= 0; bit--)
            {
                int slot = node * 2 + (int)(code >> bit & 1);
                if (bit == 0) { t[slot] = -1 - e; break; }
                if (t[slot] < 0) throw Bad("a codebook has too many codes");
                if (t[slot] == 0) { t[slot] = t.Count / 2; t.Add(0); t.Add(0); }
                node = t[slot];
            }
        }
        if (used == 1) t[0] = t[1] = -1 - only; // one code: either bit
        b.Fast = new int[1 << FastBits];
        for (int v = 0; v < b.Fast.Length; v++)
        {
            int node = 0, n = 0;
            for (; n < FastBits; n++) { node = t[node * 2 + (v >> n & 1)]; if (node <= 0) { n++; break; } }
            b.Fast[v] = node < 0 ? -1 - node << 6 | n : node == 0 ? int.MinValue : -1 - node;
        }
    }
    private const int FastBits = 10;

    // An entry, or -1 (no such code, or the packet has ended).
    private int Scalar(Book b)
    {
        uint v = Peek32(); int f = b.Fast[v & ((1 << FastBits) - 1)];
        if (f >= 0) { bitAt += f & 63; f >>= 6; }
        else if (f == int.MinValue) { End = true; return -1; }
        else
        {
            int node = -1 - f, n = FastBits; var t = b.Tree;
            while (true) { node = t[node * 2 + (int)(v >> n & 1)]; n++; if (node < 0) break; if (node == 0 || n == 32) { End = true; return -1; } }
            bitAt += n; f = -1 - node;
        }
        if (bitAt > bitEnd) { End = true; return -1; }
        return f;
    }

    private Floor ReadFloor()
    {
        if (Int(16) != 1) throw new AudioDecodeException("JS_AUDIO_FORMAT_UNSUPPORTED_VORBIS_FLOOR0: this Ogg Vorbis file is from an encoder before Vorbis 1.0 (encode it again)");
        var f = new Floor { Partitions = new int[Int(5)] }; int classes = 0;
        for (int i = 0; i < f.Partitions.Length; i++) classes = Math.Max(classes, (f.Partitions[i] = Int(4)) + 1);
        f.ClassDims = new int[classes]; f.ClassBits = new int[classes]; f.MasterBook = new int[classes]; f.SubBooks = new int[classes][];
        for (int c = 0; c < classes; c++)
        {
            f.ClassDims[c] = Int(3) + 1; f.ClassBits[c] = Int(2);
            if (f.ClassBits[c] > 0) f.MasterBook[c] = BookIndex(Int(8));
            f.SubBooks[c] = new int[1 << f.ClassBits[c]];
            for (int j = 0; j < f.SubBooks[c].Length; j++) { int k = Int(8) - 1; f.SubBooks[c][j] = k < 0 ? -1 : BookIndex(k); }
        }
        f.Multiplier = Int(2) + 1; int bits = Int(4);
        var x = new List<int> { 0, 1 << bits };
        foreach (int c in f.Partitions) for (int j = 0; j < f.ClassDims[c]; j++) x.Add(Int(bits));
        f.X = x.ToArray(); f.Order = new int[f.X.Length]; f.Low = new int[f.X.Length]; f.High = new int[f.X.Length];
        for (int i = 0; i < f.Order.Length; i++) f.Order[i] = i;
        Array.Sort((int[])f.X.Clone(), f.Order);
        for (int i = 1; i < f.Order.Length; i++) if (f.X[f.Order[i]] == f.X[f.Order[i - 1]]) throw Bad("a floor is broken");
        for (int i = 2; i < f.X.Length; i++)
        {
            int lo = 0, hi = 1;
            for (int j = 0; j < i; j++) { if (f.X[j] < f.X[i] && f.X[j] > f.X[lo]) lo = j; if (f.X[j] > f.X[i] && f.X[j] < f.X[hi]) hi = j; }
            f.Low[i] = lo; f.High[i] = hi;
        }
        return f;
    }

    // ---- Audio packets

    private static readonly int[] Ranges = [256, 128, 86, 64];
    private static readonly float[] FloorDb = MakeFloorDb(); // the specification's floor1_inverse_dB_table: 35/64 dB a step up to 1
    private static float[] MakeFloorDb() { var t = new float[256]; for (int i = 0; i < 256; i++) t[i] = (float)Math.Pow(10, (i - 255) * 0.546875 / 20); return t; }

    // The floor's values (after the steps of "amplitude value synthesis") in y, used[i]: a corner of the curve. False: a silent channel.
    private bool ReadFloorValues(Floor f, int[] y, bool[] used)
    {
        if (!Flag()) return false;
        int range = Ranges[f.Multiplier - 1], bits = Log(range - 1), at = 2;
        y[0] = Int(bits); y[1] = Int(bits);
        foreach (int c in f.Partitions)
        {
            int cbits = f.ClassBits[c], v = cbits > 0 ? Scalar(books[f.MasterBook[c]]) : 0;
            for (int j = 0; j < f.ClassDims[c]; j++) { int k = f.SubBooks[c][v & (1 << cbits) - 1]; v >>= cbits; y[at++] = k >= 0 ? Scalar(books[k]) : 0; }
        }
        if (End) return false;
        used[0] = used[1] = true;
        for (int i = 2; i < f.X.Length; i++)
        {
            int lo = f.Low[i], hi = f.High[i], dy = y[hi] - y[lo], off = Math.Abs(dy) * (f.X[i] - f.X[lo]) / (f.X[hi] - f.X[lo]);
            int p = dy < 0 ? y[lo] - off : y[lo] + off, v = y[i], high = range - p, low = p, room = Math.Min(high, low) * 2;
            used[i] = v != 0;
            if (v == 0) { y[i] = p; continue; }
            used[lo] = used[hi] = true;
            y[i] = v >= room ? high > low ? v - low + p : p - v + high - 1 : (v & 1) != 0 ? p - (v + 1) / 2 : p + v / 2;
        }
        return true;
    }

    private static void ApplyFloor(Floor f, int[] y, bool[] used, float[] spectrum, int n)
    {
        int x0 = 0, y0 = y[f.Order[0]] * f.Multiplier;
        for (int k = 1; k <= f.Order.Length; k++)
        {
            int x1, y1;
            if (k == f.Order.Length) { x1 = n; y1 = y0; if (x0 >= n) break; }
            else { int i = f.Order[k]; if (!used[i]) continue; x1 = f.X[i]; y1 = y[i] * f.Multiplier; }
            int dy = y1 - y0, dx = x1 - x0, step = dy / dx, rest = Math.Abs(dy) - Math.Abs(step) * dx, side = dy < 0 ? step - 1 : step + 1, err = 0, v = y0;
            for (int x = x0; x < Math.Min(x1, n); x++)
            {
                if (x > x0) { err += rest; if (err >= dx) { err -= dx; v += side; } else v += step; }
                spectrum[x] *= FloorDb[Math.Clamp(v, 0, 255)];
            }
            x0 = x1; y0 = y1;
        }
    }

    // The residue vectors of the channels of one submap (v[c] null: not decoded), each n long.
    private void ReadResidue(Residue r, float[][] v, int count, int n)
    {
        bool joined = r.Type == 2; int size = joined ? n * count : n, begin = Math.Min(r.Begin, size), end = Math.Min(r.End, size), parts = (end - begin) / r.Size;
        if (joined) { bool any = false; for (int c = 0; c < count; c++) any |= v[c] != null; if (!any) return; }
        int lists = joined ? 1 : count; var book = books[r.ClassBook]; int per = book.Dims;
        if (parts <= 0) return; if (per == 0) throw Bad("a residue is broken");
        if (classes.Length < lists * (parts + per)) classes = new int[lists * (parts + per)];
        int stride = parts + per;
        for (int pass = 0; pass < 8; pass++)
            for (int part = 0; part < parts;)
            {
                if (pass == 0)
                    for (int c = 0; c < lists; c++)
                    {
                        if (!joined && v[c] == null) continue;
                        int e = Scalar(book); if (e < 0) return;
                        for (int i = per - 1; i >= 0; i--) { classes[c * stride + part + i] = e % r.Classes; e /= r.Classes; }
                    }
                for (int i = 0; i < per && part < parts; i++, part++)
                    for (int c = 0; c < lists; c++)
                    {
                        if (!joined && v[c] == null) continue;
                        int k = r.Books[classes[c * stride + part]][pass]; if (k < 0) continue;
                        var b = books[k]; int at = begin + part * r.Size, dims = b.Dims; var vec = b.Vectors;
                        if (r.Type == 0)
                        {
                            int step = r.Size / dims; var to = v[c];
                            for (int j = 0; j < step; j++) { int e = Scalar(b); if (e < 0) return; for (int d = 0; d < dims; d++) to[at + j + d * step] += vec[e * dims + d]; }
                        }
                        else if (!joined)
                        {
                            var to = v[c];
                            for (int j = 0; j < r.Size;) { int e = Scalar(b); if (e < 0) return; e *= dims; for (int d = 0; d < dims && j < r.Size; d++, j++) to[at + j] += vec[e + d]; }
                        }
                        else
                        {
                            int ch = at % count, x = at / count;
                            for (int j = 0; j < r.Size;)
                            {
                                int e = Scalar(b); if (e < 0) return; e *= dims;
                                for (int d = 0; d < dims && j < r.Size; d++, j++) { v[ch][x] += vec[e + d]; if (++ch == count) { ch = 0; x++; } }
                            }
                        }
                    }
            }
    }
    private int[] classes = [];

    /// <summary>The inverse MDCT of n / 2 values into n: y[i] = sum x[k] cos(2 pi / n (i + 1/2 + n/4)(k + 1/2)), by a DCT-IV
    /// made from a complex FFT of n / 4.</summary>
    private sealed class Imdct
    {
        private readonly int m; private readonly AudioFft fft; private readonly float[] cr, ci, pr, pi, re, im, d;
        public Imdct(int n)
        {
            m = n / 2; fft = new AudioFft(m / 2); cr = new float[m / 2]; ci = new float[m / 2]; pr = new float[m / 2]; pi = new float[m / 2]; re = new float[m / 2]; im = new float[m / 2]; d = new float[m];
            for (int i = 0; i < m / 2; i++) { double a = -Math.PI * (4 * i + 1) / (4.0 * m); cr[i] = (float)Math.Cos(a); ci[i] = (float)Math.Sin(a); a = -Math.PI * i / m; pr[i] = (float)Math.Cos(a); pi[i] = (float)Math.Sin(a); }
        }
        public void Run(float[] x, float[] y)
        {
            int h = m / 2;
            for (int i = 0; i < h; i++) { float a = x[2 * i], b = x[m - 1 - 2 * i]; re[i] = a * cr[i] - b * ci[i]; im[i] = a * ci[i] + b * cr[i]; }
            fft.Transform(re, im);
            for (int i = 0; i < h; i++) { float a = re[i], b = im[i]; d[2 * i] = a * pr[i] - b * pi[i]; d[m - 1 - 2 * i] = -(a * pi[i] + b * pr[i]); }
            for (int i = 0; i < h; i++) y[i] = d[i + h];
            for (int i = h; i < 3 * h; i++) y[i] = -d[3 * h - 1 - i];
            for (int i = 3 * h; i < 4 * h; i++) y[i] = -d[i - 3 * h];
        }
    }

    private (float[][], double) Run(byte[] bytes)
    {
        ReadPages(bytes); Setup();
        int big = blockSize[1], maxX = 0; foreach (var f in floors) maxX = Math.Max(maxX, f.X.Length);
        var imdct = new[] { new Imdct(blockSize[0]), new Imdct(big) }; var slope = new float[2][];
        for (int s = 0; s < 2; s++)
        {
            int half = blockSize[s] / 2; slope[s] = new float[half];
            for (int i = 0; i < half; i++) { double a = Math.Sin((i + 0.5) / half * Math.PI / 2); slope[s][i] = (float)Math.Sin(Math.PI / 2 * a * a); }
        }
        float[][] Per(int n) { var r = new float[channels][]; for (int c = 0; c < channels; c++) r[c] = new float[n]; return r; }
        float[][] spectrum = Per(big / 2), tail = Per(big / 2), sound = Per(1 << 16), group = new float[channels][]; var y = new float[big];
        var floorY = new int[channels][]; var corner = new bool[channels][]; bool[] silent = new bool[channels], skip = new bool[channels];
        for (int c = 0; c < channels; c++) { floorY[c] = new int[maxX]; corner[c] = new bool[maxX]; }
        int before = 0, count = 0, modeBits = Log(modes.Length - 1), start = 0; long origin = 0;
        for (int p = 3; p < packets.Count; p++)
        {
            Open(packets[p]);
            if (packets[p].Length > 0 && !Flag() && Int(modeBits) is var mode && mode < modes.Length && !End)
            {
                int s = modes[mode].Long ? 1 : 0, n = blockSize[s], half = n / 2, left = s, right = s; var map = mappings[modes[mode].Mapping];
                if (s == 1) { left = Int(1); right = Int(1); }
                for (int c = 0; c < channels; c++)
                {
                    skip[c] = silent[c] = !ReadFloorValues(floors[map.Floor[map.Mux[c]]], floorY[c], corner[c]);
                    Array.Clear(spectrum[c]);
                }
                for (int i = 0; i < map.Magnitude.Length; i++) if (!skip[map.Magnitude[i]] || !skip[map.Angle[i]]) skip[map.Magnitude[i]] = skip[map.Angle[i]] = false;
                for (int k = 0; k < map.Residue.Length; k++)
                {
                    int g = 0; bool all = residues[map.Residue[k]].Type == 2, any = false;
                    for (int c = 0; c < channels; c++) if (map.Mux[c] == k) { any |= !skip[c]; group[g++] = skip[c] && !all ? null : spectrum[c]; }
                    if (any) ReadResidue(residues[map.Residue[k]], group, g, half);
                }
                for (int i = map.Magnitude.Length - 1; i >= 0; i--)
                {
                    float[] m = spectrum[map.Magnitude[i]], a = spectrum[map.Angle[i]];
                    for (int k = 0; k < half; k++)
                    {
                        float x = m[k], z = a[k];
                        if (x > 0) { if (z > 0) a[k] = x - z; else { a[k] = x; m[k] = x + z; } }
                        else if (z > 0) a[k] = x + z; else { a[k] = x; m[k] = x - z; }
                    }
                }
                int made = before == 0 ? 0 : before / 4 + n / 4, shift = before / 4 - n / 4;
                if (count + made > sound[0].Length) for (int c = 0; c < channels; c++) Array.Resize(ref sound[c], sound[c].Length * 2);
                for (int c = 0; c < channels; c++)
                {
                    if (silent[c]) Array.Clear(y, 0, n);
                    else { ApplyFloor(floors[map.Floor[map.Mux[c]]], floorY[c], corner[c], spectrum[c], half); imdct[s].Run(spectrum[c], y); }
                    float[] l = slope[left], r = slope[right]; int from = n / 4 - l.Length / 2, to = n * 3 / 4 - r.Length / 2;
                    y.AsSpan(0, from).Clear(); for (int i = 0; i < l.Length; i++) y[from + i] *= l[i];
                    for (int i = 0; i < r.Length; i++) y[to + i] *= r[r.Length - 1 - i];
                    y.AsSpan(to + r.Length, n - to - r.Length).Clear();
                    var o = sound[c]; var t = tail[c];
                    for (int i = 0; i < made; i++) { float v = i < before / 2 ? t[i] : 0; int k = i - shift; if (k >= 0) v += y[k]; o[count + i] = float.IsFinite(v) ? v : 0; }
                    y.AsSpan(half, half).CopyTo(t);
                }
                before = n; count += made;
            }
            // Page positions: the end of the last page cuts the sound; the first one says where the sound starts.
            var q = packets[p]; if (!q.PageEnd || q.Granule < 0) continue;
            if (q.FirstPage && !q.Last) { if (q.Granule < count) start = count - (int)q.Granule; else origin = q.Granule - count; }
            if (q.Last) count = (int)Math.Clamp(q.Granule - origin + start, start, count);
        }
        var res = new float[channels][];
        for (int c = 0; c < channels; c++) res[c] = sound[c].AsSpan(start, count - start).ToArray();
        return (res, rate);
    }
}
