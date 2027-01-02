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
    private readonly string source, mirror, control, computeTools, packagesTools, typeScriptTools;
    private readonly FileSystemWatcher watcher;
    private readonly object gate = new();
    private long lastEvent;
    private bool dirty, overflow, retry;
    private long lastScan;
    private Task scan;
    private readonly string entry;
    private readonly HashSet<string> hints = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, (long Size, long Modified)> stamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly JsDevStatus status = new() { ProcessId = Environment.ProcessId };
    private DateTime pendingSaveUtc;
    private bool pendingFrame;
    private string packagesFor;
    private readonly Dictionary<string, byte[]> finished = new(StringComparer.OrdinalIgnoreCase); // .ts files whose copy got code of its own: the author's bytes
    private readonly HashSet<string> packageWarnings = [];

    /// <summary>Why the saved sources cannot be loaded (a *.compute.ts that does not convert, an npm package that is not there), or null.</summary>
    public string SourceError { get; private set; }

    public JsDevWatcher(string gameDir, string productDir, string html, string computeTools = null, string packagesTools = null, string typeScriptTools = null)
    {
        this.typeScriptTools = typeScriptTools;
        this.computeTools = computeTools; this.packagesTools = packagesTools;
        source = Path.Combine(gameDir, "src");
        mirror = Path.Combine(productDir, "src");
        if (!Directory.Exists(source)) throw new JsGameException("JS_GAME_DEV_SOURCE_MISSING: " + source);
        if (!Path.GetFullPath(Path.Combine(productDir, html)).StartsWith(mirror + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new JsGameException("JS_GAME_DEV_HTML: the development reload watches src/; the page must be under src/");
        control = Path.Combine(gameDir, ".cache", "js-dev");
        Directory.CreateDirectory(control);
        foreach (var f in Directory.EnumerateFiles(control)) File.Delete(f);
        entry = Path.GetRelativePath(mirror, Path.GetFullPath(Path.Combine(productDir, html)));
        watcher = new FileSystemWatcher(source) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
        FileSystemEventHandler on = (_, e) => Mark(e.Name);
        watcher.Changed += on; watcher.Created += on; watcher.Deleted += on;
        watcher.Renamed += (_, e) => { Mark(e.OldName); Mark(e.Name); };
        watcher.Error += (_, _) => Mark(null);
        watcher.EnableRaisingEvents = true;
        try { Mirror([], true); lastScan = Stopwatch.GetTimestamp(); }
        catch { watcher.Dispose(); throw; }
    }

    /// <summary>The first page loaded: dev-game.ps1 start waits for this status.</summary>
    public void Loaded(IReadOnlyList<string> notices) { status.Generation = 1; status.Ok = true; status.Notices = [.. notices]; Write(); }

    /// <summary>A saved change not yet reloaded (captures wait for it).</summary>
    public bool Pending { get { lock (gate) return dirty; } }

    public void RetryRead() { SourceError = "JS_GAME_DEV_READ"; retry = true; }

    private void Mark(string name)
    {
        lock (gate)
        {
            if (name == null) overflow = true;
            else hints.Add(name);
            dirty = true; lastEvent = Stopwatch.GetTimestamp();
        }
    }

    // What the last mirror pass did not see. The dictionary is never changed after that pass, so another thread may read it.
    private void Reconcile(Dictionary<string, (long Size, long Modified)> known)
    {
        try
        {
            var gone = new HashSet<string>(known.Keys, known.Comparer);
            foreach (var file in new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(source, file.FullName);
                gone.Remove(rel);
                bool compute = rel.EndsWith(JsCompute.Extension, StringComparison.OrdinalIgnoreCase); // one that does not convert has no file in the mirror
                if (known.GetValueOrDefault(rel) != (file.Length, file.LastWriteTimeUtc.Ticks) || !compute && !File.Exists(Path.Combine(mirror, rel))) Mark(rel);
            }
            foreach (string rel in gone) Mark(rel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a file in the middle of a save: the next look sees it
    }

    /// <summary>A settled change (no new event for 100 ms): mirror it and return the changed files.</summary>
    public bool Changed(out IReadOnlyList<string> changed)
    {
        changed = [];
        HashSet<string> paths;
        bool full;
        lock (gate)
        {
            if (dirty ? Stopwatch.GetElapsedTime(lastEvent).TotalMilliseconds < 100 :
                Stopwatch.GetElapsedTime(lastScan).TotalMilliseconds < (retry ? 400 : 1500)) return false;
            // Even without a notification, reconcile sizes, times and missing files: away from the frame, which a large src would hold up.
            if (!dirty && !retry)
            {
                if (scan is { IsCompleted: false }) return false;
                lastScan = Stopwatch.GetTimestamp();
                var known = stamps;
                scan = Task.Run(() => Reconcile(known));
                return false;
            }
            paths = new(hints, hints.Comparer); hints.Clear();
            full = overflow; overflow = dirty = false;
            lastScan = Stopwatch.GetTimestamp();
        }
        string before = SourceError;
        List<string> list;
        try { list = Mirror(paths, full); retry = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lock (gate) { hints.UnionWith(paths); overflow |= full; }
            retry = true;
            SourceError = "JS_GAME_DEV_READ: " + e.Message;
            list = [];
        }
        // Kernels that convert again, or a new message, are a change although no loaded file differs.
        if (list.Count == 0 && before != SourceError) list.Add("(source)");
        if (list.Count == 0) return false;
        changed = list;
        long modified = list.Select(p => stamps.GetValueOrDefault(p.Replace('/', Path.DirectorySeparatorChar)).Modified).Max();
        pendingSaveUtc = modified == 0 ? DateTime.UtcNow : new DateTime(modified, DateTimeKind.Utc);
        return true;
    }

    // Copy new or different files, delete files gone from the source. Returns the changed relative paths.
    private List<string> Mirror(HashSet<string> paths, bool full)
    {
        var changed = new List<string>();
        var next = new Dictionary<string, (long, long)>(stamps.Comparer);
        var seen = new HashSet<string>(stamps.Comparer);
        var updates = new List<(string Name, byte[] Data)>();
        foreach (var file in new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(source, file.FullName);
            var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
            next[rel] = stamp;
            if (rel.EndsWith(JsCompute.Extension, StringComparison.OrdinalIgnoreCase))
            {
                string generated = rel[..^3] + ".js";
                seen.Add(generated);
                continue;
            }
            seen.Add(rel);
            string target = Path.Combine(mirror, rel);
            // Windows may defer reporting a writer's new size and time until close.
            // Always validate the small page entry when preparing a reload.
            bool checkEntry = (paths.Count > 0 || retry) && stamps.Comparer.Equals(rel, entry);
            if (!full && !checkEntry && !paths.Contains(rel) && stamps.TryGetValue(rel, out var old) && old == stamp && File.Exists(target)) continue;
            var bytes = File.ReadAllBytes(file.FullName);
            file.Refresh();
            if (stamp != (file.Length, file.LastWriteTimeUtc.Ticks)) throw new IOException("Changed while reading " + rel);
            if (File.Exists(target) && bytes.AsSpan().SequenceEqual(finished.TryGetValue(rel, out var author) ? author : File.ReadAllBytes(target))) continue;
            updates.Add((rel, bytes));
        }
        if (!seen.Contains(entry)) throw new FileNotFoundException("Missing page " + entry);
        // Finish reading every changed source before touching the running page's mirror.
        foreach (var (name, data) in updates)
        {
            string target = Path.Combine(mirror, name), temp = target + "." + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            try { File.WriteAllBytes(temp, data); File.Move(temp, target, true); }
            finally { File.Delete(temp); }
            changed.Add(name.Replace('\\', '/'));
            finished.Remove(name);
            if (JsTypeScript.Needed(name, System.Text.Encoding.UTF8.GetString(data))) finished[name] = null; // below
        }
        stamps = next;
        if (Directory.Exists(mirror))
            foreach (var file in Directory.EnumerateFiles(mirror, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(mirror, file);
                if (seen.Contains(rel)) continue;
                File.Delete(file); finished.Remove(rel);
                changed.Add(rel.Replace('\\', '/') + " (deleted)");
            }
        SourceError = null;
        try { CheckModules(); }
        catch (Exception e) when (e is IOException or JsonException or JsGameException)
        {
            SourceError = e.Message;
            return changed;
        }
        var waiting = finished.Where(f => f.Value == null).Select(f => f.Key).ToArray();
        if (waiting.Length > 0)
        {
            try
            {
                var written = JsTypeScript.Run(Path.GetDirectoryName(source), mirror, waiting, false, typeScriptTools).Written;
                foreach (var name in waiting)
                    if (written.Contains(name.Replace('\\', '/'))) finished[name] = updates.First(u => u.Name == name).Data;
                    else finished.Remove(name);
            }
            catch (Exception e) when (e is InvalidOperationException or JsGameException or IOException)
            {
                // The next save copies and finishes them again.
                foreach (var name in waiting) { finished.Remove(name); File.Delete(Path.Combine(mirror, name)); }
                SourceError = e.Message;
                return changed;
            }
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
