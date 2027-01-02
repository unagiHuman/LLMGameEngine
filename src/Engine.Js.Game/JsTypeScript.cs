using System.Text.Json;
using System.Text.RegularExpressions;

namespace Engine.Js.Game;

/// <summary>A page's own TypeScript (src/**/*.ts). Node and the iPhone bundler only erase types. enum, namespace and parameter
/// properties need code, which the SDK's tool (tools/typescript) writes into the product's copy of the file, line for line:
/// after a build (--typescript) and in the development session before each load. The same tool checks the types
/// (--typescript-check). The game's own folder is never written, and a product carries no compiler.</summary>
internal static partial class JsTypeScript
{
    // Only these start the tool: a file with erasable types alone costs nothing.
    [GeneratedRegex(@"\benum\s+[\p{L}_$]|\b(?:namespace|module)\s+[\p{L}_$][\p{L}\p{N}_$.]*\s*\{|[(,]\s*(?:@[^\n]*\s)?(?:public|private|protected|readonly|override)\s+[\p{L}_$]")]
    private static partial Regex NeedsCode();

    public static bool Is(string file) => (file.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".mts", StringComparison.OrdinalIgnoreCase))
        && !file.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(JsCompute.Extension, StringComparison.OrdinalIgnoreCase);
    public static bool Needed(string file, string text) => Is(file) && NeedsCode().IsMatch(text);

    /// <summary>Writes the named files of the source again into the target where they need code, and returns those it wrote.</summary>
    public static JsComputeResult Run(string game, string target, string[] files, bool types, string tools)
    {
        if (tools == null) throw new JsGameException("JS_TYPESCRIPT_TOOLS: " + game + " has enum, namespace or parameter properties in a .ts file: pass --typescript-tools <EngineSdk>/tools/typescript (engine build and engine dev do)");
        string input = JsonSerializer.Serialize(new Dictionary<string, object> { ["game"] = game, ["source"] = Path.Combine(game, "src"), ["target"] = target, ["files"] = files, ["types"] = types }, JsGameJson.Default.DictionaryStringObject);
        string output = JsTool.Run(Path.Combine(AppContext.BaseDirectory, JsWebGl2Host.LibNodeFileName), Path.Combine(tools, "run.mjs"), input);
        return JsonSerializer.Deserialize(output, JsGameJson.Default.JsComputeResult);
    }

    /// <summary>--typescript &lt;game&gt; [--typescript-check]: this product's copy, then exit (no window, no GPU).</summary>
    public static int Main(string game, string target, bool types, string tools)
    {
        string source = Path.Combine(game, "src");
        target ??= Path.Combine(AppContext.BaseDirectory, "src");
        var all = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Where(Is).Select(f => Path.GetRelativePath(source, f)).Order(StringComparer.Ordinal).ToArray();
        var files = all.Where(f => File.Exists(Path.Combine(target, f)) && Needed(f, File.ReadAllText(Path.Combine(source, f)))).ToArray();
        if (files.Length == 0 && !(types && all.Length > 0)) return 0;
        var r = Run(game, target, files, types, tools);
        foreach (var e in r.Errors) Console.Error.WriteLine(e);
        if (types) Console.WriteLine(r.Errors.Length > 0 ? $"JS_TYPES_FAILED: {r.Errors.Length} in {all.Length} files" : $"JS_TYPES_OK: {all.Length} files");
        return r.Errors.Length > 0 ? 1 : 0;
    }
}
