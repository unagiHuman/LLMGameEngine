using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length is < 2 or > 3 || args.Length == 3 && args[2] != "--self-test") throw new ArgumentException("shaders new-output [--self-test]");
string shaders = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]); bool test = args.Length == 3; GameFormat.NewDirectory(output);
var nativeBefore = WindowsTextRasterizer.NativeObservation(); var textCache = new TextAssetCache(); var interaction = new UiInteraction();
Texture2DAsset Text(string s, int width = 700, int height = 150) => textCache.GetOrCook(s, new(FontSize: 22, Width: width, Height: height)).Texture;
var doc = new UiDocument(); var panel = doc.AddPanel("help", UiRectTransform.Fixed(20, 20, 730, 175), new(.015f, .025f, .04f, .95f));
doc.AddImage("controls", UiRectTransform.Fixed(12, 10, 700, 150), Text("Navigation / NPC   青:追跡  緑:逃走  黄:対象\n1:対象を左 / 2:壁の右 / 0:対象なし / 3:世代更新\nN:音刺激 / P:停止再開 / F5:Nav保存 / F9:復元\n右drag:自由視点 / WASD・QE:Camera / F10:終了"), panel);
var hud = doc.AddPanel("hud", UiRectTransform.Anchored(Vector2.One, Vector2.One, new(730, 135), new(-20, -20)), new(.015f, .025f, .04f, .95f));
var status = doc.AddImage("status", UiRectTransform.Fixed(12, 10, 700, 110), Text("準備中", 700, 110), hud);
var bindings = FreeCameraController.DefaultBindings.Concat(Enumerable.Range(0, 4).Select(i => new InputActionBinding("target." + i, InputSource.Keyboard, i.ToString()))).Concat(new[] {
    new InputActionBinding("sound", InputSource.Keyboard, "n"), new InputActionBinding("pause", InputSource.Keyboard, "p"), new InputActionBinding("save", InputSource.Keyboard, "key-74"), new InputActionBinding("load", InputSource.Keyboard, "key-78"), new InputActionBinding("app.exit", InputSource.Keyboard, "key-79") });
