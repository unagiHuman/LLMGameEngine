using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Three;

/// <summary>Which names a ShaderMaterial's GLSL uses from <c>main()</c>, as a WebGL linker sees active uniforms:
/// after the material's <c>defines</c> select <c>#ifdef</c> branches, and only in <c>main</c> and the functions it reaches.
/// A sampler that is declared but only named in unreachable functions or removed branches is inactive.
/// Directives this scan cannot decide keep both branches, so the result never drops a name that may be used.</summary>
internal static class ThreeGlslActiveNames
{
    private static readonly Regex Header = new(@"([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*\([^(){};]*\)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex Identifier = new(@"[A-Za-z_]\w*", RegexOptions.CultureInvariant);
    private static readonly Regex Uniform = new(@"(?<![\w.])uniform\b[^;{}]*;", RegexOptions.CultureInvariant);

    /// <summary>The source text that is live from <c>main</c>, or null when the scan cannot tell (no main, unbalanced braces).</summary>
    internal static string? ActiveText(string source, IReadOnlyDictionary<string, object?> defines)
    {
        string text = Preprocess(StripComments(source), defines);
        var functions = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        var global = new StringBuilder();
        int depth = 0, segment = 0, bodyStart = -1;
        string? function = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '{')
            {
                if (depth == 0)
                {
                    var header = Header.Match(text, segment, i - segment);
                    if (header.Success && header.Index + header.Length == i && header.Groups[1].Value != "struct")
                    {
                        global.Append(text, segment, header.Index - segment);
                        function = header.Groups[2].Value;
                        bodyStart = i + 1;
                    }
                    else function = null;
                }
                depth++;
            }
            else if (c == '}')
            {
                if (--depth < 0) return null;
                if (depth == 0)
                {
                    if (function is not null)
                    {
                        if (!functions.TryGetValue(function, out var body)) functions[function] = body = new();
                        body.Append(text, bodyStart, i - bodyStart).Append('\n');
                    }
                    else global.Append(text, segment, i + 1 - segment);
                    function = null;
                    segment = i + 1;
                }
            }
            else if (c == ';' && depth == 0)
            {
                global.Append(text, segment, i + 1 - segment);
                segment = i + 1;
            }
        }
        if (depth != 0 || !functions.ContainsKey("main")) return null;
        global.Append(text, segment, text.Length - segment);
        var live = new StringBuilder(Uniform.Replace(global.ToString(), " "));
        var pending = new Stack<string>(["main"]);
        var reached = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryPop(out var name))
        {
            if (!reached.Add(name)) continue;
            string body = functions[name].ToString();
            live.Append('\n').Append(body);
            foreach (Match identifier in Identifier.Matches(body))
                if (functions.ContainsKey(identifier.Value) && !reached.Contains(identifier.Value)) pending.Push(identifier.Value);
        }
        // Global initializers may call functions too.
        foreach (Match identifier in Identifier.Matches(global.ToString()))
            if (functions.ContainsKey(identifier.Value) && reached.Add(identifier.Value)) live.Append('\n').Append(functions[identifier.Value]);
        return live.ToString();
    }

    private static string StripComments(string source)
    {
        source = Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        return Regex.Replace(source, @"//[^\n]*", "", RegexOptions.CultureInvariant);
    }

    private enum Branch { Off, On, Unknown }

    private sealed class Frame(bool parentLive, Branch current)
    {
        internal bool ParentLive { get; } = parentLive;
        internal Branch Current { get; set; } = current;
        internal bool AnyOn { get; set; } = current == Branch.On;
        internal bool AnyUnknown { get; set; } = current == Branch.Unknown;
    }

    /// <summary>Keeps the lines of selected branches. A condition is decided only from the material's defines and
    /// <c>#define</c> lines of the source; other macros (engine prefixes such as USE_INSTANCING) keep both branches.</summary>
    private static string Preprocess(string source, IReadOnlyDictionary<string, object?> defines)
    {
        var defined = new HashSet<string>(defines.Keys, StringComparer.Ordinal);
        var undefined = new HashSet<string>(StringComparer.Ordinal);
        var frames = new Stack<Frame>();
        bool Live() => frames.Count == 0 || frames.Peek().ParentLive && frames.Peek().Current != Branch.Off;
        var output = new StringBuilder(source.Length);
        foreach (string raw in source.Split('\n'))
        {
            string line = raw.Trim();
            if (!line.StartsWith('#'))
            {
                if (Live()) output.Append(raw).Append('\n');
                continue;
            }
            var directive = Regex.Match(line, @"^#\s*(\w+)\s*(.*)$", RegexOptions.CultureInvariant);
            string kind = directive.Groups[1].Value, rest = directive.Groups[2].Value.Trim();
            switch (kind)
            {
                case "ifdef" or "ifndef" or "if":
                {
                    var value = kind == "if" ? Condition(rest) : Defined(rest);
                    if (kind == "ifndef") value = Not(value);
                    frames.Push(new(Live(), value));
                    break;
                }
                case "elif":
                {
                    if (frames.Count == 0) return source;
                    var frame = frames.Peek();
                    var value = frame.AnyOn ? Branch.Off : Condition(rest);
                    if (value == Branch.On && frame.AnyUnknown) value = Branch.Unknown;
                    frame.Current = value;
                    frame.AnyOn |= value == Branch.On;
                    frame.AnyUnknown |= value == Branch.Unknown;
                    break;
                }
                case "else":
                {
                    if (frames.Count == 0) return source;
                    var frame = frames.Peek();
                    frame.Current = frame.AnyOn ? Branch.Off : frame.AnyUnknown ? Branch.Unknown : Branch.On;
                    break;
                }
                case "endif":
                    if (frames.Count == 0) return source;
                    frames.Pop();
                    break;
                default:
                    if (!Live()) break;
                    if (kind == "define" && Identifier.Match(rest) is { Success: true } name)
                    {
                        if (frames.Count == 0 || frames.All(frame => frame.Current == Branch.On)) { defined.Add(name.Value); undefined.Remove(name.Value); }
                        else undefined.Remove(name.Value);
                    }
                    else if (kind == "undef" && Identifier.Match(rest) is { Success: true } removed)
                    {
                        defined.Remove(removed.Value);
                        if (frames.Count == 0 || frames.All(frame => frame.Current == Branch.On)) undefined.Add(removed.Value);
                    }
                    // Macro bodies may name a sampler: keep them as live text.
                    output.Append(rest).Append('\n');
                    break;
            }
        }
        return frames.Count == 0 ? output.ToString() : source;

        Branch Defined(string name)
        {
            var match = Identifier.Match(name);
            if (!match.Success || match.Index != 0 || match.Length != name.Length) return Branch.Unknown;
            return defined.Contains(name) ? Branch.On : undefined.Contains(name) ? Branch.Off : Branch.Unknown;
        }

        Branch Condition(string expression)
        {
            expression = expression.Trim();
            if (expression == "0") return Branch.Off;
            if (expression == "1") return Branch.On;
            var single = Regex.Match(expression, @"^(!?)\s*defined\s*\(?\s*([A-Za-z_]\w*)\s*\)?$", RegexOptions.CultureInvariant);
            if (!single.Success) return Branch.Unknown;
            var value = Defined(single.Groups[2].Value);
            return single.Groups[1].Value == "!" ? Not(value) : value;
        }

        static Branch Not(Branch value) => value switch { Branch.On => Branch.Off, Branch.Off => Branch.On, _ => Branch.Unknown };
    }
}
