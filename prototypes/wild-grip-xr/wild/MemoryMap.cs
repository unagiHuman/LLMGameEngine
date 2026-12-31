using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace MeatVolumePrototype;

/// <summary>Where the memory goes: what the system counts, and in C# which field holds how much. For measuring only.</summary>
internal static class MemoryMap
{
    internal static void Step(string when) => Console.WriteLine($"-- {when}: C# in use after a full collection {GC.GetTotalMemory(true) / 1048576.0:F0} MB");
    internal static void Say(string when, object? root, bool deep)
    {
        var i = GC.GetGCMemoryInfo(); double M(long b) => b / 1048576.0;
        Console.WriteLine($"== {when}: C# in use {M(GC.GetTotalMemory(false)):F0}, taken {M(i.TotalCommittedBytes):F0} MB, large {M(i.GenerationInfo[3].SizeAfterBytes):F0} (holes {M(i.GenerationInfo[3].FragmentationAfterBytes):F0}), old {M(i.GenerationInfo[2].SizeAfterBytes):F0}, collections {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}, allocated so far {M(GC.GetTotalAllocatedBytes()):F0}");
        var s = new ProcessStartInfo("footprint", ["-p", $"{Environment.ProcessId}"]) { RedirectStandardOutput = true }; using (var p = Process.Start(s)!) { int n = 0; foreach (string l in p.StandardOutput.ReadToEnd().Split('\n')) if (l.Contains("Footprint") || l.Contains("MB") && n++ < 14) Console.WriteLine("   " + l.Trim()); p.WaitForExit(); }
#if !IOS // walks every field by reflection, which an app compiled ahead of time cannot do
        if (!deep) return;
        GC.Collect(2, GCCollectionMode.Forced, true, false); Console.WriteLine($"   after a full collection in use {M(GC.GetTotalMemory(true)):F0} MB");
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance); var byPath = new Dictionary<string, long>(); var queue = new Queue<(object At, string Path)>(); var fields = new Dictionary<Type, FieldInfo[]>(); var holds = new Dictionary<Type, bool>();
        void Put(object? o, string path) { if (o is null or Type or MemberInfo or Assembly or Pointer || !seen.Add(o)) return; queue.Enqueue((o, path)); }
        FieldInfo[] Of(Type t) { if (fields.TryGetValue(t, out var f)) return f; var list = new List<FieldInfo>(); for (var b = t; b is not null && b != typeof(object); b = b.BaseType) list.AddRange(b.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(q => Holds(q.FieldType))); return fields[t] = [.. list]; }
        bool Holds(Type t) { if (t.IsPointer || t.IsByRef || t.IsByRefLike || t.IsPrimitive || t.IsEnum) return false; if (!t.IsValueType) return true; if (holds.TryGetValue(t, out bool h)) return h; holds[t] = false; return holds[t] = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(q => Holds(q.FieldType)); }
        static string Name(FieldInfo f) => f.Name.StartsWith('<') && f.Name.Contains('>') ? f.Name[1..f.Name.IndexOf('>')] : f.Name;
        void Inside(object o, string path, int deepness) { foreach (var f in Of(o.GetType())) { object? v; try { v = f.GetValue(o); } catch { continue; } if (v is null) continue; string to = path.Count(c => c == '.') < 3 ? $"{path}.{Name(f)}" : path; if (f.FieldType.IsValueType) { if (deepness < 4) Inside(v, to, deepness + 1); } else Put(v, to); } }
        Put(root, "game"); foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name is { } name && (name.StartsWith("Engine") || name.StartsWith("Meat"))) { Type?[] types; try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; } foreach (var t in types) if (t is { ContainsGenericParameters: false }) foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) if (!f.IsLiteral && Holds(f.FieldType)) { object? v; try { v = f.GetValue(null); } catch { continue; } if (v is not null) { if (f.FieldType.IsValueType) Inside(v, $"static {t.Name}.{Name(f)}", 0); else Put(v, $"static {t.Name}.{Name(f)}"); } } }
        Put(System.Buffers.ArrayPool<byte>.Shared, "pool byte"); Put(System.Buffers.ArrayPool<uint>.Shared, "pool uint"); Put(System.Buffers.ArrayPool<int>.Shared, "pool int"); Put(System.Buffers.ArrayPool<float>.Shared, "pool float"); Put(System.Buffers.ArrayPool<System.Numerics.Vector4>.Shared, "pool Vector4"); Put(System.Buffers.ArrayPool<System.Numerics.Matrix4x4>.Shared, "pool matrix");
        long all = 0; while (queue.TryDequeue(out var q))
        {
            var t = q.At.GetType(); long size = 24; if (q.At is Array array) { var e = t.GetElementType()!; size = 24 + array.LongLength * (e.IsValueType && !e.IsPointer ? SizeOf(e) : 8); if (Holds(e)) { if (e.IsValueType) { if (array.Length < 200_000) foreach (object? v in array) if (v is not null) Inside(v, q.Path, 0); } else foreach (object? v in array) Put(v, q.Path); } }
            else if (q.At is string text) size = 22 + 2L * text.Length; else { size = 16 + 8L * Of(t).Length; Inside(q.At, q.Path, 0); }
            all += size; string key = $"{q.Path} : {t.Name}"; byPath[key] = byPath.GetValueOrDefault(key) + size;
        }
        Console.WriteLine($"   found by walking {M(all):F0} MB"); foreach (var (k, v) in byPath.OrderByDescending(q => q.Value).Take(45)) Console.WriteLine($"   {M(v),7:F1}  {k}");
#endif
    }
    /// <summary>Who makes the garbage: samples of what is allocated, by type, large ones apart.</summary>
    internal sealed class Garbage : System.Diagnostics.Tracing.EventListener
    {
        private readonly Dictionary<string, (long Bytes, int Times)> by = []; private readonly long before = GC.GetTotalAllocatedBytes();
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source) { if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)1); }
        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e) { if (e.EventName is null || !e.EventName.StartsWith("GCAllocationTick") || e.PayloadNames is null) return; object? Of(string name) => e.PayloadNames.IndexOf(name) is >= 0 and var n ? e.Payload![n] : null; long size = Convert.ToInt64(Of("ObjectSize") ?? 0), sum = Convert.ToInt64(Of("AllocationAmount64") ?? 0); bool large = Convert.ToInt32(Of("AllocationKind") ?? 0) == 1; string key = $"{(large ? "large" : "small")} {Of("TypeName")}{(large ? $" of about {size / 100000 * 100} kB" : "")}"; lock (by) { var (b, t) = by.GetValueOrDefault(key); by[key] = (b + sum, t + 1); } }
        internal void Say(string when, int frames) { double all = (GC.GetTotalAllocatedBytes() - before) / 1048576.0; Console.WriteLine($"== garbage, {when}: {all / frames:F2} MB a frame"); lock (by) foreach (var (k, v) in by.OrderByDescending(q => q.Value.Bytes).Take(40)) Console.WriteLine($"   {v.Bytes / 1048576.0 / frames,7:F3} MB a frame, {v.Times,5} times  {k}"); }
    }
#if !IOS
    private static readonly Dictionary<Type, int> sizes = [];
    private static int SizeOf(Type t) => sizes.TryGetValue(t, out int s) ? s : sizes[t] = RuntimeHelpers.SizeOf(t.TypeHandle);
#endif
}
