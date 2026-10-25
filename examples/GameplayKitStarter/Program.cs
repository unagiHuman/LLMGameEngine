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


if (args.Length is < 3 or > 4 || args.Length == 4 && args[3] != "--self-test") throw new ArgumentException("base-shaders overlay-shaders new-output [--self-test]");
string shaders = Path.GetFullPath(args[0]), overlayShaders = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]); bool test = args.Length == 4;
GameFormat.NewDirectory(output); var nativeBefore = WindowsTextRasterizer.NativeObservation();
Texture2DAsset Text(string value, int width = 390, int height = 60, float size = 26) => WindowsTextRasterizer.Cook(value, new(FontSize: size, Width: width, Height: height)).Texture;
var doc = new UiDocument();
var panel = doc.AddPanel("menu", UiRectTransform.Fixed(24, 24, 440, 410), new(.012f, .022f, .04f, .96f), blocksInput: true);
doc.AddImage("heading", UiRectTransform.Fixed(20, 12, 390, 60), Text("HP・Pickup・Timer・Goal", size: 29), panel);
var add = doc.AddButton("score", UiRectTransform.Fixed(20, 85, 400, 72), Text("加点イベント"), panel);
var toggle = doc.AddButton("toggle", UiRectTransform.Fixed(20, 174, 400, 72), Text("右側の説明を切り替え"), panel);
doc.AddButton("heal", UiRectTransform.Fixed(20, 263, 400, 72), Text("HPを10回復"), panel);
doc.AddImage("hint", UiRectTransform.Fixed(20, 350, 390, 48), Text("Tab / Shift+Tab / Enter / Space", 390, 48, 20), panel);
var info = doc.AddPanel("info", UiRectTransform.Anchored(new(1, 0), new(1, 0), new(370, 190), new(-24, 24)), new(.025f, .015f, .04f, .94f));
doc.AddImage("instructions", UiRectTransform.Fixed(14, 10, 340, 170), Text("黄色の上でE：扉を開く。\n右ドラッグで視点。\nWASD / QE で移動。\nEscでFocusを解除。", 340, 170, 24), info);
var hud = doc.AddPanel("hud", UiRectTransform.Anchored(Vector2.One, Vector2.One, new(410, 150), new(-24, -24)), new(.015f, .035f, .025f, .96f));
var scoreImage = doc.AddImage("score-text", UiRectTransform.Fixed(14, 12, 380, 65), Text("Score 0", 380, 65, 34), hud);
var statusImage = doc.AddImage("event-status", UiRectTransform.Fixed(14, 90, 380, 48), Text("HP 100 / Goal 0", 380, 48, 24), hud); var input = new InputActionMap(FreeCameraController.DefaultBindings.Concat(UiInteraction.DefaultBindings).Concat(new[] { new InputActionBinding("app.exit", InputSource.Keyboard, "q"), new InputActionBinding("interact", InputSource.Keyboard, "e") }));
using var window = new GameWindow(input, new("Gameplay Kit | HP / Pickup / Door / Timer / Goal | RMB camera | Q close"));
var interaction = new UiInteraction(); var worldPointer = new PointerInteraction(); var game = KitScene.Create(); game.Session.TryGetHandle(KitScene.Id(2), out var sensorHandle); var progress = new KitScenario(new(KitScene.Id(2), sensorHandle), record: test); bool infoVisible = true;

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
long lastHp = -1; bool lastGoal = false; long lastScore = -1, sizeRevision = window.SizeRevision; int initialWidth = window.Width; var captures = new List<string>(); var trace = new List<string>();
UiLayoutFrame layout = doc.Layout(window.Width, window.Height); UiViewport viewport = new(window.Width, window.Height); RenderSceneFrame scene = Scene();
Vector2 worldTarget = default; bool resized = false, anchored = false, keyboardFocus = false;
try
{
    presenter = renderer.CreateWindowPresenter(window.Handle); WidgetNative.Focus(window.Handle);
    while (window.IsOpen)
    {
        frameNumber++; var uiEvents = new List<UiEvent>(); var pointerEvents = new List<PointerInteractionEvent>();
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
                // Project the static door. Send a complete native click before queued OS moves can turn it into a drag.
                var pickPosition = game.Session.Physics.Bodies.First(body => body.State.Definition.Id == 3).State.Position;
                var center = new Vector3((float)(pickPosition.XRaw / 4294967296d), (float)(pickPosition.YRaw / 4294967296d), (float)(pickPosition.ZRaw / 4294967296d));
                ScreenRay.Project(scene.Camera, center, new(0, 0, window.Width, window.Height), out worldTarget);
                Mouse(0x201, 1, (int)worldTarget.X, (int)worldTarget.Y);
                Mouse(0x202, 0, (int)worldTarget.X, (int)worldTarget.Y);
            }

            if (frameNumber == 18) WidgetNative.Resize(window.Handle, 0, 0, 0, 1600, 940, 6);
            if (frameNumber == 20) Mouse(0x204, 2, 700, 450);
            if (frameNumber == 21) { Mouse(0x200, 2, 740, 465); Mouse(0x205, 0, 740, 465); }
            if (frameNumber == 25) { Key(0x53, true); Key(0x10, true); }
            if (frameNumber == 34) { Mouse(0x201, 1, 100, 320); Mouse(0x202, 0, 100, 320); } if (frameNumber == 30) Tap(0x45); if (frameNumber == 31) { Key(0x53, false); Key(0x10, false); }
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
                var worldEvents = worldPointer.Process(pointer, picker, surface); pointerEvents.AddRange(worldEvents); foreach (var e in worldEvents)
                    if (e.Kind == PointerInteractionKind.Click && e.Target.ObjectId is 1 or 2 or 3) { worldClicks++; }
            }
        }
        Apply(interaction.ProcessActions(snapshot, layout, viewport));
        if (frameNumber == 8) keyboardFocus = interaction.Focused == add;
        var common = new List<GameplayEvent>();
        for (int i = 0; i < 4; i++) common.AddRange(GameplayEventAdapters.Physics(game.Session, game.Session.Step()));
        common.AddRange(GameplayEventAdapters.Actions(snapshot)); common.AddRange(GameplayEventAdapters.Ui(uiEvents, frameNumber));
        common.AddRange(GameplayEventAdapters.Pointer(pointerEvents, frameNumber, identity => physics.TryResolve(identity, out var target) ? new(target.Entity, target.Handle) : null));
        progress.Step(new(progress.World.Tick + 1, "kit-demo", common));
        if (progress.DoorJustOpened && game.Session.TryGetHandle(KitScene.Id(3), out var doorHandle)) game.Session.QueueDestroy(doorHandle); if (progress.Score != lastScore || progress.Hp != lastHp || progress.GoalDone != lastGoal) { doc.SetImage(scoreImage, Text("Score " + progress.Score, 380, 65, 34)); doc.SetImage(statusImage, Text($"HP {progress.Hp} / Goal {(progress.GoalDone ? 1 : 0)}", 380, 48, 24)); lastScore = progress.Score; lastHp = progress.Hp; lastGoal = progress.GoalDone; }
        double now = clock.Elapsed.TotalSeconds; float dt = test ? (frameNumber is >= 25 and <= 30 ? .1f : 1f / 60) : (float)Math.Clamp(now - previous, 0, .1); previous = now;
        camera.Update(snapshot, dt); physics.Synchronize(); builder.SetCamera("main", camera.Apply(authored)); scene = Scene();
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
            uiEvents.AddRange(result.Events); foreach (var e in result.Events)
            {
                trace.Add(frameNumber + ":" + e.Kind + ":" + e.Target.Name + ":" + (e.Pointer?.Device ?? "action"));
                if (e.Kind == UiEventKind.Cancelled) cancelled++;
                if (e.Kind != UiEventKind.Activated) continue;
                uiActivations++;

                if (e.Target == toggle) { infoVisible = !infoVisible; doc.SetVisible(info, infoVisible); }
            }
        }
    }
}
finally { presenter?.Dispose(); renderer.Dispose(); }
if (presenter is null) throw new Exception("PRESENTER_MISSING"); var resources = renderer.Resources(); var consumer = presenter.Resources(); var native = WindowsTextRasterizer.NativeObservation();
if (resources.Live != 0 || resources.AllocationBytes != 0 || consumer.Live != 0 || consumer.AllocationBytes != 0 || consumer.NtHandlesOpened != consumer.NtHandlesClosed || native.Live != nativeBefore.Live) throw new Exception("RESOURCE_RETAINED");
if (test && (consumer.PresentCount != 40 || progress.Score != 13 || uiActivations != 4 || worldClicks != 1 || cancelled != 1 || blockedDown != 3 || !resized || !anchored || !keyboardFocus || captures.Count != 7)) throw new Exception($"WIDGET_SELF_TEST score={progress.Score}, ui={uiActivations}, world={worldClicks}, cancel={cancelled}, blocked={blockedDown}, resized={resized}, anchor={anchored}, keyboard={keyboardFocus}");
File.WriteAllText(Path.Combine(output, "events.txt"), string.Join('\n', trace)); File.WriteAllBytes(Path.Combine(output, "session.bin"), game.Session.Save()); File.WriteAllBytes(Path.Combine(output, "logic.bin"), progress.World.Save());
using (var stream = File.Create(Path.Combine(output, "widgets.json"))) using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
{
    writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteNumber("frames", consumer.PresentCount); 
    writer.WriteNumber("score", progress.Score); writer.WriteNumber("uiActivations", uiActivations); writer.WriteNumber("worldClicks", worldClicks); writer.WriteNumber("cancelledPresses", cancelled); writer.WriteNumber("blockedDown", blockedDown);
    writer.WriteBoolean("resized", resized); writer.WriteBoolean("anchorRetained", anchored); writer.WriteBoolean("keyboardFocus", keyboardFocus); writer.WriteNumber("ordinaryImageReadbackBytes", 0); writer.WriteNumber("cpuImageTransferBytes", 0);
    writer.WriteNumber("diagnosticCaptures", presenter.DiagnosticObservation().Captures); writer.WriteNumber("rendererCreated", resources.Created); writer.WriteNumber("rendererDestroyed", resources.Destroyed);
    writer.WriteNumber("presenterCreated", consumer.Created); writer.WriteNumber("presenterDestroyed", consumer.Destroyed); writer.WriteNumber("handlesOpened", consumer.NtHandlesOpened); writer.WriteNumber("handlesClosed", consumer.NtHandlesClosed);
    writer.WriteNumber("nativeTextAcquired", native.Acquired - nativeBefore.Acquired); writer.WriteNumber("nativeTextReleased", native.Released - nativeBefore.Released); writer.WriteEndObject();
}
if (test && (progress.Pickups != 1 || progress.Doors != 1 || progress.Hp != 85 || !progress.GoalDone || progress.TimeLeft != 0 || game.Session.TryGetHandle(KitScene.Id(3), out _) || !progress.VerifyReplay())) throw new Exception("KIT_DEMO_SELF_TEST");
progress.SaveHistory(Path.Combine(output, "kit-history.bin"));
File.WriteAllText(Path.Combine(output, "kit-result.txt"), $"pickup={progress.Pickups};door={progress.Doors};hp={progress.Hp};score={progress.Score};time={progress.TimeLeft};goal={progress.GoalDone};replay={test}");
Console.WriteLine($"Gameplay kit scene: {consumer.PresentCount} Present; score={progress.Score}, UI={uiActivations}, world={worldClicks}, cancel={cancelled}, renderer {resources.Created}/{resources.Destroyed}.");
RenderSceneFrame Scene() { string state = "{\"tick\":" + game.Session.Tick + "}", hash = GameFormat.Hash(state); return builder.BuildFrame(new("gameplay-kit", hash, state, hash, hash, checked((int)game.Session.Tick), 1, 1), "main", shadowEnabled: false); }
void Key(uint code, bool down) => WidgetNative.Send(window.Handle, down ? 0x100u : 0x101u, code, 0);
void Tap(uint code) { Key(code, true); Key(code, false); }
void Mouse(uint message, nuint button, int x, int y) => WidgetNative.Send(window.Handle, message, button, (nint)((y << 16) | (x & 0xffff)));
internal static partial class WidgetNative
{
    [LibraryImport("user32.dll", EntryPoint = "SetFocus")] internal static partial nint Focus(nint hwnd);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] internal static partial nint Send(nint hwnd, uint message, nuint key, nint parameter);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos")] internal static partial int Resize(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
