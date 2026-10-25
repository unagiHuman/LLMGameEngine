using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace Engine.Gameplay;

public sealed partial class InputRecording
{
    public byte[] ToUtf8()
    {
        using var stream = new MemoryStream(encodedBytes);
        stream.Write(prefix);
        for (int i = 0; i < encodedFrames.Count; i++)
        {
            if (i > 0) stream.WriteByte((byte)',');
            stream.Write(encodedFrames[i]);
        }
        stream.Write("]}"u8);
        return stream.ToArray();
    }
    public void Save(string path) => File.WriteAllBytes(path, ToUtf8());
    public static InputRecording Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaximumBytes) throw new GameException("INPUT_RECORDING_BYTES");
        byte[] bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
        return FromUtf8(bytes);
    }
    public static InputRecording FromUtf8(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            using var document = GameFormat.ParseStrict(bytes, MaximumBytes);
            var root = document.RootElement; Fields(root, "schemaVersion", "contract", "bindingSha256", "bindings", "frames");
            if (root.GetProperty("schemaVersion").GetInt32() != 1 || Text(root, "contract") != Contract)
                throw new GameException("INPUT_RECORDING_CONTRACT");
            var bindingsJson = root.GetProperty("bindings"); Array(bindingsJson, 256);
            var bindings = new List<InputActionBinding>();
            foreach (var item in bindingsJson.EnumerateArray())
            {
                Fields(item, "action", "source", "control", "mode", "minimum", "maximum", "deadzone", "polarity");
                bindings.Add(new(Text(item, "action"), EnumText<InputSource>(item, "source"), Text(item, "control"),
                    EnumText<InputActionMode>(item, "mode"), Int(item, "minimum"), Int(item, "maximum"), Int(item, "deadzone"), Int(item, "polarity")));
            }
            var recording = new InputRecording(bindings);
            if (Text(root, "bindingSha256") != recording.BindingSha256) throw new GameException("INPUT_RECORDING_BINDINGS");
            var frames = root.GetProperty("frames"); Array(frames, MaximumFrames);
            foreach (var item in frames.EnumerateArray())
            {
                Fields(item, "frame", "deltaBits", "surfaceWidth", "surfaceHeight", "droppedPointers", "actions", "pointers");
                var states = new Dictionary<string, InputActionState>(StringComparer.Ordinal);
                var actions = item.GetProperty("actions"); Array(actions, 256);
                foreach (var action in actions.EnumerateArray())
                {
                    Fields(action, "action", "raw", "pressed", "released", "cancelled");
                    if (!states.TryAdd(Text(action, "action"), new(Long(action, "raw"), Bool(action, "pressed"), Bool(action, "released"), Bool(action, "cancelled"))))
                        throw new GameException("INPUT_RECORDING_ACTIONS");
                }
                var pointerJson = item.GetProperty("pointers"); Array(pointerJson, MaximumPointersPerFrame);
                var pointers = new List<PointerSample>();
                foreach (var pointer in pointerJson.EnumerateArray())
                {
                    Fields(pointer, "sequence", "source", "device", "id", "kind", "button", "xBits", "yBits", "surfaceWidth", "surfaceHeight");
                    pointers.Add(new(Long(pointer, "sequence"), new(EnumText<InputSource>(pointer, "source"), Text(pointer, "device"), Int(pointer, "id")),
                        EnumText<PointerEventKind>(pointer, "kind"), new Vector2(Float(pointer, "xBits"), Float(pointer, "yBits")),
                        EnumText<PointerButton>(pointer, "button"), Int(pointer, "surfaceWidth"), Int(pointer, "surfaceHeight")));
                }
                recording.Append(new InputActionSnapshot(Long(item, "frame"), states), Float(item, "deltaBits"), pointers,
                    Int(item, "surfaceWidth"), Int(item, "surfaceHeight"), Long(item, "droppedPointers"));
            }
            return recording;
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or OverflowException or KeyNotFoundException or ArgumentException)
        { throw new GameException("INPUT_RECORDING_JSON"); }
    }
    private static byte[] EncodeBindings(InputActionBinding[] bindings)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) WriteBindings(writer, bindings);
        return stream.ToArray();
    }
    private static byte[] EncodePrefix(InputActionBinding[] bindings, string hash)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("contract", Contract);
            writer.WriteString("bindingSha256", hash); writer.WritePropertyName("bindings"); WriteBindings(writer, bindings);
            writer.WriteStartArray("frames"); writer.Flush();
        }
        return stream.ToArray();
    }
    private static void WriteBindings(Utf8JsonWriter writer, InputActionBinding[] bindings)
    {
        writer.WriteStartArray();
        foreach (var binding in bindings)
        {
            writer.WriteStartObject(); writer.WriteString("action", binding.Action); writer.WriteString("source", binding.Source.ToString());
            writer.WriteString("control", binding.Control); writer.WriteString("mode", binding.Mode.ToString());
            writer.WriteNumber("minimum", binding.Minimum); writer.WriteNumber("maximum", binding.Maximum);
            writer.WriteNumber("deadzone", binding.Deadzone); writer.WriteNumber("polarity", binding.Polarity); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static byte[] EncodeFrame(RecordedInputFrame frame)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); Long(writer, "frame", frame.Actions.Frame); Bits(writer, "deltaBits", frame.DeltaSeconds);
            writer.WriteNumber("surfaceWidth", frame.SurfaceWidth); writer.WriteNumber("surfaceHeight", frame.SurfaceHeight);
            Long(writer, "droppedPointers", frame.DroppedPointerSamples); writer.WriteStartArray("actions");
            foreach (var entry in frame.Actions.Actions.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject(); writer.WriteString("action", entry.Key); Long(writer, "raw", entry.Value.ValueRaw);
                writer.WriteBoolean("pressed", entry.Value.Pressed); writer.WriteBoolean("released", entry.Value.Released);
                writer.WriteBoolean("cancelled", entry.Value.Cancelled); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("pointers");
            foreach (var pointer in frame.Pointers)
            {
                writer.WriteStartObject(); Long(writer, "sequence", pointer.Sequence); writer.WriteString("source", pointer.Pointer.Source.ToString());
                writer.WriteString("device", pointer.Pointer.Device); writer.WriteNumber("id", pointer.Pointer.Id);
                writer.WriteString("kind", pointer.Kind.ToString()); writer.WriteString("button", pointer.Button.ToString());
                Bits(writer, "xBits", pointer.Position.X); Bits(writer, "yBits", pointer.Position.Y);
                writer.WriteNumber("surfaceWidth", pointer.SurfaceWidth); writer.WriteNumber("surfaceHeight", pointer.SurfaceHeight); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return stream.ToArray();
    }
    private static void Long(Utf8JsonWriter writer, string name, long value) => writer.WriteString(name, value.ToString(CultureInfo.InvariantCulture));
    private static void Bits(Utf8JsonWriter writer, string name, float value) => writer.WriteNumber(name, BitConverter.SingleToInt32Bits(value));
    private static long Long(JsonElement item, string name) => GameFormat.Raw(Text(item, name));
    private static int Int(JsonElement item, string name) => item.GetProperty(name).GetInt32();
    private static bool Bool(JsonElement item, string name) => item.GetProperty(name).GetBoolean();
    private static float Float(JsonElement item, string name) => BitConverter.Int32BitsToSingle(Int(item, name));
    private static string Text(JsonElement item, string name) => item.GetProperty(name).GetString() ?? throw new GameException("INPUT_RECORDING_JSON");
    private static T EnumText<T>(JsonElement item, string name) where T : struct, Enum
    {
        string text = Text(item, name);
        return Enum.TryParse<T>(text, out var value) && Enum.IsDefined(value) && value.ToString() == text ? value : throw new GameException("INPUT_RECORDING_ENUM");
    }
    private static void Array(JsonElement value, int maximum)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > maximum) throw new GameException("INPUT_RECORDING_JSON");
    }
    private static void Fields(JsonElement value, params string[] fields)
    {
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != fields.Length
            || value.EnumerateObject().Any(p => !fields.Contains(p.Name, StringComparer.Ordinal))) throw new GameException("INPUT_RECORDING_JSON");
    }
}
