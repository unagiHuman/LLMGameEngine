using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Samples.ThreeJs;

// J20: the engine's V8 (libnode beside the exe) on its own, no GPU, no WebGL: the pure-JS bench (js/pages/j20/bench.cjs) and
// V8 facts (versions, flags, heap), to tell V8 itself from the engine's binding. Same libnode and settings as JsWebGl2Host
// unless flags are given.
//   js-bench <out.json> [--v8 "<flags>"] [--affinity <hex mask>] [--rounds N] [--script file.js] [--per-call]
//     --v8: platform args (as node's command line, e.g. "--max-semi-space-size=32")
//     --affinity: SetThreadAffinityMask of this (the JS) thread before the runtime is created
//     --per-call: run each timed round as its own C# -> JS call (a frame-shaped call: a Node-API scope per round)
internal static class J20
{
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessorNumber();

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemCpuSetInformation(nint info, uint length, out uint returned, nint process, uint flags);

    /// <summary>The efficiency class of each logical processor (CPU sets; on a hybrid CPU the P-cores have the higher class).</summary>
    internal static byte[] EfficiencyClasses()
    {
        GetSystemCpuSetInformation(0, 0, out uint len, 0, 0);
        var buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetSystemCpuSetInformation(buf, len, out len, 0, 0)) return [];
            var map = new SortedDictionary<int, byte>();
            for (int at = 0; at < len;)
            {
                int size = Marshal.ReadInt32(buf, at);
                // SYSTEM_CPU_SET_INFORMATION: Size(4) Type(4) Id(4) Group(2) LogicalProcessorIndex(1) CoreIndex(1)
                // LastLevelCacheIndex(1) NumaNodeIndex(1) EfficiencyClass(1)
                map[Marshal.ReadByte(buf, at + 14)] = Marshal.ReadByte(buf, at + 18);
                at += size;
            }
            return map.Values.ToArray();
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
    internal static uint Cpu() => GetCurrentProcessorNumber();

    private static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    internal static int Bench(string[] all)
    {
        string Opt(string name) { int i = Array.IndexOf(all, name); return i >= 0 && i + 1 < all.Length ? all[i + 1] : null; }
        string outPath = all[1];
        string v8 = Opt("--v8"), aff = Opt("--affinity"), script = Opt("--script") ?? Path.Combine(AppContext.BaseDirectory, "js", "pages", "j20", "bench.cjs");
        int rounds = int.TryParse(Opt("--rounds"), out var r) ? r : 30;
        bool perCall = all.Contains("--per-call");
        if (aff != null) SetThreadAffinityMask(GetCurrentThread(), (nuint)Convert.ToUInt64(aff, 16));
        var args = new List<string> { "node" };
        if (v8 != null) args.AddRange(v8.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var platform = new NodeEmbeddingPlatform(new() { LibNodePath = Path.Combine(AppContext.BaseDirectory, Engine.Js.JsWebGl2Host.LibNodeFileName), Args = args.ToArray() });
        var runtime = NodeEmbeddingRuntime.Create(platform, new() { MainScript = "globalThis.__engineRequire = require('module').createRequire(process.execPath);" });
        uint cpuBefore = GetCurrentProcessorNumber();
        string json;
        using (var scope = new NodeEmbeddingNodeApiScope(runtime))
        {
            JSValue.RunScript($"globalThis.__bench = (m => typeof m === 'function' ? m : m.default)(__engineRequire({Q(Path.GetFullPath(script))}));");
            if (!perCall)
                json = (string)JSValue.RunScript($"JSON.stringify(__bench({{rounds:{rounds}}}))");
            else json = null;
        }
        if (perCall)
        {
            // Each round a separate C# -> JS call, as frames are: warm calls, then timed ones, a fresh Node-API scope each.
            var times = new Dictionary<string, List<double>>();
            string[] names = ["props", "matmul", "trig", "poly", "closures", "alloc", "sort", "words"];
            foreach (var n in names)
            {
                var list = times[n] = [];
                for (int i = 0; i < 30 + rounds; i++)
                {
                    using var scope = new NodeEmbeddingNodeApiScope(runtime);
                    var res = JSValue.RunScript($"__bench({{rounds:1,warm:0,only:['{n}']}}).cases.{n}.median");
                    if (i >= 30) list.Add((double)res);
                    runtime.RunEventLoopNoWait();
                }
            }
            var sb = new StringBuilder("{\"cases\":{");
            double sum = 0;
            foreach (var (n, l) in times) { l.Sort(); double m = l[l.Count / 2]; sum += m; sb.Append($"\"{n}\":{{\"median\":{m:0.####},\"min\":{l[0]:0.####}}},"); }
            sb.Length--; sb.Append($"}},\"sum\":{sum:0.###}}}");
            json = sb.ToString();
        }
        string facts;
        using (var scope = new NodeEmbeddingNodeApiScope(runtime))
            facts = (string)JSValue.RunScript("JSON.stringify({versions: process.versions, execArgv: process.execArgv, argv: process.argv, " +
                "heap: __engineRequire('v8').getHeapStatistics(), spaces: __engineRequire('v8').getHeapSpaceStatistics().map(s => ({name: s.space_name, size: s.space_size})), " +
                "arch: process.arch, config: process.config && process.config.variables ? Object.fromEntries(Object.entries(process.config.variables).filter(([k]) => /v8|pointer|sandbox|debug|lto|pgo|opt|clang/i.test(k))) : null})");
        uint cpuAfter = GetCurrentProcessorNumber();
        File.WriteAllText(outPath, $"{{\"side\":\"engine\",\"v8Args\":{Q(v8 ?? "")},\"affinity\":{Q(aff ?? "")},\"perCall\":{(perCall ? "true" : "false")},\"cpuBefore\":{cpuBefore},\"cpuAfter\":{cpuAfter},\"bench\":{json},\"facts\":{facts}}}");
        Console.WriteLine(json);
        runtime.Dispose(); platform.Dispose();
        return 0;
    }
}
