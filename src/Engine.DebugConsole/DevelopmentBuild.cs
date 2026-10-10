using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentSourceFile(string Path, string Sha256, long Bytes);
internal sealed record DevelopmentBuildAttempt(string Status, string Runtime, string Project, string Runner,
    string SourceScopeSha256, string GoalSourceSha256, DevelopmentSourceFile[] SourceFiles,
    bool CacheHit, int RestoreExitCode, int BuildExitCode, long Started, long Completed, long Frequency,
    string? Diagnostic);
internal sealed record DevelopmentSwitch(string Status, int OldProcessId, int NewProcessId, string Mode,
    string BeforeSnapshotSha256, string AfterSnapshotSha256, long Started, long Completed, long Frequency, string? Diagnostic);

internal sealed partial class DevelopmentBuild
{
    private readonly DevelopmentConfiguration config;
    private readonly Dictionary<string, DevelopmentBuildAttempt> cache = new(StringComparer.Ordinal);
    private int ordinal;
    internal List<DevelopmentBuildAttempt> Attempts { get; } = [];
    internal DevelopmentBuild(DevelopmentConfiguration config) => this.config = config;
    // Absolute Windows paths and canonical relative paths have different ordinal ordering.
    // Compare in the saved canonical domain so an unchanged Source cannot trigger a rebuild.
    internal bool SourcesMatch(DevelopmentBuildAttempt attempt)=>SourceFiles(config.Root,Path.GetDirectoryName(config.Project)!).OrderBy(f=>f.Path,StringComparer.Ordinal).SequenceEqual(attempt.SourceFiles.Where(f=>!f.Path.StartsWith("candidate/",StringComparison.Ordinal)).OrderBy(f=>f.Path,StringComparer.Ordinal));
    internal bool ProductsMatch(DevelopmentBuildAttempt attempt)=>VerifyCached(attempt);
    internal async Task<DevelopmentBuildAttempt> Build(string? goalSource = null)
    {
        if(config.BuiltRunner is not null)return FixedProducts(goalSource);
        long started = Stopwatch.GetTimestamp(); string sourceDirectory = Path.GetDirectoryName(config.Project)!;
        var sourceFiles = SourceFiles(config.Root, sourceDirectory);
        // Keep the existing in-process CoreCLR fast path, while observing the
        // fixed SDK, inherited controls and parent environment as well as Source.
        bool memoryEligible = config.Runtime == "CoreCLR" && Path.GetFullPath(config.Dotnet).Equals(Path.Combine(config.Root, ".tools", "dotnet", "dotnet.exe"), StringComparison.OrdinalIgnoreCase);
        string? validation = memoryEligible ? CoreValidationKey() : null;
        string overrideKey = goalSource is null ? "none" : "some:" + GameFormat.Hash(goalSource);
        string key = GameFormat.Hash(string.Join("\n", sourceFiles.Select(f => f.Path + "=" + f.Sha256)) + "\n" + config.Runtime + "\n" + overrideKey + "\n" + validation);
        if (validation is not null && cache.TryGetValue(key, out var existing) && VerifyCached(existing) &&
            sourceFiles.SequenceEqual(SourceFiles(config.Root, sourceDirectory)) && validation == CoreValidationKey())
        {
            var reused = existing with { CacheHit = true, Started = started, Completed = Stopwatch.GetTimestamp() }; Attempts.Add(reused); Save(); return reused;
        }
        string output = Path.Combine(config.Output, "build-" + (++ordinal).ToString("D4", System.Globalization.CultureInfo.InvariantCulture)); GameFormat.NewDirectory(output);
        string staged = Path.Combine(output, "project"); Directory.CreateDirectory(staged);
        foreach (string file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories).Where(p => !GeneratedPath(Path.GetRelativePath(sourceDirectory, p))))
        {
            string target = Path.Combine(staged, Path.GetRelativePath(sourceDirectory, file)); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, false);
        }
        string project = Path.Combine(staged, Path.GetFileName(config.Project)); var xml = XDocument.Load(project);
        foreach (var element in xml.Descendants().Where(e => e.Name.LocalName is "ProjectReference" or "Content" or "None"))
        {
            var include = element.Attribute("Include"); if (include is null || include.Value.Contains("$(", StringComparison.Ordinal) || Path.IsPathRooted(include.Value)) continue;
            string original = Path.GetFullPath(include.Value, sourceDirectory);
            if (!original.StartsWith(sourceDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) include.Value = original;
        }
        xml.Save(project);
        string goalPath = Path.Combine(staged, "GravityGateGoalRule.cs"); if (!File.Exists(goalPath)) throw new GameException("DEV_CONSOLE_GOAL_SOURCE_MISSING");
        if (goalSource is not null) File.WriteAllText(goalPath, goalSource, DevelopmentFormat.Utf8);
        string copiedGoal = Path.Combine(staged,"Content","GravityGateGoalRule.cs");
        if(File.Exists(copiedGoal))File.WriteAllBytes(copiedGoal,File.ReadAllBytes(goalPath));
        string goalHash = GameFormat.Hash(File.ReadAllBytes(goalPath));
        var stagedFiles = Directory.EnumerateFiles(staged, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(p => new DevelopmentSourceFile("candidate/" + Path.GetRelativePath(staged, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
        var combined = sourceFiles.Concat(stagedFiles).OrderBy(f => f.Path, StringComparer.Ordinal).ToArray();
        string scopeHash = GameFormat.Hash(string.Join("\n", combined.Select(f => f.Path + "=" + f.Sha256)));
        string products = Path.Combine(output, "products"); bool native = config.Runtime == "NativeAOT"; int restore = -1, build = -1;
        string runner = Path.Combine(products, Path.GetFileNameWithoutExtension(project) + (native ? ".exe" : ".dll")); string? diagnostic = null; bool cacheHit = false, supported = false;
        try
        {
            bool? cached = await ConsoleBuildCache.Build(config.Root, project, config.Project, config.Runtime, "Locked", output, config.Dotnet);
            if (cached.HasValue) { cacheHit = cached.Value; supported = true; restore = build = 0; }
            else
            {
                restore = await Invoke(output, "restore", ["restore", project, "-r", "win-x64", "-m:1", "--disable-build-servers", "-p:PublishAot=" + native.ToString().ToLowerInvariant(), "-p:EnableGameDevelopment=true", "--locked-mode"]);
                if (restore == 0) build = await Invoke(output, "compile", [native ? "publish" : "build", project, "-c", "Release", "-r", "win-x64", "-m:1", "--disable-build-servers", "--no-restore", "-p:EnableGameDevelopment=true", "-p:PublishAot=" + native.ToString().ToLowerInvariant(), "-o", products]);
            }
            if (restore != 0 || build != 0 || !File.Exists(runner)) diagnostic = restore != 0 ? "DEV_BUILD_RESTORE" : "DEV_BUILD_COMPILE";
            if (diagnostic is null && !sourceFiles.SequenceEqual(SourceFiles(config.Root, sourceDirectory))) diagnostic = "DEV_BUILD_SOURCE_CHANGED";
        }
        catch (Exception error) { diagnostic = error.GetType().Name + ":" + error.Message; }
        var attempt = new DevelopmentBuildAttempt(diagnostic is null ? "passed" : "failed", config.Runtime, project, runner, scopeHash, goalHash, combined, cacheHit,
            restore, build, started, Stopwatch.GetTimestamp(), Stopwatch.Frequency, diagnostic); Attempts.Add(attempt);
        File.WriteAllText(Path.Combine(output, "receipt.json"), JsonSerializer.Serialize(attempt, DevelopmentConsoleJson.Default.DevelopmentBuildAttempt) + "\n", DevelopmentFormat.Utf8);
        if (diagnostic is null)
        {
            string file = Path.Combine(output, "products-manifest.json");
            var productsManifest = supported
                ? JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(output, "build-cache.json")), ConsoleBuildCacheJson.Default.ConsoleBuildCacheResult)!.Files!.Select(f => new DevelopmentSourceFile(f.Path.Replace('/', Path.DirectorySeparatorChar), f.Sha256, f.Bytes)).OrderBy(f => f.Path, StringComparer.Ordinal).ToArray()
                : Directory.EnumerateFiles(products, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(p => new DevelopmentSourceFile(Path.GetRelativePath(products, p), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
            File.WriteAllText(file, JsonSerializer.Serialize(productsManifest, DevelopmentConsoleJson.Default.DevelopmentSourceFileArray) + "\n", DevelopmentFormat.Utf8);
            if (supported && validation is not null && validation == CoreValidationKey()) cache[key] = attempt;
        }
        Save(); return attempt;
    }
    private string CoreValidationKey()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(config.Root, "global.json")));
        string sdk = json.RootElement.GetProperty("sdk").GetProperty("version").GetString()!;
        if (!Version.TryParse(sdk, out _)) throw new GameException("DEV_BUILD_SDK_VERSION");
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { config.Dotnet };
        string directory = Path.Combine(config.Root, ".tools", "dotnet", "sdk", sdk);
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            if (Path.GetExtension(file) is ".props" or ".targets" || Path.GetFileName(file) is "MSBuild.dll" or "Microsoft.Build.dll" or "csc.dll" or "Microsoft.CodeAnalysis.dll" or "Microsoft.CodeAnalysis.CSharp.dll") files.Add(file);
        string scope = GameFormat.Hash(string.Join("\n", "console-source-v1", Path.GetFullPath(config.Project), config.Runtime, "Locked"))[..32];
        var directories = new[] { config.Root, Path.GetDirectoryName(config.Project)!, config.Output,
            Path.Combine(config.Root, ".cache", "console-build", "sources", scope, "project"),
            Path.Combine(config.Root, ".cache", "console-build", "cache", scope) }.Concat(cache.Values.Select(a => Path.GetDirectoryName(a.Project)!));
        foreach (string start in directories)
            for (string? parent = Path.GetFullPath(start); parent is not null; parent = Path.GetDirectoryName(parent))
                foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "NuGet.Config", "nuget.config", "global.json", ".editorconfig" })
                    if (File.Exists(Path.Combine(parent, name))) files.Add(Path.Combine(parent, name));
        var lines = new List<string>();
        foreach (string file in files.Order(StringComparer.Ordinal))
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            lines.Add(file + "=" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream)));
        }
        lines.AddRange(Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Select(e => new { Name = OperatingSystem.IsWindows() ? ((string)e.Key).ToUpperInvariant() : (string)e.Key, e.Value })
            .OrderBy(e => e.Name, StringComparer.Ordinal).Select(e => "env:" + e.Name + "=" + e.Value));
        return GameFormat.Hash(string.Join("\n", lines));
    }
    private bool VerifyCached(DevelopmentBuildAttempt attempt)
    {
        string root = Path.GetDirectoryName(attempt.Runner)!; string manifest = Path.Combine(Path.GetDirectoryName(root)!, "products-manifest.json");
        if (!File.Exists(manifest)) return false; var files = DevelopmentFormat.Parse(File.ReadAllBytes(manifest), DevelopmentConsoleJson.Default.DevelopmentSourceFileArray);
        string[] actual = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(root,p)).Order(StringComparer.Ordinal).ToArray();
        return actual.SequenceEqual(files.Select(f => f.Path).Order(StringComparer.Ordinal)) && files.All(f => File.Exists(Path.Combine(root, f.Path)) && new FileInfo(Path.Combine(root, f.Path)).Length == f.Bytes && GameFormat.Hash(File.ReadAllBytes(Path.Combine(root, f.Path))) == f.Sha256);
    }
    private static bool GeneratedPath(string path) => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj" or ".git" or ".cache" or "artifacts");
    internal static DevelopmentSourceFile[] SourceFiles(string root, string gameDirectory)
    {
        var files = new List<string>();
        foreach (string name in new[] {"src", "eng", "assets", "tests", "spec", "third_party"})
        { string directory = Path.Combine(root, name); if (Directory.Exists(directory)) files.AddRange(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(p => !GeneratedPath(Path.GetRelativePath(root, p)))); }
        foreach (string name in new[] {"Directory.Build.props", "Directory.Build.targets", "global.json", "NuGet.Config", "LLMGameEngine.slnx", ".gitattributes", ".github/workflows/windows-core.yml"}) if (File.Exists(Path.Combine(root, name))) files.Add(Path.Combine(root, name));
        // Generated games may live under artifacts; their original Source still belongs to the build cache key.
        files.AddRange(Directory.EnumerateFiles(gameDirectory, "*", SearchOption.AllDirectories).Where(p => !GeneratedPath(Path.GetRelativePath(gameDirectory, p))));
        return files.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).Select(p => new DevelopmentSourceFile(Path.GetRelativePath(root, p).Replace('\\', '/'), GameFormat.Hash(File.ReadAllBytes(p)), new FileInfo(p).Length)).ToArray();
    }
    private async Task<int> Invoke(string output, string name, string[] args)
    {
        var start = new ProcessStartInfo(config.Dotnet) { WorkingDirectory = config.Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in args) start.ArgumentList.Add(argument);
        start.Environment["DOTNET_CLI_HOME"] = Path.Combine(config.Root, ".cache", "dotnet-home"); start.Environment["NUGET_PACKAGES"] = Path.Combine(config.Root, ".cache", "nuget", "packages");
        using var process = Process.Start(start) ?? throw new GameException("DEV_BUILD_START"); var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(10)); }
        catch { if (!process.HasExited) process.Kill(true); throw; }
        File.WriteAllText(Path.Combine(output, name + ".stdout.log"), await stdout, DevelopmentFormat.Utf8); File.WriteAllText(Path.Combine(output, name + ".stderr.log"), await stderr, DevelopmentFormat.Utf8);
        return process.ExitCode;
    }
    private void Save() => File.WriteAllText(Path.Combine(config.Output, "build-attempts.json"), JsonSerializer.Serialize(Attempts.ToArray(), DevelopmentConsoleJson.Default.DevelopmentBuildAttemptArray) + "\n", DevelopmentFormat.Utf8);
}

