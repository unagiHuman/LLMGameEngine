using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Generated.CoastalShallows;

if (args.Length != 3) throw new ArgumentException("Expected SDK root, new output directory and fixture mode.");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]), mode = args[2];
if (Directory.Exists(output)) throw new InvalidOperationException("New output required.");
Directory.CreateDirectory(output);
string S(string p) => Path.Combine(sdk, "shaders", p);
var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("forward.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
{ MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")), OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
using var renderer = ForwardRenderer.CreateDefault(paths);
var caps = renderer.Capabilities;
string engine = Path.Combine(sdk, "tools", "surface-cook", "root");
var timings = new List<object>();
var realWarnings = new List<object>();
T Measure<T>(string name, Func<T> run)
{
    var start = DateTimeOffset.Now; var clock = Stopwatch.StartNew(); T result = run(); clock.Stop();
    timings.Add(new { name, started = start.ToString("o"), seconds = clock.Elapsed.TotalSeconds, gpuLock = "held by parent" });
    Console.WriteLine($"{name}: {clock.Elapsed.TotalSeconds:F3}s"); return result;
}
void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

// The previous R4 fixture injects one synthetic 1,177,884-byte cache file after
// a successful Cook; here the ordinary authoring result is the observer.
if (mode == "synthetic")
{
    using var fake = new ShaderDevelopmentCooker(engine, Path.Combine(output,"fake-output"), Path.Combine(output,"fake-cache"));
    var job = new RenderAuthoringJob(fake);
    var publish = typeof(ShaderDevelopmentCooker).GetMethod("PublishPersistent", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var files = new Dictionary<string, byte[]> { ["post.comp.spv"] = new byte[1177884] };
    RenderAuthoringBuildResult RunFake(string key) => job.Build(c => {
        publish.Invoke(fake, ["post", key, files]); return c.Forward("fixture", "scene", "view").Color;
    }, RenderTargetProfile.WindowsLight, caps);
    var first = RunFake(new string('a',64)); var repeat = RunFake(new string('a',64)); var other = RunFake(new string('b',64));
    var warnings = first.Diagnostics.Where(d => d.Code == "AUTHORING_PERSISTENT_CACHE_FILE_LIMIT").ToArray();
    Require(first.Succeeded && repeat.Succeeded && other.Succeeded && warnings.Length == 1, "Synthetic warning or Cook success missing.");
    var warning = warnings[0];
    Require(warning.Severity == "warning" && warning.Subject == "post.comp.spv" && warning.Actual == "1177884" && warning.Expected == "1048576" && warning.Hint is { } hint && hint.Contains("ShaderCookCacheBudget") && hint.Contains("-ShaderCacheFileBytes"), "Synthetic warning fields incorrect.");
    Require(!repeat.Diagnostics.Any(d => d.Code == warning.Code) && !other.Diagnostics.Any(d => d.Code == warning.Code), "Existing process-wide warning was repeated.");
    File.WriteAllText(Path.Combine(output,"result.json"), JsonSerializer.Serialize(new { status = "passed", mode, warning.Subject, warning.Actual, warning.Expected, warning.Hint }));
    return;
}
if (mode == "direct")
{
    using var direct = new ShaderDevelopmentCooker(engine, Path.Combine(output,"direct-output"), Path.Combine(output,"direct-cache"));
    using var otherOwner = new ShaderDevelopmentCooker(engine, Path.Combine(output,"direct-other-output"), Path.Combine(output,"direct-other-cache"));
    var publish = typeof(ShaderDevelopmentCooker).GetMethod("PublishPersistent", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var files = new Dictionary<string, byte[]> { ["post.comp.spv"] = new byte[1177884] };
    var old = Console.Error; using var captured = new StringWriter();
    try { Console.SetError(captured); publish.Invoke(direct, ["post", new string('c',64), files]); publish.Invoke(direct, ["post", new string('c',64), files]); publish.Invoke(otherOwner, ["post", new string('d',64), files]); }
    finally { Console.SetError(old); }
    Require(captured.ToString().Split('\n').Count(s => s.Contains("AUTHORING_PERSISTENT_CACHE_FILE_LIMIT")) == 1, "Direct cooker warning was lost or repeated.");
    string? oldBytes = Environment.GetEnvironmentVariable("ENGINE_SHADER_CACHE_FILE_BYTES"), oldDirectory = Environment.GetEnvironmentVariable("ENGINE_SHADER_CACHE_DIRECTORY");
    try
    {
        Environment.SetEnvironmentVariable("ENGINE_SHADER_CACHE_FILE_BYTES", "1048576");
        Environment.SetEnvironmentVariable("ENGINE_SHADER_CACHE_DIRECTORY", Path.Combine(output,"ignored-flow-cache"));
        var b = ShaderCookCacheBudget.Compatibility;
        using var explicitOwner = new ShaderDevelopmentCooker(engine, Path.Combine(output,"precedence-output"), Path.Combine(output,"precedence-cache"), ShaderCookReflectionEncoding.CompilerJson,
            new ShaderCookCacheBudget(2097152,b.EntryBytes,b.MemoryBytes,b.PersistentBytes,b.MemoryEntries,b.PersistentEntries));
        Require(explicitOwner.CacheBudget.FileBytes == 2097152 && !Directory.Exists(Path.Combine(output,"ignored-flow-cache")), "Explicit C# budget did not take precedence.");
    }
    finally { Environment.SetEnvironmentVariable("ENGINE_SHADER_CACHE_FILE_BYTES", oldBytes); Environment.SetEnvironmentVariable("ENGINE_SHADER_CACHE_DIRECTORY", oldDirectory); }
    File.WriteAllText(Path.Combine(output,"result.json"), JsonSerializer.Serialize(new { status = "passed", mode, output = captured.ToString() }));
    return;
}
if (mode != "real") throw new ArgumentException("Unknown fixture mode.");

// The unchanged B composition supplies a real compute product and exercises the
// public job result, an explicit compatibility budget and an explicit 2 MiB budget.
RenderAuthoringBuildResult Run(RenderAuthoringJob job) => job.Build(SurfaceRecipe.ComposePipeline, RenderTargetProfile.WindowsDeferred, caps);
using (var c = new ShaderDevelopmentCooker(engine, Path.Combine(output,"compat-output"), Path.Combine(output,"compat-cache"), ShaderCookReflectionEncoding.CompilerJson, ShaderCookCacheBudget.Compatibility))
{
    var job = new RenderAuthoringJob(c);
    var first = Measure("compatibility-cold", () => Run(job));
    Require(first.Succeeded && first.Diagnostics.Any(d => d.Code == "AUTHORING_PERSISTENT_CACHE_FILE_LIMIT" && d.Subject == "post.comp.spv" && int.Parse(d.Actual!) > 1048576 && d.Expected == "1048576"), "Real Cook warning missing.");
    CookDiagnostics.Report(first);
    realWarnings.AddRange(first.Diagnostics.Where(d => d.Code == "AUTHORING_PERSISTENT_CACHE_FILE_LIMIT").Select(d => new { d.Subject, d.Actual, d.Expected, d.Hint }));
    c.BeginJob(); var again = Measure("compatibility-repeat", () => Run(job));
    Require(again.Succeeded && !again.Diagnostics.Any(d => d.Code == "AUTHORING_PERSISTENT_CACHE_FILE_LIMIT"), "Repeated product warnings were not suppressed.");
}
var compat = ShaderCookCacheBudget.Compatibility;
var budget = new ShaderCookCacheBudget(2097152, compat.EntryBytes, compat.MemoryBytes, compat.PersistentBytes, compat.MemoryEntries, compat.PersistentEntries);
using (var c = new ShaderDevelopmentCooker(engine, Path.Combine(output,"explicit-output"), Path.Combine(output,"explicit-cache"), ShaderCookReflectionEncoding.CompilerJson, budget))
{
    var job = new RenderAuthoringJob(c); var first = Measure("explicit-cold", () => Run(job));
    Require(first.Succeeded && c.PersistentCacheOversizeWrites == 0, "Explicit budget did not fit.");
    int starts = c.CompilerStarts; c.BeginJob(); var again = Measure("explicit-disk", () => Run(job));
    Require(again.Succeeded && again.PersistentCacheHits > 0 && again.CookCount == 0 && c.CompilerStarts == starts, "Second Cook was not a validated disk hit.");
    Console.WriteLine($"DISK_HITS {again.PersistentCacheHits}, MEMORY_HITS {again.CacheHits}");
    File.WriteAllText(Path.Combine(output,"result.json"), JsonSerializer.Serialize(new { status = "passed", syntheticBytes = 1177884, defaultBytes = 1048576, explicitBytes = 2097152, diskHits = again.PersistentCacheHits, memoryHits = again.CacheHits, realWarnings, timings }, new JsonSerializerOptions { WriteIndented = true }));
}
