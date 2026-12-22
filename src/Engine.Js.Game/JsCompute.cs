using System.Text.Json;

namespace Engine.Js.Game;

internal sealed class JsComputeResult
{
    public string[] Written { get; set; } = [];
    public string[] Removed { get; set; } = [];
    public string[] Errors { get; set; } = [];
    public Dictionary<string, string[]> Kernels { get; set; } = [];
}

/// <summary>GPU kernels written in TypeScript (src/**/*.compute.ts, spec/js-compute-build-v1.md): the SDK's converter
/// (tools/compute) writes &lt;product&gt;/src/**/*.compute.js. build-game.ps1 runs it on the finished product
/// (--compute-convert), the development session before each load. The game's own folder is never written, and a product
/// carries neither the converter nor the .ts files.</summary>
internal static class JsCompute
{
    public const string Extension = ".compute.ts";
    public static bool Any(string source) => Directory.EnumerateFiles(source, "*" + Extension, SearchOption.AllDirectories).Any();

    public static JsComputeResult Convert(string source, string target, string tools)
    {
        if (tools == null) throw new JsGameException("JS_COMPUTE_TOOLS: " + source + " has " + Extension + " files: pass --compute-tools <EngineSdk>/tools/compute (build-game.ps1 and dev-game.ps1 do)");
        string input = JsonSerializer.Serialize(new Dictionary<string, object> { ["source"] = source, ["target"] = target }, JsGameJson.Default.DictionaryStringObject);
        string output = JsTool.Run(Path.Combine(AppContext.BaseDirectory, JsWebGl2Host.LibNodeFileName), Path.Combine(tools, "run.mjs"), input);
        return JsonSerializer.Deserialize(output, JsGameJson.Default.JsComputeResult);
    }

    /// <summary>--compute-convert &lt;game&gt;: the product's kernels, then exit (no window, no GPU).</summary>
    public static int Main(string game, string tools)
    {
        var r = Convert(Path.Combine(game, "src"), Path.Combine(AppContext.BaseDirectory, "src"), tools);
        foreach (var (file, kernels) in r.Kernels) Console.WriteLine($"JS_COMPUTE src/{file}: {string.Join(", ", kernels)}");
        foreach (var e in r.Errors) Console.Error.WriteLine(e);
        return r.Errors.Length > 0 ? 1 : 0;
    }
}
