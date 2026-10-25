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
    public bool Enabled => target > 0;
    public IReadOnlyList<string> Keys => Array.AsReadOnly(keys);
    public GameSmokeSession()
    {
        string? value = Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_FRAMES");
        if (value is null) return;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out target) || target is < 1 or > 4096)
            throw new ArgumentException("GAME_SMOKE_FRAMES: expected 1..4096");
        receipt = Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_RECEIPT") ?? throw new ArgumentException("GAME_SMOKE_RECEIPT");
        foreach (string entry in (Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_KEYS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = entry.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int at) || at < 0 || at >= target || schedule.ContainsKey(at))
                throw new ArgumentException("GAME_SMOKE_KEYS: expected unique frame:key+key entries within Frames");
            var controls = parts[1] == "-" ? [] : parts[1].Split('+');
            if (controls.Any(k => k.Length is < 1 or > 32 || k.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '.')) || controls.Distinct(StringComparer.Ordinal).Count() != controls.Length)
                throw new ArgumentException("GAME_SMOKE_KEYS: expected distinct lowercase keyboard control names");
            schedule.Add(at, controls.Select(k => k.ToLowerInvariant()).ToArray());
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
        frame++; return true;
    }
}
