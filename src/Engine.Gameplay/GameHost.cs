using System.Collections.ObjectModel;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay;

public sealed record GameHostSettings(long TimestampFrequency, int TickHz = 64, int MaximumCatchUpSteps = 8,
    int MaximumPendingInputFrames = 64, int MaximumPendingPointerSamples = 4096);

/// <summary>One immutable host observation. Input batches preserve order across frames that had no fixed step.</summary>
public sealed class GameHostInput
{
    internal GameHostInput(InputActionSnapshot actions, PointerSample[] pointers, int width, int height, bool active)
    { Actions = actions; Pointers = Array.AsReadOnly(pointers); Width = width; Height = height; Active = active; }
    public InputActionSnapshot Actions { get; }
    public ReadOnlyCollection<PointerSample> Pointers { get; }
    public int Width { get; }
    public int Height { get; }
    public bool Active { get; }
}

/// <summary>Inputs are offered on the first successful fixed step only. HeldActions has no edges or deltas.</summary>
public sealed record GameHostStep(long Tick, Fix64 DeltaTime, InputActionSnapshot HeldActions,
    IReadOnlyList<GameHostInput> Inputs, long Epoch);
public sealed record GameHostFrame(long Frame, long Tick, int Steps, double InterpolationAlpha, double ElapsedSeconds,
    double DiscardedElapsedSeconds, bool Paused, GameHostInput Input, int PendingInputFrames, long Epoch);

/// <summary>Platform-independent game callbacks. Client owns simulation transactions and rendering adapters.</summary>
public interface IGameHostClient : IDisposable
{
    void FixedUpdate(GameHostStep step);
    void Present(GameHostFrame frame);
}

