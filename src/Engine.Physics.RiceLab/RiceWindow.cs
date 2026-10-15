using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics.Grains;
using Engine.Rendering.Vulkan;
using Engine.Core.Jobs;

namespace Engine.Physics.Lab;

/// <summary>Native Lab for the dedicated grain prototype; the GPU view never drives physics.</summary>
internal sealed unsafe class RiceWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint h, uint m, nuint w, nint l);
    private static readonly Dictionary<nint, RiceWindow> Views = [];
    private readonly WindowProcedure procedure = Route;
    private readonly string className = "EnginePhysicsRice-" + Guid.NewGuid().ToString("N");
    private readonly nint instance = NativeLab.Module(null);
    private RiceGrainWorld world;
    private readonly RiceOptions options;
    private readonly JobScheduler? scheduler;
    private readonly RiceView view;
    private readonly ForwardRenderer renderer;
    private readonly ForwardPreparedPreview preview;
    private readonly DevelopmentFixedStepLoop fixedLoop;
    private readonly Stopwatch clock = new();
    private readonly List<RiceCapturedFrame> captures = [];
    private readonly List<long> tossInputs = [];
    private nint window, hud, status;
    private byte[] rgba = [], bgra = [];
    private int width, height, frames, maximumEscaped, peakAirborne;
    private long renderedTick, successfulSteps, maximumPair, maximumBowl, actionRevision;
    private double totalStepMilliseconds, maximumStepMilliseconds, nextFrame, nextCapture, nextSummary;
    private bool registered, closed, disposed, visible, captureFinished, renderingFailed, tossPending;
    private const int PauseId = 500, StepId = 501, ResetId = 502, TossId = 503, LeftId = 504, RightId = 505, InId = 506, OutId = 507;
    internal string? Failure { get; private set; }

    internal RiceWindow(RiceGrainWorld world, ForwardShaderPaths paths, string build, RiceOptions options, JobScheduler? scheduler)
    {
        this.world = world; this.options = options; this.scheduler = scheduler; view = new(world, build, Path.GetFileName(options.Output));
        fixedLoop = new(Stopwatch.Frequency, world.FixedTicksPerSecond, 8);
        renderer = new(paths, null, null, null, gpuPresentation: true);
        try
        {
            var initial = renderer.CaptureDevelopment(view.Initial(world)); AcceptPixels(initial.ColorRgba, initial.Width, initial.Height);
            preview = renderer.PrepareDevelopmentPreview();
            NativeLab.Dpi(-4); nint name = Marshal.StringToHGlobalUni(className);
            try
            {
                var wc = new NativeLab.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = instance, Background = 6, ClassName = name };
                if (NativeLab.Register(ref wc) == 0) throw new InvalidOperationException("RICE_WINDOW_REGISTER"); registered = true;
            }
            finally { Marshal.FreeHGlobal(name); }
            window = NativeLab.Create(0, className, "LLM Game Engine | Rice and Moving Wok", 0x00ca0000, 40, 30, 1280, 760, 0, 0, instance, 0);
            if (window == 0) throw new InvalidOperationException("RICE_WINDOW_CREATE"); Views.Add(window, this);
            Child("STATIC", "RICE + MOVING WOK | dedicated fixed-point capsule prototype | 1 unit = 1 cm | Vulkan", 12, 12, 1230, 24, 0);
            string[] names = ["Pause / Run", "One Tick", "Reset", "Toss (T)", "Orbit Left", "Orbit Right", "Zoom In", "Zoom Out"];
            for (int i = 0; i < names.Length; i++) Child("BUTTON", names[i], 12 + i * 120, 44, 112, 32, PauseId + i);
            hud = Child("STATIC", "", 992, 100, 250, 340, 0); status = Child("STATIC", "", 992, 460, 250, 183, 0);
            Child("STATIC", "Space: pause/run | N: one fixed Tick | R: reset | T: toss | Left/Right: orbit | Up/Down: zoom | Esc: close", 12, 666, 1230, 35, 0);
            fixedLoop.Reset(Stopwatch.GetTimestamp(), options.Paused); Refresh(); NativeLab.Show(window, 5); NativeLab.Update(window); NativeLab.Foreground(window);
            visible = NativeLab.Visible(window) != 0; if (!visible) throw new InvalidOperationException("RICE_WINDOW_NOT_VISIBLE");
        }
        catch { Dispose(); throw; }
    }
    private nint Child(string type, string text, int x, int y, int w, int h, int id)
    {
        nint child = NativeLab.Create(0, type, text, 0x50010000, x, y, w, h, window, id, instance, 0);
        return child != 0 ? child : throw new InvalidOperationException("RICE_WINDOW_CONTROL");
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
                int action = key switch { 32 => PauseId, 78 => StepId, 82 => ResetId, 84 => TossId, 37 => LeftId, 39 => RightId, 38 => InId, 40 => OutId, _ => 0 };
                if (action != 0) { Action(action); continue; }
            }
            NativeLab.Translate(ref message); NativeLab.Dispatch(ref message);
        }
    }
    private void Action(int id)
    {
        if (closed || renderingFailed || id < PauseId || id > OutId) return;
        try
        {
            actionRevision++;
            switch (id)
            {
                case PauseId:
                    if (Failure is not null) return;
                    if (fixedLoop.IsPaused) fixedLoop.Resume(Stopwatch.GetTimestamp()); else fixedLoop.Pause(Stopwatch.GetTimestamp()); break;
                case StepId: fixedLoop.Pause(Stopwatch.GetTimestamp()); if (Failure is null) Step(); break;
                case ResetId:
                    world = new RiceGrainWorld(options.Grains, world.SolverMode, world.CollisionShape, world.FixedTicksPerSecond, world.BowlMotionProfile, world.AdaptiveSolverProfile); Failure = null; tossPending = false; fixedLoop.Reset(Stopwatch.GetTimestamp(), true);
                    successfulSteps = 0; totalStepMilliseconds = maximumStepMilliseconds = 0; maximumPair = maximumBowl = 0;
                    maximumEscaped = peakAirborne = 0; tossInputs.Clear(); break;
                case TossId:
                    if (Failure is not null) return;
                    tossPending = true;
                    // Paused interaction advances exactly one fixed Tick so the
                    // user can immediately inspect the newly authored bowl pose.
                    if (fixedLoop.IsPaused) Step(); break;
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
        bool toss = tossPending || options.AutoToss && Program.AutoToss(world); long before = world.Tick, start = Stopwatch.GetTimestamp();
        Program.Advance(world, toss, scheduler); tossPending = false; if (toss) tossInputs.Add(before);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds; successfulSteps++; totalStepMilliseconds += elapsed;
        maximumStepMilliseconds = Math.Max(maximumStepMilliseconds, elapsed);
        var actual = world.LastStatistics; maximumPair = Math.Max(maximumPair, actual.MaximumPairPenetrationRaw);
        maximumBowl = Math.Max(maximumBowl, actual.MaximumBowlPenetrationRaw); maximumEscaped = Math.Max(maximumEscaped, actual.EscapedGrains);
        peakAirborne = Math.Max(peakAirborne, actual.AirborneGrains);
    }
    private void AcceptPixels(byte[] pixels, int w, int h)
    {
        if (w <= 0 || h <= 0 || pixels.Length != checked(w * h * 4)) throw new InvalidDataException("RICE_CAPTURE_EXTENT");
        rgba = pixels; width = w; height = h; if (bgra.Length != pixels.Length) bgra = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i += 4) { bgra[i] = pixels[i + 2]; bgra[i + 1] = pixels[i + 1]; bgra[i + 2] = pixels[i]; bgra[i + 3] = pixels[i + 3]; }
        renderedTick = world.Tick; frames++;
    }
    private void Draw()
    {
        try { var frame = renderer.CaptureDevelopmentPreview(preview, view.Frame(world)); AcceptPixels(frame.ColorRgba, frame.Width, frame.Height); }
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
    private void Fail(Exception error) { Failure = error.Message; fixedLoop.Pause(Stopwatch.GetTimestamp()); Refresh(); WriteSummary(); }
    private void Refresh()
    {
        if (window == 0) return; var s = world.LastStatistics;
        NativeLab.Text(hud, FormattableString.Invariant($"{world.Count} {world.CollisionShape.ToString().ToLowerInvariant()} grains\r\n1 unit = 1 cm\r\n\r\nTick: {world.Tick}\r\nSimulation: {world.Tick / (double)world.FixedTicksPerSecond:F2} sec\r\nFixed timestep: 1 / {world.FixedTicksPerSecond} sec\r\nBowl motion: {world.BowlMotionProfile}\r\nSolver: {world.SolverMode}\r\nAdaptive profile: {world.AdaptiveSolverProfile}\r\nSubsteps: {s.Substeps}\r\nContact work: {s.Contacts}\r\nVelocity rows: {s.VelocitySolves}\r\nCandidate pairs: {s.CandidatePairs}\r\nRising / above rim: {s.AirborneGrains}\r\nEscaped: {s.EscapedGrains}\r\n\r\nMax pair depth: {maximumPair * 10d / Fix64.Scale:F4} mm\r\nMax bowl depth: {maximumBowl * 10d / Fix64.Scale:F4} mm\r\nStep mean: {(successfulSteps == 0 ? 0 : totalStepMilliseconds / successfulSteps):F2} ms\r\nStep max: {maximumStepMilliseconds:F2} ms\r\nDiscarded wall: {fixedLoop.TotalDiscardedElapsedSeconds:F3} sec"));
        string state = Failure is null ? fixedLoop.IsPaused ? "PAUSED" : "RUNNING" : "PAUSED: STEP / VIEW REFUSED";
        NativeLab.Text(status, state + "\r\n\r\n" + (Failure is null ? "Toss: T / button\r\nAuto toss: " + (options.AutoToss ? $"Tick{2 * world.FixedTicksPerSecond} + Tick{4 * world.FixedTicksPerSecond}" : "off")
            + "\r\n\r\nActual GPU grains and bowl.\r\nCapture: " + captures.Count.ToString(CultureInfo.InvariantCulture) + (captureFinished ? " (complete)" : "")
            : Failure + (renderingFailed ? "\r\nClose and restart the view." : "")));
    }
    private void RecordFrame(double wallSeconds)
    {
        if (options.CaptureSeconds <= 0 || captureFinished || captures.Count >= 450 || wallSeconds < nextCapture || wallSeconds > options.CaptureSeconds) return;
        string relative = "frames/frame-" + captures.Count.ToString("D4", CultureInfo.InvariantCulture) + ".png";
        Directory.CreateDirectory(Path.Combine(options.Output, "frames")); PngCapture.Write(Path.Combine(options.Output, relative), rgba, width, height);
        captures.Add(new(relative, renderedTick, wallSeconds, Convert.ToHexStringLower(SHA256.HashData(rgba)))); nextCapture = wallSeconds + 1d / 15;
    }
    private void WriteSummary()
    {
        var s = world.LastStatistics;
        var summary = new RiceRunSummary("physics-rice-lab-v2", "CoreCLR", world.Count, .01, world.Tick, world.Tick / (double)world.FixedTicksPerSecond, clock.Elapsed.TotalSeconds,
            successfulSteps == 0 ? 0 : totalStepMilliseconds / successfulSteps, maximumStepMilliseconds, fixedLoop.TotalDiscardedElapsedSeconds,
            frames, width, height, visible, Failure, captures.ToArray(), tossInputs.ToArray(), s.Substeps, s.Contacts, s.CandidatePairs,
            maximumPair, maximumBowl, maximumEscaped, peakAirborne, world.SolverMode.ToString(), world.SimulationContract, world.CollisionShape.ToString(),
            options.Workers, s.LocalGroups, s.BodyIntegrations, s.PredictionRestarts, s.JobPhases, s.JobBatches, s.PositionRepairs, world.FixedTicksPerSecond, 1000d / world.FixedTicksPerSecond, world.BowlMotionProfile.ToString(), world.AdaptiveSolverProfile.ToString());
        string target = Path.Combine(options.Output, "summary.json"), pending = target + ".pending";
        File.WriteAllText(pending, JsonSerializer.Serialize(summary, RiceJson.Default.RiceRunSummary)); File.Move(pending, target, true);
    }
    internal void Run()
    {
        clock.Restart(); fixedLoop.Reset(Stopwatch.GetTimestamp(), options.Paused); RecordFrame(0); WriteSummary();
        while (!closed)
        {
            Pump(); if (closed) break;
            try
            {
                int due = CaptureDeadlineReached ? 0 : fixedLoop.Advance(Stopwatch.GetTimestamp()).StepCount;
                for (int i = 0; i < due; i++)
                {
                    if (closed || fixedLoop.IsPaused || CaptureDeadlineReached) break;
                    long revision = actionRevision;
                    Step();
                    // Only consume credit from the host epoch that offered this Tick.
                    if (revision != actionRevision || fixedLoop.IsPaused) break;
                    fixedLoop.ConsumeStep();
                    Pump();
                    if (closed || revision != actionRevision || fixedLoop.IsPaused || CaptureDeadlineReached) break;
                }
                if (closed) break;
                double now = clock.Elapsed.TotalSeconds;
                if (!renderingFailed && now >= nextFrame && (!fixedLoop.IsPaused || renderedTick != world.Tick))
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
    private bool CaptureDeadlineReached => options.CaptureSeconds > 0 && !captureFinished && clock.Elapsed.TotalSeconds >= options.CaptureSeconds;
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        try { if (window != 0) NativeLab.Destroy(window); }
        finally
        {
            try { renderer.Dispose(); var resources = renderer.Resources(); if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("RICE_NATIVE_LIVE"); }
            finally { if (registered) { NativeLab.Unregister(className, instance); registered = false; } GC.KeepAlive(procedure); }
        }
    }
}
