using System.Net;

namespace Engine.Three.Addons;

/// <summary>Read the first value for a key in a URL form-encoded query.</summary>
public sealed class URLSearchParams
{
    // Immutable once parsed. Keep a single bounded entry per thread for location.search.
    [ThreadStatic] private static string? lastSearch;
    [ThreadStatic] private static Dictionary<string, string>? lastValues;
    private readonly Dictionary<string, string> values;

    public URLSearchParams(string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        if (search == lastSearch && lastValues is not null) { values = lastValues; return; }
        string original = search;
        values = new(StringComparer.Ordinal);
        if (search.StartsWith('?')) search = search[1..];
        foreach (string pair in search.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = pair.IndexOf('=');
            string name = separator < 0 ? pair : pair[..separator];
            string value = separator < 0 ? "" : pair[(separator + 1)..];
            values.TryAdd(WebUtility.UrlDecode(name), WebUtility.UrlDecode(value));
        }
        if (original.Length <= 4096) { lastSearch = original; lastValues = values; }
    }

    public string? get(string name) => values.GetValueOrDefault(name);
    public bool has(string name) => values.ContainsKey(name);
}