/// <summary>Owner-thread fixed update/presentation boundary. Wall time is not a game checkpoint.
/// Failed callbacks stop the host; Reset is explicit after the caller repairs/restores its client.</summary>
public sealed class GameHost : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly IGameHostClient client;
    private readonly GameFixedStepClock clock;
    private readonly GameHostSettings settings;
    private readonly Dictionary<string, InputActionMode> modes;
    private readonly List<GameHostInput> pending = [];
    private int pendingPointers;
    private long lastInputFrame, lastPointer, frame, epoch, lastTimestamp;
    private bool anchored, paused, busy, disposed;
    public long Tick { get; private set; }
    public bool Faulted { get; private set; }
    public long Epoch => epoch;
    public int PendingInputFrames => pending.Count;
    public int PendingSteps => clock.PendingStepCount;
    public long TimestampFrequency => settings.TimestampFrequency;
    public GameHostFrame? Frame { get; private set; }

    public GameHost(IGameHostClient client, IEnumerable<InputActionBinding> bindings, GameHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(client); ArgumentNullException.ThrowIfNull(settings);
        var declared = new InputActionMap(bindings).Bindings;
        if (settings.TickHz is < 1 or > 1000 || settings.MaximumCatchUpSteps is < 1 or > 256
            || settings.MaximumPendingInputFrames is < 1 or > 4096 || settings.MaximumPendingPointerSamples is < 1 or > 65_536)
            throw new GameException("GAME_HOST_SETTINGS");
        clock = new(settings.TimestampFrequency, settings.TickHz, settings.MaximumCatchUpSteps);
        modes = declared.GroupBy(b => b.Action, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Mode, StringComparer.Ordinal);
        this.client = client; this.settings = settings;
    }

    public GameHostFrame Advance(long timestamp, InputActionSnapshot actions, IEnumerable<PointerSample>? pointers = null,
        int width = 1280, int height = 720, bool active = true)
    {
        Outside(); if (Faulted) throw new GameException("GAME_HOST_FAULTED"); ValidateTime(timestamp);
        ArgumentNullException.ThrowIfNull(actions);
        if (actions.Frame <= lastInputFrame || actions.Actions.Count != modes.Count || actions.Actions.Keys.Any(k => !modes.ContainsKey(k)))
            throw new GameException("GAME_HOST_INPUT");
        if (!Surface(width, height)) throw new GameException("GAME_HOST_SURFACE");
        var samples = pointers?.Take(4097).ToArray() ?? [];
        if (samples.Length > 4096) throw new GameException("GAME_HOST_POINTER_LIMIT");
        long pointerSequence = lastPointer;
        foreach (var p in samples)
        {
            if (p.Sequence <= pointerSequence || !Enum.IsDefined(p.Kind) || !Enum.IsDefined(p.Button) || !Enum.IsDefined(p.Pointer.Source)
                || string.IsNullOrWhiteSpace(p.Pointer.Device) || p.Pointer.Device.Length > 128 || p.Pointer.Id < 0
                || !float.IsFinite(p.Position.X) || !float.IsFinite(p.Position.Y) || !Surface(p.SurfaceWidth, p.SurfaceHeight))
                throw new GameException("GAME_HOST_POINTER");
            pointerSequence = p.Sequence;
        }
        bool stopped = paused || !active || width == 0;
        bool changing = stopped != clock.IsPaused;
        if (!stopped && ((changing ? 0 : pending.Count) >= settings.MaximumPendingInputFrames
            || (changing ? 0 : pendingPointers) + samples.Length > settings.MaximumPendingPointerSamples)) throw new GameException("GAME_HOST_INPUT_CAPACITY");
        if (Tick > long.MaxValue - settings.MaximumCatchUpSteps || frame == long.MaxValue) throw new GameException("GAME_HOST_COUNTER");
        var input = new GameHostInput(actions, samples, width, height, active);
        var held = new InputActionSnapshot(actions.Frame, actions.Actions.ToDictionary(p => p.Key,
            p => new InputActionState(!stopped && modes[p.Key] != InputActionMode.Delta ? p.Value.ValueRaw : 0, false, false, false), StringComparer.Ordinal));
        if (changing)
        {
            if (stopped) clock.Pause(timestamp); else clock.Resume(timestamp);
            ClearInput(); epoch++;
        }
        lastTimestamp = timestamp; anchored = true; lastInputFrame = actions.Frame; lastPointer = pointerSequence;
        if (stopped) ClearInput(); else { pending.Add(input); pendingPointers += samples.Length; }
        var scheduled = clock.Advance(timestamp); int completed = 0;
        busy = true;
        try
        {
            for (int i = 0; i < scheduled.StepCount; i++)
            {
                var offered = Array.AsReadOnly(pending.ToArray());
                client.FixedUpdate(new(Tick + 1, Fix64.FromInt64(1) / Fix64.FromInt64(settings.TickHz), held, offered, epoch));
                clock.ConsumeStep(); Tick++; completed++; ClearInput();
            }
            var result = new GameHostFrame(++frame, Tick, completed, clock.InterpolationAlpha, scheduled.ElapsedSeconds,
                scheduled.DiscardedElapsedSeconds, stopped, input, pending.Count, epoch);
            if (width > 0) client.Present(result);
            Frame = result; return result;
        }
        catch { Faulted = true; throw; }
        finally { busy = false; }
    }

    /// <summary>Pause discards pending controls/time; resume never catches up paused wall time.</summary>
    public void SetPaused(long timestamp, bool value)
    {
        Outside(); if (Faulted) throw new GameException("GAME_HOST_FAULTED"); ValidateTime(timestamp);
        if (value) clock.Pause(timestamp); else clock.Resume(timestamp);
        lastTimestamp = timestamp; anchored = true; paused = value; ClearInput(); epoch++;
    }
    /// <summary>Client state must already have been restored. No former wall-time debt or input is restored.</summary>
    public void Reset(long timestamp, long tick = 0)
    {
        Outside(); if (timestamp < 0 || tick < 0 || tick > long.MaxValue - settings.MaximumCatchUpSteps) throw new GameException("GAME_HOST_RESET");
        clock.Reset(timestamp); lastTimestamp = timestamp; anchored = true; Tick = tick; paused = false; Faulted = false;
        lastInputFrame = 0; lastPointer = 0; ClearInput(); epoch++; Frame = null;
    }
    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new GameException("GAME_HOST_THREAD");
        if (disposed) return; if (busy) throw new GameException("GAME_HOST_REENTRANT");
        disposed = true; ClearInput(); client.Dispose();
    }
    private void ClearInput() { pending.Clear(); pendingPointers = 0; }
    private void ValidateTime(long timestamp)
    { if (timestamp < 0 || anchored && timestamp < lastTimestamp) throw new GameException("GAME_HOST_CLOCK"); }
    private void Outside()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new GameException("GAME_HOST_THREAD");
        ObjectDisposedException.ThrowIf(disposed, this); if (busy) throw new GameException("GAME_HOST_REENTRANT");
    }
    private static bool Surface(int width, int height) => width == 0 && height == 0 || width is >= 1 and <= 32768 && height is >= 1 and <= 32768;
}
