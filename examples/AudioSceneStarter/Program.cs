using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Simulation.Authoring;
using Samples.Scene;

if (args.Length is < 3 or > 4 || args.Length == 4 && args[3] != "--self-test") throw new ArgumentException("base-shaders overlay-shaders new-output [--self-test]");
string shaders = Path.GetFullPath(args[0]), overlayShaders = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]); bool test = args.Length == 4;
GameFormat.NewDirectory(output); var nativeBefore = WindowsTextRasterizer.NativeObservation();
var textCache = new TextAssetCache(); Texture2DAsset Text(string value, int width = 390, int height = 60, float size = 26) => textCache.GetOrCook(value, new(FontSize: size, Width: width, Height: height)).Texture;
var doc = new UiDocument();
var panel = doc.AddPanel("menu", UiRectTransform.Fixed(24, 24, 440, 410), new(.012f, .022f, .04f, .96f), blocksInput: true);
doc.AddImage("heading", UiRectTransform.Fixed(20, 12, 390, 60), Text("音声・BGM・効果音", size: 29), panel);
var add = doc.AddButton("score", UiRectTransform.Fixed(20, 85, 400, 72), Text("加点する・効果音"), panel);
var toggle = doc.AddButton("toggle", UiRectTransform.Fixed(20, 174, 400, 72), Text("右側の説明を切り替え"), panel);
var disabled = doc.AddButton("disabled", UiRectTransform.Fixed(20, 263, 400, 72), Text("無効なボタン"), panel); doc.SetEnabled(disabled, false);
doc.AddImage("hint", UiRectTransform.Fixed(20, 350, 390, 48), Text("Tab / Shift+Tab / Enter / Space", 390, 48, 20), panel);
var info = doc.AddPanel("info", UiRectTransform.Anchored(new(1, 0), new(1, 0), new(370, 190), new(-24, 24)), new(.025f, .015f, .04f, .94f));
doc.AddImage("instructions", UiRectTransform.Fixed(14, 10, 340, 170), Text("クリックで選択・実行。\n右ドラッグで視点。\nWASD / QE で移動。\nEscでFocusを解除。", 340, 170, 24), info);
var hud = doc.AddPanel("hud", UiRectTransform.Anchored(Vector2.One, Vector2.One, new(410, 95), new(-24, -24)), new(.015f, .035f, .025f, .96f));
var scoreImage = doc.AddImage("score-text", UiRectTransform.Fixed(14, 12, 380, 65), Text("Score 0", 380, 65, 34), hud);
var pauseMusic = doc.AddButton("pause-music", UiRectTransform.Fixed(24, 450, 440, 64), Text("BGMを一時停止", 420, 60, 26));
string assetsRoot = Path.Combine(output, "assets"); Directory.CreateDirectory(assetsRoot);
File.WriteAllBytes(Path.Combine(assetsRoot, "music.wav"), AudioAssets.Music()); File.WriteAllBytes(Path.Combine(assetsRoot, "effect.wav"), AudioAssets.Effect());
var assetCache = new AssetCache(assetsRoot, Path.Combine(output, "cache"), new(64 * 1024 * 1024, 64 * 1024 * 1024));
var musicAsset = WaveAudioImport.ImportCached(assetCache, "music.wav"); var effectAsset = WaveAudioImport.ImportCached(assetCache, "effect.wav");
if (!WaveAudioImport.ImportCached(assetCache, "music.wav").Hit || assetCache.ImportCalls != 2) throw new Exception("AUDIO_CACHE");
File.WriteAllBytes(Path.Combine(output, "preview.wav"), AudioAssets.Preview(musicAsset.Clip, effectAsset.Clip));
musicAsset.Clip.Save(Path.Combine(output, "music.audio")); effectAsset.Clip.Save(Path.Combine(output, "effect.audio"));
var mixer = new AudioMixer(); mixer.AddBus("music", 250); mixer.AddBus("sfx", 400);
var bgm = mixer.Play(musicAsset.Clip, new(Loop: true, Bus: "music")); WindowsAudioOutput? audio = null;
bool musicPaused = false; int effects = 0, pauseToggles = 0;
var input = new InputActionMap(FreeCameraController.DefaultBindings.Concat(UiInteraction.DefaultBindings).Concat(new[] { new InputActionBinding("app.exit", InputSource.Keyboard, "q") }));
using var window = new GameWindow(input, new("Audio | BGM / Effects / Pause | RMB camera / WASD | Q close"));
var interaction = new UiInteraction(); var worldPointer = new PointerInteraction(); var progress = new WidgetProgress(); bool infoVisible = true;
var game = SceneGame.Create(); int selfChecks = SceneGame.SelfCheck(); for (int i = 0; i < 400; i++) game.Session.Step();
var camera = new FreeCameraController(new(5, 3.5f, 7), new(0, .8f, 0));
var authored = ForwardCamera.Create(camera.Position, new(0, .8f, 0), new(5, 7, 4), Vector3.Zero) with { Ambient = .35f };
var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 16f / 9, .1f, 100); projection.M22 = -projection.M22;
authored = authored with { ViewProjection = Matrix4x4.CreateLookAt(authored.Eye, authored.Eye - authored.ViewDirection, Vector3.UnitY) * projection };
var builder = new RenderSceneBuilder().AddCamera("main", authored); using var physics = game.Bind(builder, "primitives");
string Shader(string name) => Path.Combine(shaders, name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("forward.frag.spv"), Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"))
{ MaterialPackage = MaterialShaderPackage.Load(Shader("material-default/package.json")), OverlayShaders = new(Path.Combine(overlayShaders, "ui-overlay.vert.spv"), Path.Combine(overlayShaders, "ui-overlay.frag.spv")) };
var renderer = new ForwardRenderer(paths, null, null, gpuPresentation: true); ForwardWindowPresenter? presenter = null;
var clock = Stopwatch.StartNew(); double previous = clock.Elapsed.TotalSeconds; int frameNumber = 0, uiActivations = 0, worldClicks = 0, cancelled = 0, blockedDown = 0;
long lastScore = 0, sizeRevision = window.SizeRevision; int initialWidth = window.Width; var captures = new List<string>(); var trace = new List<string>();
UiLayoutFrame layout = doc.Layout(window.Width, window.Height); UiViewport viewport = new(window.Width, window.Height); RenderSceneFrame scene = Scene();
Vector2 worldTarget = default; bool resized = false, anchored = false, keyboardFocus = false;
try
{
    try { audio = new WindowsAudioOutput(mixer); }
    catch (AudioOutputException error) when (error.Code == "AUDIO_DEVICE_OPEN") { File.WriteAllText(Path.Combine(output, "device-unavailable.txt"), error.Code + ":" + error.NativeResult); }
    presenter = renderer.CreateWindowPresenter(window.Handle); WidgetNative.Focus(window.Handle);
    while (window.IsOpen)
    {
        frameNumber++; int points = 0;
        if (test)
        {
            if (frameNumber == 1) Mouse(0x200, 0, 100, 140);
            if (frameNumber == 2) Mouse(0x201, 1, 100, 140);
            if (frameNumber == 3) Mouse(0x202, 0, 100, 140);
            if (frameNumber == 5) Tap(0x09);
            if (frameNumber == 6) Key(0x0d, true);
            if (frameNumber == 7) Key(0x0d, false);
            if (frameNumber == 8) { Key(0x10, true); Tap(0x09); }
            if (frameNumber == 9) { Key(0x10, false); Key(0x20, true); }
            if (frameNumber == 10) Key(0x20, false);
            if (frameNumber == 11) Mouse(0x201, 1, 100, 140);
            if (frameNumber == 12) doc.SetEnabled(add, false);
            if (frameNumber == 13) Mouse(0x202, 0, 100, 140);
            if (frameNumber == 14) doc.SetEnabled(add, true);
            if (frameNumber == 15)
            {
                // Use the real scene projection and CPU mesh picker, rather than a magic screen coordinate.
                var sphere = game.Session.Physics.Bodies.First(body => body.State.Definition.Id == 2).State.Position;
                var center = new Vector3((float)(sphere.XRaw / 4294967296d), (float)(sphere.YRaw / 4294967296d), (float)(sphere.ZRaw / 4294967296d));
                ScreenRay.Project(scene.Camera, center, new(0, 0, window.Width, window.Height), out worldTarget);
                Mouse(0x201, 1, (int)worldTarget.X, (int)worldTarget.Y);
            }
            if (frameNumber == 16) Mouse(0x202, 0, (int)worldTarget.X, (int)worldTarget.Y);
            if (frameNumber == 18) WidgetNative.Resize(window.Handle, 0, 0, 0, 1600, 940, 6);
            if (frameNumber == 20) Mouse(0x204, 2, 700, 450);
            if (frameNumber == 21) { Mouse(0x200, 2, 740, 465); Mouse(0x205, 0, 740, 465); }
            if (frameNumber == 25) { Key(0x53, true); Key(0x10, true); }
            if (frameNumber == 31) { Key(0x53, false); Key(0x10, false); }
            if (frameNumber is 33 or 34) { Mouse(0x201, 1, 100, 480); Mouse(0x202, 0, 100, 480); }
        }
        var snapshot = window.PumpEvents(); var pointers = window.TakePointerEvents(); if (!window.IsOpen) break;
        if (snapshot["app.exit"].Pressed) { window.Close(); break; }
        viewport = new(window.Width, window.Height); layout = doc.Layout(Math.Max(1, window.Width), Math.Max(1, window.Height));
        Apply(interaction.Refresh(layout, viewport));
        var picker = scene.CreatePicker();
        foreach (var pointer in pointers)
        {
            var result = interaction.ProcessPointer(pointer, layout, viewport); Apply(result);
            if (result.Handled && pointer.Kind == PointerEventKind.Down) blockedDown++;
            if (!result.Handled)
            {
                var surface = new ScreenViewport(0, 0, Math.Max(1, pointer.SurfaceWidth), Math.Max(1, pointer.SurfaceHeight));
                foreach (var e in worldPointer.Process(pointer, picker, surface))
                    if (e.Kind == PointerInteractionKind.Click && e.Target.ObjectId is 1 or 2 or 3) { worldClicks++; points++; }
            }
        }
        Apply(interaction.ProcessActions(snapshot, layout, viewport));
        if (frameNumber == 8) keyboardFocus = interaction.Focused == add;
        for (int i = 0; i < points; i++) { mixer.Play(effectAsset.Clip, new(Bus: "sfx")); effects++; } progress.Step(points); if (progress.Score != lastScore) { doc.SetImage(scoreImage, Text("Score " + progress.Score, 380, 65, 34)); lastScore = progress.Score; }
        double now = clock.Elapsed.TotalSeconds; float dt = test ? (frameNumber is >= 25 and <= 30 ? .1f : 1f / 60) : (float)Math.Clamp(now - previous, 0, .1); previous = now;
        camera.Update(snapshot, dt); game.Session.Step(); physics.Synchronize(); builder.SetCamera("main", camera.Apply(authored)); scene = Scene();
        layout = doc.Layout(Math.Max(1, window.Width), Math.Max(1, window.Height)); Apply(interaction.Refresh(layout, viewport));
        if (viewport.Width == 0 || viewport.Height == 0) { Thread.Sleep(10); continue; }
        if (window.SizeRevision != sizeRevision) { presenter.Resize((uint)window.Width, (uint)window.Height); sizeRevision = window.SizeRevision; resized = window.Width != initialWidth; }
        if (layout.TryGet(hud, out var hudNode)) anchored = MathF.Abs(hudNode.Bounds.X + hudNode.Bounds.Width - (window.Width - 24)) < .01f;
        string? capture = test ? frameNumber switch { 1 => "hover", 2 => "pressed", 4 => "near", 8 => "keyboard-focus", 19 => "resized", 28 => "travel", 40 => "far", _ => null } : null;
        var presented = presenter.Present(scene.ToForwardFrameInput() with { Overlay = layout.Draw(interaction) }, capture is not null);
        if (presented.ImageReadbackBytes != 0 || presented.CpuImageTransferBytes != 0) throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if (capture is not null) { Png.Write(Path.Combine(output, capture + ".png"), presenter.CaptureDiagnosticRgba(), 1920, 1080); captures.Add(capture); }
        if (test && frameNumber >= 40) { window.Close(); break; }
        void Apply(UiInputResult result)
        {
            foreach (var e in result.Events)
            {
                trace.Add(frameNumber + ":" + e.Kind + ":" + e.Target.Name + ":" + (e.Pointer?.Device ?? "action"));
                if (e.Kind == UiEventKind.Cancelled) cancelled++;
                if (e.Kind != UiEventKind.Activated) continue;
                uiActivations++;
                if (e.Target == add) points++;
                else if (e.Target == toggle) { infoVisible = !infoVisible; doc.SetVisible(info, infoVisible); }
                else if (e.Target == pauseMusic) { musicPaused = !musicPaused; if (!mixer.SetPaused(bgm, musicPaused)) throw new Exception("BGM_LIFETIME"); pauseToggles++; doc.SetImage(pauseMusic, Text(musicPaused ? "BGMを再開" : "BGMを一時停止", 420, 60, 26)); }
            }
        }
    }
}
finally { try { mixer.StopAll(); if (audio is not null) { try { audio.StopAndFlush(); } finally { audio.Dispose(); } } } finally { presenter?.Dispose(); renderer.Dispose(); } }
var sound = audio?.Observation();
if (sound is not null && (sound.Status != "closed" || sound.SubmittedBlocks == 0 || sound.PlayedFrames == 0 || sound.Allocations != sound.Frees || sound.HandlesOpened != sound.HandlesClosed || sound.Prepared != sound.Unprepared || sound.Fault is not null)) throw new Exception("AUDIO_RESOURCE_OR_OUTPUT");
if (test && (effects != 3 || pauseToggles != 2 || musicPaused || mixer.Observation().StartedVoices != 4 || mixer.Observation().Voices != 0)) throw new Exception("AUDIO_GAME_SELF_TEST");
using (var file = File.Create(Path.Combine(output, "audio.json"))) using (var json = new Utf8JsonWriter(file, new() { Indented = true }))
{
    json.WriteStartObject(); json.WriteString("deviceStatus", sound?.Status ?? "unavailable"); json.WriteNumber("effects", effects); json.WriteNumber("pauseToggles", pauseToggles); json.WriteNumber("cacheImports", assetCache.ImportCalls);
    json.WriteNumber("submitted", sound?.SubmittedBlocks ?? 0); json.WriteNumber("completed", sound?.CompletedBlocks ?? 0); json.WriteNumber("cancelled", sound?.CancelledBlocks ?? 0); json.WriteNumber("playedFrames", sound?.PlayedFrames ?? 0);
    json.WriteNumber("allocations", sound?.Allocations ?? 0); json.WriteNumber("frees", sound?.Frees ?? 0); json.WriteNumber("prepared", sound?.Prepared ?? 0); json.WriteNumber("unprepared", sound?.Unprepared ?? 0);
    json.WriteNumber("handlesOpened", sound?.HandlesOpened ?? 0); json.WriteNumber("handlesClosed", sound?.HandlesClosed ?? 0); json.WriteString("submittedPcmSha256", sound?.SubmittedPcmSha256); json.WriteString("scope", sound?.Scope); json.WriteEndObject();
}
if (presenter is null) throw new Exception("PRESENTER_MISSING"); var resources = renderer.Resources(); var consumer = presenter.Resources(); var native = WindowsTextRasterizer.NativeObservation();
if (resources.Live != 0 || resources.AllocationBytes != 0 || consumer.Live != 0 || consumer.AllocationBytes != 0 || consumer.NtHandlesOpened != consumer.NtHandlesClosed || native.Live != nativeBefore.Live) throw new Exception("RESOURCE_RETAINED");
if (test && (consumer.PresentCount != 40 || progress.Score != 3 || uiActivations != 5 || worldClicks != 1 || cancelled != 1 || blockedDown != 4 || !resized || !anchored || !keyboardFocus || captures.Count != 7)) throw new Exception($"AUDIO_UI_SELF_TEST score={progress.Score}, ui={uiActivations}, world={worldClicks}, cancel={cancelled}, blocked={blockedDown}, resized={resized}, anchor={anchored}, keyboard={keyboardFocus}");
File.WriteAllText(Path.Combine(output, "events.txt"), string.Join('\n', trace)); File.WriteAllBytes(Path.Combine(output, "session.bin"), game.Session.Save()); File.WriteAllBytes(Path.Combine(output, "logic.bin"), progress.World.Save());
using (var stream = File.Create(Path.Combine(output, "widgets.json"))) using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
{
    writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteNumber("frames", consumer.PresentCount); writer.WriteNumber("selfChecks", selfChecks);
    writer.WriteNumber("score", progress.Score); writer.WriteNumber("uiActivations", uiActivations); writer.WriteNumber("worldClicks", worldClicks); writer.WriteNumber("cancelledPresses", cancelled); writer.WriteNumber("blockedDown", blockedDown);
    writer.WriteBoolean("resized", resized); writer.WriteBoolean("anchorRetained", anchored); writer.WriteBoolean("keyboardFocus", keyboardFocus); writer.WriteNumber("ordinaryImageReadbackBytes", 0); writer.WriteNumber("cpuImageTransferBytes", 0);
    writer.WriteNumber("diagnosticCaptures", presenter.DiagnosticObservation().Captures); writer.WriteNumber("rendererCreated", resources.Created); writer.WriteNumber("rendererDestroyed", resources.Destroyed);
    writer.WriteNumber("presenterCreated", consumer.Created); writer.WriteNumber("presenterDestroyed", consumer.Destroyed); writer.WriteNumber("handlesOpened", consumer.NtHandlesOpened); writer.WriteNumber("handlesClosed", consumer.NtHandlesClosed);
    writer.WriteNumber("nativeTextAcquired", native.Acquired - nativeBefore.Acquired); writer.WriteNumber("nativeTextReleased", native.Released - nativeBefore.Released); writer.WriteEndObject();
}
Console.WriteLine($"Audio scene: {consumer.PresentCount} Present; score={progress.Score}, UI={uiActivations}, world={worldClicks}, cancel={cancelled}, renderer {resources.Created}/{resources.Destroyed}.");
RenderSceneFrame Scene() { string state = "{\"tick\":" + game.Session.Tick + "}", hash = GameFormat.Hash(state); return builder.BuildFrame(new("audio-scene", hash, state, hash, hash, checked((int)game.Session.Tick), 1, 1), "main", shadowEnabled: false); }
void Key(uint code, bool down) => WidgetNative.Send(window.Handle, down ? 0x100u : 0x101u, code, 0);
void Tap(uint code) { Key(code, true); Key(code, false); }
void Mouse(uint message, nuint button, int x, int y) => WidgetNative.Send(window.Handle, message, button, (nint)((y << 16) | (x & 0xffff)));
internal sealed class WidgetProgress
{
    public LogicWorld World { get; }
    private readonly LogicActor actor;
    private readonly LogicField<long> pending, score;
    public long Score => actor.Read(score);
    public WidgetProgress()
    {
        var control = new LogicState("widget.control"); pending = control.Int64("activations", minimum: 0, maximum: 4096);
        var progress = new LogicState("widget.progress"); score = progress.Int64("score", minimum: 0);
        World = new LogicRecipe(control, progress).Use("score", new LogicRule(new("widget.score", 1, reads: [control, progress], writes: [progress]), frame =>
        { foreach (var entity in frame.Query(control, progress)) entity.Write(score, checked(entity.Read(score) + entity.Read(pending))); })).Build(seed: 42);
        actor = World.Spawn("player", "Player", control.Create(), progress.Create());
    }
    public void Step(int count) => World.Step(World.CreateInput().With(actor, pending, (long)count));
}
internal static partial class WidgetNative
{
    [LibraryImport("user32.dll", EntryPoint = "SetFocus")] internal static partial nint Focus(nint hwnd);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] internal static partial nint Send(nint hwnd, uint message, nuint key, nint parameter);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos")] internal static partial int Resize(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}

