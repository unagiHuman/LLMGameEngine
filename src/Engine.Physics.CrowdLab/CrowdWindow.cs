using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Rendering.Vulkan;

namespace Engine.Physics.Lab;

/// <summary>Visible Win32 preview of accepted physics poses, with bounded wall-clock capture.</summary>
internal sealed unsafe class CrowdWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint h, uint m, nuint w, nint l);
    private static readonly Dictionary<nint, CrowdWindow> Views = [];
    private readonly WindowProcedure procedure = Route;
    private readonly string className = "EnginePhysicsCrowd-" + Guid.NewGuid().ToString("N");
    private readonly nint instance = NativeLab.Module(null);
    private readonly CrowdScene scene;
    private readonly JobScheduler jobs;
    private readonly CrowdOptions options;
    private readonly CrowdView view;
    private readonly ForwardRenderer renderer;
    private readonly ForwardPreparedPreview preview;
    private readonly DevelopmentFixedStepLoop fixedLoop = new(Stopwatch.Frequency, 64, 8);
    private readonly Stopwatch clock = new();
    private readonly List<CrowdCapturedFrame> captures = [];
    private nint window, hud, status;
    private byte[] rgba = [], bgra = [];
    private int width, height, frames;
    private long renderedTick, successfulSteps;
    private int recoveryTicks, recoveryAttempts, maximumSubsteps, maximumIterations;
    private double totalStepMilliseconds, maximumStepMilliseconds, nextFrame, nextCapture, nextSummary;
    private bool registered, closed, disposed, visible, captureFinished, renderingFailed;
    private const int PauseId = 400, StepId = 401, ResetId = 402, LeftId = 403, RightId = 404, InId = 405, OutId = 406;
    internal string? Failure { get; private set; }

    internal CrowdWindow(CrowdScene scene, JobScheduler jobs, ForwardShaderPaths paths, string build, CrowdOptions options)
    {
        this.scene = scene; this.jobs = jobs; this.options = options;
        view = new(scene, build, Path.GetFileName(options.Output));
        renderer = new(paths, null, null, null, gpuPresentation: true);
        try
        {
            var initial = renderer.CaptureDevelopment(view.Initial(scene));
            AcceptPixels(initial.ColorRgba, initial.Width, initial.Height);
            preview = renderer.PrepareDevelopmentPreview();
            NativeLab.Dpi(-4); nint name = Marshal.StringToHGlobalUni(className);
            try
            {
                var wc = new NativeLab.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = instance, Background = 6, ClassName = name };
                if (NativeLab.Register(ref wc) == 0) throw new InvalidOperationException("CROWD_WINDOW_REGISTER");
                registered = true;
            }
            finally { Marshal.FreeHGlobal(name); }
            window = NativeLab.Create(0, className, "LLM Game Engine | Many Ragdolls and Boxes", 0x00ca0000, 40, 30, 1280, 760, 0, 0, instance, 0);
            if (window == 0) throw new InvalidOperationException("CROWD_WINDOW_CREATE");
            Views.Add(window, this);
            Child("STATIC", "MANY RAGDOLLS + BOXES | C# / Q32.32 / Batched Physics / Vulkan", 12, 12, 1230, 24, 0);
            string[] names = ["Pause / Run", "One Tick", "Reset", "Orbit Left", "Orbit Right", "Zoom In", "Zoom Out"];
            for (int i = 0; i < names.Length; i++) Child("BUTTON", names[i], 12 + i * 136, 44, 128, 32, PauseId + i);
            hud = Child("STATIC", "", 992, 100, 250, 290, 0);
            status = Child("STATIC", "", 992, 405, 250, 238, 0);
            Child("STATIC", "Space: pause/run | N: one fixed Tick | R: reset | Left/Right: orbit | Up/Down: zoom | Esc: close", 12, 666, 1230, 35, 0);
            fixedLoop.Reset(Stopwatch.GetTimestamp(), options.Paused);
            Refresh(); NativeLab.Show(window, 5); NativeLab.Update(window); NativeLab.Foreground(window);
            visible = NativeLab.Visible(window) != 0;
            if (!visible) throw new InvalidOperationException("CROWD_WINDOW_NOT_VISIBLE");
        }
        catch { Dispose(); throw; }
    }

    private nint Child(string type, string text, int x, int y, int w, int h, int id)
    {
        nint child = NativeLab.Create(0, type, text, 0x50010000, x, y, w, h, window, id, instance, 0);
        return child != 0 ? child : throw new InvalidOperationException("CROWD_WINDOW_CONTROL");
    }
    private static nint Route(nint h, uint m, nuint w, nint l) => Views.TryGetValue(h, out var value) ? value.Message(h, m, w, l) : NativeLab.Default(h, m, w, l);
    private nint Message(nint h, uint m, nuint w, nint l)
    {
        if (m == 0x111) { Action((int)(w & 0xffff)); return 0; }
        if (m == 0xf) { nint dc = NativeLab.BeginPaint(h, out var p); try { Paint(dc); } finally { NativeLab.EndPaint(h, ref p); } return 0; }
        if (m == 0x318) { Paint((nint)w); return 0; }
        if (m == 0x10) { NativeLab.Destroy(h); return 0; }
        if (m == 2) { Views.Remove(h); closed = true; window = 0; return 0; }
        return NativeLab.Default(h, m, w, l);
    }
    private void Pump()
    {
        while (NativeLab.Peek(out var message, 0, 0, 0, 1) != 0)
        {
            if (message.Id == 0x100)
            {
                int key = (int)message.WParam;
                if (key == 27) { if (window != 0) NativeLab.Send(window, 0x10, 0, 0); continue; }
                int action = key switch { 32 => PauseId, 78 => StepId, 82 => ResetId, 37 => LeftId, 39 => RightId, 38 => InId, 40 => OutId, _ => 0 };
                if (action != 0) { Action(action); continue; }
            }
            NativeLab.Translate(ref message); NativeLab.Dispatch(ref message);
        }
    }
    private void Action(int id)
    {
        if (closed || renderingFailed) return;
        try
        {
            switch (id)
            {
                case PauseId:
                    if (Failure is not null) return;
                    if (fixedLoop.IsPaused) fixedLoop.Resume(Stopwatch.GetTimestamp()); else fixedLoop.Pause(Stopwatch.GetTimestamp());
                    break;
                case StepId:
                    fixedLoop.Pause(Stopwatch.GetTimestamp());
                    if (Failure is null) Step();
                    break;
                case ResetId:
                    scene.Reset(); Failure = null; fixedLoop.Reset(Stopwatch.GetTimestamp(), true);
                    break;
                case LeftId: view.Orbit(-.12f); break;
                case RightId: view.Orbit(.12f); break;
                case InId: view.Zoom(1); break;
                case OutId: view.Zoom(-1); break;
                default: return;
            }
            Draw(); Refresh();
        }
        catch (Exception error) { Fail(error); }
    }
    private void Step()
    {
        long start = Stopwatch.GetTimestamp();
        scene.Step(jobs);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        successfulSteps++; totalStepMilliseconds += elapsed; maximumStepMilliseconds = Math.Max(maximumStepMilliseconds, elapsed);
        var actual = scene.World.LastStatistics;
        if (actual.RecoveryRetryCount > 0) recoveryTicks++;
        recoveryAttempts += actual.RecoveryRetryCount;
        maximumSubsteps = Math.Max(maximumSubsteps, actual.Substeps); maximumIterations = Math.Max(maximumIterations, actual.VelocityIterations);
    }
    private void AcceptPixels(byte[] pixels, int w, int h)
    {
        if (w <= 0 || h <= 0 || pixels.Length != checked(w * h * 4)) throw new InvalidDataException("CROWD_CAPTURE_EXTENT");
        rgba = pixels; width = w; height = h;
        if (bgra.Length != pixels.Length) bgra = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i += 4) { bgra[i] = pixels[i + 2]; bgra[i + 1] = pixels[i + 1]; bgra[i + 2] = pixels[i]; bgra[i + 3] = pixels[i + 3]; }
        renderedTick = scene.World.Tick; frames++;
    }
    private void Draw()
    {
        try
        {
            var frame = renderer.CaptureDevelopmentPreview(preview, view.Frame(scene));
            AcceptPixels(frame.ColorRgba, frame.Width, frame.Height);
        }
        catch { renderingFailed = true; throw; }
        if (window != 0) { NativeLab.Invalidate(window, 0, 0); NativeLab.Update(window); }
    }
    private void Paint(nint dc)
    {
        if (bgra.Length == 0) return;
        var info = new NativeLab.BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32, ImageBytes = (uint)bgra.Length };
        NativeLab.StretchMode(dc, 3);
        fixed (byte* bytes = bgra) NativeLab.Stretch(dc, 12, 100, 960, 540, 0, 0, width, height, bytes, ref info, 0, 0x00cc0020);
    }
    private void Fail(Exception error)
    {
        Failure = error.Message; fixedLoop.Pause(Stopwatch.GetTimestamp()); Refresh(); WriteSummary();
    }
    private void Refresh()
    {
        if (window == 0) return;
        NativeLab.Text(hud, FormattableString.Invariant($"{scene.RagdollCount} ragdolls\r\n{scene.BoxCount} dynamic boxes\r\n{scene.BodyCount} bodies / {scene.JointCount} joints\r\n\r\nTick: {scene.World.Tick}\r\nSimulation: {scene.World.Tick / 64d:F2} sec\r\nFixed timestep: 1 / 64 sec\r\nBase budget: {options.Substeps} x {scene.World.Settings.VelocityIterations}\r\nUsed budget: {scene.World.LastStatistics.Substeps} x {scene.World.LastStatistics.VelocityIterations}\r\nRecovery: {recoveryTicks} ticks / {recoveryAttempts} retries\r\nJobs: {options.Workers}\r\n\r\nStep mean: {(successfulSteps == 0 ? 0 : totalStepMilliseconds / successfulSteps):F2} ms\r\nStep max: {maximumStepMilliseconds:F2} ms\r\nDiscarded wall: {fixedLoop.TotalDiscardedElapsedSeconds:F3} sec\r\nRender: {width} x {height}"));
        string state = Failure is null ? fixedLoop.IsPaused ? "PAUSED" : "RUNNING" : "PAUSED: STEP / VIEW REFUSED";
        NativeLab.Text(status, state + "\r\n\r\n" + (Failure is null ? "Actual body collision shapes.\r\nOne shared physics World.\r\n\r\nCapture: " + captures.Count.ToString(CultureInfo.InvariantCulture) + " frames" + (captureFinished ? " (complete)" : "") : Failure + (renderingFailed ? "\r\nClose and restart the view." : "")));
    }
    private void RecordFrame(double wallSeconds)
    {
        if (options.CaptureSeconds <= 0 || captureFinished || captures.Count >= 450 || wallSeconds < nextCapture || wallSeconds > options.CaptureSeconds) return;
        string relative = "frames/frame-" + captures.Count.ToString("D4", CultureInfo.InvariantCulture) + ".png";
        Directory.CreateDirectory(Path.Combine(options.Output, "frames"));
        PngCapture.Write(Path.Combine(options.Output, relative), rgba, width, height);
        captures.Add(new(relative, renderedTick, wallSeconds, Convert.ToHexStringLower(SHA256.HashData(rgba))));
        nextCapture = wallSeconds + 1d / 15;
    }
    private void WriteSummary()
    {
        var summary = new CrowdRunSummary("physics-crowd-lab-v2", "CoreCLR", scene.RagdollCount, scene.BoxCount, scene.BodyCount, scene.JointCount,
            options.Workers, options.Substeps, scene.World.Settings.VelocityIterations, scene.World.Tick, scene.World.Tick / 64d, clock.Elapsed.TotalSeconds,
            successfulSteps == 0 ? 0 : totalStepMilliseconds / successfulSteps, maximumStepMilliseconds, fixedLoop.TotalDiscardedElapsedSeconds,
            frames, width, height, visible, Failure, captures.ToArray(), recoveryTicks, recoveryAttempts, maximumSubsteps, maximumIterations);
        string target = Path.Combine(options.Output, "summary.json"), pending = target + ".pending";
        File.WriteAllText(pending, JsonSerializer.Serialize(summary, CrowdJson.Default.CrowdRunSummary));
        File.Move(pending, target, true);
    }
    internal void Run()
    {
        clock.Restart(); fixedLoop.Reset(Stopwatch.GetTimestamp(), options.Paused);
        RecordFrame(0); WriteSummary();
        while (!closed)
        {
            Pump(); if (closed) break;
            try
            {
                int due = fixedLoop.Advance(Stopwatch.GetTimestamp()).StepCount;
                for (int i = 0; i < due; i++) { Step(); fixedLoop.ConsumeStep(); }
                double now = clock.Elapsed.TotalSeconds;
                if (!renderingFailed && now >= nextFrame && (!fixedLoop.IsPaused || renderedTick != scene.World.Tick))
                { Draw(); now = clock.Elapsed.TotalSeconds; nextFrame = now + 1d / 30; RecordFrame(now); }
                if (options.CaptureSeconds > 0 && !captureFinished && now >= options.CaptureSeconds)
                {
                    captureFinished = true; fixedLoop.Pause(Stopwatch.GetTimestamp()); Refresh(); WriteSummary();
                    if (options.ExitAfterCapture) { NativeLab.Send(window, 0x10, 0, 0); continue; }
                }
                if (now >= nextSummary) { Refresh(); WriteSummary(); nextSummary = now + 1; }
            }
            catch (Exception error) { Fail(error); }
            Thread.Sleep(1);
        }
        clock.Stop(); WriteSummary();
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try { if (window != 0) NativeLab.Destroy(window); }
        finally
        {
            try
            {
                renderer.Dispose();
                var resources = renderer.Resources();
                if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("CROWD_NATIVE_LIVE");
            }
            finally { if (registered) { NativeLab.Unregister(className, instance); registered = false; } GC.KeepAlive(procedure); }
        }
    }
}
