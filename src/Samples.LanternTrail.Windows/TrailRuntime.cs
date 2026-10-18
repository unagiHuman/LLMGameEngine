using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Engine.Rendering.Vulkan;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

internal sealed class TrailRuntime : IDisposable
{
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    internal readonly CodeGameSession Code;
    internal TrailGame Game => ((TrailSession)Code).Game;
    internal TrailScene Scene => ((TrailSession)Code).Scene;
    internal byte[] SaveBytes() => Convert.FromBase64String(Code.Save());
    internal long TickNumber { get { using var state=JsonDocument.Parse(Code.State());return state.RootElement.GetProperty("tick").GetInt64(); } }
    internal PipelineDevelopmentSession Session { get; private set; } = null!;
    internal TrailGpuView? View { get; set; }
    internal Func<(string State, string? Reason)>? Playback { get; set; }
    internal long Revision { get; private set; }
    private readonly ShaderDevelopmentCooker? cooker;
    private readonly RenderAuthoringJob? job;
    private readonly TrailPlayerContent? playerContent;
    private readonly RenderPipelineSettings settings = new(512, 288, 512, 288, BloomThreshold: .8f, BloomIntensity: .3f);
    private readonly RenderPipelineShaderPaths effects = null!;
    private readonly ForwardShaderPaths paths = null!;
    private readonly string output, sourceHash;
    internal string DataDirectory { get; }
    internal TrailLook Accepted { get; private set; } = TrailLook.Day;
    internal TrailLook Shown { get; private set; } = TrailLook.Day;
    internal bool Pending => Shown != Accepted;
    internal string? Error { get; private set; }
    internal readonly List<ForwardNativeResources> Teardowns = [];
    internal readonly List<object> Operations = [];
    internal int CaptureCount { get; private set; }
    internal int CookCount => cooker?.CookCount ?? 0;
    internal bool IsPlayer => playerContent is not null;
    internal TrailRuntime(TrailPlayerContent content, string output, string dataDirectory)
    {
        DataDirectory = dataDirectory;
        playerContent = content; this.output = output; sourceHash = content.Manifest.SourceHash;
        Code = CodeGameCatalog.Create(content.Manifest.GameId, sourceHash); Revision = 2;
        _ = content.Package(Shown);
    }
    private bool disposed;
    internal TrailRuntime(string root, string shaders, string output, string sourceHash, bool dash = true, string gameId = "lantern-trail")
    {
        DataDirectory = output;
        this.output = output; this.sourceHash = sourceHash;
        Code = CodeGameCatalog.Create(gameId, sourceHash,dash);
        cooker = new(root, Path.Combine(output, "cook")); job = new(cooker);
        effects = new(Path.Combine(shaders, "effects.comp.spv"));
        paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        try { if (!Preview(TrailLook.Day)) throw new InvalidOperationException(Error); Commit(); }
        catch { Dispose(); throw; }
    }
    internal RenderAuthoringPlan Plan(TrailLook look)
    {
        if(Code is TrailSession)return TrailLook.BuildPlan(RenderFeatureBindings.Empty.With(TrailLook.Input,look));
        if(look!=TrailLook.Day&&look!=TrailLook.Night)throw new RenderContractException("GAME_APPEARANCE_NOT_DECLARED");
        Code.SetLook(look==TrailLook.Night?1:0);return Code.Plan(false);
    }
    internal ForwardFrameInput Frame(bool close = false) => Frame(Shown, close);
    private ForwardFrameInput Frame(TrailLook look,bool close=false)
    {
        if(Code is TrailSession trail)return trail.Scene.Bind(trail.Game.Capture(),look,SaveBytes(),close).ToForwardFrameInput();
        Code.SetLook(look==TrailLook.Night?1:0);Code.CloseCamera=close;return Code.Render();
    }
    internal bool Preview(TrailLook look)
    {
        using var activity = View?.Work("preparing");
        var before = SaveBytes(); var clock = Stopwatch.StartNew();
        PipelineDevelopmentSession? candidate = null;
        try
        {
            long nextRevision = checked(Revision + 1);
            var declaration = Plan(look);
            var input = Frame(look);
            if (playerContent is not null)
            {
                View?.Replace(playerContent.Package(look), input);
                Shown = look; Revision = nextRevision; Error = null; return true;
            }
            candidate = job!.CreateSession(paths, settings, effects);
            var applied = job.TryApply(candidate, candidate.Revision, declaration, settings, effects, input);
            if (applied.Application?.PreviousTeardown is { } old) Teardowns.Add(old);
            if (applied.Application?.CandidateTeardown is { } bad) Teardowns.Add(bad);
            if (!applied.Applied)
            {
                Error = string.Join("; ", applied.Diagnostics.Select(d => d.Code + ": " + d.Message));
                Operations.Add(new { operation = "preview-rejected", look.Id, tick = TickNumber, diagnostics = applied.Diagnostics });
                return false;
            }
            View?.Replace(Package(candidate), input);
            var previous = Session; Session = candidate; candidate = null;
            Shown = look; Revision = nextRevision; Error = null;
            if (previous is not null) { previous.Dispose(); Teardowns.Add(previous.Resources()); }
            Operations.Add(new { operation = "preview", look.Id, tick = TickNumber, revision = Revision, milliseconds = clock.Elapsed.TotalMilliseconds });
            return true;
        }
        catch (Exception e) when (e is RenderContractException or ShaderBuildException or RenderingAuthoringFailure or ArgumentException)
        {
            Error = e.Message; Operations.Add(new { operation = "preview-rejected", look.Id, tick = TickNumber, diagnostic = RenderingAuthoringDiagnostics.FromException(e) });
            return false;
        }
        finally
        {
            if (candidate is not null) { candidate.Dispose(); Teardowns.Add(candidate.Resources()); }
            _ = Frame(Shown);
            if (!before.SequenceEqual(SaveBytes())) throw new InvalidOperationException("PRESENTATION_MUTATED_LOGIC");
        }
    }
    internal void Commit()
    {
        long nextRevision = checked(Revision + 1);
        Accepted = Shown; Revision = nextRevision;
        Operations.Add(new { operation = "accept", Shown.Id, tick = TickNumber, revision = Revision });
    }
    internal bool Revert()
    {
        bool ok = Preview(Accepted); Operations.Add(new { operation = "revert", tick = TickNumber, success = ok }); return ok;
    }
    // The public DPV package keeps its existing <=256px authoring budget. Reuse the accepted IR/programs,
    // explicitly export at 256x144, then let its existing presentation renderer select native 1080p.
    internal byte[] Package() => playerContent?.Package(Shown) ?? Package(Session);
    private byte[] Package(PipelineDevelopmentSession session) => DevelopmentPipelinePackage.Create(session.MaterialPackage!, null,
        settings with { RenderWidth = 256, RenderHeight = 144, OutputWidth = 256, OutputHeight = 144 }, paths,
        effects.EffectsCompute, session.ExportColorPipeline(), session.MaterialPrograms);
    internal object Inspect()
    {
        var playback = Playback?.Invoke() ?? (State: "running", Reason: (string?)null);
        return new { tick = TickNumber, gameId=Code.GameId, saveSchema=Code.SaveSchema, accepted = Accepted.Id, shown = Shown.Id,
        appearance = new { accepted = Accepted, shown = Shown }, pending = Pending, sourceHash, planHash = Plan(Shown).Sha256, revision = Revision,
        appearanceRevision = Revision, playbackState = playback.State, pauseReason = playback.Reason, connectionState = View?.ConnectionState ?? "disconnected", authoringMode = !IsPlayer,
        game = JsonSerializer.Deserialize<JsonElement>(Code.State()), lastCommand = View is null ? null : Operations.LastOrDefault(),
        renderSize = View is null ? new[] { 512, 288 } : new[] { 1920, 1080 }, historyCount = Session?.InspectColorHistory().Length ?? 0, error = Error };
    }

