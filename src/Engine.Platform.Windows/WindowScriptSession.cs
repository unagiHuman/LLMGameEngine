using System.Text.Json;

namespace Engine.Platform.Windows;

// Optional launcher handshake. Inspect reads the caller's accepted state on its owner thread.
internal sealed class WindowScriptSession
{
    private readonly string? receipt = Environment.GetEnvironmentVariable("LLM_GAME_SCRIPT_RECEIPT");
    private readonly string? gate = Environment.GetEnvironmentVariable("LLM_GAME_SCRIPT_GATE");
    private readonly int target;
    private int frames;
    private bool ready;
    private readonly string? readyPath = Environment.GetEnvironmentVariable("LLM_GAME_SCRIPT_READY");
    internal WindowScriptSession()
    {
        if (receipt is null) return;
        if (readyPath is null || gate is null || !int.TryParse(Environment.GetEnvironmentVariable("LLM_GAME_SCRIPT_FRAMES"), out target) || target is < 1 or > 4096)
            throw new ArgumentException("GAME_SCRIPT_CONFIGURATION: frames 1..4096 and launcher gate required.");
    }
    internal bool BeginFrame(Func<string>? inspect)
    {
        if (receipt is null) return true;
        if (!ready) { File.WriteAllText(readyPath!, "event pump ready"); ready = true; }
        if (!File.Exists(gate)) return true;
        if (frames == target)
        {
            if (inspect is null) throw new InvalidOperationException("GAME_SCRIPT_INSPECT_REQUIRED: set GameWindow.InspectState to the game's Inspect method.");
            string state = inspect();
            if (state.Length > 65536) throw new InvalidOperationException("GAME_SCRIPT_INSPECT_LIMIT");
            using var parsed = JsonDocument.Parse(state);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("GAME_SCRIPT_INSPECT_OBJECT");
            using var stream = new FileStream(receipt, FileMode.CreateNew);
            using var json = new Utf8JsonWriter(stream);
            json.WriteStartObject(); json.WriteNumber("frames", frames); json.WriteString("atUtc", DateTimeOffset.UtcNow);
            json.WritePropertyName("inspect"); parsed.RootElement.WriteTo(json); json.WriteEndObject();
            return false;
        }
        frames++;
        return true;
    }
}
