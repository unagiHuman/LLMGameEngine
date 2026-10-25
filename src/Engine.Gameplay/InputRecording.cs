using System.Collections.ObjectModel;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay;

/// <summary>Game-visible actions, ordered pointer samples and the exact time step used by the host.
/// This is input history, not a checkpoint of the game, camera or pointer controller.</summary>
public sealed class RecordedInputFrame
{
    internal RecordedInputFrame(InputActionSnapshot actions, float deltaSeconds, PointerSample[] pointers,
        int surfaceWidth, int surfaceHeight, long droppedPointerSamples)
    {
        Actions = actions; DeltaSeconds = deltaSeconds; Pointers = System.Array.AsReadOnly(pointers);
        SurfaceWidth = surfaceWidth; SurfaceHeight = surfaceHeight; DroppedPointerSamples = droppedPointerSamples;
    }
    public InputActionSnapshot Actions { get; }
    public float DeltaSeconds { get; }
    public ReadOnlyCollection<PointerSample> Pointers { get; }
    public int SurfaceWidth { get; }
    public int SurfaceHeight { get; }
    public long DroppedPointerSamples { get; }
}

/// <summary>Bounded semantic input recording. Append validates and encodes a candidate before publishing it.
/// Playback bypasses hardware quantization and starts from the caller's matching game/controller state.</summary>
public sealed partial class InputRecording
{
    public const int MaximumBytes = 16 * 1024 * 1024;
    public const int MaximumFrames = 65_536;
    public const int MaximumPointersPerFrame = 4096;
    public const string Contract = "engine-input-actions-pointer-v1";
    private readonly InputActionBinding[] bindings;
    private readonly Dictionary<string, InputActionMode> modes;
    private readonly List<RecordedInputFrame> frames = [];
    private readonly List<byte[]> encodedFrames = [];
    private readonly byte[] prefix;
    private int encodedBytes;
    private long pointerSequence;
    public InputRecording(IEnumerable<InputActionBinding> bindings)
    {
        this.bindings = new InputActionMap(bindings).Bindings;
        if (this.bindings.Any(b => !Name(b.Action) || !Name(b.Control))) throw new GameException("INPUT_RECORDING_NAME");
        modes = this.bindings.GroupBy(b => b.Action, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Mode, StringComparer.Ordinal);
        BindingSha256 = GameFormat.Hash(EncodeBindings(this.bindings));
        prefix = EncodePrefix(this.bindings, BindingSha256);
        encodedBytes = prefix.Length + 2; // closing array and object
        Frames = frames.AsReadOnly();
    }
    public InputActionBinding[] Bindings => bindings.ToArray();
    public string BindingSha256 { get; }
    public ReadOnlyCollection<RecordedInputFrame> Frames { get; }
    public int EncodedByteCount => encodedBytes;
    public void RequireBindings(IEnumerable<InputActionBinding> expected)
    {
        var candidate = new InputActionMap(expected);
        if (GameFormat.Hash(EncodeBindings(candidate.Bindings)) != BindingSha256)
            throw new GameException("INPUT_RECORDING_BINDINGS");
    }
    public void Append(InputActionSnapshot actions, float deltaSeconds, IEnumerable<PointerSample>? pointers = null,
        int surfaceWidth = 0, int surfaceHeight = 0, long droppedPointerSamples = 0)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (frames.Count >= MaximumFrames) throw new GameException("INPUT_RECORDING_FRAME_LIMIT");
        if (actions.Frame < 1 || frames.Count > 0 && (frames[^1].Actions.Frame == long.MaxValue || actions.Frame != frames[^1].Actions.Frame + 1))
            throw new GameException("INPUT_RECORDING_FRAME_SEQUENCE");
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0 || deltaSeconds > 60 || !Surface(surfaceWidth, surfaceHeight)
            || droppedPointerSamples < 0 || frames.Count > 0 && droppedPointerSamples < frames[^1].DroppedPointerSamples)
            throw new GameException("INPUT_RECORDING_FRAME");
        if (actions.Actions.Count != modes.Count) throw new GameException("INPUT_RECORDING_ACTIONS");
        foreach (var entry in actions.Actions)
        {
            if (!modes.TryGetValue(entry.Key, out var mode)) throw new GameException("INPUT_RECORDING_ACTIONS");
            long limit = mode == InputActionMode.Delta ? 1_000_000L * Fix64.Scale : Fix64.Scale;
            var value = entry.Value;
            if (value.ValueRaw < -limit || value.ValueRaw > limit || value.Cancelled && !value.Released
                || mode == InputActionMode.Delta && (value.Pressed || value.Released || value.Cancelled))
                throw new GameException("INPUT_RECORDING_ACTION_STATE");
        }
        // Bound an arbitrary enumerable before materializing it.
        var samples = pointers?.Take(MaximumPointersPerFrame + 1).ToArray() ?? [];
        if (samples.Length > MaximumPointersPerFrame) throw new GameException("INPUT_RECORDING_POINTER_LIMIT");
        long nextSequence = pointerSequence;
        foreach (var sample in samples)
        {
            if (sample.Sequence <= nextSequence || sample.Sequence <= 0) throw new GameException("INPUT_RECORDING_POINTER_SEQUENCE");
            if (!Enum.IsDefined(sample.Kind) || !Enum.IsDefined(sample.Button) || !Enum.IsDefined(sample.Pointer.Source)
                || !Name(sample.Pointer.Device) || sample.Pointer.Id < 0 || !float.IsFinite(sample.Position.X)
                || !float.IsFinite(sample.Position.Y) || !Surface(sample.SurfaceWidth, sample.SurfaceHeight))
                throw new GameException("INPUT_RECORDING_POINTER");
            nextSequence = sample.Sequence;
        }
        var candidate = new RecordedInputFrame(actions, deltaSeconds, samples, surfaceWidth, surfaceHeight, droppedPointerSamples);
        byte[] encoded = EncodeFrame(candidate);
        int nextBytes = checked(encodedBytes + encoded.Length + (frames.Count == 0 ? 0 : 1));
        if (nextBytes > MaximumBytes) throw new GameException("INPUT_RECORDING_BYTES");
        frames.Add(candidate); encodedFrames.Add(encoded); encodedBytes = nextBytes; pointerSequence = nextSequence;
    }
    public InputPlayback CreatePlayback() => new(frames.ToArray());
    private static bool Name(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl)) return false;
        // Utf8JsonWriter replaces invalid UTF-16. Reject it rather than silently changing an input identity.
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i])) { if (++i == value.Length || !char.IsLowSurrogate(value[i])) return false; }
            else if (char.IsLowSurrogate(value[i])) return false;
        }
        return true;
    }
    private static bool Surface(int width, int height) => width == 0 && height == 0 || width is >= 1 and <= 32768 && height is >= 1 and <= 32768;
}

/// <summary>An independent cursor over an immutable recording snapshot. Rewind requires resetting game/controller state too.</summary>
public sealed class InputPlayback
{
    private readonly RecordedInputFrame[] frames;
    internal InputPlayback(RecordedInputFrame[] frames) => this.frames = frames;
    public int Position { get; private set; }
    public int Count => frames.Length;
    public bool TryRead(out RecordedInputFrame? frame)
    {
        if (Position == frames.Length) { frame = null; return false; }
        frame = frames[Position++]; return true;
    }
    public void Seek(int position)
    {
        if (position < 0 || position > frames.Length) throw new ArgumentOutOfRangeException(nameof(position));
        Position = position;
    }
}
