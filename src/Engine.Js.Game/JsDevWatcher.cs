using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Engine.Js.Game;

internal sealed record JsDevCapture(string Id, string Png);

/// <summary>dev-game.ps1 reads this (gameDir/.cache/js-dev/status.json) after each load or reload.</summary>
internal sealed class JsDevStatus
{
    public int ProcessId { get; set; }
    public int Generation { get; set; }
    public bool Ok { get; set; }
    public string Error { get; set; }
    public double LoadMs { get; set; }
    /// <summary>From the newest saved source file's write time to the end of the first frame of the reloaded page.</summary>
    public double SaveToFrameMs { get; set; }
    public string[] Changed { get; set; } = [];
    /// <summary>Page extensions' warnings from the last successful load (e.g. JS_OFFLOAD_STALE).</summary>
    public string[] Notices { get; set; } = [];
    public long Frame { get; set; }
    public int Reloads { get; set; }
    public int FailedReloads { get; set; }
    public string Utc { get; set; }
}

/// <summary>Development session of a JS game: gameDir/src is mirrored into the product's src (so 'three' resolves from
/// the product's node_modules exactly as in the release), and a change reloads the page. Requests from dev-game.ps1
/// (capture) arrive as files in gameDir/.cache/js-dev/.</summary>
internal sealed partial class JsDevWatcher : IDisposable
{
    private readonly string source, mirror, control, computeTools, packagesTools;
    private readonly FileSystemWatcher watcher;
    private readonly object gate = new();
    private long lastEvent;
    private bool dirty;
    private readonly JsDevStatus status = new() { ProcessId = Environment.ProcessId };
    private DateTime pendingSaveUtc;
    private bool pendingFrame;
    private string packagesFor;
    private readonly HashSet<string> packageWarnings = [];

    /// <summary>Why the saved sources cannot be loaded (a *.compute.ts that does not convert, an npm package that is not there), or null.</summary>
    public string SourceError { get; private set; }

