using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Rendering;
using Engine.Physics.Session;
using Engine.Rendering.Vulkan;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal sealed record LargeMutableLabWindowObservation(long WindowHandle, bool WasVisible, int Frames, int PaintCalls,
    string GpuRgbaSha256, ForwardNativeResources Resources, VulkanDeviceInfo Device, PhysicsLargeMutableCaptureObservation[] Captures);

/// <summary>Independent large-body Lab. All visible edits use a Game Fork and
/// staged capture; run uses the common bounded fixed-step accumulator.</summary>
internal sealed unsafe class LargeMutableLabWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint h, uint m, nuint w, nint l);
    private static readonly Dictionary<nint, LargeMutableLabWindow> Views = [];
    private readonly WindowProcedure procedure = Route;
    private readonly string className = "EngineLargeMutableLab-" + Guid.NewGuid().ToString("N");
    private readonly nint instance = NativeLab.Module(null);
    private readonly LargeMutableLabSession session;
    private readonly PhysicsLargeMutableCapture capture;
    private readonly ProductionLabLogging logging;
    private readonly DevelopmentFixedStepLoop fixedLoop = new(Stopwatch.Frequency, 64, 8);
    private readonly string output, build;
    private readonly Dictionary<int, nint> controls = [];
    private nint window, hud, status;
    private byte[] rgba = [], bgra = [];
    private int frames, paintCalls;
    private long windowHandle;
    private bool registered, disposed, closed, visible, uncertain, suspended;
    private string? failure;
    private const int PauseId = 310, StepId = 311, ResetId = 312, ClearId = 313, Spawn128 = 314, Spawn512 = 315, Spawn1000 = 316,
        Split128 = 317, Split512 = 318, Split1000 = 319, NextId = 320, ImpulseId = 321, DeleteId = 322,
        Delete128 = 323, Delete512 = 324, Delete1000 = 325, SaveId = 326, LoadId = 327, InspectId = 328;

    internal LargeMutableLabWindow(ForwardShaderPaths paths, LargeMutableLabSession session, string build, string output, ProductionLabLogging logging)
    {
        this.session = session; this.build = build; this.output = output; this.logging = logging; capture = new(paths, build);
        try
        {
            Render(static _ => { }); fixedLoop.Reset(Stopwatch.GetTimestamp(), session.Paused);
            NativeLab.Dpi(-4); nint name = Marshal.StringToHGlobalUni(className);
            try
            {
                var wc = new NativeLab.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = instance, Background = 6, ClassName = name };
                if (NativeLab.Register(ref wc) == 0) throw new InvalidOperationException("LARGE_MUTABLE_LAB_REGISTER"); registered = true;
            }
            finally { Marshal.FreeHGlobal(name); }
            window = NativeLab.Create(0, className, "LLM Game Engine | Large Mutable Physics Lab", 0x00ca0000, 80, 60, 1120, 850, 0, 0, instance, 0);
            if (window == 0) throw new InvalidOperationException("LARGE_MUTABLE_LAB_WINDOW");
            Views.Add(window, this); windowHandle = window.ToInt64();
            Child("STATIC", "LARGE MUTABLE PHYSICS — fixed Sphere / Box + Plane | atomic ECS / Physics | Vulkan", 12, 10, 1080, 25, 0);
            string[] names = ["Pause / Run", "Step", "Reset Full", "Clear (1 body)", "Spawn batch128", "Spawn batch512", "Spawn batch1000",
                "Split128", "Split512", "Split1000", "Select Next", "Impulse Up", "Delete Selected", "Delete128", "Delete512", "Delete1000", "Save", "Load", "Inspect JSON"];
            for (int i = 0; i < names.Length; i++) controls[310 + i] = Child("BUTTON", names[i], 12 + (i % 6) * 180, 42 + (i / 6) * 38, 172, 32, 310 + i);
            hud = Child("STATIC", "", 550, 208, 532, 420, 0); status = Child("STATIC", "", 550, 640, 532, 126, 0);
            Child("STATIC", "Space: pause/run | N: fixed Step | Tab: select | I: impulse up | Delete: selected body\r\nC: clear to protected sentinel | S/L: complete Game Save/Load | D: Inspect | Esc: close", 12, 752, 1080, 50, 0);
            Refresh(); NativeLab.Show(window, 5); NativeLab.Update(window); NativeLab.Foreground(window);
            visible = NativeLab.Visible(window) != 0;
            if (!visible) throw new InvalidOperationException("LARGE_MUTABLE_LAB_NOT_VISIBLE");
        }
        catch { Dispose(); throw; }
    }
    private nint Child(string type, string text, int x, int y, int width, int height, int id)
    {
        nint result = NativeLab.Create(0, type, text, 0x50010000, x, y, width, height, window, id, instance, 0);
        if (result == 0) throw new InvalidOperationException("LARGE_MUTABLE_LAB_CONTROL"); return result;
    }
    private static nint Route(nint h, uint m, nuint w, nint l) => Views.TryGetValue(h, out var view) ? view.Message(h, m, w, l) : NativeLab.Default(h, m, w, l);
    private nint Message(nint h, uint m, nuint w, nint l)
    {
        if (m == 0x111) { Action((int)(w & 0xffff)); return 0; }
        if (m == 0xf) { nint dc = NativeLab.BeginPaint(h, out var paint); try { Paint(dc); } finally { NativeLab.EndPaint(h, ref paint); } return 0; }
        if (m == 0x318) { Paint((nint)w); return 0; }
        if (m == 0x10) { NativeLab.Destroy(h); return 0; }
        if (m == 2) { Views.Remove(h); closed = true; window = 0; return 0; }
        return NativeLab.Default(h, m, w, l);
    }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static void Apply(LargeMutableLabSession target, int id, byte[]? saved)
    {
        switch (id)
        {
            case PauseId: target.Pause(!target.Paused); break;
            case StepId: target.Pause(true); target.Execute("step"); break;
            case ResetId: target.Pause(true); target.Execute("reset", target.Game.SelectedProfile == PhysicsLargeMutableProfile.Large1000 ? "1000" : "4000"); break;
            case ClearId: target.Pause(true); target.Execute("reset", "1"); break;
            case Spawn128: case Spawn512: case Spawn1000: target.Execute("spawn-batch", id == Spawn128 ? "128" : id == Spawn512 ? "512" : "1000"); break;
            case Split128: case Split512: case Split1000: target.Execute("spawn-split", id == Split128 ? "128" : id == Split512 ? "512" : "1000"); break;
            case NextId: target.Game.SelectNext(); break;
            case ImpulseId:
                if (target.Game.SelectedBody is not { } input) throw new InvalidDataException("LARGE_MUTABLE_LAB_SELECTION");
                target.Game.Execute(PhysicsLargeMutableGame.ImpulseCommand(input, new PhysicsVector3(0, Fix64.Scale / 16, 0)), static (a, b) => checked(a + b)); break;
            case DeleteId:
                if (target.Game.SelectedBody is not { } removed) throw new InvalidDataException("LARGE_MUTABLE_LAB_SELECTION");
                target.Game.Execute(PhysicsLargeMutableGame.LifetimeCommand("destroy", removed), static (a, b) => checked(a + b)); break;
            case Delete128: case Delete512: case Delete1000:
                target.Execute("destroy-batch", id == Delete128 ? "128" : id == Delete512 ? "512" : "1000", target.Game.SceneEpoch.ToString(CultureInfo.InvariantCulture)); break;
            case LoadId: target.Load(saved!); break;
            default: throw new InvalidDataException("LARGE_MUTABLE_LAB_ACTION");
        }
    }
    private void Action(int id)
    {
        if (!controls.ContainsKey(id)) return;
        long before = session.Game.Tick;
        try
        {
            if (id == SaveId) WriteAtomic("session.lmutgame", session.Save());
            else if (id == InspectId) LargeMutableLabProgram.WriteInspect(Path.Combine(output, "inspect.json"), session.Game);
            else
            {
                if (uncertain) throw new InvalidOperationException("LARGE_MUTABLE_LAB_CAPTURE_UNCERTAIN");
                byte[]? saved = id == LoadId ? ReadSave() : null;
                Render(target => Apply(target, id, saved)); suspended = false;
                long timestamp = Stopwatch.GetTimestamp();
                if (id is ResetId or ClearId or LoadId) fixedLoop.Reset(timestamp, session.Paused);
                else if (session.Paused) fixedLoop.Pause(timestamp); else fixedLoop.Resume(timestamp);
            }
            failure = null; logging.Record(new(id, Name(id), before, session.Game.Tick, true, null));
        }
        catch (Exception error) { failure = error.Message; logging.Record(new(id, Name(id), before, session.Game.Tick, false, error.Message)); }
        Refresh(); NativeLab.Invalidate(window, 0, 0); NativeLab.Update(window);
    }
    private static string Name(int id) => id switch
    {
        PauseId => "pause/run", StepId => "step", ResetId => "reset-full", ClearId => "clear", Spawn128 or Spawn512 or Spawn1000 => "spawn-batch",
        Split128 or Split512 or Split1000 => "spawn-split", NextId => "select-next", ImpulseId => "impulse-up", DeleteId => "destroy",
        Delete128 or Delete512 or Delete1000 => "destroy-batch", SaveId => "save", LoadId => "load", InspectId => "inspect", _ => "unknown"
    };
    private void Render(Action<LargeMutableLabSession> action)
    {
        try { var pixels = LargeMutableLabCapture.Apply(session, action, build, capture.Prepare); rgba = pixels.Rgba; bgra = pixels.Bgra; frames++; }
        catch (LabCaptureExchangeException error) { uncertain |= error.Uncertain; throw; }
    }
    private void Refresh()
    {
        var game = session.Game; var inspected = game.Inspect(); var fields = inspected[0].Fields.ToDictionary(f => f.Name, f => f.Value);
        string selected = game.SelectedBody is { } body ? $"{body.Entity}\r\nhandle {body.Handle.Index}:{body.Handle.Generation} | collider {body.ColliderId} | slot {body.Slot}" : "none";
        string pose = inspected.Length == 2 ? string.Join("\r\n", inspected[1].Fields.Where(f => f.Name.Contains("position", StringComparison.Ordinal)).Select(f => f.Name + " = " + f.Value)) : "";
        NativeLab.Text(hud, $"{game.Profile} / {game.Recipe}\r\nGame Tick {game.Tick} | Physics Tick {game.PhysicsTick} | {(session.Paused ? "PAUSED" : suspended ? "SUSPENDED" : "RUNNING")}\r\nBodies {game.BodyCount}/{game.BodyCapacity} + Plane1\r\nWorld cap {fields["worldBodyCapacity"]} | ECS cap {fields["ecsEntityCapacity"]}\r\nReserved {game.ReservedBodyCount} | backlog {game.BacklogCount}\r\nFIFO {game.PendingCount}/{fields["pendingCapacity"]} | impulses {game.PendingImpulseCount}\r\nSleeping {game.SleepingBodyCount} | workers {game.WorkerCount}\r\nCatchup max8 | discarded wall time {fixedLoop.TotalDiscardedElapsedSeconds:F3}s\r\nJobs velocity {fields["lastVelocityJobRanges"]} / position {fields["lastPositionJobRanges"]}\r\nDelta created {fields["lastCreatedEntities"]} / destroyed {fields["lastDestroyedEntities"]} / values {fields["lastComponentChanges"]}\r\nSelected {selected}\r\n{pose}\r\nProjection {capture.LastCommittedProjection} | log {logging.Level.ToString().ToLowerInvariant()}");
        foreach (var pair in controls) NativeLab.Enable(pair.Value, uncertain && pair.Key is not (SaveId or InspectId) ? 0 : 1);
        if (!uncertain)
        {
            int available = game.BodyCapacity - game.BodyCount - game.ReservedBodyCount;
            foreach (var pair in new[] { (Spawn128, 128), (Spawn512, 512), (Spawn1000, 1000), (Split128, 128), (Split512, 512), (Split1000, 1000) }) NativeLab.Enable(controls[pair.Item1], available >= pair.Item2 ? 1 : 0);
            NativeLab.Enable(controls[ImpulseId], game.SelectedBody is { Slot: > 0 } ? 1 : 0);
            NativeLab.Enable(controls[DeleteId], game.SelectedBody is { Slot: > 0 } ? 1 : 0);
        }
        NativeLab.Text(status, failure is null ? "Batch commits its whole count in one Step.\r\nSplit reserves the whole count and drains 256 per Step.\r\nClear keeps the protected sentinel; Plane stays fixed.\r\nSave/Load preserves pending commands and full lifetimes."
            : (uncertain ? "Capture uncertain; close and restart. Save/Inspect remain available.\r\n" : "Operation refused; accepted Game retained.\r\n") + failure);
    }
    private byte[] ReadSave()
    {
        var file = new FileInfo(Path.Combine(output, "session.lmutgame"));
        if (file.Length is <228 or >PhysicsLargeMutableGame.MaximumSaveBytes) throw new InvalidDataException("LARGE_MUTABLE_LAB_SAVE_SIZE");
        return File.ReadAllBytes(file.FullName);
    }
    private void WriteAtomic(string name, byte[] bytes) { string path = Path.Combine(output, name), pending = path + ".pending"; File.WriteAllBytes(pending, bytes); File.Move(pending, path, true); }
    internal void SaveLatest() => WriteAtomic("latest.lmutgame", session.Save());
    private void Paint(nint dc)
    {
        if (bgra.Length == 0) return; paintCalls++;
        var info = new NativeLab.BitmapInfo { Size = 40, Width = 256, Height = -256, Planes = 1, Bits = 32, ImageBytes = 256 * 256 * 4 };
        NativeLab.StretchMode(dc, 3);
        fixed (byte* bytes = bgra) NativeLab.Stretch(dc, 12, 208, 512, 512, 0, 0, 256, 256, bytes, ref info, 0, 0x00cc0020);
    }
    private void Pump()
    {
        while (NativeLab.Peek(out var message, 0, 0, 0, 1) != 0)
        {
            if (message.Id == 0x100)
            {
                int key = (int)message.WParam;
                if (key == 27) { NativeLab.Send(window, 0x10, 0, 0); continue; }
                int id = key switch { 32 => PauseId, 78 => StepId, 67 => ClearId, 9 => NextId, 73 => ImpulseId, 46 => DeleteId, 83 => SaveId, 76 => LoadId, 68 => InspectId, _ => 0 };
                if (id != 0) { Action(id); continue; }
            }
            NativeLab.Translate(ref message); NativeLab.Dispatch(ref message);
        }
    }
    internal void Run()
    {
        while (!closed)
        {
            Pump();
            if (!session.Paused && !suspended && !uncertain && !closed)
            {
                int count = fixedLoop.Advance(Stopwatch.GetTimestamp()).StepCount;
                if (count > 0)
                {
                    long before = session.Game.Tick;
                    try
                    {
                        Render(target => { for (int i = 0; i < count; i++) target.Execute("step"); }); fixedLoop.ConsumeSteps(count);
                        logging.Record(new(StepId, "fixed-step-" + count, before, session.Game.Tick, true, null));
                        Refresh(); NativeLab.Invalidate(window, 0, 0); NativeLab.Update(window);
                    }
                    catch (Exception error) { suspended = true; failure = error.Message; fixedLoop.Pause(Stopwatch.GetTimestamp()); logging.Record(new(StepId, "fixed-step-" + count, before, session.Game.Tick, false, error.Message)); Refresh(); }
                }
            }
            Thread.Sleep(1);
        }
    }
    internal LargeMutableLabWindowObservation Smoke()
    {
        Pump(); PngCapture.Write(Path.Combine(output, "large-initial.png"), rgba, 256, 256);
        Click(ClearId); Click(Spawn128); Click(StepId); Click(NextId); Click(ImpulseId); Click(SaveId);
        byte[] pending = session.Save(); Click(StepId); Click(LoadId);
        if (!pending.AsSpan().SequenceEqual(session.Save())) throw new InvalidDataException("LARGE_MUTABLE_LAB_PENDING_LOAD");
        Click(StepId); Click(DeleteId); Click(StepId); Click(Split512); Click(StepId); Click(StepId); Click(InspectId);
        if (session.Game.BacklogCount != 0 || session.Game.BodyCount != 640 || uncertain || failure is not null)
            throw new InvalidDataException("LARGE_MUTABLE_LAB_SMOKE");
        PngCapture.Write(Path.Combine(output, "large-final.png"), rgba, 256, 256); SaveLatest();
        NativeLab.Send(window, 0x10, 0, 0); Pump(); Dispose(); return Observation();
    }
    private void Click(int id)
    {
        NativeLab.Send(window, 0x111, (nuint)id, controls[id]); Pump();
        if (failure is not null) throw new InvalidDataException("LARGE_MUTABLE_LAB_ACTION: " + failure);
    }
    internal LargeMutableLabWindowObservation Observation() => new(windowHandle, visible, frames, paintCalls,
        Convert.ToHexStringLower(SHA256.HashData(rgba)), capture.Resources(), capture.DeviceInfo, capture.Observations);
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try { if (window != 0) NativeLab.Destroy(window); }
        finally
        {
            try { capture.Dispose(); if (capture.Resources().Live != 0 || capture.Resources().AllocationBytes != 0) throw new InvalidOperationException("LARGE_MUTABLE_LAB_NATIVE_LIVE"); }
            finally { if (registered) { NativeLab.Unregister(className, instance); registered = false; } GC.KeepAlive(procedure); }
        }
    }
}
