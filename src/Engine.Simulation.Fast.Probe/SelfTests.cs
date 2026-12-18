using System.Security.Cryptography;
using Engine.Simulation.Fast;
using Samples.FastBoids;

namespace Engine.Simulation.Fast.Probe;

/// <summary>Self tests of the fast path. Writes selftest-&lt;runtime&gt;.txt (one line per check) and returns 0 when all pass.</summary>
internal static class SelfTests
{
    private static readonly List<string> Lines = [];
    private static int failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        Lines.Add((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " (" + detail + ")" : ""));
        if (!ok) failures++;
    }

    private static void Expect(string code, string name, Action a)
    {
        try { a(); Check(name + " -> " + code, false, "no error"); }
        catch (FastWorldException e) { Check(name + " -> " + code, e.Code == code, e.Message); }
    }

    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);
        Diagnostics();
        Conversions();
        Discard();
        Ranges();
        Structural();
        MultiSystem();
        SaveLoad();
        Threads();
        Allocation();
        Check("example runs", Example.Run(false) == 0);
        string text = $"runtime {Program.Runtime()} {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\n" + string.Join('\n', Lines) + $"\n{Lines.Count - failures} passed, {failures} failed\n";
        File.WriteAllText(Path.Combine(output, $"selftest-{Program.Runtime()}.txt"), text);
        Console.Write(text);
        return failures == 0 ? 0 : 4;
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed class Mover(FastColumn<float> p, FastColumn<float> v) : IFastSystem
    {
        public int NanAtTick = -1, ThrowAtTick = -1, ReadOther = -1;
        public FastColumn<float> Other;
        public void Run(in FastChunk c)
        {
            var x = c.Read(p); var u = c.Read(v); var o = c.Write(p);
            if (c.Tick + 1 == ThrowAtTick && c.Index == 0) throw new InvalidOperationException("planned");
            if (c.Tick + 1 == ReadOther) c.Read(Other);
            for (int r = 0; r < c.Count; r++) o[r] = x[c.Start + r] + u[c.Start + r];
            if (c.Tick + 1 == NanAtTick && c.Count > 0) o[0] = float.NaN;
        }
    }

    private static (FastWorld World, FastTable T, FastColumn<float> P, FastColumn<float> V, FastColumn<float> Q, Mover M) Small(int n, int threads = 1, int chunk = 4)
    {
        var b = new FastWorldBuilder();
        var t = b.Table("thing", n + 16);
        var p = t.Float("p"); var v = t.Float("v", 1f); var q = t.Float("q");
        var m = new Mover(p, v) { Other = q };
        b.System("move", t.Handle, m, [p, v], [p], chunk);
        var w = b.Build(threads);
        for (int i = 0; i < n; i++) { var e = w.Create(t.Handle); w.Set(e, p, i); }
        return (w, t.Handle, p, v, q, m);
    }

    private static void Diagnostics()
    {
        Expect("ECS_FAST_NAME", "empty table name", () => new FastWorldBuilder().Table("", 1));
        Expect("ECS_FAST_NAME", "duplicate table", () => { var b = new FastWorldBuilder(); b.Table("a", 1); b.Table("a", 1); });
        Expect("ECS_FAST_NAME", "bad column name", () => new FastWorldBuilder().Table("a", 1).Float("x y"));
        Expect("ECS_FAST_NAME", "duplicate column", () => { var t = new FastWorldBuilder().Table("a", 1); t.Float("x"); t.Int("x"); });
        Expect("ECS_FAST_CAPACITY", "capacity 0", () => new FastWorldBuilder().Table("a", 0));
        Expect("ECS_FAST_CAPACITY_MEMORY", "capacity beyond memory", () => { var b = new FastWorldBuilder(); var t = b.Table("a", Array.MaxLength / 4); for (int i = 0; i < 64; i++) t.Float("c" + i); b.Build(); });
        Expect("ECS_FAST_INPUT_NOT_FINITE", "initial NaN", () => new FastWorldBuilder().Table("a", 1).Float("x", float.NaN));
        Expect("ECS_FAST_INPUT_RANGE", "range min > max", () => new FastWorldBuilder().Table("a", 1).Float("x", 1f, 0f, 0f));
        Expect("ECS_FAST_INPUT_RANGE", "initial outside range", () => new FastWorldBuilder().Table("a", 1).Float("x", 0f, 1f, 2f));
        Expect("ECS_FAST_COLUMN_COUNT", "65 columns", () => { var t = new FastWorldBuilder().Table("a", 1); for (int i = 0; i < 65; i++) t.Int("c" + i); });
        Expect("ECS_FAST_WRITE_TABLE", "write another table", () =>
        {
            var b = new FastWorldBuilder(); var a = b.Table("a", 1); var x = a.Float("x"); var c = b.Table("c", 1); c.Float("y");
            b.System("s", c.Handle, new Mover(x, x), [], [x]);
        });
        Expect("ECS_FAST_WRITE_CONFLICT", "two writers", () =>
        {
            var b = new FastWorldBuilder(); var a = b.Table("a", 1); var x = a.Float("x");
            b.System("s1", a.Handle, new Mover(x, x), [], [x]); b.System("s2", a.Handle, new Mover(x, x), [], [x]);
        });
        Expect("ECS_FAST_COLUMN_UNKNOWN", "unknown column", () => { var b = new FastWorldBuilder(); var a = b.Table("a", 1); a.Float("x"); b.System("s", a.Handle, new Mover(default, default), [new FastColumnRef(0, 5)], []); });
        Expect("ECS_FAST_TABLE_UNKNOWN", "unknown table", () => { var b = new FastWorldBuilder(); var a = b.Table("a", 1); var x = a.Float("x"); b.System("s", new FastTable(3), new Mover(x, x), [], []); });
        Expect("ECS_FAST_SYSTEM_NULL", "null system", () => { var b = new FastWorldBuilder(); var a = b.Table("a", 1); b.System("s", a.Handle, null!, [], []); });
        Expect("ECS_FAST_CHUNK_ROWS", "chunk 0", () => { var b = new FastWorldBuilder(); var a = b.Table("a", 1); var x = a.Float("x"); b.System("s", a.Handle, new Mover(x, x), [], [], 0); });
        Expect("ECS_FAST_THREADS", "threads 0", () => { var b = new FastWorldBuilder(); b.Table("a", 1).Float("x"); b.Build(0); });
        Expect("ECS_FAST_BUILT", "builder reused", () => { var b = new FastWorldBuilder(); b.Table("a", 1).Float("x"); b.Build().Dispose(); b.Table("c", 1); });
        Expect("ECS_FAST_COLUMN_UNKNOWN", "table without columns", () => { var b = new FastWorldBuilder(); b.Table("a", 1); b.Build(); });
        var (w, t, p, v, q, m) = Small(8);
        using (w)
        {
            Expect("ECS_FAST_INPUT_NOT_FINITE", "Set NaN", () => w.Set(w.EntityAt(t, 0), p, float.PositiveInfinity));
            Expect("ECS_FAST_COLUMN_KIND", "int column used as float", () => w.Current(new FastColumn<int>(0, 0)));
            var dead = w.EntityAt(t, 7); w.Destroy(dead);
            Expect("ECS_FAST_ENTITY", "stale entity", () => w.Set(dead, p, 1f));
            Expect("ECS_FAST_ROW", "row outside", () => w.EntityAt(t, 99));
            m.ReadOther = 1;
            long tick = w.Tick;
            Expect("ECS_FAST_UNDECLARED_READ", "system reads undeclared", () => w.Step());
            Check("undeclared read discards the tick", w.Tick == tick);
            m.ReadOther = -1;
            while (w.Count(t) < w.Capacity(t)) w.Create(t);
            Expect("ECS_FAST_TABLE_FULL", "create beyond capacity", () => w.Create(t));
            Expect("ECS_FAST_SAVE_MAGIC", "load garbage", () => w.Load(new byte[40]));
            var other = Small(2).World;
            Expect("ECS_FAST_SAVE_DEFINITION", "load another declaration", () =>
            {
                var b = new FastWorldBuilder(); b.Table("thing", 64).Float("p"); using var x = b.Build(); w.Load(x.Save());
            });
            Expect("ECS_FAST_SAVE_NONFINITE", "load NaN bits", () => { var bad = other.Save(); int o = bad.Length - 4; bad[o] = 0; bad[o + 1] = 0; bad[o + 2] = 0xC0; bad[o + 3] = 0x7F; w.Load(bad); });
            Expect("ECS_FAST_SAVE_CORRUPT", "load cut save", () => w.Load(other.Save().AsSpan(0, other.Save().Length - 3)));
            var good = other.Save(); good[11] = (byte)'X';
            Expect("ECS_FAST_SAVE_CONTRACT", "load other contract", () => w.Load(good));
            other.Dispose();
        }
        Expect("ECS_FAST_INPUT_NOT_FINITE", "Q32.32 from NaN", () => FastQ32.FromFloat(float.NaN));
    }

    private static void Conversions()
    {
        Check("Q32 1.0 -> 2^32", FastQ32.FromFloat(1f) == 1L << 32);
        Check("Q32 -2.5", FastQ32.FromFloat(-2.5f) == -(5L << 31));
        Check("Q32 -0 -> 0", FastQ32.FromFloat(-0f) == 0);
        Check("Q32 half away from zero", FastQ32.FromFloat(1.5f / 4294967296f) == 2 && FastQ32.FromFloat(-1.5f / 4294967296f) == -2);
        Check("Q32 just below a half", FastQ32.FromFloat(0.49999997f / 4294967296f) == 0);
        Check("Q32 saturates", FastQ32.FromFloat(3e9f) == long.MaxValue && FastQ32.FromFloat(-3e9f) == long.MinValue);
        Check("float from Q32 1.0", FastQ32.ToFloat(1L << 32) == 1f);
        Check("float from Q32 rounds to even", FastQ32.ToFloat((1L << 32) + 128) == 1f && FastQ32.ToFloat((1L << 32) + 384) == BitConverter.Int32BitsToSingle(0x3F800001 + 0));
        Check("Q32 round trip of floats", FastQ32.ToFloat(FastQ32.FromFloat(0.1f)) == 0.1f && FastQ32.ToFloat(FastQ32.FromFloat(-1234.5678f)) == -1234.5678f);
    }

    private static void Discard()
    {
        var (w, t, p, _, _, m) = Small(10, threads: 3, chunk: 3);
        using (w)
        {
            w.Step();
            var before = w.Save();
            m.NanAtTick = 2;
            Expect("ECS_FAST_INTERNAL_NONFINITE", "NaN written by a system", () => w.Step());
            Check("NaN tick keeps tick 1", w.Tick == 1);
            Check("NaN tick keeps the bytes", w.Save().AsSpan().SequenceEqual(before));
            Check("after a discarded tick Previous == Current", w.Previous(p).SequenceEqual(w.Current(p)));
            m.NanAtTick = -1; m.ThrowAtTick = 2;
            Expect("ECS_FAST_SYSTEM_FAILED", "exception in a system", () => w.Step());
            Check("failed tick keeps the bytes", w.Save().AsSpan().SequenceEqual(before));
            m.ThrowAtTick = -1;
            w.Step();
            Check("the world continues after discarded ticks", w.Tick == 2 && w.Current(p)[3] == 5f);
        }
    }

    private sealed class Push(FastColumn<float> x) : IFastSystem
    {
        public void Run(in FastChunk c) { var o = c.Write(x); for (int r = 0; r < c.Count; r++) o[r] = (c.Start + r) % 2 == 0 ? 1e9f : -1e9f; }
    }

    private static void Ranges()
    {
        var b = new FastWorldBuilder(); var t = b.Table("a", 8); var x = t.Float("x", -10f, 10f, 0f);
        b.System("push", t.Handle, new Push(x), [], [x], 3);
        using var w = b.Build();
        for (int i = 0; i < 8; i++) w.Create(t.Handle);
        w.Step();
        Check("range clamps and counts", w.LastStatistics.Clamped == 8 && w.Current(x)[0] == 10f && w.Current(x)[1] == -10f, $"clamped {w.LastStatistics.Clamped}");
        Expect("ECS_FAST_INPUT_RANGE", "Set outside the range", () => w.Set(w.EntityAt(t.Handle, 0), x, 11f));
    }

    /// <summary>Spawns and despawns from a system: every 3rd row spawns a child, rows with age > 4 die.</summary>
    private sealed class Life(FastTable table, FastColumn<float> pos, FastColumn<int> age) : IFastSystem
    {
        public void Run(in FastChunk c)
        {
            var p = c.Read(pos); var a = c.Read(age); var oa = c.Write(age);
            for (int r = 0; r < c.Count; r++)
            {
                int i = c.Start + r;
                oa[r] = a[i] + 1;
                if (a[i] > 4) c.Destroy(c.Entity(table, i));
                else if (i % 3 == 0) { var n = c.Create(table); n.Set(pos, p[i] + 0.5f); }
            }
        }
    }

    private static (FastWorld, FastTable, FastColumn<float>, FastColumn<int>) LifeWorld(int threads, int capacity = 4096)
    {
        var b = new FastWorldBuilder(); var t = b.Table("life", capacity); var pos = t.Float("pos"); var age = t.Int("age");
        b.System("life", t.Handle, new Life(t.Handle, pos, age), [pos, age], [age], 5);
        var w = b.Build(threads, logCapacity: 1 << 20);
        for (int i = 0; i < 20; i++) { var e = w.Create(t.Handle); w.Set(e, pos, i); }
        return (w, t.Handle, pos, age);
    }

    private static void Structural()
    {
        var (w1, t, pos, _) = LifeWorld(1);
        var (w4, _, _, _) = LifeWorld(4);
        using (w1) using (w4)
        {
            bool same = true;
            for (int i = 0; i < 40; i++) { w1.Step(); w4.Step(); same &= w1.Save().AsSpan().SequenceEqual(w4.Save()); }
            Check("creates and destroys: 1 and 4 threads give the same bytes", same, $"count {w1.Count(t)}");
            // Replaying the log reproduces the row -> slot table.
            var rows = new List<int>();
            for (long s = 0; s < w1.LogWritten(t); s++)
            {
                var e = w1.LogAt(t, s);
                if (e.Type == FastLogEntry.Create) { if (e.Row != rows.Count) { same = false; break; } rows.Add(e.Slot); }
                else if (e.Type == FastLogEntry.Destroy) { if (rows[e.Row] != e.Slot) { same = false; break; } if (e.Row == rows.Count - 1) rows.RemoveAt(e.Row); }
                else if (e.Type == FastLogEntry.Move) { rows[e.Row] = e.Slot; rows.RemoveAt(e.Aux); }
            }
            bool logOk = same && rows.Count == w1.Count(t);
            for (int r = 0; logOk && r < rows.Count; r++) logOk = w1.EntityAt(t, r).Slot == rows[r];
            Check("the structural log replays to the row order", logOk, $"{w1.LogWritten(t)} entries");
            var (wf, tf, _, _) = LifeWorld(2, capacity: 24);
            using (wf)
            {
                long dropped = 0; int most = 0;
                for (int i = 0; i < 12; i++) { wf.Step(); dropped += wf.LastStatistics.CreatesDropped; most = Math.Max(most, wf.Count(tf)); }
                Check("creates beyond capacity are dropped and counted", most <= 24 && dropped > 0, $"dropped {dropped}, most {most}");
            }
        }
    }

    private sealed class AddOne(FastColumn<float> src, FastColumn<float> dst) : IFastSystem
    {
        public void Run(in FastChunk c) { var s = c.Read(src); var o = c.Write(dst); for (int r = 0; r < c.Count; r++) o[r] = s[c.Start + r] + 1f; }
    }

    private static void MultiSystem()
    {
        var b = new FastWorldBuilder(); var t = b.Table("a", 16); var x = t.Float("x"); var y = t.Float("y"); var z = t.Float("z");
        b.System("x", t.Handle, new AddOne(x, x), [x], [x]);
        b.System("y", t.Handle, new AddOne(x, y), [x], [y]);
        b.System("z", t.Handle, new AddOne(y, z), [y], [z]);
        using var w = b.Build(2);
        for (int i = 0; i < 16; i++) w.Create(t.Handle);
        w.Step(); w.Step();
        Check("a later system reads what an earlier system wrote this tick", w.Current(x)[5] == 2f && w.Current(y)[5] == 3f && w.Current(z)[5] == 4f,
            $"{w.Current(x)[5]} {w.Current(y)[5]} {w.Current(z)[5]}");
        Check("Previous is the tick before", w.Previous(x)[5] == 1f && w.Previous(z)[5] == 3f);
        WriteLess();
    }

    // J16b: a system that writes no column (only its Prepare builds scratch others read, e.g. a shared grid).
    private sealed class SumAll(FastColumn<float> src) : IFastSystem
    {
        public float Sum;
        public void Prepare(in FastSystemContext c) { var s = c.Read(src); float a = 0; for (int i = 0; i < s.Length; i++) a += s[i]; Sum = a; }
        public void Run(in FastChunk c) { }
    }

    private sealed class UseSum(SumAll grid, FastColumn<float> dst) : IFastSystem
    {
        public void Run(in FastChunk c) { var o = c.Write(dst); for (int r = 0; r < c.Count; r++) o[r] = grid.Sum; }
    }

    private static void WriteLess()
    {
        var b = new FastWorldBuilder(); var t = b.Table("a", 8); var x = t.Float("x", 2f); var y = t.Float("y");
        var grid = new SumAll(x);
        b.System("grid", t.Handle, grid, [x], []);
        b.System("use", t.Handle, new UseSum(grid, y), [], [y]);
        using var w = b.Build(2);
        for (int i = 0; i < 8; i++) w.Create(t.Handle);
        var before = w.Current(x).ToArray();
        w.Step();
        Check("a system without writes runs (its Prepare feeds a later system)", w.Current(y)[3] == 16f && w.Current(x).SequenceEqual(before) && w.Tick == 1,
            $"y {w.Current(y)[3]}");
    }

    private static void SaveLoad()
    {
        using var a = new Flock(3000, 1, 256);
        using var c = new Flock(3000, 1, 256);
        for (int i = 0; i < 40; i++) { a.Step(); c.Step(); }
        var s = a.World.Save();
        using var b = new Flock(3000, 2, 256);
        b.World.Load(s);
        Check("Save after Load gives the same bytes", b.World.Save().AsSpan().SequenceEqual(s));
        bool same = true;
        for (int i = 0; i < 40; i++) { b.Step(); c.Step(); same &= b.World.Save().AsSpan().SequenceEqual(c.World.Save()); }
        Check("Save -> Load continues with the same bits (40 ticks, 2 threads after 1)", same);
        Expect("ECS_FAST_SAVE_DEFINITION", "load a flock save with another chunk size", () => { using var d = new Flock(3000, 1, 512); d.World.Load(s); });
        var (w, t, p, _, _, _) = Small(5);
        using (w)
        {
            var save = w.Save();
            w.Step(); w.Destroy(w.EntityAt(t, 0)); var e = w.Create(t); w.Set(e, p, 7f);
            w.Load(save);
            Check("Load restores entities, free list and tick", w.Tick == 0 && w.Count(t) == 5 && w.Save().AsSpan().SequenceEqual(save) && w.LogWritten(t) == 0);
        }
    }

    private static void Threads()
    {
        string H(Flock f) => Convert.ToHexStringLower(SHA256.HashData(f.World.Save()));
        using var f1 = new Flock(20000, 1);
        using var f2 = new Flock(20000, 2);
        using var f6 = new Flock(20000, 6);
        bool same = true;
        for (int i = 0; i < 30; i++) { f1.Step(); f2.Step(); f6.Step(); same &= H(f1) == H(f2) && H(f1) == H(f6); }
        Check("flock 20000: 1, 2 and 6 threads give the same bytes every tick (30 ticks)", same);
    }

    private static void Allocation()
    {
        foreach (int threads in new[] { 1, 4 })
        {
            using var f = new Flock(5000, threads);
            for (int i = 0; i < 20; i++) f.Step();
            long a = GC.GetTotalAllocatedBytes(true);
            for (int i = 0; i < 100; i++) f.Step();
            long d = GC.GetTotalAllocatedBytes(true) - a;
            Check($"steady state allocates 0 bytes per tick ({threads} threads)", d == 0, $"{d} bytes in 100 ticks");
        }
        var (w, t, _, _) = LifeWorld(3, capacity: 2000);
        using (w)
        {
            for (int i = 0; i < 80; i++) w.Step();
            long a = GC.GetTotalAllocatedBytes(true);
            for (int i = 0; i < 20; i++) w.Step();
            long d = GC.GetTotalAllocatedBytes(true) - a;
            Check("creates and destroys allocate 0 bytes once buffers have grown", d == 0, $"{d} bytes in 20 ticks, count {w.Count(t)}");
        }
    }
}
