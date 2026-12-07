using System.Net;

namespace Engine.Three.Addons;

/// <summary>Read the first value for a key in a URL form-encoded query.</summary>
public sealed class URLSearchParams
{
    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

    public URLSearchParams(string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        if (search.StartsWith('?')) search = search[1..];
        foreach (string pair in search.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = pair.IndexOf('=');
            string name = separator < 0 ? pair : pair[..separator];
            string value = separator < 0 ? "" : pair[(separator + 1)..];
            values.TryAdd(WebUtility.UrlDecode(name), WebUtility.UrlDecode(value));
        }
    }

    public string? get(string name) => values.GetValueOrDefault(name);
    public bool has(string name) => values.ContainsKey(name);
}
