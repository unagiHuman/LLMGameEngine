using Engine.Core.Numerics.Prototypes;
using System.Text.Json;

namespace Engine.Gameplay;

public sealed record InputBinding(string Source, string Control, string Action, int Deadzone, int Minimum, int Maximum);
public sealed record BindingProfile(int SchemaVersion, string Quantizer, InputBinding[] Bindings);
public sealed record RawInputPacket(long Sequence, long Tick, string Source, string Device, string Control, int Value, string Edge, int NativeFlags = 0, int RepeatCount = 1, int PointerId = 0, int X = 0, int Y = 0, int NativeCode = 0, int NativeValue = 0);
public sealed record ActionEvent(long Sequence, string Action,
    [property: System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.WriteAsString | System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)] long ValueRaw, string Edge);
public sealed record InputFrame(long Tick, ActionEvent[] Events);
public sealed record InputTape(int SchemaVersion, BindingProfile Profile, string BindingSha256, RawInputPacket[] RawPackets, InputFrame[] Frames);
/// <summary>Integer observed samples and all ordered edges remain recorded; quantization is explicit and not reversible analog input.</summary>
public sealed class InputRouter
{
    public const string Quantizer = "signed-integer-deadzone-rne-q32.32-v1";
    /// <summary>Most frames and raw packets of one recorded tape.</summary>
    public const int MaximumFrames = 4096, MaximumPackets = 16384;
    private readonly BindingProfile profile;
    private long sequence;
    private readonly List<RawInputPacket> raw = [];
    private readonly HashSet<string> pressed = new(StringComparer.Ordinal);
    public InputRouter(BindingProfile profile) { Validate(profile); this.profile = profile with { Bindings = [..profile.Bindings] }; }
    public string BindingSha256 => GameFormat.Hash(JsonSerializer.Serialize(profile, GameJson.Default.BindingProfile));
    public RawInputPacket[] CaptureRaw() => [..raw];
    public long Sequence => sequence;
    public static BindingProfile Default => new(1, Quantizer, [new("keyboard", "right", "drive", 0, -1, 1), new("keyboard", "gate", "gate", 0, 0, 1), new("controller", "leftX", "drive", 4096, -32768, 32767), new("controller", "a", "gate", 0, 0, 1), new("touch", "drive", "drive", 0, -32768, 32767), new("touch", "gate", "gate", 0, 0, 1)]);
    public static void Validate(BindingProfile value)
    {
        if (value is null || value.SchemaVersion != 1 || value.Quantizer != Quantizer || value.Bindings is null || value.Bindings.Length is < 1 or > 32) throw new GameException("INPUT_BINDING_SCHEMA");
        var controls = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in value.Bindings)
            if (binding is null || binding.Source is not ("keyboard" or "controller" or "touch") || binding.Action is not ("drive" or "gate") || string.IsNullOrWhiteSpace(binding.Control) || binding.Control.Length > 64 || binding.Minimum >= binding.Maximum || binding.Minimum < -32768 || binding.Maximum > 32767 || binding.Deadzone < 0 || binding.Deadzone >= binding.Maximum || !controls.Add(binding.Source + ":" + binding.Control)) throw new GameException("INPUT_BINDING_INVALID");
    }
    public ActionEvent? Route(RawInputPacket packet)
    {
        if (packet is null) throw new GameException("INPUT_PACKET_NULL");
        if (packet.Sequence != sequence + 1) throw new GameException("INPUT_SEQUENCE");
        if (packet.Tick is < 1 or > MaximumFrames || raw.Count >= MaximumPackets || packet.Edge is not ("down" or "up" or "sample") || packet.RepeatCount is < 1 or > 65535) throw new GameException("INPUT_BOUNDS");
        var binding = profile.Bindings.SingleOrDefault(x => x.Source == packet.Source && x.Control == packet.Control) ?? throw new GameException("INPUT_UNKNOWN_CONTROL");
        if (packet.Value < binding.Minimum || packet.Value > binding.Maximum) throw new GameException("INPUT_RANGE");
        long value = Quantize(packet.Value, binding);
        string key = packet.Source + ":" + packet.Device + ":" + packet.Control;
        bool repeated = packet.Edge == "down" && pressed.Contains(key);
        sequence = packet.Sequence; raw.Add(packet);
        if (packet.Edge == "down") pressed.Add(key); else if (packet.Edge == "up") pressed.Remove(key);
        // Gate is one rising-edge action; ignored repeats remain in the lossless raw tape.
        if (binding.Action == "gate" && (repeated || packet.Edge != "down")) return null;
        return new(packet.Sequence, binding.Action, packet.Edge == "up" ? 0 : value, packet.Edge);
    }
    public static long Quantize(int value, InputBinding binding)
    {
        if (value < binding.Minimum || value > binding.Maximum) throw new GameException("INPUT_RANGE");
        long magnitude = Math.Abs((long)value);
        if (magnitude <= binding.Deadzone) return 0;
        long denominator = value < 0 ? -(long)binding.Minimum : binding.Maximum;
        return (Fix64.FromInt64(value < 0 ? -(magnitude - binding.Deadzone) : magnitude - binding.Deadzone) / Fix64.FromInt64(denominator - binding.Deadzone)).Raw;
    }
    public static void ValidateTape(InputTape tape)
    {
        if (tape is null || tape.SchemaVersion != 1 || !GameFormat.IsHash(tape.BindingSha256) || tape.Profile is null || tape.Frames is null || tape.RawPackets is null || tape.Frames.Length > MaximumFrames || tape.RawPackets.Length > MaximumPackets) throw new GameException("INPUT_TAPE_SCHEMA");
        var replay = new InputRouter(tape.Profile); if (replay.BindingSha256 != tape.BindingSha256) throw new GameException("INPUT_BINDING_HASH");
        long seq = 0, tick = 0;
        foreach (var frame in tape.Frames) { if (frame is null || frame.Tick != ++tick || frame.Events is null || frame.Events.Length > 64) throw new GameException("INPUT_TAPE_SEQUENCE"); foreach (var e in frame.Events) { if (e is null || e.Sequence <= seq || e.Action is not ("drive" or "gate") || e.ValueRaw < -Fix64.Scale || e.ValueRaw > Fix64.Scale) throw new GameException("INPUT_TAPE_EVENT"); seq = e.Sequence; } }
        var expected = new Dictionary<long, List<ActionEvent>>(); long previousTick = 0;
        foreach (var packet in tape.RawPackets)
        {
            if (packet is null || packet.Tick < previousTick || packet.Tick > tape.Frames.Length) throw new GameException("INPUT_RAW_TICK"); previousTick = packet.Tick;
            var e = replay.Route(packet); if (e is not null) { if (!expected.TryGetValue(packet.Tick, out var list)) expected[packet.Tick] = list = []; list.Add(e); }
        }
        foreach (var frame in tape.Frames) { ActionEvent[] actual = expected.TryGetValue(frame.Tick, out var list) ? [..list] : []; if (!frame.Events.SequenceEqual(actual)) throw new GameException("INPUT_RAW_ACTION_MISMATCH"); }
    }
    public static string TapeHash(InputTape tape) => GameFormat.Hash(JsonSerializer.Serialize(tape, GameJson.Default.InputTape));
    public static InputTape Read(string path) { byte[] bytes = File.ReadAllBytes(path); using var strict = GameFormat.ParseStrict(bytes); var tape = JsonSerializer.Deserialize(bytes, GameJson.Default.InputTape) ?? throw new GameException("INPUT_JSON"); ValidateTape(tape); return tape; }
}