    internal byte[] Capture(string name, bool close = false, bool native1080 = false)
    {
        using var activity = View?.Work("capture");
        if (name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) throw new ArgumentException("CAPTURE_NAME");
        string folder = Path.Combine(output, "captures", name);
        Directory.CreateDirectory(folder);
        byte[] save = SaveBytes(); long tick = TickNumber; var plan = Plan(Shown);
        var input = Frame(Shown,close);
        // Every comparison starts cold with identical preparation frames. This scene deliberately has no temporal effects.
        int histories = Session?.InspectColorHistory().Length ?? 0;
        if (histories != 0) Session!.ResetTemporalHistory("authoring-comparison");
        const int warmup = 2;
        PipelineFrameCapture capture;
        string gpu;
        if (native1080 || IsPlayer)
        {
            using var renderer = DevelopmentPipelinePackage.Load(Package()).CreateGpuPresentationRenderer();
            try
            {
                if (histories != 0) renderer.ResetTemporalHistory("authoring-comparison");
                for (int i = 0; i < warmup; i++) renderer.DrawPipeline(input);
                capture = renderer.CapturePipeline(input);
                gpu = renderer.DeviceInfo.Name;
            }
            finally { renderer.Dispose(); Teardowns.Add(renderer.Resources()); }
        }
        else
        {
            var offscreen = Session ?? throw new InvalidOperationException("AUTHORING_SESSION_REQUIRED");
            for (int i = 0; i < warmup; i++) offscreen.Draw(input);
            capture = offscreen.Capture(input);
            gpu = offscreen.DeviceInfo.Name;
        }
        var document = RenderSceneDocument.FromScene(input.Scene, shadowEnabled: input.ShadowEnabled);
        PngCapture.Write(Path.Combine(folder, "color.png"), capture.ColorRgba, capture.OutputWidth, capture.OutputHeight);
        File.WriteAllBytes(Path.Combine(folder, "logic.save"), save);
        File.WriteAllText(Path.Combine(folder, "scene.json"), document.CanonicalJson);
        File.WriteAllText(Path.Combine(folder, "plan.json"), plan.CanonicalJson);
        File.WriteAllText(Path.Combine(folder, "receipt.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1, tick, gameId=Code.GameId, sourceHash,
            engineBuildHash = Hash(File.ReadAllBytes(typeof(ForwardRenderer).Assembly.Location)), gameBuildHash = Hash(File.ReadAllBytes(typeof(TrailGame).Assembly.Location)),
            hostBuildHash = Hash(File.ReadAllBytes(typeof(TrailRuntime).Assembly.Location)),
            look = Shown, revision = Revision, planHash = plan.Sha256, sceneHash = document.Sha256,
            saveHash = Hash(save), colorHash = Hash(capture.ColorRgba), width = capture.OutputWidth, height = capture.OutputHeight,
            packageExtent = new[] { 256, 144 }, previewExtent = new[] { 512, 288 },
            camera = new { close, eye = new[] { input.Scene.Camera.Eye.X, input.Scene.Camera.Eye.Y, input.Scene.Camera.Eye.Z },
                viewProjection = new[] { input.Scene.Camera.ViewProjection.M11, input.Scene.Camera.ViewProjection.M12, input.Scene.Camera.ViewProjection.M13, input.Scene.Camera.ViewProjection.M14,
                    input.Scene.Camera.ViewProjection.M21, input.Scene.Camera.ViewProjection.M22, input.Scene.Camera.ViewProjection.M23, input.Scene.Camera.ViewProjection.M24,
                    input.Scene.Camera.ViewProjection.M31, input.Scene.Camera.ViewProjection.M32, input.Scene.Camera.ViewProjection.M33, input.Scene.Camera.ViewProjection.M34,
                    input.Scene.Camera.ViewProjection.M41, input.Scene.Camera.ViewProjection.M42, input.Scene.Camera.ViewProjection.M43, input.Scene.Camera.ViewProjection.M44 } },
            historyReset = histories == 0 ? "not-configured" : "authoring-comparison", warmupFrames = warmup, historyCount = histories,
            actualGpu = gpu, graphicsOnly = true
        }, Json));
        CaptureCount++; return capture.ColorRgba;
    }
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private sealed record SaveEnvelope(string GameId,int SaveSchema,string SourceHash,string Payload);
    internal string SavePath=>Path.Combine(DataDirectory,"saves",Code.GameId,"schema-"+Code.SaveSchema,"current.save");
    internal void SaveGame()
    {
        string path = SavePath; Directory.CreateDirectory(Path.GetDirectoryName(path)!);
         File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(new SaveEnvelope(Code.GameId,Code.SaveSchema,sourceHash,Code.Save()),Json)); File.Move(path + ".tmp", path, true);
    }
    internal void LoadGame()
    {
        string path=SavePath;
        if(!File.Exists(path)){string legacy=Path.Combine(DataDirectory,"saves/current.save");if(File.Exists(legacy))path=legacy;}
        if (!File.Exists(path)) throw new FileNotFoundException("SAVE_NOT_FOUND", path);
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("SAVE_SIZE");
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            var save=JsonSerializer.Deserialize<SaveEnvelope>(bytes,Json)??throw new InvalidDataException("SAVE_NULL");
            if(save.GameId!=Code.GameId||save.SaveSchema!=Code.SaveSchema)throw new InvalidDataException("SAVE_INCOMPATIBLE");
            Code.Restore(save.Payload);
        }
        catch (Exception e) when (e is JsonException or FormatException or ArgumentException or InvalidOperationException or InvalidDataException or Engine.Simulation.Authoring.LogicAuthoringException or Engine.Simulation.EcsException)
        { throw new InvalidDataException("SAVE_INCOMPATIBLE_OR_CORRUPT", e); }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (Session is not null) { Session.Dispose(); Teardowns.Add(Session.Resources()); } cooker?.Dispose();
        File.WriteAllText(Path.Combine(output, "operations.json"), JsonSerializer.Serialize(Operations, Json));
        File.WriteAllText(Path.Combine(output, "teardowns.json"), JsonSerializer.Serialize(Teardowns, Json));
    }
}
