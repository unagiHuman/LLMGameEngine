using System.Globalization;
using System.Text.Json;

namespace Engine.Gameplay;

/// <summary>Explicit bounded launch contract used by run-game.ps1. Hosts call TryBeginFrame once per
/// displayed frame and close normally when it returns false. Keys are keyboard control names,
/// scheduled as zero-based frame:key+key;frame:- (release all). No simulation limits are changed.</summary>
public sealed class GameSmokeSession
{
    private readonly int target;
    private readonly string? receipt;
    private readonly SortedDictionary<int, string[]> schedule = [];
    private int frame;
    private string[] keys = [];
    /// <summary>Supported semantic keyboard controls. key-* virtual-key fallbacks and f1..f24 are not smoke names.</summary>
    public static IReadOnlyList<string> SupportedKeys { get; } = Array.AsReadOnly(
        "abcdefghijklmnopqrstuvwxyz0123456789".Select(c=>c.ToString()).Concat(
            new[] { "space", "enter", "escape", "left", "up", "right", "down", "shift", "control", "alt", "tab" }).ToArray());
    public bool Enabled => target > 0;
    public IReadOnlyList<string> Keys => Array.AsReadOnly(keys);
    public GameSmokeSession()
    {
        string? value = Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_FRAMES");
        if (value is null) return;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out target) || target is < 1 or > 4096)
            throw new ArgumentException("GAME_SMOKE_FRAMES: expected 1..4096");
        receipt = Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_RECEIPT") ?? throw new ArgumentException("GAME_SMOKE_RECEIPT");
        try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(receipt))!); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { throw new IOException("GAME_SMOKE_RECEIPT_DIRECTORY: " + receipt, error); }
        foreach (string entry in (Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_KEYS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = entry.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int at) || at < 0 || at >= target || schedule.ContainsKey(at))
                throw new ArgumentException("GAME_SMOKE_KEYS: expected unique frame:key+key entries within Frames");
            var controls = parts[1] == "-" ? [] : parts[1].ToLowerInvariant().Split('+');
            if (controls.Any(k => !SupportedKeys.Contains(k)) || controls.Distinct(StringComparer.Ordinal).Count() != controls.Length)
                throw new ArgumentException("GAME_SMOKE_KEYS: distinct controls required; supported=" + string.Join(",", SupportedKeys) + "; InputActionBinding uses the same name (A=a, not key-41); key-* and f1..f24 unsupported. See SDK docs/getting-started.md#smoke-keys-and-failures.");
            schedule.Add(at, controls);
        }
    }
    /// <summary>True for each requested frame; false on the next pump. A receipt proves the whole bound was reached,
    /// and the launcher additionally requires exit code zero after normal disposal.</summary>
    public bool TryBeginFrame()
    {
        if (!Enabled) return true;
        if (frame == target)
        {
            using var stream = new FileStream(receipt!, FileMode.CreateNew);
            using var json = new Utf8JsonWriter(stream);
            json.WriteStartObject(); json.WriteNumber("frames", frame); json.WriteEndObject();
            frame++; return false;
        }
        if (frame > target) return false;
        if (schedule.TryGetValue(frame, out var next)) keys = next;
        frame++;
        using (var stream = new FileStream(receipt + ".progress.json", FileMode.Create))
        using (var json = new Utf8JsonWriter(stream))
        { json.WriteStartObject(); json.WriteNumber("frames", frame); json.WriteEndObject(); }
        return true;
    }
}
