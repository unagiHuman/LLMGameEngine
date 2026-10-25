using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Gameplay.Browser;

public sealed record BrowserHostControl([property: JsonRequired] InputSource Source,
    [property: JsonRequired] string Control, [property: JsonRequired] int Value);
public sealed record BrowserHostPointer([property: JsonRequired] long Sequence, [property: JsonRequired] InputSource Source,
    [property: JsonRequired] int Id, [property: JsonRequired] PointerEventKind Kind,
    [property: JsonRequired] float X, [property: JsonRequired] float Y, [property: JsonRequired] PointerButton Button);
public sealed record BrowserHostPacket([property: JsonRequired] long Timestamp,
    [property: JsonRequired] int Width, [property: JsonRequired] int Height,
    [property: JsonRequired] bool Active, [property: JsonRequired] bool Paused,
    [property: JsonRequired] BrowserHostControl[] Controls, [property: JsonRequired] BrowserHostPointer[] Pointers);

/// <summary>Single browser surface/aggregated device per source. Integer microseconds, ordered DOM input,
/// bounded transport and explicit cancellation feed the same GameHost used by Windows. Rendering and
/// audio remain client-owned. No browser API, wall clock, or JS callback is read by this class.</summary>
public sealed class BrowserGameHost : IDisposable
{
    public const long TimestampFrequency = 1_000_000;
    public const long MaximumTimestamp = 9_007_199_254_740_991; // exact JS integer
    private readonly InputActionBinding[] bindings;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private InputActionMap actions;
    private long lastTimestamp, lastPointer;
    private bool paused, disposed;
    public GameHost Host { get; }
    public BrowserGameHost(IGameHostClient client, IEnumerable<InputActionBinding> bindings)
    {
        actions = new(bindings); this.bindings = actions.Bindings;
        Host = new(client, this.bindings, new(TimestampFrequency));
    }
    public GameHostFrame Advance(BrowserHostPacket packet)
    {
        Outside();
        // Validate the ENTIRE transport before changing action edges or the host clock.
        ArgumentNullException.ThrowIfNull(packet);
        if (packet.Timestamp < lastTimestamp || packet.Timestamp > MaximumTimestamp || packet.Timestamp < 0)
            throw new GameException("BROWSER_HOST_CLOCK");
        if (!(packet.Width == 0 && packet.Height == 0 || packet.Width is >= 1 and <= 32768 && packet.Height is >= 1 and <= 32768))
            throw new GameException("BROWSER_HOST_SURFACE");
        if (packet.Controls is null || packet.Pointers is null || packet.Controls.Length > 1024 || packet.Pointers.Length > 4096)
            throw new GameException("BROWSER_HOST_CAPACITY");
        foreach (var sample in packet.Controls)
        {
            if (sample is null || !Enum.IsDefined(sample.Source) || string.IsNullOrWhiteSpace(sample.Control)
                || sample.Control.Length > 128 || sample.Control.Any(char.IsControl)) throw new GameException("BROWSER_HOST_CONTROL");
            if (bindings.Any(b => b.Source == sample.Source && b.Control == sample.Control && (sample.Value < b.Minimum || sample.Value > b.Maximum)))
                throw new GameException("BROWSER_HOST_RANGE");
        }
        long sequence = lastPointer;
        foreach (var p in packet.Pointers)
        {
            if (p is null || p.Sequence <= sequence || p.Sequence > MaximumTimestamp || !Enum.IsDefined(p.Source)
                || !Enum.IsDefined(p.Kind) || !Enum.IsDefined(p.Button) || p.Id < 0 || !float.IsFinite(p.X) || !float.IsFinite(p.Y))
                throw new GameException("BROWSER_HOST_POINTER");
            sequence = p.Sequence;
        }
        bool stopped = packet.Paused || !packet.Active || packet.Width == 0;
        // A visible stopped frame clears pending input. A running overflow is rejected atomically.
        if (!stopped && !paused && Host.Frame?.Paused != true &&
            (Host.PendingInputFrames >= 64 || pendingPointers + packet.Pointers.Length > 4096))
            throw new GameException("BROWSER_HOST_PENDING");
        if (Host.Faulted) throw new GameException("GAME_HOST_FAULTED");
        if (paused != packet.Paused) { Host.SetPaused(packet.Timestamp, packet.Paused); paused = packet.Paused; pendingPointers = 0; }
        if (stopped) actions.Cancel();
        else foreach (var c in packet.Controls) actions.Submit(new(c.Source, c.Source.ToString(), c.Control, c.Value));
        var pointers = packet.Pointers.Select(p => new PointerSample(p.Sequence, new(p.Source, p.Source.ToString(), p.Id), p.Kind,
            new Vector2(p.X, p.Y), p.Button, packet.Width, packet.Height)).ToArray();
        var result = Host.Advance(packet.Timestamp, actions.TakeSnapshot(), pointers, packet.Width, packet.Height, packet.Active);
        lastTimestamp = packet.Timestamp; lastPointer = sequence;
        pendingPointers = result.Paused || result.Steps > 0 ? 0 : pendingPointers + pointers.Length;
        return result;
    }
    private int pendingPointers;
    /// <summary>Call only after client checkpoint validation/restoration. Discards all controls and wall debt.</summary>
    public void Reset(long timestamp, long tick = 0)
    {
        Outside();
        if (timestamp < 0 || timestamp > MaximumTimestamp) throw new GameException("BROWSER_HOST_CLOCK");
        Host.Reset(timestamp, tick); actions = new(bindings); lastTimestamp = timestamp; lastPointer = 0; pendingPointers = 0; paused = false;
    }
    public void Dispose() { if (disposed) return; Host.Dispose(); disposed = true; }
    private void Outside()
    {
        if (owner != Environment.CurrentManagedThreadId) throw new GameException("GAME_HOST_THREAD");
        ObjectDisposedException.ThrowIf(disposed, this);
    }
    public static BrowserHostPacket ReadPacket(string json)
    {
        if (json is null || json.Length > 1_048_576) throw new GameException("BROWSER_HOST_JSON_BOUNDS");
        return JsonSerializer.Deserialize(json, BrowserHostJson.Default.BrowserHostPacket) ?? throw new GameException("BROWSER_HOST_JSON");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(BrowserHostPacket))]
public partial class BrowserHostJson : JsonSerializerContext;
