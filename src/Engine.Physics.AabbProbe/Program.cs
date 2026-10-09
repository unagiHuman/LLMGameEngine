using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Physics;

namespace Engine.Physics.AabbProbe;

internal static unsafe class Program
{
    private const int WarmCalls = 10_000, SampleCount = 32;
    private static long s_resultSink;
    private static void Require(bool value, string name)
    { if (!value) throw new InvalidOperationException("aabb-probe: " + name); }
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string? mode = null, output = null, library = null, runtime = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (i + 1 >= args.Length) throw new ArgumentException("Incomplete AABB probe option.");
            switch (args[i])
            {
                case "--case": mode = args[++i]; break;
                case "--output": output = args[++i]; break;
                case "--native-library": library = args[++i]; break;
                case "--runtime": runtime = args[++i]; break;
                default: throw new ArgumentException("Unknown AABB probe option: " + args[i]);
            }
        }
        if (output is null || !Path.IsPathFullyQualified(output) || Path.Exists(output))
            throw new ArgumentException("Use an absolute new --output directory.");
        string actualRuntime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
        Require(runtime == actualRuntime, "requested-runtime-matches-product");
        if (mode == "capabilities")
        {
            Directory.CreateDirectory(output);
            Write(output, writer => { Header(writer, actualRuntime); Capabilities(writer, null); });
            return 0;
        }
        if (library is null || !Path.IsPathFullyQualified(library) || !File.Exists(library))
            throw new ArgumentException("Use an absolute --native-library DLL.");
        Require(Vector256.IsHardwareAccelerated && Avx2.IsSupported,
            "host-supports-avx2-target-before-native-library-load");
        var native = new NativeApi(library);
        Require((native.Capabilities() & 7) == 7,
            "explicit-avx2-target-all-three-widths-available");
        switch (mode)
        {
            case "verify": Verify(output, actualRuntime, native); break;
            case "cost": Cost(output, actualRuntime, native); break;
            default: throw new ArgumentException("Use --case capabilities|verify|cost.");
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Bounds(long MinX, long MinY, long MinZ, long MaxX, long MaxY, long MaxZ);

    private sealed class Data
    {
        internal readonly Bounds[] Rows;
        internal readonly long[][] Columns;
        internal readonly long[] Query;
        internal readonly byte[] Hits;
        internal readonly byte[] Expected;
        internal readonly string Name;
        internal readonly int ExpectedCount;
        internal int Count => Rows.Length;
        internal Data(string name, Bounds[] rows, long[]? query = null)
        {
            Name = name; Rows = rows; Query = query ?? [-16, -16, -16, 16, 16, 16];
            Columns = Enumerable.Range(0, 6).Select(_ => new long[rows.Length]).ToArray();
            Hits = new byte[rows.Length + 4]; Array.Fill(Hits, (byte)0xa5);
            Expected = new byte[rows.Length]; Pack();
            for (int i = 0; i < rows.Length; i++)
            {
                Bounds b = rows[i];
                // Independent scalar oracle: no shared kernel, SIMD, or tree.
                Expected[i] = (byte)(b.MinX <= Query[3] && Query[0] <= b.MaxX
                    && b.MinY <= Query[4] && Query[1] <= b.MaxY
                    && b.MinZ <= Query[5] && Query[2] <= b.MaxZ ? 1 : 0);
                ExpectedCount += Expected[i];
            }
        }
        internal void Pack()
        {
            for (int i = 0; i < Rows.Length; i++)
            {
                Bounds b = Rows[i]; Columns[0][i] = b.MinX; Columns[1][i] = b.MinY; Columns[2][i] = b.MinZ;
                Columns[3][i] = b.MaxX; Columns[4][i] = b.MaxY; Columns[5][i] = b.MaxZ;
            }
        }
        internal int Direct(AabbKernelMode mode, int start, int count, int? outputLength = null) => AabbBatchKernel.Scan(
            Columns[0].AsSpan(start, count), Columns[1].AsSpan(start, count), Columns[2].AsSpan(start, count),
            Columns[3].AsSpan(start, count), Columns[4].AsSpan(start, count), Columns[5].AsSpan(start, count),
            Query[0], Query[1], Query[2], Query[3], Query[4], Query[5], Hits.AsSpan(start, outputLength ?? count), mode);
        internal bool Correct() => Hits.AsSpan(0, Count).SequenceEqual(Expected)
            && Hits.AsSpan(Count).IndexOfAnyExcept((byte)0xa5) < 0;
        internal string InputHash()
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(Rows.AsSpan()));
            foreach (long[] column in Columns) hash.AppendData(MemoryMarshal.AsBytes(column.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(Query.AsSpan()));
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
    }

    private static Data Fixture(string name, int count)
    {
        var rows = new Bounds[count];
        for (int i = 0; i < count; i++)
            rows[i] = name == "early-reject"
                ? ((i & 63) == 0 ? new(-8, -8, -8, 8, 8, 8) : new(64 + i, -8, -8, 65 + i, 8, 8))
                : ((i & 31) == 0 ? new(-8, -8, 64, 8, 8, 65) : new(-8, -8, -8, 8, 8, 8));
        return new(name, rows);
    }

    private sealed class NativeApi
    {
        // Deliberately retained for process lifetime. NativeAOT library unload
        // is unsupported; there is no NativeLibrary.Free or finalizer.
        private readonly nint _handle;
        private readonly delegate* unmanaged[Cdecl]<int> _capabilities;
        private readonly delegate* unmanaged[Cdecl]<long> _allocated;
        private readonly delegate* unmanaged[Cdecl]<int, int> _collections;
        internal readonly delegate* unmanaged[Cdecl]<int, int, long*, long*, long*, long*, long*, long*, long*, byte*, int, int> Scan;
        internal NativeApi(string path)
        {
            _handle = NativeLibrary.Load(path);
            var abi = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(_handle, "aabb_kernel_abi_v1");
            Require(abi() == 1, "native-abi-v1");
            Scan = (delegate* unmanaged[Cdecl]<int, int, long*, long*, long*, long*, long*, long*, long*, byte*, int, int>)NativeLibrary.GetExport(_handle, "aabb_kernel_scan_v1");
            _capabilities = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(_handle, "aabb_kernel_capabilities_v1");
            _allocated = (delegate* unmanaged[Cdecl]<long>)NativeLibrary.GetExport(_handle, "aabb_kernel_allocated_v1");
            _collections = (delegate* unmanaged[Cdecl]<int, int>)NativeLibrary.GetExport(_handle, "aabb_kernel_gc_v1");
        }
        internal int Capabilities() => _capabilities();
        internal long Allocated() => _allocated();
        internal int CollectionCount(int generation) => _collections(generation);
    }

    private sealed class NativeBuffers : IDisposable
    {
        private readonly NativeApi _api;
        private readonly GCHandle[] _pins = new GCHandle[8];
        private readonly nint[] _addresses = new nint[8];
        private readonly int _count;
        internal NativeBuffers(NativeApi api, Data data)
        {
            _api = api; _count = data.Count;
            try
            {
                for (int i = 0; i < 8; i++)
                {
                    _pins[i] = GCHandle.Alloc(i < 6 ? data.Columns[i] : i == 6 ? data.Query : data.Hits, GCHandleType.Pinned);
                    _addresses[i] = _pins[i].AddrOfPinnedObject();
                }
            }
            catch { Dispose(); throw; }
        }
        internal int Call(AabbKernelMode mode, int start, int count, int? outputLength = null) => _api.Scan((int)mode, count,
            (long*)_addresses[0] + start, (long*)_addresses[1] + start, (long*)_addresses[2] + start,
            (long*)_addresses[3] + start, (long*)_addresses[4] + start, (long*)_addresses[5] + start,
            (long*)_addresses[6], (byte*)_addresses[7] + start, outputLength ?? count);
        internal int Alias() => _api.Scan(0, _count, (long*)_addresses[0], (long*)_addresses[1], (long*)_addresses[2],
            (long*)_addresses[3], (long*)_addresses[4], (long*)_addresses[5], (long*)_addresses[6], (byte*)_addresses[5], _count);
        internal int QueryAlias() => _api.Scan(0, _count, (long*)_addresses[0], (long*)_addresses[1], (long*)_addresses[2],
            (long*)_addresses[3], (long*)_addresses[4], (long*)_addresses[5], (long*)_addresses[6], (byte*)_addresses[6], _count);
        internal int NullColumn() => _api.Scan(0, _count, null, (long*)_addresses[1], (long*)_addresses[2],
            (long*)_addresses[3], (long*)_addresses[4], (long*)_addresses[5], (long*)_addresses[6], (byte*)_addresses[7], _count);
        public void Dispose()
        {
            for (int i = 0; i < _pins.Length; i++) if (_pins[i].IsAllocated) { _pins[i].Free(); _pins[i] = default; }
        }
    }

    private sealed class Operation : IDisposable
    {
        internal readonly Data Data;
        internal readonly AabbKernelMode Mode;
        internal readonly bool Dll, Packing, PackOnly;
        internal readonly JobScheduler? Scheduler;
        private readonly NativeBuffers _native;
        private readonly JobGraph? _graph;
        private readonly int[] _counts;
        internal Operation(Data data, AabbKernelMode mode, bool dll, NativeApi native,
            JobScheduler? scheduler = null, bool packing = false, bool packOnly = false)
        {
            Data = data; Mode = mode; Dll = dll; Scheduler = scheduler; Packing = packing; PackOnly = packOnly;
            _native = new(native, data); _counts = new int[scheduler?.WorkerCount ?? 1];
            if (scheduler is not null)
            {
                _graph = new();
                for (int part = 0; part < _counts.Length; part++)
                {
                    int index = part, start = data.Count * part / _counts.Length;
                    int count = data.Count * (part + 1) / _counts.Length - start;
                    _graph.Add(() => _counts[index] = Call(start, count));
                }
            }
        }
        private int Call(int start, int count)
        {
            int result = Dll ? _native.Call(Mode, start, count) : Data.Direct(Mode, start, count);
            if (result < 0) throw new InvalidOperationException("native scan status " + result);
            return result;
        }
        internal int Execute()
        {
            if (Packing || PackOnly) Data.Pack();
            if (PackOnly) return 0;
            if (Scheduler is null) return Call(0, Data.Count);
            Scheduler.Schedule(_graph!).Complete();
            int count = 0; foreach (int result in _counts) count += result; return count;
        }
        public void Dispose() => _native.Dispose();
    }

    private static void Verify(string output, string runtime, NativeApi native)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        foreach (int length in new[] { 0, 1, 2, 3, 4, 5, 7, 8, 9, 15, 16, 17, 64, 4096, 65536 })
        {
            foreach (string scene in new[] { "early-reject", "high-hit" })
            {
                Data data = Fixture(scene, length); string input = data.InputHash();
                using var buffers = new NativeBuffers(native, data);
                for (int mode = 0; mode < 4; mode++)
                {
                    Require(data.Direct((AabbKernelMode)mode, 0, length, data.Hits.Length) == data.ExpectedCount && data.Correct(), "direct-tail-oracle");
                    Array.Fill(data.Hits, (byte)0xa5);
                    Require(buffers.Call((AabbKernelMode)mode, 0, length, data.Hits.Length) == data.ExpectedCount && data.Correct(), "dll-tail-oracle");
                }
                Require(data.InputHash() == input, "input-held");
                hashes.Add(scene + "-" + length, Hash(data.Expected));
            }
            checks.Add("both-fixtures-direct-dll-all-widths-auto-tail-" + length);
        }
        Bounds[] edges = [new(long.MinValue, long.MinValue, long.MinValue, long.MinValue, long.MinValue, long.MinValue),
            new(long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue),
            new(-1, -1, -1, 0, 0, 0), new(0, 0, 0, 1, 1, 1), new(1, -1, -1, 2, 1, 1),
            new(-2, -1, -1, -1, 1, 1), new(-1, 1, -1, 1, 2, 1), new(-1, -2, -1, 1, -1, 1),
            new(-1, -1, 1, 1, 1, 2), new(-1, -1, -2, 1, 1, -1)];
        foreach (long[] query in new long[][] { [-1, -1, -1, 1, 1, 1], [0, 0, 0, 0, 0, 0],
            [long.MinValue, long.MinValue, long.MinValue, long.MaxValue, long.MaxValue, long.MaxValue] })
        {
            Data data = new("edge", edges, query); using var buffers = new NativeBuffers(native, data);
            for (int mode = 0; mode < 4; mode++)
                Require(data.Direct((AabbKernelMode)mode, 0, data.Count) == data.ExpectedCount && data.Correct()
                    && buffers.Call((AabbKernelMode)mode, 0, data.Count) == data.ExpectedCount && data.Correct(), "signed-extremes-closed-faces");
        }
        checks.Add("signed-int64-extremes-touching-six-faces-and-one-unit-misses");
        Data invalid = Fixture("high-hit", 4); using var invalidBuffers = new NativeBuffers(native, invalid);
        bool Reject(Action action) { try { action(); return false; } catch (ArgumentException) { return true; } }
        long[] c = invalid.Columns[0];
        Check(Reject(() => AabbBatchKernel.Scan(c, c.AsSpan(0, 3), c, c, c, c, 0, 0, 0, 0, 0, 0, invalid.Hits, AabbKernelMode.Scalar))
            && invalid.Hits.All(b => b == 0xa5), "managed-length-reject-before-write");
        Check(Reject(() => AabbBatchKernel.Scan(c, c, c, c, c, c, 0, 0, 0, 0, 0, 0, invalid.Hits.AsSpan(0, 3), AabbKernelMode.Scalar))
            && invalid.Hits.All(b => b == 0xa5), "managed-output-short-before-write");
        Check(Reject(() => invalid.Direct((AabbKernelMode)99, 0, 4)) && invalid.Hits.All(b => b == 0xa5), "managed-mode-before-write");
        for (int column = 0; column < 6; column++)
        {
            long[] before = (long[])invalid.Columns[column].Clone();
            Span<byte> alias = MemoryMarshal.AsBytes(invalid.Columns[column].AsSpan());
            bool rejected = false;
            try { AabbBatchKernel.Scan(invalid.Columns[0], invalid.Columns[1], invalid.Columns[2], invalid.Columns[3], invalid.Columns[4], invalid.Columns[5], 0, 0, 0, 0, 0, 0, alias, AabbKernelMode.Scalar); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected && invalid.Columns[column].AsSpan().SequenceEqual(before), "all-input-column-alias-before-write");
        }
        checks.Add("managed-each-of-six-input-aliases-held");
        Check(invalidBuffers.Call((AabbKernelMode)99, 0, 4) == -2 && invalidBuffers.Call(AabbKernelMode.Scalar, 0, 4, 3) == -1
            && invalidBuffers.NullColumn() == -1 && invalid.Hits.All(b => b == 0xa5), "dll-invalid-mode-short-null-before-write");
        long[] aliasBefore = (long[])invalid.Columns[5].Clone();
        Check(invalidBuffers.Alias() == -1 && invalid.Columns[5].AsSpan().SequenceEqual(aliasBefore), "dll-alias-input-held");
        long[] queryBefore = (long[])invalid.Query.Clone();
        Check(invalidBuffers.QueryAlias() == -1 && invalid.Query.AsSpan().SequenceEqual(queryBefore), "dll-query-alias-input-held");
        Check(native.Scan(0, -1, null, null, null, null, null, null, null, null, 0) == -1
            && native.Scan(0, AabbBatchKernel.MaximumCount + 1, null, null, null, null, null, null, null, null, int.MaxValue) == -1,
            "dll-negative-and-maximum-plus-one-null-metadata-reject");
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers);
            foreach (string scene in new[] { "early-reject", "high-hit" })
                foreach (int mode in new[] { 0, 1, 2 }) foreach (bool dll in new[] { false, true })
                {
                    Data data = Fixture(scene, 4099); using var op = new Operation(data, (AabbKernelMode)mode, dll, native, scheduler);
                    Require(op.Execute() == data.ExpectedCount && data.Correct(), "jobs-disjoint-ranges-full-oracle");
                }
            checks.Add("jobs-" + workers + "-disjoint-tail-ranges-direct-dll-three-widths");
        }
        Directory.CreateDirectory(output);
        Write(output, writer =>
        {
            Header(writer, runtime); Capabilities(writer, native);
            writer.WriteNumber("checkCount", checks.Count); writer.WriteStartArray("checks");
            foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            writer.WriteStartObject("resultHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
            writer.WriteString("scope", "Independent six-comparison scalar oracle, exact byte/count outputs, signed extremes/closed touch/tails/empty/Auto, validation and all input aliases before write. DLL validates count maximum before Span construction; valid caller-owned addresses only. Jobs1/2/4 use disjoint output ranges and complete before publication. Same linked kernel in caller and NativeAOT DLL; AVX2-specific win-x64 NativeAOT products. No World/default broadphase promotion, engine regression suite, GPU, or C++.");
        });
    }

    private sealed record Measurement(string Scene, string Kind, string Backend, string Mode, int Count, int Workers,
        int Loops, double Mean, double Median, double P95, double Max, double Wall, long Allocated, int[] Gc,
        long LibraryAllocated, int[] LibraryGc, long Checksum, string ResultHash, string InputHash, int HitCount);

    private static Measurement Measure(Operation op, NativeApi native, string kind)
    {
        int loops = op.Scheduler is null ? op.Data.Count == 64 ? 4096 : op.Data.Count == 4096 ? 64 : 4
            : op.Data.Count == 65536 ? 1 : 16;
        for (int i = 0; i < 8; i++) op.Execute();
        var samples = new double[SampleCount]; int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
        int[] libraryGc = [native.CollectionCount(0), native.CollectionCount(1), native.CollectionCount(2)];
        long libraryAllocation = native.Allocated(), allocation = GC.GetTotalAllocatedBytes(true), checksum = 0;
        long windowStart = Stopwatch.GetTimestamp();
        for (int sample = 0; sample < samples.Length; sample++)
        {
            long start = Stopwatch.GetTimestamp();
            int sum = 0; for (int call = 0; call < loops; call++) sum += op.Execute();
            samples[sample] = Ms(Stopwatch.GetTimestamp() - start) / loops;
            checksum += sum;
        }
        double wall = Ms(Stopwatch.GetTimestamp() - windowStart);
        allocation = GC.GetTotalAllocatedBytes(true) - allocation; libraryAllocation = native.Allocated() - libraryAllocation;
        for (int generation = 0; generation < 3; generation++) { gc[generation] = GC.CollectionCount(generation) - gc[generation]; libraryGc[generation] = native.CollectionCount(generation) - libraryGc[generation]; }
        Volatile.Write(ref s_resultSink, checksum);
        Require(checksum == (op.PackOnly ? 0L : (long)op.Data.ExpectedCount * loops * SampleCount), "measured-count-checksum");
        if (op.PackOnly)
        {
            // Packing output is consumed after the window by the independent
            // scan check; no packing work can be discarded as dead stores.
            Require(op.Data.Direct(AabbKernelMode.Scalar, 0, op.Data.Count) == op.Data.ExpectedCount, "packed-columns-consumed");
        }
        Require(op.Data.Correct(), "measured-final-byte-oracle");
        double mean = samples.Average(); Array.Sort(samples);
        return new(op.Data.Name, kind, op.Dll ? "NativeAOT-DLL" : "Direct", op.PackOnly ? "none" : op.Mode.ToString(), op.Data.Count,
            op.Scheduler?.WorkerCount ?? 0, loops, mean, (samples[15] + samples[16]) / 2, samples[(int)Math.Ceiling(samples.Length * .95) - 1], samples[^1], wall,
            allocation, gc, libraryAllocation, libraryGc, checksum, Hash(op.Data.Hits.AsSpan(0, op.Data.Count)), op.Data.InputHash(), op.Data.ExpectedCount);
    }

    private static void Cost(string output, string runtime, NativeApi native)
    {
        // One mode-specific JIT warmup, not repeated for every size/job/DLL cell.
        Data warm = Fixture("high-hit", 4096);
        for (int mode = 0; mode < 3; mode++)
        {
            using var op = new Operation(warm, (AabbKernelMode)mode, false, native);
            long sum = 0; for (int call = 0; call < WarmCalls; call++) sum += op.Execute();
            Volatile.Write(ref s_resultSink, sum);
            using var dll = new Operation(warm, (AabbKernelMode)mode, true, native);
            for (int call = 0; call < 32; call++) dll.Execute();
        }
        // Dataset, hashes, worker creation and graph preparation give background
        // tier promotion time outside windows; no JIT override or forced GC.
        var dataSets = (from scene in new[] { "early-reject", "high-hit" } from count in new[] { 64, 4096, 65536 } select Fixture(scene, count)).ToArray();
        var results = new List<Measurement>();
        using var jobs1 = new JobScheduler(1); using var jobs2 = new JobScheduler(2); using var jobs4 = new JobScheduler(4);
        JobScheduler?[] schedulers = [null, jobs1, jobs2, jobs4];
        foreach (JobScheduler scheduler in new[] { jobs1, jobs2, jobs4 })
        {
            using var op = new Operation(warm, AabbKernelMode.Scalar, false, native, scheduler);
            for (int i = 0; i < 32; i++) op.Execute();
        }
        foreach (Data data in dataSets)
        {
            using (var packing = new Operation(data, AabbKernelMode.Scalar, false, native, packOnly: true))
                results.Add(Measure(packing, native, "pack-only"));
            foreach (int mode in new[] { 0, 1, 2 }) foreach (bool dll in new[] { false, true })
            {
                foreach (JobScheduler? scheduler in schedulers)
                {
                    using var op = new Operation(data, (AabbKernelMode)mode, dll, native, scheduler);
                    results.Add(Measure(op, native, "scan"));
                }
                using var packScan = new Operation(data, (AabbKernelMode)mode, dll, native, packing: true);
                results.Add(Measure(packScan, native, "pack-and-scan"));
            }
        }
        using Process process = Process.GetCurrentProcess(); process.Refresh();
        Directory.CreateDirectory(output);
        Write(output, writer =>
        {
            Header(writer, runtime); Capabilities(writer, native);
            writer.WriteNumber("modeWarmCalls", WarmCalls); writer.WriteNumber("modeWarmCount", 4096);
            writer.WriteNumber("sampleCount", SampleCount); writer.WriteNumber("windowCount", results.Count);
            writer.WriteNumber("processPeakWorkingSetBytes", process.PeakWorkingSet64); writer.WriteNumber("processPrivateMemoryBytesAtEnd", process.PrivateMemorySize64);
            writer.WriteStartArray("windows");
            foreach (Measurement r in results)
            {
                writer.WriteStartObject(); writer.WriteString("scene", r.Scene); writer.WriteString("kind", r.Kind);
                writer.WriteString("backend", r.Backend); writer.WriteString("mode", r.Mode); writer.WriteNumber("count", r.Count);
                writer.WriteNumber("workers", r.Workers); writer.WriteNumber("scheduledJobsPerCall", r.Workers);
                writer.WriteNumber("innerLoops", r.Loops); writer.WriteNumber("callCount", (long)r.Loops * SampleCount);
                writer.WriteNumber("meanMillisecondsPerCall", r.Mean); writer.WriteNumber("medianMillisecondsPerCall", r.Median);
                writer.WriteNumber("p95MillisecondsPerCall", r.P95); writer.WriteNumber("maxMillisecondsPerCall", r.Max); writer.WriteNumber("windowWallMilliseconds", r.Wall);
                writer.WriteNumber("callerAllThreadAllocatedBytes", r.Allocated); writer.WriteNumber("callerAllocatedBytesPerCall", r.Allocated / (double)(r.Loops * SampleCount));
                writer.WriteNumber("libraryAllThreadAllocatedBytes", r.LibraryAllocated);
                for (int g = 0; g < 3; g++) { writer.WriteNumber("callerGen" + g, r.Gc[g]); writer.WriteNumber("libraryGen" + g, r.LibraryGc[g]); }
                writer.WriteNumber("hitCount", r.HitCount); writer.WriteNumber("checksum", r.Checksum); writer.WriteString("resultHash", r.ResultHash); writer.WriteString("inputHash", r.InputHash);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteString("scope", "Kernel experiment, not World performance or default tree promotion. Two fixtures: early X rejection with1/64 hits, and high hit with31/32 hits/late Z rejection. Contiguous long SoA scalar/128/256; direct caller kernel and same-source NativeAOT DLL. Serial and reused Engine JobScheduler1/2/4, fixed disjoint ranges, Schedule/Complete and caller-runtime graph snapshots included. Eight cell warmups,32 fixed inner-loop samples; p95 describes sample-average calls, not individual-call tail latency. Mode-specific10000-call4096 warmup once; normal CoreCLR tiered JIT flags unset, natural GC, no GC.Collect. DLL load/runtime initialization and32 warm calls per mode are outside windows. Packing of six-long AoS into six SoA arrays is timed separately and with serial scan, uses preallocated output, includes no source creation/pinning/hashes/JSON. Native buffers pinned outside windows, ordinary unmanaged transition included; embedded DLL runtime counters measured independently from caller runtime, no double-total assumption and no whole-process zero-allocation claim. AVX2-specific win-x64 NativeAOT executable/DLL require AVX2; no portable SIMD claim. Hashes/count checks consume all final results outside windows. No Sample/PhysicsWorld regression, GPU, C++ or concurrent measurement processes. Native DLL stays loaded until process exit.");
        });
    }

    private static void Write(string output, Action<Utf8JsonWriter> contents)
    {
        using var stream = File.Create(Path.Combine(output, "report.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); contents(writer); writer.WriteEndObject();
    }
    private static void Header(Utf8JsonWriter writer, string runtime)
    {
        writer.WriteString("status", "passed"); writer.WriteString("runtime", runtime); writer.WriteString("rid", "win-x64");
        writer.WriteString("nativeAotTarget", "AVX2-specific; not portable baseline"); writer.WriteString("framework", RuntimeInformation.FrameworkDescription);
        writer.WriteNumber("processorCount", Environment.ProcessorCount); writer.WriteNumber("stopwatchFrequency", Stopwatch.Frequency);
        writer.WriteBoolean("serverGc", System.Runtime.GCSettings.IsServerGC);
        writer.WriteStartObject("jitEnvironment");
        foreach (string key in new[] { "DOTNET_TieredCompilation", "COMPlus_TieredCompilation", "DOTNET_TieredPGO", "COMPlus_TieredPGO", "DOTNET_TC_QuickJit", "COMPlus_TC_QuickJit", "DOTNET_TC_QuickJitForLoops", "COMPlus_TC_QuickJitForLoops" })
            writer.WriteString(key, Environment.GetEnvironmentVariable(key));
        writer.WriteEndObject();
    }
    private static void Capabilities(Utf8JsonWriter writer, NativeApi? native)
    {
        writer.WriteNumber("maximumCount", AabbBatchKernel.MaximumCount);
        writer.WriteBoolean("vector128HardwareAccelerated", Vector128.IsHardwareAccelerated); writer.WriteBoolean("vector256HardwareAccelerated", Vector256.IsHardwareAccelerated);
        writer.WriteBoolean("avx2Supported", Avx2.IsSupported); writer.WriteBoolean("sse42Supported", Sse42.IsSupported);
        writer.WriteString("autoResolved", AabbBatchKernel.Resolve(AabbKernelMode.Auto).ToString());
        if (native is not null) writer.WriteNumber("nativeModeMask", native.Capabilities());
    }
}