var input = new InputActionMap(bindings); using var window = new GameWindow(input, new("G6 Navigation NPC | 1/2 target N sound P pause | RMB + WASD | F10 close"));
var world = new NavigationLabWorld(); byte[] physicsBefore = world.Obstacles.Save();
var free = new FreeCameraController(new(-10, 10, 14), new(0, .5f, 0));
var authored = ForwardCamera.Create(new(-10, 10, 14), new(0, .5f, 0), new(-4, 8, 6), Vector3.Zero) with { Ambient = .5f };
string Shader(string name) => Path.Combine(shaders, name);
var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("forward.frag.spv"), Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"))
{ MaterialPackage = MaterialShaderPackage.Load(Shader("material-default/package.json")), OverlayShaders = new(Shader("ui-overlay.vert.spv"), Shader("ui-overlay.frag.spv")) };
var renderer = new ForwardRenderer(paths, null, null, gpuPresentation: true); ForwardWindowPresenter? presenter = null;
var timer = Stopwatch.StartNew(); double previousTime = timer.Elapsed.TotalSeconds; long sizeRevision = window.SizeRevision;
int frame = 0, attacks = 0, sounds = 0, pauses = 0, saves = 0, loads = 0, failed = 0, occluded = 0; bool restoredExactly = false, crossedWall = false;
byte[]? savedGuard = null, savedRunner = null; string lastStatus = "";
var trace = new List<string>(); var events = new List<string>(); var captures = new List<string>(); var cameras = new HashSet<string>(); var states = new HashSet<NpcState>(); var updateMs = new List<double>(); var presentMs = new List<double>();
try
{
    presenter = renderer.CreateWindowPresenter(window.Handle);
    while (window.IsOpen)
    {
        frame++;
        if (test)
        {
            FocusTestWindow();
            if (frame == 13) Tap(0x31); if (frame == 42) Tap(0x32); if (frame is 48 or 60 or 72 or 84 or 96) Tap(0x4e);
            if (frame is 26 or 30) Tap(0x50); if (frame == 65) Tap(0x74); if (frame == 70) Tap(0x78);
            if (frame == 130) { var p = NavigationLabWorld.Float(world.Guard.Position); free = new(p + new Vector3(3, 2.4f, 4), p); }
            if (frame is >= 132 and < 140) Key(0x44, true); if (frame == 140) Key(0x44, false); if (frame is >= 132 and <= 140) Drag(6, 0);
            if (frame == 156) free = new(new(11, 11, 15), new(0, .7f, 0));
        }
        var snapshot = window.PumpEvents(); window.TakePointerEvents(); if (!window.IsOpen) break;
        if (snapshot["app.exit"].Pressed) { window.Close(); break; }
        if (window.Width == 0 || window.Height == 0) { Thread.Sleep(10); continue; }
        if (window.SizeRevision != sizeRevision) { presenter.Resize((uint)window.Width, (uint)window.Height); sizeRevision = window.SizeRevision; }
        for (int i = 0; i < 4; i++) if (snapshot["target." + i].Pressed) world.SelectTarget(i);
        if (snapshot["pause"].Pressed) { if (world.Guard.Paused) { world.Guard.Resume(); world.Runner.Resume(); } else { world.Guard.Pause(); world.Runner.Pause(); } pauses++; }
        if (snapshot["save"].Pressed) { savedGuard = world.Guard.Save(); savedRunner = world.Runner.Save(); File.WriteAllBytes(Path.Combine(output, "saved-guard.bin"), savedGuard); File.WriteAllBytes(Path.Combine(output, "saved-runner.bin"), savedRunner); saves++; }
        bool restored = false;
        if (snapshot["load"].Pressed && savedGuard is not null && savedRunner is not null)
        {
            world.Guard.Restore(savedGuard); world.Runner.Restore(savedRunner); restored = true; loads++;
            restoredExactly = world.Guard.Save().SequenceEqual(savedGuard) && world.Runner.Save().SequenceEqual(savedRunner); if (!restoredExactly) throw new Exception("NPC_RESTORE_CHANGED"); world.Synchronize();
        }
        if (test && frame == 75)
        {
            byte[] accepted = world.Guard.Save(), bad = accepted.ToArray(); bad[^1] ^= 1;
            try { world.Guard.Restore(bad); throw new Exception("BAD_SAVE_ACCEPTED"); } catch (GameException e) when (e.Code == "NAV_SNAPSHOT") { failed++; }
            if (!world.Guard.Save().SequenceEqual(accepted)) throw new Exception("FAILED_RESTORE_MUTATED");
        }
        double now = timer.Elapsed.TotalSeconds; float dt = test ? .1f : (float)Math.Clamp(now - previousTime, 0, .1); previousTime = now;
        bool sound = snapshot["sound"].Pressed; if (sound) sounds++;
        var updateClock = Stopwatch.StartNew();
        if (!restored) world.Step(Fix64.FromRaw(checked((long)Math.Round(dt * (double)Fix64.Scale))), sound); updateClock.Stop(); updateMs.Add(updateClock.Elapsed.TotalMilliseconds);
        var a = world.Guard.Frame; var b = world.Runner.Frame; states.Add(a.State); states.Add(b.State);
        if (a.State == NpcState.Investigate && !a.Visible) occluded++; if (world.Guard.Position.XRaw > NavigationLabWorld.F("1").Raw) crossedWall = true;
        if (!restored) foreach (var e in a.Events) { attacks++; events.Add($"{frame}:{e.SourceTick}:{e.Name}:{e.Target!.Value.Id}:{e.Target.Value.Lifetime}"); }
        free.Update(snapshot, test ? .05f : dt); var direction = free.Direction;
        var camera = new CameraLens(Far: 100).Apply(authored, new(free.Position, direction, Vector3.Normalize(Vector3.UnitY - direction * Vector3.Dot(Vector3.UnitY, direction)), CameraRigMode.Orbit, true, false, 1, 1, 1, false, false), window.Width / (float)window.Height);
        cameras.Add(free.Position + "/" + direction);
        string text = $"青 {a.State}  緑 {b.State}   視認 {(a.Visible ? 1 : 0)} / 音 {(a.Heard ? 1 : 0)}\n経路 {world.Guard.Route.Count}点 / 攻撃要求 {attacks} / 音刺激 {sounds}\nNav保存 {saves} / 復元 {loads} / 停止 {(world.Guard.Paused ? 1 : 0)}";
        if (text != lastStatus) { doc.SetImage(status, Text(text, 700, 110)); lastStatus = text; }
        trace.Add($"{frame}:{a.Tick}:{a.State}:{a.Position.XRaw}:{a.Position.ZRaw}:{a.Visible}:{a.Heard}:{b.State}:{b.Position.XRaw}:{b.Position.ZRaw}");
        string? capture = test ? frame switch { 10 => "patrol", 36 => "attack", 66 => "investigate", 70 => "restore", 130 => "near", 138 => "travel", 156 => "far", _ => null } : null;
        var presentClock = Stopwatch.StartNew(); var presented = presenter.Present(world.Frame(camera, frame).ToForwardFrameInput() with { Overlay = doc.Layout(window.Width, window.Height).Draw(interaction) }, capture is not null); presentClock.Stop(); presentMs.Add(presentClock.Elapsed.TotalMilliseconds);
        if (presented.ImageReadbackBytes != 0 || presented.CpuImageTransferBytes != 0) throw new Exception("ORDINARY_IMAGE_TRANSFER");
        if (capture is not null) { Png.Write(Path.Combine(output, capture + ".png"), presenter.CaptureDiagnosticRgba(), 1920, 1080); captures.Add(capture); File.WriteAllBytes(Path.Combine(output, capture + "-guard.bin"), world.Guard.Save()); }
        if (test && frame >= 180) { FocusTestWindow(); Tap(0x79); if (!window.PumpEvents()["app.exit"].Pressed) throw new Exception("F10_EXIT_NOT_BOUND"); window.Close(); break; }
    }
}
finally { presenter?.Dispose(); renderer.Dispose(); }
var resources = renderer.Resources(); var consumer = presenter!.Resources(); var native = WindowsTextRasterizer.NativeObservation();
if (resources.Live != 0 || resources.AllocationBytes != 0 || consumer.Live != 0 || consumer.AllocationBytes != 0 || consumer.NtHandlesOpened != consumer.NtHandlesClosed || native.Live != nativeBefore.Live) throw new Exception("RESOURCE_RETAINED");
if (!physicsBefore.SequenceEqual(world.Obstacles.Save())) throw new Exception("NPC_MUTATED_STATIC_PHYSICS");
if (test && (consumer.PresentCount != 180 || attacks == 0 || sounds != 5 || pauses != 2 || saves != 1 || loads != 1 || failed != 1 || !restoredExactly || !crossedWall || occluded == 0 || world.ClearanceChecks != 358 || captures.Count != 7 || cameras.Count < 8 || !new[] { NpcState.Patrol, NpcState.Chase, NpcState.Flee, NpcState.Investigate, NpcState.Attack }.All(states.Contains)))
    throw new Exception($"NPC_SELF_TEST frames={consumer.PresentCount};attacks={attacks};sound={sounds};pause={pauses};save={saves};load={loads};failed={failed};crossed={crossedWall};occluded={occluded};cameras={cameras.Count};states={string.Join(',', states)}");