/// <summary>Console-internal controller. The UI's single pending operation owns requests and rebuilds.</summary>
internal sealed class DevelopmentController : IDisposable
{
    private readonly DevelopmentConfiguration config;
    private readonly DevelopmentBuild builds;
    private readonly string runId = Guid.NewGuid().ToString("D");
    private int generation;
    private DevelopmentBuildAttempt? currentBuild;
    private readonly HashSet<DevelopmentClient> pendingGpuRetirements=[];
    internal DevelopmentClient Client { get; private set; } = null!;
    internal List<DevelopmentSwitch> Switches { get; } = [];
    internal DevelopmentBuild Builds => builds;
    internal int PendingGpuRetirementCount=>pendingGpuRetirements.Count;
    internal DevelopmentController(DevelopmentConfiguration config) { this.config = config; builds = new(config); }
    internal async Task Start()
    {
        var attempt = await builds.Build(); if (attempt.Status != "passed") throw new GameException(attempt.Diagnostic ?? "DEV_BUILD_FAILED");
        Client = await Launch(attempt, null, "exact");currentBuild=attempt;
    }
    private Task<DevelopmentClient> Launch(DevelopmentBuildAttempt attempt, string? snapshot, string mode) => DevelopmentClient.Start(config, attempt.Runner, attempt.SourceScopeSha256, attempt.GoalSourceSha256, ++generation, runId,
        Path.Combine(config.Output, "connection-" + generation.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)), snapshot, mode);
    internal async Task<DevReply> Play()
    {
        if(currentBuild is null)throw new GameException("DEV_PLAY_BUILD_MISSING");
        if(!builds.SourcesMatch(currentBuild)||!builds.ProductsMatch(currentBuild)||Client.Exited)
        {
            string goalPath=Path.Combine(Path.GetDirectoryName(config.Project)!,"GravityGateGoalRule.cs");
            string path=Path.GetRelativePath(config.Root,goalPath).Replace('\\','/');string? prior=currentBuild.SourceFiles.SingleOrDefault(f=>f.Path==path)?.Sha256;
            string hash=GameFormat.Hash(File.ReadAllBytes(goalPath));string mode=hash!=prior&&hash!=Client.Accepted.Snapshot.State.Goal.ActiveSourceSha256?"code-change":"exact";
            string? preservedGoal=hash==prior?DevelopmentGoalSource.Create(Client.Accepted.Snapshot.State.Goal.GoalThresholdRaw):null;
            var switched=await Rebuild(preservedGoal,mode);if(switched.Status!="passed")throw new GameException(switched.Diagnostic??"DEV_PLAY_BUILD_FAILED");
        }
        if(config.GpuDisplay){await Client.GpuCommand("gpuPlay");return Client.Accepted;}return await Client.Request("play");
    }
    internal async Task<DevelopmentClient> StartPeer(DevSnapshot snapshot)
    {
        var attempt=await builds.Build();if(attempt.Status!="passed")throw new GameException(attempt.Diagnostic??"DEV_PEER_BUILD");
        string path=Path.Combine(config.Output,"peer-input-"+(generation+1).ToString("D4",System.Globalization.CultureInfo.InvariantCulture)+".json");DevelopmentFormat.WriteSnapshot(path,snapshot);
        return await Launch(attempt,path,"exact");
    }
    internal async Task<DevelopmentSwitch> Rebuild(string? source, string mode, DevSnapshot? candidateSnapshot=null)
    {
        if(!Client.Exited&&Client.GpuReply is not null)await Client.Synchronize();
        if (!Client.Exited && Client.Accepted.Snapshot.State.RunMode == "playing") await Client.Request("pause");
        var before = Client.Accepted.Snapshot; int oldPid = Client.ProcessId; long started = Stopwatch.GetTimestamp();
        string snapshot = Path.Combine(config.Output, "switch-input-" + (Switches.Count + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ".json"); DevelopmentFormat.WriteSnapshot(snapshot, candidateSnapshot??before);
        DevelopmentClient? candidate = null; string? diagnostic = null; int newPid = 0; string afterSha = before.ContentSha256;
        try
        {
            var attempt = await builds.Build(source); if (attempt.Status != "passed") throw new GameException(attempt.Diagnostic ?? "DEV_BUILD_FAILED");
            started = Stopwatch.GetTimestamp(); // Build has its own receipt; restore/switch budget starts here.
            candidate = await Launch(attempt, snapshot, mode);
            if(config.GpuDisplay)await candidate.Synchronize();
            if (candidate.ProcessId == oldPid) throw new GameException("DEV_SWITCH_PID");
            if (mode == "exact" && DevelopmentFormat.SnapshotJson(candidate.Accepted.Snapshot) != DevelopmentFormat.SnapshotJson(before)) throw new GameException("DEV_SWITCH_EXACT_STATE");
            if (JsonSerializer.Serialize(candidate.Accepted.Snapshot.State.Game, GameJson.Default.GameSave) != JsonSerializer.Serialize(before.State.Game, GameJson.Default.GameSave)) throw new GameException("DEV_SWITCH_GAME_STATE");
            newPid = candidate.ProcessId; afterSha = candidate.Accepted.Snapshot.ContentSha256;
            // The old paused process remains alive through compile, restore and actual candidate GPU validation.
            var old = Client; Client = candidate; candidate = null;currentBuild=attempt;
            // A successful candidate does not prove consumer imports/Present are retired.
            // Keep the old connected Runner alive until the UI owner destroys imports
            // and sends its exact pending Release with gpuDisconnect.
            if(old.HasGpuConnection&&!old.Exited)pendingGpuRetirements.Add(old);
            else
            {
                try { if (!old.Exited) await old.Request("exit"); } catch { /* This only affects old-process retirement after the accepted switch. */ }
                try { old.Dispose(); } catch (Exception retirementError) { File.WriteAllText(Path.Combine(config.Output,"old-retirement-"+oldPid+".log"),retirementError.ToString(),DevelopmentFormat.Utf8); }
            }
        }
        catch (Exception error) { diagnostic = error.GetType().Name + ":" + error.Message; candidate?.Dispose(); }
        var result = new DevelopmentSwitch(diagnostic is null ? "passed" : "failed", oldPid, newPid, mode, before.ContentSha256, afterSha, started, Stopwatch.GetTimestamp(), Stopwatch.Frequency, diagnostic); Switches.Add(result);
        File.WriteAllText(Path.Combine(config.Output, "switches.json"), JsonSerializer.Serialize(Switches.ToArray(), DevelopmentConsoleJson.Default.DevelopmentSwitchArray) + "\n", DevelopmentFormat.Utf8); return result;
    }
    internal void CompleteGpuRetirement(DevelopmentClient client)
    {
        if(!pendingGpuRetirements.Contains(client))return;
        if(!client.Exited&&client.HasGpuConnection)throw new GameException("DEV_GPU_RETIRE_DISCONNECT_REQUIRED");
        client.Dispose();pendingGpuRetirements.Remove(client);
    }
    public void Dispose()
    {
        foreach(var old in pendingGpuRetirements.ToArray())CompleteGpuRetirement(old);
        if(Client is not null)Client.Dispose();
    }
}
