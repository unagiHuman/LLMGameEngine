using System.Text.Json;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

internal static class TrailPlayerProgram
{
    internal static int Run(string[] args)
    {
        bool injectFailure = args.Contains("--verify-player-fail");
        bool verify = args.Contains("--verify-player") || injectFailure; string? data = null;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--data" && i + 1 < args.Length && data is null) data = Path.GetFullPath(args[++i]);
            else if (args[i] is not ("--player" or "--verify-player" or "--verify-player-fail")) throw new ArgumentException("--player|--verify-player [--data <user-data-directory>]");
        var content = TrailPlayerContent.Load(AppContext.BaseDirectory);
        data = DataDirectory(verify, data, content.Manifest.GameId);
        string install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        if (string.Equals(data, install, StringComparison.OrdinalIgnoreCase) || data.StartsWith(install + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("PLAYER_DATA_MUST_BE_OUTSIDE_INSTALL");
        string output = Path.Combine(data, "runs", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(output);
        Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "last-run.json"), JsonSerializer.Serialize(new { output }, TrailRuntime.Json));
        using var runtime = new TrailRuntime(content, output, data);
        using var window = new TrailWindow(runtime, output);
        if (verify) Verify(runtime, window, output, injectFailure); else window.Run();
        return 0;
    }
    internal static string DataDirectory(bool verify, string? requested, string gameId="lantern-trail") => verify
        ? Path.Combine(requested ?? Path.Combine(Path.GetTempPath(), "LLMGameEngine"), "verification", Guid.NewGuid().ToString("N"))
        : requested ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LLMGameEngine", gameId=="lantern-trail"?"LanternTrail":gameId);
    private static void Verify(TrailRuntime runtime, TrailWindow window, string output, bool injectFailure)
    {
        var results = new List<object>(); string status = "failed"; string? failure = null;
        void Check(bool ok, string name) { results.Add(new { name, passed = ok }); if (!ok) throw new InvalidOperationException(name); }
        try
        {
            Check(runtime.IsPlayer && runtime.CookCount == 0, "player starts from owned Cook products without authoring session");
            string legacy=Path.Combine(runtime.DataDirectory,"saves/current.save");Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            byte[] older=System.Text.Encoding.UTF8.GetBytes("sentinel-older-save-schema");File.WriteAllBytes(legacy,older);
            byte[] start = runtime.SaveBytes(); runtime.SaveGame(); runtime.Code.Tick(1,0,false); runtime.LoadGame();
            if (injectFailure) throw new InvalidOperationException("INJECTED_VERIFICATION_FAILURE");
            Check(start.SequenceEqual(runtime.SaveBytes()), "Save and Restore use separate user-data directory");
            Check(File.ReadAllBytes(legacy).SequenceEqual(older)&&runtime.SavePath.Contains("schema-"+runtime.Code.SaveSchema),"new game schema never overwrites the older Windows save");
            byte[] scoped=File.ReadAllBytes(runtime.SavePath);File.WriteAllBytes(legacy,scoped);File.Delete(runtime.SavePath);
            runtime.Code.Tick(1,0,false);runtime.LoadGame();
            Check(start.SequenceEqual(runtime.SaveBytes()),"matching legacy save remains readable before its first scoped save");
            File.WriteAllBytes(legacy,older);File.WriteAllBytes(runtime.SavePath,scoped);

            window.Draw(); runtime.Capture("day", native1080: true);
            Check(runtime.Preview(TrailLook.Night), "cooked night preview connects without compiler");
            window.Draw(); runtime.Capture("night", native1080: true);
            Check(runtime.Revert() && runtime.Shown == TrailLook.Day, "cooked revert reconnects day");
            runtime.Capture("day-reverted", native1080: true);
            Check(File.ReadAllBytes(Path.Combine(output, "captures/day/color.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(output, "captures/day-reverted/color.png"))), "player revert keeps exact 1080p pixels");
            Check(!runtime.Preview(TrailLook.Day with { Id = "uncooked", Intensity = 5 }) && runtime.Shown == TrailLook.Day && runtime.CookCount == 0, "uncooked edit rejected without loading a compiler");
            var scenario=CodeGameScenarios.Build(runtime.Code.GameId,"verification");
            if(scenario.Actions is {} actions)foreach(var action in actions){runtime.Code.PointerTick(action.Aim,action.Primary);window.Draw();}
            foreach (var input in scenario.Trace) { runtime.Code.Tick(input.X,input.Z,input.Dash); window.Draw(); }
            Check(runtime.Code.Save()==scenario.Save, "standalone game reaches goal with exact reference Save");
            runtime.Capture("victory", native1080: true); runtime.SaveGame();
            Check(window.View.OrdinaryMappedBytes == 0 && window.View.ConsumerImageBytes == 0 && runtime.CookCount == 0, "standalone ordinary frames transfer zero CPU image bytes and perform zero Cook");
            status = "passed";
        }
        catch (Exception e) { failure = e.ToString(); }
        finally
        {
            window.Dispose(); runtime.Dispose();
            bool reclaimed = window.View.Consumer is { Live: 0, AllocationBytes: 0 }
                && window.View.Producers.Concat(runtime.Teardowns).All(r => r.Live == 0 && r.Created == r.Destroyed);
            if (!reclaimed) { status = "failed"; failure ??= "PLAYER_NATIVE_LEAK"; }
            File.WriteAllText(Path.Combine(output, "player-report.json"), JsonSerializer.Serialize(new { status, failure, results, reclaimed, runtime.CookCount, window.View.OrdinaryFrames,
                install = AppContext.BaseDirectory, data = runtime.DataDirectory, scope = "Self-contained Windows CoreCLR player, no engine root or source lookup" }, TrailRuntime.Json));
        }
        if (status != "passed") throw new InvalidOperationException("PLAYER_VERIFICATION_FAILED: " + failure);
    }
}