    public JsDevWatcher(string gameDir, string productDir, string html, string computeTools = null, string packagesTools = null)
    {
        this.computeTools = computeTools; this.packagesTools = packagesTools;
        source = Path.Combine(gameDir, "src");
        mirror = Path.Combine(productDir, "src");
        if (!Directory.Exists(source)) throw new JsGameException("JS_GAME_DEV_SOURCE_MISSING: " + source);
        if (!Path.GetFullPath(Path.Combine(productDir, html)).StartsWith(mirror + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new JsGameException("JS_GAME_DEV_HTML: the development reload watches src/; the page must be under src/");
        control = Path.Combine(gameDir, ".cache", "js-dev");
        Directory.CreateDirectory(control);
        foreach (var f in Directory.EnumerateFiles(control)) File.Delete(f);
        Mirror(); // the product's copy is the build-time one; start from the current sources
        watcher = new FileSystemWatcher(source) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
        FileSystemEventHandler on = (_, _) => { lock (gate) { dirty = true; lastEvent = Stopwatch.GetTimestamp(); } };
        watcher.Changed += on; watcher.Created += on; watcher.Deleted += on; watcher.Renamed += (s, e) => on(s, e);
        watcher.EnableRaisingEvents = true;
    }

    /// <summary>The first page loaded: dev-game.ps1 start waits for this status.</summary>
    public void Loaded(IReadOnlyList<string> notices) { status.Generation = 1; status.Ok = true; status.Notices = [.. notices]; Write(); }

    /// <summary>A saved change not yet reloaded (captures wait for it).</summary>
    public bool Pending { get { lock (gate) return dirty; } }

    /// <summary>A settled change (no new event for 100 ms): mirror it and return the changed files.</summary>
    public bool Changed(out IReadOnlyList<string> changed)
    {
        changed = [];
        lock (gate)
        {
            if (!dirty || Stopwatch.GetElapsedTime(lastEvent).TotalMilliseconds < 100) return false;
            dirty = false;
        }
        string before = SourceError;
        var list = Mirror();
        // Kernels that convert again, or a new message, are a change although no loaded file differs.
        if (list.Count == 0 && before != SourceError) list.Add("(" + JsCompute.Extension + ")");
        if (list.Count == 0) return false;
        changed = list;
        pendingSaveUtc = list.Select(p => File.Exists(Path.Combine(source, p)) ? File.GetLastWriteTimeUtc(Path.Combine(source, p)) : DateTime.UtcNow).Max();
        return true;
    }

    // Copy new or different files, delete files gone from the source. Returns the changed relative paths.
    private List<string> Mirror()
    {
        var changed = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(JsCompute.Extension, StringComparison.OrdinalIgnoreCase)) { seen.Add(Path.GetRelativePath(source, file)[..^3] + ".js"); continue; } // the generated file
                    string rel = Path.GetRelativePath(source, file);
                    seen.Add(rel);
                    string target = Path.Combine(mirror, rel);
                    byte[] bytes = File.ReadAllBytes(file);
                    if (File.Exists(target) && SHA256.HashData(bytes).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(target)))) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllBytes(target, bytes);
                    changed.Add(rel.Replace('\\', '/'));
                }
                break;
            }
            catch (IOException) when (attempt < 5) { Thread.Sleep(30); changed.Clear(); seen.Clear(); } // the editor is still writing
        }
        if (Directory.Exists(mirror))
            foreach (var file in Directory.EnumerateFiles(mirror, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(mirror, file);
                if (seen.Contains(rel)) continue;
                File.Delete(file);
                changed.Add(rel.Replace('\\', '/') + " (deleted)");
            }
        SourceError = null;
        try { CheckModules(); }
        catch (Exception e) when (e is IOException or JsonException or JsGameException)
        {
            SourceError = e.Message;
            return changed;
        }
        if (JsCompute.Any(source))
        {
            try
            {
                var r = JsCompute.Convert(source, mirror, computeTools);
                changed.AddRange(r.Written.Select(f => f[..^3] + ".ts")); // named as the author's file
                if (r.Errors.Length > 0) SourceError = string.Join('\n', r.Errors);
            }
            catch (Exception e) when (e is InvalidOperationException or JsGameException or IOException) { SourceError = e.Message; }
        }
        // The npm packages follow the import lines (a new package, or another name from one).
        string game = Path.GetDirectoryName(source);
        if (SourceError == null && JsPackages.Any(game) && ImportLines() is var lines && lines != packagesFor)
        {
            try
            {
                var r = JsPackages.Prepare(game, Path.GetDirectoryName(mirror), packagesTools);
                foreach (var w in r.Warnings) if (packageWarnings.Add(w)) Console.WriteLine("warning " + w);
                if (r.Errors.Length > 0) SourceError = string.Join('\n', r.Errors);
            }
            catch (Exception e) when (e is InvalidOperationException or JsGameException or IOException) { SourceError = e.Message; }
            packagesFor = SourceError == null ? lines : null; // after a failure (npm install) every save looks again
        }
        return changed;
    }

    // The running product belongs to a particular selection. Never load a
    // candidate against a different lock, even if its imports happen to work.
    private void CheckModules()
    {
        string game = Path.GetDirectoryName(source);
        string engine = Path.Combine(Path.GetDirectoryName(mirror), "js", "engine");
        string file = Path.Combine(engine, "selection.json");
        if (!File.Exists(file)) return;
        using var selection = JsonDocument.Parse(File.ReadAllBytes(file));
        foreach (var item in selection.RootElement.GetProperty("hashes").EnumerateObject())
        {
            string input = item.Name.StartsWith("engine.modules.", StringComparison.Ordinal)
                ? Path.Combine(game, item.Name) : Path.Combine(engine, item.Name);
            if (!File.Exists(input) || Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(input))) != item.Value.GetString())
                throw new JsGameException("SDK_MODULE_LOCK: " + item.Name + " changed. Restore the locked files or run engine dev update.");
        }
    }

    private string ImportLines()
    {
        var text = new System.Text.StringBuilder();
        foreach (var file in Directory.EnumerateFiles(mirror, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".html" or ".htm": text.Append(File.ReadAllText(file)); break;
                case ".js" or ".mjs" or ".ts" or ".mts": foreach (Match m in ImportLine().Matches(File.ReadAllText(file))) text.Append(m.ValueSpan).Append('\n'); break;
            }
        return text.ToString();
    }

    [GeneratedRegex(@"\b(import|export|URL)\b[^;'""`]*['""`][^'""`]+['""`]")]
    private static partial Regex ImportLine();

    public void Report(bool ok, int generation, double loadMs, string error, IReadOnlyList<string> changed, IReadOnlyList<string> notices = null)
    {
        status.Ok = ok; status.Error = error; status.LoadMs = loadMs; status.Changed = [.. changed]; status.Generation = generation;
        if (ok) status.Notices = [.. notices ?? []];
        if (ok) { status.Reloads++; pendingFrame = true; status.SaveToFrameMs = 0; }
        else { status.FailedReloads++; Write(); }
    }

    /// <summary>After each frame: the first frame of a reloaded page completes the save-to-frame time.</summary>
    public void Presented(Stopwatch clock, long frame, int generation)
    {
        status.Frame = frame;
        if (!pendingFrame) return;
        pendingFrame = false;
        status.SaveToFrameMs = (DateTime.UtcNow - pendingSaveUtc).TotalMilliseconds;
        Console.WriteLine($"JS_GAME_SAVE_TO_FRAME {status.SaveToFrameMs:F0} ms (generation {generation})");
        Write();
    }

    /// <summary>dev-game.ps1 stop: gameDir/.cache/js-dev/stop.request.</summary>
    public bool StopRequested() => File.Exists(Path.Combine(control, "stop.request"));

    public JsDevCapture TakeCapture()
    {
        foreach (var req in Directory.EnumerateFiles(control, "capture-*.request"))
        {
            string id = Path.GetFileNameWithoutExtension(req)["capture-".Length..];
            string png;
            try { png = File.ReadAllText(req).Trim(); File.Delete(req); } catch (IOException) { continue; }
            return new JsDevCapture(id, png);
        }
        return null;
    }

    public void CaptureDone(JsDevCapture request, string error, long frame, int generation)
    {
        var o = new Dictionary<string, object> { ["png"] = request.Png, ["ok"] = error == null, ["error"] = error, ["frame"] = frame, ["generation"] = generation, ["pageOk"] = status.Ok, ["pageError"] = status.Error };
        string path = Path.Combine(control, "capture-" + request.Id + ".done");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(o, JsGameJson.Default.DictionaryStringObject));
        File.Move(path + ".tmp", path, true);
    }

    /// <summary>Product mirror paths in messages back to the game's source paths.</summary>
    public string SourcePaths(string text)
    {
        if (text == null) return null;
        string mirrorUrl = new Uri(mirror + Path.DirectorySeparatorChar).AbsoluteUri, sourceUrl = new Uri(source + Path.DirectorySeparatorChar).AbsoluteUri;
        return text.Replace(mirrorUrl, sourceUrl, StringComparison.OrdinalIgnoreCase).Replace(mirror, source, StringComparison.OrdinalIgnoreCase);
    }

    private void Write()
    {
        status.Utc = DateTime.UtcNow.ToString("O");
        string path = Path.Combine(control, "status.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(status, JsGameJson.Default.JsDevStatus));
        File.Move(path + ".tmp", path, true);
    }

    public void Dispose()
    {
        watcher.Dispose();
        try { File.Delete(Path.Combine(control, "status.json")); File.Delete(Path.Combine(control, "stop.request")); } catch { }
    }
}