File.WriteAllBytes(Path.Combine(output, "guard.bin"), world.Guard.Save()); File.WriteAllBytes(Path.Combine(output, "runner.bin"), world.Runner.Save()); File.WriteAllBytes(Path.Combine(output, "physics.bin"), physicsBefore);
File.WriteAllText(Path.Combine(output, "trace.txt"), string.Join('\n', trace)); File.WriteAllText(Path.Combine(output, "events.txt"), string.Join('\n', events)); updateMs.Sort(); presentMs.Sort();
using (var stream = File.Create(Path.Combine(output, "navigation-npc.json"))) using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
{
    w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteNumber("frames", consumer.PresentCount); w.WriteNumber("attacks", attacks); w.WriteNumber("sounds", sounds); w.WriteNumber("pauses", pauses); w.WriteNumber("saves", saves); w.WriteNumber("loads", loads); w.WriteNumber("failedCandidates", failed); w.WriteBoolean("restoredExactly", restoredExactly); w.WriteBoolean("crossedWall", crossedWall); w.WriteNumber("occludedFrames", occluded); w.WriteNumber("statesSeen", states.Count); w.WriteNumber("cameraCount", cameras.Count);
    w.WriteNumber("wallClearanceChecks", world.ClearanceChecks); w.WriteNumber("rendererCreated", resources.Created); w.WriteNumber("rendererDestroyed", resources.Destroyed); w.WriteNumber("presenterCreated", consumer.Created); w.WriteNumber("presenterDestroyed", consumer.Destroyed); w.WriteNumber("handlesOpened", consumer.NtHandlesOpened); w.WriteNumber("handlesClosed", consumer.NtHandlesClosed); w.WriteNumber("fontAcquired", native.Acquired - nativeBefore.Acquired); w.WriteNumber("fontReleased", native.Released - nativeBefore.Released); w.WriteNumber("peakAllocationBytes", resources.PeakAllocationBytes); w.WriteNumber("npcUpdateCpuMedianMs", updateMs.Count > 0 ? updateMs[updateMs.Count / 2] : 0); w.WriteNumber("cpuPresentMedianMs", presentMs.Count > 0 ? presentMs[presentMs.Count / 2] : 0); w.WriteNumber("ordinaryImageReadbackBytes", 0); w.WriteNumber("cpuImageTransferBytes", 0); w.WriteEndObject();
}
Console.WriteLine($"Navigation NPC: {consumer.PresentCount} Present; attacks={attacks}; wall detour={crossedWall}; renderer {resources.Created}/{resources.Destroyed}.");
void FocusTestWindow()
{
    for(int attempt=0;attempt<3;attempt++)
    {
        window.PumpEvents();window.TakePointerEvents();
        uint own=NavigationNative.CurrentThread(),other=NavigationNative.WindowThread(NavigationNative.Active(),out _);
        bool attached=other!=0&&other!=own&&NavigationNative.Attach(own,other,1)!=0;
        try
        {
            NavigationNative.Show(window.Handle,9);NavigationNative.Raise(window.Handle);NavigationNative.Foreground(window.Handle);
            if(!window.Focused)NavigationNative.Focus(0);NavigationNative.Focus(window.Handle);
        }
        finally{if(attached)NavigationNative.Attach(own,other,0);}
        if(!window.Focused)NavigationNative.Focus(0);NavigationNative.Focus(window.Handle);
        window.PumpEvents();window.TakePointerEvents();
        if(window.Focused&&NavigationNative.Active()==window.Handle)return;
    }
    throw new Exception($"SELF_TEST_WINDOW_FOCUS_REQUIRED focused={window.Focused} active={NavigationNative.Active()} handle={window.Handle}");
}
void Key(uint code,bool down)=>NavigationNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>NavigationNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class NavigationNative
{
    [LibraryImport("kernel32.dll",EntryPoint="GetCurrentThreadId")]internal static partial uint CurrentThread();
    [LibraryImport("user32.dll",EntryPoint="GetWindowThreadProcessId")]internal static partial uint WindowThread(nint window,out uint process);
    [LibraryImport("user32.dll",EntryPoint="AttachThreadInput")]internal static partial int Attach(uint own,uint other,int attach);
    [LibraryImport("user32.dll",EntryPoint="ShowWindow")]internal static partial int Show(nint window,int command);
    [LibraryImport("user32.dll",EntryPoint="BringWindowToTop")]internal static partial int Raise(nint window);
    [LibraryImport("user32.dll",EntryPoint="GetForegroundWindow")]internal static partial nint Active();
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SetForegroundWindow")]internal static partial int Foreground(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}

