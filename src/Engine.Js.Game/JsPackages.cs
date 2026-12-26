using System.Text.Json;

namespace Engine.Js.Game;

internal sealed class JsPackage
{
    public string Name { get; set; }
    public string Version { get; set; }
    public string License { get; set; }
}

internal sealed class JsPackagesResult
{
    public JsPackage[] Packages { get; set; } = [];
    public int Files { get; set; }
    public int Changed { get; set; }
    public string[] Errors { get; set; } = [];
    public string[] Warnings { get; set; } = [];
}

/// <summary>The npm packages a game's pages import (tools/packages/trace.mjs): the files a browser would run, written into the
/// product's node_modules with the list packages.json that the page loader, a browser build and the iPhone's page file read.
/// build-game.ps1 runs it on the finished product (--packages), the development session before each load. The game's own
/// node_modules is only read.</summary>
internal static class JsPackages
{
    /// <summary>Anything beside three.js, which the product carries by itself.</summary>
    public static bool Any(string game)
    {
        string modules = Path.Combine(game, "node_modules");
        return Directory.Exists(modules) && Directory.EnumerateDirectories(modules).Any(d => Path.GetFileName(d) is var n && n != "three" && !n.StartsWith('.'));
    }

    public static JsPackagesResult Prepare(string game, string product, string tools)
    {
        if (tools == null) throw new JsGameException("JS_PACKAGE_TOOLS: " + game + " has npm packages: pass --packages-tools <EngineSdk>/tools/packages (build-game.ps1 and dev-game.ps1 do)");
        string input = JsonSerializer.Serialize(new Dictionary<string, object> { ["source"] = Path.Combine(game, "src"), ["modules"] = Path.Combine(game, "node_modules"), ["target"] = Path.Combine(product, "node_modules") }, JsGameJson.Default.DictionaryStringObject);
        string output = JsTool.Run(Path.Combine(AppContext.BaseDirectory, JsWebGl2Host.LibNodeFileName), Path.Combine(tools, "run.mjs"), input);
        return JsonSerializer.Deserialize(output, JsGameJson.Default.JsPackagesResult);
    }

    /// <summary>--packages &lt;game&gt;: the product's packages, then exit (no window, no GPU).</summary>
    public static int Main(string game, string tools)
    {
        if (!Any(game)) return 0;
        var r = Prepare(game, AppContext.BaseDirectory, tools);
        foreach (var p in r.Packages) Console.WriteLine($"JS_PACKAGE {p.Name} {p.Version} ({(p.License is { Length: > 0 } l ? l : "no license named")})");
        foreach (var w in r.Warnings) Console.WriteLine("warning " + w);
        foreach (var e in r.Errors) Console.Error.WriteLine(e);
        return r.Errors.Length > 0 ? 1 : 0;
    }
}
