using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Engine.Gameplay.SdkGenerator;

namespace Engine.Cli;

internal static partial class ProjectCli
{
    private static int OpenLargePhysicsDevelopment(Dictionary<string, string> options, EngineProject? descriptor, TemplateManifest? sdk,
        string root, string directory, string? project, string? runtime)
    {
        if (options.Keys.Intersect(new[] { "--pipeline", "--gpu-game-view", "--controller-profile", "--stabilized", "--scene-editing", "--history" }).Any())
            throw new ArgumentException("SDK10 uses its independent large-body Game recipe and readback Console.");
        if (sdk is not null)
        {
            if (sdk.SchemaVersion != 10 || sdk.TemplateId != "physics-large-mutable-development-v1" || sdk.Serializer != "DEVHOST1/LMUTGM01/RIGSES37"
                || sdk.SaveMigration != "current-only-version1-strict-no-profile-or-layout-migration" || string.IsNullOrWhiteSpace(sdk.GameName)
                || Path.GetFileName(sdk.GameName) != sdk.GameName || sdk.Factory != "Generated." + sdk.GameName + ".PhysicsLargeMutableGame"
                || !Path.TrimEndingDirectorySeparator(Path.GetFullPath(sdk.EngineRoot)).Equals(root, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Invalid SDK10 large Game factory contract.");
            string expected = Path.Combine(directory, sdk.GameName + ".csproj");
            if (project is not null && !project.Equals(expected, StringComparison.OrdinalIgnoreCase)
                || descriptor is not null && (descriptor.Name != sdk.GameName || descriptor.TemplateId != sdk.TemplateId))
                throw new ArgumentException("SDK10 project identity differs from its manifest.");
            project = expected;
        }
        else if (project?.Equals(Path.Combine(root, "src/Samples.PhysicsMutable/Samples.PhysicsMutable.csproj"), StringComparison.OrdinalIgnoreCase) != true)
            throw new ArgumentException("Large Game options require SDK10 or the actual Sample project.");
        if (project is null || !File.Exists(project)) throw new IOException("The large Game project is missing.");
        string? profile = options.GetValueOrDefault("--game-profile");
        if (profile is not (null or "large1000" or "large4000")) throw new ArgumentException("SDK10 --game-profile requires large1000|large4000.");
        string? recipe = options.GetValueOrDefault("--large-recipe");
        if (recipe is not (null or "Burst" or "NaturalSleep")) throw new ArgumentException("SDK10 --large-recipe requires Burst|NaturalSleep.");
        string workers = options.GetValueOrDefault("--workers") ?? "4", level = options.GetValueOrDefault("--log-level") ?? "test";
        if (!int.TryParse(workers, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count is <1 or >32)
            throw new ArgumentException("SDK10 --workers requires 1..32.");
        if (level is not ("play" or "test" or "detailed")) throw new ArgumentException("DEVELOPMENT_LOG_LEVEL");
        string? save = options.TryGetValue("--save", out string? requestedSave) ? Path.GetFullPath(requestedSave) : null;
        if (save is not null && (!File.Exists(save) || new FileInfo(save).Length is <56 or >64 * 1024 * 1024))
            throw new ArgumentException("Use a bounded DEVHOST1 save.");
        // With a save and no explicit profile, the authenticated launcher
        // metadata chooses the saved alias. The runner then fully validates
        // current/branch Game state and the pinned recipe and seed.
        if (save is null) profile ??= "large1000";
        string? initial = options.GetValueOrDefault("--large-initial-count");
        if (initial is not null && save is not null) throw new ArgumentException("SDK10 --large-initial-count applies only to fresh scenes; omit it with --save.");
        if (initial is not null && (!int.TryParse(initial, NumberStyles.None, CultureInfo.InvariantCulture, out int bodies)
            || bodies < 1 || bodies > (save is null && profile == "large1000" ? 1024 : 4000)))
            throw new ArgumentException("SDK10 initial count exceeds the selected Body capacity.");
        runtime ??= descriptor?.DefaultRuntime ?? "CoreCLR";
        string session = Path.Combine(root, "artifacts/physics-large-sdk/project-open-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.GetDirectoryName(session)!); string receipt = session + ".launch.json";
        var start = new ProcessStartInfo("pwsh") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = root };
        foreach (string argument in new[] { "-NoProfile", "-File", Path.Combine(root, "eng/launch-physics-console.ps1"), "-Runtime", runtime,
            "-ProjectPath", project, "-OutputDirectory", session, "-LaunchReceipt", receipt, "-Workers", workers, "-LogLevel", level }) start.ArgumentList.Add(argument);
        if (profile is not null) { start.ArgumentList.Add("-Profile"); start.ArgumentList.Add(profile); }
        if (recipe is not null) { start.ArgumentList.Add("-LargeRecipe"); start.ArgumentList.Add(recipe); }
        if (initial is not null) { start.ArgumentList.Add("-LargeInitialCount"); start.ArgumentList.Add(initial); }
        if (save is not null) { start.ArgumentList.Add("-SavePath"); start.ArgumentList.Add(save); }
        using var launcher = Process.Start(start) ?? throw new InvalidOperationException("Cannot start the large Game launcher.");
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromMinutes(15))
        {
            if (File.Exists(receipt))
            {
                var state = JsonSerializer.Deserialize(File.ReadAllText(receipt), ProjectJson.Default.LaunchReceipt) ?? throw new JsonException("Invalid launch receipt.");
                if (state.Status == "failed") throw new InvalidOperationException(state.Message ?? "SDK10 preparation failed.");
                if (state.Status == "started" && state.ProcessId is >0)
                {
                    using var console = Process.GetProcessById(state.ProcessId.Value);
                    if (!console.HasExited && console.MainWindowHandle != 0)
                        return Reply(new("engine.project.open", true, "opened", descriptor?.Name ?? sdk?.GameName ?? "PhysicsLargeMutable", project, root, runtime, console.Id, session));
                }
            }
            if (launcher.HasExited) throw new InvalidOperationException("SDK10 launcher exited before readiness. " + session + ".launcher.log");
            Thread.Sleep(100);
        }
        launcher.Kill(true); throw new InvalidOperationException("SDK10 Console preparation timed out.");
    }
}
