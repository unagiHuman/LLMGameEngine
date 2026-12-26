using System.Globalization;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Three;

// The visible HTML's CSS and layout: the C# form of the js-three backend's src/Engine.Js.Game/js/ui.js, without form controls.
// Both give the same display list for the same page (tools/ts2cs/tests/html.mjs); change them together.
public static partial class THREE
{
    internal readonly record struct HtmlDeclaration(string Name, string Value, bool Important);
    internal sealed record HtmlRule(Func<HtmlElement, bool> Match, (int Id, int Class, int Tag) Weight, List<HtmlDeclaration> Declarations, int Origin, string? Media);

    internal static partial class HtmlCss
    {
        internal static readonly string[] Sides = ["top", "right", "bottom", "left"];
        internal static readonly string[] Corners = ["border-top-left-radius", "border-top-right-radius", "border-bottom-right-radius", "border-bottom-left-radius"];
        internal static readonly HashSet<string> Shorthands = new(StringComparer.Ordinal)
        {
            "border-radius", "margin", "padding", "inset", "border", "border-top", "border-right", "border-bottom", "border-left", "border-width", "border-color",
            "border-style", "background", "font", "flex", "flex-flow", "gap", "grid-gap", "word-wrap", "overflow", "place-content", "place-items", "list-style"
        };

        internal static List<HtmlDeclaration> Declarations(string body)
        {
            var result = new List<HtmlDeclaration>();
            foreach (string part in Split(body, ';'))
            {
                int colon = part.IndexOf(':');
                if (colon < 0) continue;
                string name = part[..colon].Trim().ToLowerInvariant(), value = part[(colon + 1)..].Trim();
                var important = Regex.Match(value, @"!\s*important\s*$", RegexOptions.IgnoreCase);
                if (important.Success) value = value[..important.Index].Trim();
                if (name.Length != 0 && value.Length != 0) result.Add(new(name, value, important.Success));
            }
            return result;
        }

        // Splits outside quotes, parentheses and brackets.
        internal static List<string> Split(string s, char separator)
        {
            var result = new List<string>();
            int depth = 0, start = 0; char quote = '\0';
            for (int k = 0; k <= s.Length; k++)
            {
                char c = k < s.Length ? s[k] : separator;
                if (k < s.Length && quote != 0) { if (c == quote) quote = '\0'; continue; }
                if (k < s.Length && c is '"' or '\'') quote = c;
                else if (c is '(' or '[') depth++;
                else if (c is ')' or ']') depth--;
                else if ((separator == ' ' ? char.IsWhiteSpace(c) : c == separator) && depth <= 0 || k == s.Length)
                {
                    string part = s[start..k].Trim();
                    if (part.Length != 0) result.Add(part);
                    start = k + 1;
                }
            }
            return result;
        }

        internal static double? Number(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    public sealed partial class HtmlPage
    {
        // ---------- style sheets ----------
        private int parsedSheets = -1;
        private readonly List<HtmlRule> rules = [];

        private void ParseSheets()
        {
            if (parsedSheets == Sheets.Count) return;
            parsedSheets = Sheets.Count;
            rules.Clear();
            Sheet(HtmlCss.UserAgent, 0);
            foreach (string s in Sheets) Sheet(s, 1);
        }

        private void Sheet(string text, int origin)
        {
            text = Regex.Replace(text, @"/\*[\s\S]*?\*/", "");
            int i = 0;
            Block(null);
            void Block(string? media)
            {
                while (true)
                {
                    while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                    if (i >= text.Length) return;
                    if (text[i] == '}') { i++; return; }
                    if (text[i] == '@')
                    {
                        int stop = text.AsSpan(i).IndexOfAny('{', ';');
                        string head = stop < 0 ? text[i..] : text[i..(i + stop)];
                        i = stop < 0 ? text.Length : i + stop + 1;
                        string rule = Regex.Match(head, @"^@[\w-]+").Value;
                        if (stop >= 0 && text[i - 1] == ';') { if (rule != "@charset") Note(rule + " (not applied)"); continue; }
                        if (rule == "@media") { string query = head[6..].Trim(); Block(media is null ? query : media + " and " + query); continue; }
                        Note(rule + " (not applied)");
                        for (int depth = 1; i < text.Length && depth > 0; i++) depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
                        continue;
                    }
                    int open = text.IndexOf('{', i);
                    if (open < 0) return;
                    int close = text.IndexOf('}', open);
                    if (close < 0) close = text.Length;
                    var declarations = HtmlCss.Declarations(text[(open + 1)..close]);
                    foreach (string selector in HtmlCss.Split(text[i..open], ','))
                        if (Selector(selector) is { } s) rules.Add(new(s.Match, s.Weight, declarations, origin, media));
                    i = Math.Min(text.Length, close + 1);
                }
            }
        }

        /// <summary>Compound selectors joined by descendant (space) and child (&gt;) combinators; null (and a note) outside the subset.</summary>
        internal (Func<HtmlElement, bool> Match, (int, int, int) Weight)? Selector(string text)
        {
            var chain = new List<(Func<HtmlElement, bool> Test, bool Child)>();
            (int Id, int Class, int Tag) weight = default;
            bool child = false;
            foreach (string token in Regex.Replace(text, @"\s*>\s*", " > ").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == ">") { child = true; continue; }
                if (Compound(token, text) is not { } c) return null;
                weight = (weight.Id + c.Weight.Item1, weight.Class + c.Weight.Item2, weight.Tag + c.Weight.Item3);
                chain.Add((c.Test, child));
                child = false;
            }
            if (chain.Count == 0) return null;
            return (e =>
            {
                int k = chain.Count - 1;
                if (!chain[k].Test(e)) return false;
                HtmlElement? node = e;
                for (; k > 0; k--)
                {
                    bool direct = chain[k].Child;
                    var test = chain[k - 1].Test;
                    node = node!.Parent;
                    if (!direct) while (node is not null && !test(node)) node = node.Parent;
                    if (node is null || direct && !test(node)) return false;
                }
                return true;
            }, weight);
        }

        private (Func<HtmlElement, bool> Test, (int, int, int) Weight)? Compound(string token, string whole)
        {
            var parts = Regex.Matches(token, @"::?[\w-]+(\([^)]*\))?|^[a-zA-Z][\w-]*|\*|#[\w-]+|\.[\w-]+|\[[^\]]+\]").Select(m => m.Value).ToArray();
            (Func<HtmlElement, bool>, (int, int, int))? No(string why) { Note($"\"{whole}\"{why}; the rule is not applied"); return null; }
            if (string.Concat(parts) != token) return No("");
            int ids = 0, classes = 0, tags = 0;
            var tests = new List<Func<HtmlElement, bool>>();
            foreach (string p in parts)
            {
                string name = p[1..];
                if (p == "*") continue;
                if (p.StartsWith("::", StringComparison.Ordinal)) return No($" (pseudo-element {p})");
                if (p[0] == '#') { ids++; tests.Add(e => e.id == name); }
                else if (p[0] == '.') { classes++; tests.Add(e => e.classList.contains(name)); }
                else if (p[0] == '[')
                {
                    classes++;
                    var m = Regex.Match(p, @"^\[\s*([\w-]+)\s*(?:([~|^$*]?=)\s*(""[^""]*""|'[^']*'|[^\]]*?))?\s*\]$");
                    if (!m.Success) return No("");
                    string key = m.Groups[1].Value, op = m.Groups[2].Value, v = m.Groups[3].Value.Trim('"', '\'');
                    tests.Add(e => e.getAttribute(key) is { } a && op switch
                    {
                        "" => true, "=" => a == v, "~=" => a.Split((char[]?)null).Contains(v), "^=" => a.StartsWith(v, StringComparison.Ordinal),
                        "$=" => a.EndsWith(v, StringComparison.Ordinal), "*=" => a.Contains(v, StringComparison.Ordinal),
                        _ => a == v || a.StartsWith(v + "-", StringComparison.Ordinal)
                    });
                }
                else if (p[0] == ':')
                {
                    classes++;
                    int open = p.IndexOf('(');
                    string pseudo = (open < 0 ? name : p[1..open]).ToLowerInvariant(), argument = open < 0 ? "" : p[(open + 1)..^1].Trim();
                    if (Pseudo(pseudo, argument, whole) is not { } test) return No($" ({p})");
                    tests.Add(test);
                }
                else { tags++; string tag = p.ToLowerInvariant(); tests.Add(e => e.localName == tag); }
            }
            return (e => tests.TrueForAll(t => t(e)), (ids, classes, tags));
        }

        private Func<HtmlElement, bool>? Pseudo(string name, string argument, string whole)
        {
            switch (name)
            {
                case "hover": return e => hover.Contains(e);
                case "active": return e => active.Contains(e);
                case "disabled": return e => e.disabled;
                case "enabled": return e => !e.disabled;
                case "root": return e => e.Parent is null;
                case "empty": return e => e.Nodes.Count == 0;
                case "not": return Compound(argument, whole) is { } c ? e => !c.Test(e) : null;
                case "only-child": return e => e.Parent?.Elements.Count() == 1;
            }
            bool last = name is "last-child" or "nth-last-child";
            (int A, int B)? every = name switch { "first-child" or "last-child" => (0, 1), "nth-child" or "nth-last-child" => Every(argument), _ => null };
            if (every is not var (a, b)) return null;
            return e =>
            {
                if (e.Parent is not { } parent) return false;
                var all = parent.Elements.ToList();
                int i = last ? all.Count - all.IndexOf(e) : all.IndexOf(e) + 1;
                return a == 0 ? i == b : (i - b) / (double)a >= 0 && (i - b) % a == 0;
            };
            static (int, int)? Every(string s)
            {
                s = Regex.Replace(s, @"\s+", "").ToLowerInvariant();
                if (s == "odd") return (2, 1);
                if (s == "even") return (2, 0);
                var m = Regex.Match(s, @"^(?:([+-]?\d*)n)?([+-]?\d+)?$");
                if (!m.Success || s.Length == 0) return null;
                string a = m.Groups[1].Value;
                int step = !s.Contains('n') ? 0 : a is "" or "+" ? 1 : a == "-" ? -1 : int.Parse(a, CultureInfo.InvariantCulture);
                return (step, m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0);
            }
        }

        private bool Media(string query) => query.Split(',').Any(q => Regex.Split(q, @"\band\b", RegexOptions.IgnoreCase).All(part =>
        {
            string s = part.Trim().ToLowerInvariant();
            if (s is "" or "screen" or "all" or "only screen") return true;
            if (s == "print") return false;
            var m = Regex.Match(s, @"^\(\s*(min|max)-(width|height)\s*:\s*([\d.]+)(px|em|rem)?\s*\)$");
            if (m.Success)
            {
                double v = HtmlCss.Number(m.Groups[3].Value) ?? 0, x = m.Groups[2].Value == "width" ? viewWidth : viewHeight;
                if (m.Groups[4].Value is "em" or "rem") v *= 16;
                return m.Groups[1].Value == "min" ? x >= v : x <= v;
            }
            m = Regex.Match(s, @"^\(\s*orientation\s*:\s*(landscape|portrait)\s*\)$");
            if (m.Success) return viewWidth >= viewHeight == (m.Groups[1].Value == "landscape");
            m = Regex.Match(s, @"^\(\s*prefers-color-scheme\s*:\s*(light|dark)\s*\)$");
            if (m.Success) return m.Groups[1].Value == "light";
            Note($"@media {s} (treated as not matching)");
            return false;
        }));

        // ---------- computed style ----------
        private sealed class Computed(HtmlElement? element, Dictionary<string, string> values, Dictionary<string, string> variables)
        {
            internal readonly HtmlElement? Element = element;
            internal readonly Dictionary<string, string> Values = values, Variables = variables;
            internal double FontSize = 16;
            internal int FontWeight = 400;
            internal double[] Color = [0, 0, 0, 1];
            internal bool Native; // a button the page has not styled: a browser draws its own box
            internal string? this[string name] => Values.TryGetValue(name, out var v) ? v : null;
            internal string Display => this["display"] ?? "inline";

            // The box around loose text in a flex container: the container's inherited values only.
            internal Computed Anonymous()
            {
                var own = Values.Where(p => HtmlCss.Inherited.Contains(p.Key)).ToDictionary(StringComparer.Ordinal);
                own["display"] = "block";
                return new(Element, own, Variables) { FontSize = FontSize, FontWeight = FontWeight, Color = Color };
            }
        }

        private Computed Compute(HtmlElement e, Computed parent, List<HtmlRule> applied)
        {
            var found = new List<(HtmlDeclaration D, int Origin, (int, int, int) Weight)>();
            foreach (var r in applied) if (r.Match(e)) foreach (var d in r.Declarations) found.Add((d, r.Origin, r.Weight));
            if (e.getAttribute("style") is { } attribute) foreach (var d in HtmlCss.Declarations(attribute)) found.Add((d, 2, default));
            foreach (var (name, value) in e.style.Values) if (value.Length != 0) found.Add((new(name, value, false), 2, default));
            // A stable order: later declarations of the same weight win.
            var order = found.OrderBy(x => x.D.Important).ThenBy(x => x.D.Important ? -x.Origin : x.Origin).ThenBy(x => x.Weight).Select(x => x.D).ToList();
            var variables = parent.Variables;
            if (order.Exists(d => d.Name.StartsWith("--", StringComparison.Ordinal)))
            {
                variables = new(variables, StringComparer.Ordinal);
                foreach (var d in order) if (d.Name.StartsWith("--", StringComparison.Ordinal)) variables[d.Name] = d.Value;
            }
            var declared = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var d in order)
            {
                if (d.Name.StartsWith("--", StringComparison.Ordinal)) continue;
                string? value = d.Value.Contains("var(", StringComparison.Ordinal) ? Substitute(d.Value, variables) : d.Value;
                if (value is null) { Note($"{d.Name}: {d.Value} (an undefined var())"); continue; }
                if (HtmlCss.Shorthands.Contains(d.Name)) Expand(d.Name, value, declared); else declared[d.Name] = value;
            }
            var own = parent.Values.Where(p => HtmlCss.Inherited.Contains(p.Key)).ToDictionary(StringComparer.Ordinal);
            var s = new Computed(e, own, variables) { FontSize = parent.FontSize, FontWeight = parent.FontWeight, Color = parent.Color };
            s.Native = e.localName == "button" && !found.Exists(x => x.Origin > 0 && (x.D.Name.StartsWith("border", StringComparison.Ordinal) || x.D.Name.StartsWith("background", StringComparison.Ordinal)));
            foreach (var (name, raw) in declared)
            {
                string value = raw.Trim();
                bool inherited = HtmlCss.Inherited.Contains(name);
                if (value is "initial" or "unset" or "revert")
                {
                    if (value == "initial" || !inherited) own.Remove(name);
                    if (value == "initial" && name == "color") s.Color = [0, 0, 0, 1];
                    continue;
                }
                if (!HtmlCss.Supported.Contains(name))
                {
                    if (!HtmlCss.Quiet.Contains(name) && !name.StartsWith("-webkit-scrollbar", StringComparison.Ordinal))
                        Note(name + (name is "transition" or "animation" ? " (values change at once)" : " (not applied)"));
                    continue;
                }
                if (value == "inherit") { if (parent[name] is { } p) own[name] = p; else own.Remove(name); }
                else own[name] = value;
            }
            if (declared.TryGetValue("font-size", out var size) && size != "inherit") s.FontSize = FontSize(size, parent.FontSize);
            if (declared.TryGetValue("color", out var color) && color != "inherit" && color is not ("initial" or "unset" or "revert"))
                s.Color = Color(color, parent.Color) ?? parent.Color;
            if (declared.TryGetValue("font-weight", out var weight)) s.FontWeight = weight switch
            {
                "normal" or "initial" => 400, "bold" => 700, "bolder" => Math.Min(900, parent.FontWeight + 300), "lighter" => Math.Max(100, parent.FontWeight - 300),
                _ => HtmlCss.Number(weight) is >= 100 and <= 900 and var n ? (int)n : parent.FontWeight
            };
            if (s["letter-spacing"] is { } spacing && spacing != "normal" && !Regex.IsMatch(spacing, @"^0*\.?0*[a-z]*$")) Note("letter-spacing (text is drawn without the extra spacing)");
            if (s["font-style"] is { } slant && slant != "normal") Note($"font-style: {slant} (drawn upright)");
            return s;
        }

        private static string? Substitute(string value, Dictionary<string, string> variables)
        {
            for (int guard = 0; value.Contains("var(", StringComparison.Ordinal) && guard < 16; guard++)
            {
                var m = Regex.Match(value, @"var\(\s*(--[\w-]+)\s*(?:,\s*([^()]*(?:\([^()]*\))?[^()]*))?\)");
                if (!m.Success) return null;
                if (!variables.TryGetValue(m.Groups[1].Value, out var v)) v = m.Groups[2].Success ? m.Groups[2].Value : null;
                if (v is null) return null;
                value = value[..m.Index] + v.Trim() + value[(m.Index + m.Length)..];
            }
            return value;
        }

        private void Expand(string name, string value, Dictionary<string, string> set)
        {
            var parts = HtmlCss.Split(value, ' ');
            if (parts.Count == 0) return;
            void Four(string prefix, string suffix = "")
            {
                string a = parts[0], b = parts.Count > 1 ? parts[1] : a, c = parts.Count > 2 ? parts[2] : a, d = parts.Count > 3 ? parts[3] : b;
                (set[prefix + "top" + suffix], set[prefix + "right" + suffix], set[prefix + "bottom" + suffix], set[prefix + "left" + suffix]) = (a, b, c, d);
            }
            switch (name)
            {
                case "margin" or "padding": Four(name + "-"); return;
                case "border-radius": // across / down, from the top left
                {
                    var axes = HtmlCss.Split(value, '/').Select(v => HtmlCss.Split(v.Trim(), ' ')).ToList();
                    for (int k = 0; k < 4; k++)
                    {
                        string At(List<string> v) => v[k < v.Count ? k : k == 3 && v.Count > 1 ? 1 : 0];
                        string across = At(axes[0]), down = At(axes[^1]);
                        set[HtmlCss.Corners[k]] = across == down ? across : across + " " + down;
                    }
                    return;
                }
                case "inset": Four(""); return;
                case "list-style":
                    if (parts.Contains("inside")) Note("list-style-position: inside (drawn outside)");
                    set["list-style-type"] = parts.Find(p => p is not ("inside" or "outside") && !p.StartsWith("url(", StringComparison.Ordinal)) ?? "disc";
                    return;
                case "border-width" or "border-color" or "border-style": Four("border-", name[6..]); return;
                case "border" or "border-top" or "border-right" or "border-bottom" or "border-left":
                {
                    string w = "medium", s = "none", c = "currentcolor";
                    foreach (string p in parts)
                        if (Regex.IsMatch(p, "^(none|hidden|solid|dashed|dotted|double|groove|ridge|inset|outset)$", RegexOptions.IgnoreCase)) s = p.ToLowerInvariant();
                        else if (Regex.IsMatch(p, @"^([\d.]+(px|em|rem)?|thin|medium|thick)$", RegexOptions.IgnoreCase)) w = p;
                        else c = p;
                    foreach (string side in name == "border" ? HtmlCss.Sides : [name[7..]])
                        (set[$"border-{side}-width"], set[$"border-{side}-style"], set[$"border-{side}-color"]) = (w, s, c);
                    return;
                }
                case "background":
                {
                    if (value == "none") { (set["background-color"], set["background-image"]) = ("transparent", "none"); return; }
                    var g = Regex.Match(value, @"(linear-gradient\(.*\)|url\(.*?\)|(?:radial|conic|repeating-[\w-]+)-gradient\(.*\))", RegexOptions.IgnoreCase);
                    set["background-image"] = g.Success ? g.Value : "none";
                    set["background-color"] = HtmlCss.Split(g.Success ? value.Remove(g.Index, g.Length) : value, ' ').LastOrDefault(p =>
                        !Regex.IsMatch(p, @"^(no-repeat|repeat|repeat-x|repeat-y|center|top|left|right|bottom|fixed|scroll|cover|contain|/|border-box|padding-box|content-box)$", RegexOptions.IgnoreCase)) ?? "transparent";
                    return;
                }
                case "font":
                {
                    var m = Regex.Match(value.Trim(), @"^(.*?)([\d.]+(?:px|em|rem|%|pt)|xx-small|x-small|small|medium|large|x-large|xx-large|smaller|larger)(?:\s*/\s*([^\s]+))?\s+(.+)$", RegexOptions.IgnoreCase);
                    if (!m.Success) { Note("font: " + value); return; }
                    (set["font-style"], set["font-weight"]) = ("normal", "normal");
                    foreach (string p in HtmlCss.Split(m.Groups[1].Value, ' '))
                    {
                        if (Regex.IsMatch(p, @"^(bold|bolder|lighter|normal|\d00)$", RegexOptions.IgnoreCase)) set["font-weight"] = p;
                        if (Regex.IsMatch(p, "^(italic|oblique)$", RegexOptions.IgnoreCase)) set["font-style"] = p;
                    }
                    (set["font-size"], set["line-height"]) = (m.Groups[2].Value, m.Groups[3].Success ? m.Groups[3].Value : "normal");
                    return;
                }
                case "flex":
                {
                    var numbers = parts.Where(p => Regex.IsMatch(p, @"^[\d.]+$")).ToList();
                    string? basis = parts.Find(p => !Regex.IsMatch(p, @"^[\d.]+$"));
                    (set["flex-grow"], set["flex-shrink"], set["flex-basis"]) = value switch
                    {
                        "none" => ("0", "0", "auto"),
                        "auto" => ("1", "1", "auto"),
                        _ => (numbers.Count > 0 ? numbers[0] : "1", numbers.Count > 1 ? numbers[1] : "1", basis ?? "0%")
                    };
                    return;
                }
                case "flex-flow": foreach (string p in parts) set[p.Contains("wrap", StringComparison.Ordinal) ? "flex-wrap" : "flex-direction"] = p; return;
                case "gap" or "grid-gap": (set["row-gap"], set["column-gap"]) = (parts[0], parts.Count > 1 ? parts[1] : parts[0]); return;
                case "word-wrap": set["overflow-wrap"] = value.Trim(); return;
                case "overflow": (set["overflow-x"], set["overflow-y"]) = (parts[0], parts.Count > 1 ? parts[1] : parts[0]); return;
                case "place-content": (set["align-content"], set["justify-content"]) = (parts[0], parts.Count > 1 ? parts[1] : parts[0]); return;
                default: set["align-items"] = parts[0]; return; // place-items: justify-items is for a grid only
            }
        }

        private double FontSize(string v, double parent) => v switch
        {
            "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24, "xx-large" => 32,
            "smaller" => parent / 1.2, "larger" => parent * 1.2, _ => Length(v, parent, parent) ?? parent
        };

        // A length in CSS pixels, null for auto / unknown. basis: what % refers to.
        private double? Length(string? v, double? basis, double fontSize)
        {
            if (v is null or "auto" or "none" or "") return null;
            v = v.Trim();
            var m = Regex.Match(v, @"^(-?[\d.]+)(px|%|em|rem|vw|vh|vmin|vmax|pt|ch|ex)?$");
            if (m.Success && HtmlCss.Number(m.Groups[1].Value) is { } n) return Unit(n, m.Groups[2].Value, basis, fontSize);
            if (v is "thin") return 1;
            if (v is "medium") return 3;
            if (v is "thick") return 5;
            if (v.StartsWith("calc(", StringComparison.Ordinal) && Calc(v[4..], basis, fontSize) is var (known, result) && known) return result;
            Note("the length " + v + " (not applied)");
            return null;
        }
        private double? Unit(double n, string unit, double? basis, double fontSize) => unit switch
        {
            "%" => n * basis / 100, "em" => n * fontSize, "rem" => n * 16, "pt" => n * 4 / 3, "ch" or "ex" => n * fontSize / 2,
            "vw" => n * viewWidth / 100, "vh" => n * viewHeight / 100,
            "vmin" => n * Math.Min(viewWidth, viewHeight) / 100, "vmax" => n * Math.Max(viewWidth, viewHeight) / 100, _ => n
        };
        // + - * / and parentheses over lengths. Known is false for other text; the value is null for a % of an unknown size.
        private (bool Known, double? Value) Calc(string text, double? basis, double fontSize)
        {
            int i = 0; bool known = true;
            double? value = Sum();
            Space();
            return (known && i == text.Length, value is { } v && double.IsFinite(v) ? v : null);
            void Space() { while (i < text.Length && char.IsWhiteSpace(text[i])) i++; }
            bool Take(char c) { Space(); if (i < text.Length && text[i] == c) { i++; return true; } return false; }
            double? Sum() { var a = Product(); while (true) if (Take('+')) a += Product(); else if (Take('-')) a -= Product(); else return a; }
            double? Product() { var a = Atom(); while (true) if (Take('*')) a *= Atom(); else if (Take('/')) a /= Atom(); else return a; }
            double? Atom()
            {
                if (Take('-')) return -Atom();
                if (Take('(')) { var a = Sum(); known &= Take(')'); return a; }
                Space();
                var m = Regex.Match(text[i..], @"^([\d.]+)(px|%|em|rem|vw|vh|vmin|vmax|pt)?");
                if (!m.Success || HtmlCss.Number(m.Groups[1].Value) is not { } n) { known = false; i = text.Length; return null; }
                i += m.Length;
                return Unit(n, m.Groups[2].Value, basis, fontSize);
            }
        }

        private double[]? Color(string v, double[] current)
        {
            v = v.Trim().ToLowerInvariant();
            if (v == "currentcolor") return current;
            if (HtmlCss.Named.TryGetValue(v, out var named)) return named;
            var m = Regex.Match(v, "^#([0-9a-f]{3,8})$");
            if (m.Success)
            {
                string h = m.Groups[1].Value;
                if (h.Length is 3 or 4) h = string.Concat(h.Select(c => new string(c, 2)));
                if (h.Length is not (6 or 8)) return null;
                double Byte(int at) => Convert.ToInt32(h.Substring(at, 2), 16);
                return [Byte(0), Byte(2), Byte(4), h.Length == 8 ? Byte(6) / 255 : 1];
            }
            m = Regex.Match(v, @"^(rgba?|hsla?)\((.*)\)$");
            if (m.Success)
            {
                var p = Regex.Split(m.Groups[2].Value, @"[\s,/]+").Where(x => x.Length != 0).ToArray();
                double N(string x) => HtmlCss.Number(x.TrimEnd('%').Replace("deg", "", StringComparison.Ordinal)) ?? 0;
                if (p.Length >= 3)
                {
                    double a = p.Length < 4 ? 1 : p[3].EndsWith('%') ? N(p[3]) / 100 : N(p[3]);
                    if (m.Groups[1].Value.StartsWith("rgb", StringComparison.Ordinal))
                        return [.. p.Take(3).Select(x => x.EndsWith('%') ? N(x) * 2.55 : N(x)), a];
                    double hue = N(p[0]) / 360, s = N(p[1]) / 100, l = N(p[2]) / 100;
                    double F(int n) { double k = (n + hue * 12) % 12; return 255 * (l - s * Math.Min(l, 1 - l) * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))); }
                    return [F(0), F(8), F(4), a];
                }
            }
            Note("the color " + v + " (not applied)");
            return null;
        }

        private (bool Horizontal, double[][] Stops)? Gradient(string v, double[] current)
        {
            var m = Regex.Match(v.Trim(), @"^linear-gradient\((.*)\)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) { Note($"background-image: {v[..Math.Min(40, v.Length)]} (not drawn)"); return null; }
            var parts = HtmlCss.Split(m.Groups[1].Value, ',');
            string direction = "to bottom";
            if (parts.Count > 0 && Regex.IsMatch(parts[0], @"^(to\s|[-\d.]+deg)")) { direction = parts[0]; parts.RemoveAt(0); }
            if (direction is not ("to bottom" or "180deg" or "to top" or "0deg" or "to right" or "90deg" or "to left" or "270deg"))
                Note($"linear-gradient direction {direction} (drawn top to bottom)");
            var colors = new List<double[]>();
            var at = new List<double?>();
            foreach (string part in parts)
            {
                var p = HtmlCss.Split(part, ' ');
                if (Color(p[0], current) is not { } c) return null;
                colors.Add(c);
                at.Add(p.Count > 1 && p[1].EndsWith('%') ? HtmlCss.Number(p[1][..^1]) / 100 : null);
            }
            if (colors.Count < 2) return null;
            at[0] ??= 0;
            at[^1] ??= 1;
            for (int i = 1; i < at.Count - 1; i++)
            {
                if (at[i] is not null) continue;
                int j = i;
                while (at[j] is null) j++;
                double a = at[i - 1]!.Value, b = at[j]!.Value;
                for (int k = i; k < j; k++) at[k] = a + (b - a) * (k - i + 1) / (j - i + 1);
            }
            bool reverse = direction is "to top" or "0deg" or "to left" or "270deg";
            var stops = colors.Select((c, i) => (double[])[reverse ? 1 - at[i]!.Value : at[i]!.Value, .. c]);
            return (direction is "to right" or "90deg" or "to left" or "270deg", [.. reverse ? stops.Reverse() : stops]);
        }

        // ---------- text ----------
        private readonly Dictionary<(string, double, int), (double W, double H)> measured = [];
        private double textScale = 1;
        private double viewWidth, viewHeight;
        private (double W, double H) TextSize(string text, double px, int weight)
        {
            if (measured.TryGetValue((text, px, weight), out var r)) return r;
            if (measured.Count > 20000) measured.Clear();
            var (w, h) = rasterizer!.Measure(text, Math.Min(256, Math.Max(1, px * textScale)), weight);
            return measured[(text, px, weight)] = (w / textScale, h / textScale);
        }
        private double SpaceWidth(Computed s) => Math.Max(0, TextSize("x x", s.FontSize, s.FontWeight).W - TextSize("xx", s.FontSize, s.FontWeight).W);
        private double TextHeight(Computed s) => TextSize("Xg", s.FontSize, s.FontWeight).H;
        private double LineHeight(Computed s)
        {
            string v = s["line-height"] ?? "normal";
            if (v == "normal") return TextHeight(s);
            return HtmlCss.Number(v) is { } factor ? factor * s.FontSize : Length(v, s.FontSize, s.FontSize) ?? TextHeight(s);
        }
        // How a style's text stands on its baseline, in whole device pixels as in Chrome: its ascent and height, and its line's height over and under the baseline.
        private readonly record struct Standing(double Ascent, double Height, double Up, double Down);
        private Standing Stand(Computed s)
        {
            double h = TextHeight(s), high = LineHeight(s), a = Math.Floor(s.FontSize * 1.079 * textScale + .5) / textScale, up = a + Math.Floor((high - h) / 2 * textScale + 1e-6) / textScale;
            return new(a, h, up, high - up);
        }
        private static string Transform(string t, Computed s) => s["text-transform"] switch { "uppercase" => t.ToUpperInvariant(), "lowercase" => t.ToLowerInvariant(), _ => t };

        // ---------- boxes ----------
        private sealed class Line { internal readonly List<Atom> Atoms = []; internal double Width; internal Atom? Break; }
        private sealed class Atom
        {
            internal required Computed Style;
            internal required Box[] Owners;
            internal bool IsBreak, Space, Keep, Wrap, Opens, Closes;
            internal bool Split, Breaks; // the text was cut before this word; a line can break before this
            internal string? Word;
            internal Box? Content;
            internal double Width, Before, After; // the margin of the box that opens or closes here
            internal int Spaces;
        }
        private sealed record Run(Box Owner, Computed Style, Line Line, bool Space) { internal double X, Y, Width, Height; internal string Text = ""; }
        private sealed class Fragment { internal double X0 = double.PositiveInfinity, X1 = double.NegativeInfinity, Y0, Y1; }
        private sealed class Box(HtmlElement? element, Computed style)
        {
            internal readonly HtmlElement? Element = element;
            internal readonly Computed Style = style;
            internal string Display = "block", Position = "static";
            internal string? Text;
            internal bool Break, Anonymous;
            /// <summary>While its content is laid out: what its own height in % refers to.</summary>
            internal (double? Height, bool Set) Outer;
            internal readonly List<Box> Children = [];
            internal List<Box> AnonymousItems = [];
            internal double[] Margin = [0, 0, 0, 0], Padding = [0, 0, 0, 0], Border = [0, 0, 0, 0];
            internal bool[] Auto = [false, false, false, false];
            internal double X = double.NaN, Y, W, H, MarginWidth, MarginHeight;
            internal (double X, double Y)? Static;
            internal bool Laid; // its content was laid out: Inside is its height, First and Last where its first and last line stand in it
            internal double Inside, At;
            internal Func<double?>? First, Last;
            internal Box? Within; // what an absolute box is placed in
            internal OrderedDictionary<Line, Fragment>? Fragments;
            internal List<Run> Runs = [];
            internal double Base, Grow, Shrink, Minimum, Maximum, MainMargin, Start, Size, Off;
            internal bool InFlow => Text is not null || Break || Position is not ("absolute" or "fixed");
            internal bool Inline => Text is not null || Break || Display is "inline" or "inline-block" or "inline-flex";
            internal double Horizontal => Padding[1] + Padding[3] + Border[1] + Border[3];
            internal double Vertical => Padding[0] + Padding[2] + Border[0] + Border[2];
            internal double ContentX => X + Border[3] + Padding[3];
            internal double ContentY => Y + Border[0] + Padding[0];
        }

        private Box? Build(HtmlElement e, Computed inherited, Box? parent, List<HtmlRule> applied)
        {
            var s = Compute(e, inherited, applied);
            string display = s.Display;
            if (display == "none") return null;
            string position = s["position"] ?? "static";
            if (display is "grid" or "inline-grid" or "table" or "table-row" or "table-cell")
            {
                Note($"display: {display} (laid out as a block)");
                display = display.StartsWith("inline", StringComparison.Ordinal) ? "inline-block" : "block";
            }
            if (display == "list-item") display = "block";
            if (position is "absolute" or "fixed" || parent?.Display is "flex" or "inline-flex") display = display is "inline-flex" or "flex" ? "flex" : "block";
            if (position == "sticky") { Note("position: sticky (laid out as relative)"); position = "relative"; }
            var box = new Box(e, s) { Display = display, Position = position };
            foreach (var n in e.Nodes)
            {
                if (n is HtmlText t) { if (t.Data.Length != 0) box.Children.Add(new(null, s) { Text = t.Data }); continue; }
                var child = (HtmlElement)n;
                if (child.localName == "br") { box.Children.Add(new(null, s) { Break = true }); continue; }
                if (Build(child, s, box, applied) is not { } c) continue;
                if (c.Display == "contents") box.Children.AddRange(c.Children); else box.Children.Add(c);
            }
            return box;
        }

        private void Edges(Box b, double width)
        {
            var s = b.Style;
            for (int k = 0; k < 4; k++)
            {
                string side = HtmlCss.Sides[k];
                b.Margin[k] = Length(s["margin-" + side], width, s.FontSize) ?? 0;
                b.Auto[k] = s["margin-" + side] == "auto";
                b.Padding[k] = Length(s["padding-" + side], width, s.FontSize) ?? 0;
                b.Border[k] = s[$"border-{side}-style"] is null or "none" or "hidden" ? 0 : Length(s[$"border-{side}-width"] ?? "medium", null, s.FontSize) ?? 0;
            }
        }
        // What a height in % refers to: the content height of the box around, when it does not depend on what is in it (else null).
        private double? within;
        private double InHeight(Box b, double? height, double x, double y, double w, bool measureOnly)
        {
            var was = within; var outer = b.Outer;
            b.Outer = (was, true);
            if (!b.Anonymous) within = height is { } h ? Math.Max(0, h - b.Vertical) : null;
            double content = LayoutContent(b, x, y, w, measureOnly);
            b.Inside = content;
            within = was; b.Outer = outer;
            return content;
        }
        // A width / height declaration as a border-box size, or null.
        private double? Declared(Box b, string name, double? basis)
        {
            if (basis is null && name.EndsWith("height", StringComparison.Ordinal)) basis = b.Outer.Set ? b.Outer.Height : within;
            if (Length(b.Style[name], basis, b.Style.FontSize) is not { } v) return null;
            return b.Style["box-sizing"] == "border-box" ? v : v + (name.Contains("width", StringComparison.Ordinal) ? b.Horizontal : b.Vertical);
        }
        private double Clamp(Box b, string name, double v, double? basis)
        {
            if (Declared(b, "max-" + name, basis) is { } max) v = Math.Min(v, max);
            if (Declared(b, "min-" + name, basis) is { } min) v = Math.Max(v, min);
            return v;
        }

        private List<Box> absolutes = [];
        private List<Run> runs = [];
        private List<(Box Box, Line Line)> fragments = [];
        private Dictionary<HtmlElement, Box> placed = [];
        private bool measuring;

        private static readonly Regex Words = new("[ ]+|[^ ]+", RegexOptions.CultureInvariant);
        private void Atoms(IEnumerable<Box> items, List<Atom> result, Box[] owners)
        {
            foreach (var item in items)
            {
                var s = item.Style;
                if (item.Break) { result.Add(new() { IsBreak = true, Style = s, Owners = owners }); continue; }
                if (item.Text is not null)
                {
                    string ws = s["white-space"] ?? "normal";
                    bool spaces = ws is "pre" or "pre-wrap" or "break-spaces", wrap = ws is not ("nowrap" or "pre");
                    string text = Transform(item.Text, s);
                    var lines = spaces || ws == "pre-line" ? text.Split('\n') : [text.Replace('\n', ' ')];
                    for (int k = 0; k < lines.Length; k++)
                    {
                        if (k > 0) result.Add(new() { IsBreak = true, Style = s, Owners = owners });
                        string line = spaces ? lines[k] : Regex.Replace(lines[k], @"[ \t\r\f]+", " ");
                        bool split = false;
                        foreach (string part in wrap ? ThreeLineBreak.Pieces(line, s["word-break"]) : Words.Matches(line).Select(m => m.Value))
                        {
                            bool space = part[0] == ' ';
                            result.Add(space ? new() { Space = true, Spaces = part.Length, Keep = spaces, Wrap = wrap, Style = s, Owners = owners }
                                : new() { Word = part, Wrap = wrap, Split = split, Style = s, Owners = owners });
                            split = !space;
                        }
                    }
                    continue;
                }
                if (item.Display == "inline")
                {
                    Edges(item, 0);
                    Box[] inner = [.. owners, item];
                    result.Add(new() { Style = s, Owners = inner, Width = item.Margin[3] + item.Border[3] + item.Padding[3], Before = item.Margin[3], Opens = true });
                    Atoms(item.Children.Where(c => c.InFlow), result, inner);
                    result.Add(new() { Style = s, Owners = inner, Width = item.Margin[1] + item.Border[1] + item.Padding[1], After = item.Margin[1], Closes = true });
                    if (!measuring) absolutes.AddRange(item.Children.Where(c => !c.InFlow));
                    continue;
                }
                result.Add(new() { Content = item, Style = s, Owners = owners });
            }
        }

        // Marks where a line can break before a word or a box: as in one text over all the inline elements. top: the style around them.
        private static void MarkBreaks(List<Atom> atoms, Computed top)
        {
            static bool Wraps(Computed s) => s["white-space"] is not ("nowrap" or "pre");
            bool any = false, spaceBefore = false, wrapBefore = false, here = false;
            int end = 0, earlier = 0;
            foreach (var a in atoms)
            {
                if (a.IsBreak) { any = here = false; continue; }
                if (a.Opens && a.Owners[^1].Element?.localName == "wbr") here = Wraps(a.Owners.Length > 1 ? a.Owners[^2].Style : top);
                if (a.Space) { wrapBefore = a.Wrap || any && spaceBefore && wrapBefore; any = spaceBefore = true; here = false; continue; }
                if (a.Word is null && a.Content is null) continue;
                bool wrap = a.Word is not null ? a.Wrap : Wraps(a.Owners.Length > 0 ? a.Owners[^1].Style : top);
                a.Breaks = here || any && (spaceBefore ? wrapBefore : wrap && wrapBefore && (a.Split
                    || ThreeLineBreak.Breaks(end, a.Word is null ? ThreeLineBreak.Object : ThreeLineBreak.First(a.Word), a.Word is null ? null : a.Style["word-break"], end, earlier)));
                (any, spaceBefore, wrapBefore, here) = (true, false, wrap, false);
                end = a.Word is null ? ThreeLineBreak.Object : ThreeLineBreak.Last(a.Word);
                earlier = a.Word is { Length: > 1 } w ? w[^2] : -1;
            }
        }
        // overflow-wrap: a word wider than the line breaks at any character.
        private static bool Anywhere(Computed s) => s["overflow-wrap"] is "anywhere" or "break-word" || s["word-break"] == "break-word";
        private static List<string> Characters(string t)
        {
            var parts = new List<string>();
            foreach (var r in t.EnumerateRunes())
                if (parts.Count > 0 && (r.Value is 0x200d or >= 0x1f3fb and <= 0x1f3ff || parts[^1][^1] == '\u200d'
                    || System.Text.Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)) parts[^1] += r.ToString();
                else parts.Add(r.ToString());
            return parts;
        }
        private double WordWidth(string t, Computed s) => TextSize(t, s.FontSize, s.FontWeight).W;

        // The widest line without wrapping.
        private double WidestLine(List<Box> items)
        {
            bool before = measuring;
            measuring = true;
            try { return Lines(items, double.PositiveInfinity, false, items[0].Style).Max(l => l.Width); }
            finally { measuring = before; }
        }

        private List<Line> Lines(List<Box> items, double w, bool wrap, Computed top)
        {
            var atoms = new List<Atom>();
            Atoms(items, atoms, []);
            MarkBreaks(atoms, top);
            var line = new Line();
            var lines = new List<Line> { line };
            void Next() => lines.Add(line = new());
            static void Trim(Line l) { while (l.Atoms.Count > 0 && l.Atoms[^1] is { Space: true, Keep: false } last) { l.Width -= last.Width; l.Atoms.RemoveAt(l.Atoms.Count - 1); } }
            foreach (var a in atoms)
            {
                if (a.IsBreak) { line.Break = a; Next(); continue; }
                if (a is { Space: true, Keep: false } && (line.Atoms.Count == 0 || line.Atoms[^1].Space)) continue;
                if (a.Word is not null) a.Width = TextSize(a.Word, a.Style.FontSize, a.Style.FontWeight).W;
                else if (a.Space) a.Width = SpaceWidth(a.Style) * (a.Keep ? a.Spaces : 1);
                else if (a.Content is not null) { SizeInline(a.Content, w); a.Width = a.Content.MarginWidth; }
                if (wrap && line.Atoms.Count > 0 && (a.Word is not null || a.Content is not null || a.Closes && a.Width > 0) && line.Width + a.Width > w + 0.01)
                {
                    // The new line starts at the last place a line can break: here, or before what this belongs to, with the inline boxes that start there.
                    var l = line.Atoms;
                    int k = l.Count;
                    if (!a.Breaks) { k--; while (k > 0 && !l[k].Breaks) k--; }
                    while (k > 0 && l[k - 1].Opens) k--;
                    if (k > 0)
                    {
                        var moved = l.GetRange(k, l.Count - k);
                        double wide = moved.Sum(m => m.Width);
                        l.RemoveRange(k, moved.Count);
                        line.Width -= wide;
                        Trim(line);
                        Next();
                        line.Atoms.AddRange(moved);
                        line.Width = wide;
                    }
                }
                if (wrap && a.Word is not null && a.Wrap && line.Width + a.Width > w + 0.01 && Anywhere(a.Style))
                {
                    var all = Characters(a.Word);
                    for (int from = 0; from < all.Count;)
                    {
                        int n = 0;
                        while (from + n < all.Count && line.Width + WordWidth(string.Concat(all.GetRange(from, n + 1)), a.Style) <= w + 0.01) n++;
                        if (n > 0 || line.Atoms.TrueForAll(o => o.Opens))
                        {
                            n = Math.Max(n, 1);
                            string word = string.Concat(all.GetRange(from, n));
                            from += n;
                            var part = new Atom { Word = word, Wrap = true, Style = a.Style, Owners = a.Owners, Width = WordWidth(word, a.Style), Breaks = a.Breaks };
                            line.Atoms.Add(part);
                            line.Width += part.Width;
                        }
                        if (from < all.Count) Next();
                    }
                    continue;
                }
                if (a.Closes && a.Width == 0 && line.Atoms.Count == 0 && lines.Count > 1 && lines[^2].Break is not null) { lines[^2].Atoms.Add(a); continue; } // it ends with the line break before it
                line.Atoms.Add(a);
                line.Width += a.Width;
            }
            foreach (var l in lines) Trim(l);
            return lines;
        }

        // Lays out inline content at (x, y) in width w; returns the height.
        private double LayoutInline(List<Box> items, double x, double y, double w, Box container)
        {
            double cy = y;
            double? firstBase = null, lastBase = null;
            foreach (var l in Lines(items, w, true, container.Style))
            {
                if (l.Atoms.Count == 0 && l.Break is null) continue;
                var stand = new LineStand(this, l, container);
                double lh = stand.High;
                if (!stand.Empty) { firstBase ??= cy + stand.Up; lastBase = cy + stand.Up; }
                double cx = x + container.Style["text-align"] switch { "center" => (w - l.Width) / 2, "right" or "end" => w - l.Width, _ => 0 };
                foreach (var a in l.Atoms)
                {
                    if (a.Content is { } content) PlaceInline(content, cx + content.Margin[3], cy + stand.Top(content) + content.Margin[0]);
                    else if (a.Word is not null || a.Space)
                    {
                        double th = TextHeight(a.Style);
                        runs.Add(new(a.Owners.Length > 0 ? a.Owners[^1] : container, a.Style, l, a.Word is null)
                            { X = cx, Y = cy + stand.Top(a.Owners.Length > 0 ? a.Owners[^1] : container), Width = a.Width, Height = th, Text = a.Word ?? " " });
                    }
                    // An inline box is as high as its own text with its padding and border, and its margin is outside it.
                    foreach (var o in a.Owners)
                    {
                        o.Fragments ??= [];
                        if (!o.Fragments.TryGetValue(l, out var f))
                        {
                            double th = TextHeight(o.Style), top = cy + stand.Top(o);
                            o.Fragments.Add(l, f = new() { Y0 = top - o.Padding[0] - o.Border[0], Y1 = stand.Empty ? top : top + th + o.Padding[2] + o.Border[2] }); fragments.Add((o, l));
                        }
                        bool own = o == a.Owners[^1];
                        f.X0 = Math.Min(f.X0, cx + (own ? a.Before : 0));
                        f.X1 = Math.Max(f.X1, cx + a.Width - (own ? a.After : 0));
                    }
                    cx += a.Width;
                }
                cy += lh;
            }
            lineBases = (firstBase, lastBase);
            return cy - y;
        }
        private (double? First, double? Last) lineBases; // where the first and the last line of the inline content just laid out stand

        // How the texts and boxes of a line stand. High: its height, Up: its baseline from its top, Top(o): the top of the text of an inline element
        // (or of the block around), or of a box's margin box, from the line's top.
        private sealed class LineStand
        {
            private sealed class Group { internal double Up = double.NegativeInfinity, Down = double.NegativeInfinity; internal string? Side; internal double Height => Up + Down; }
            private sealed record Node(Standing Text, Computed Style, Group Group, double Shift);
            private readonly HtmlPage page;
            private readonly Dictionary<Box, Node> nodes = [];
            private readonly List<Group> groups = [new()]; // after the first: what is aligned with the line's top or bottom, on a baseline of its own
            private readonly Node root;
            internal readonly double High;
            internal readonly bool Empty;
            internal double Up => groups[0].Up;

            internal LineStand(HtmlPage page, Line l, Box container)
            {
                this.page = page;
                root = Put(container, page.Stand(container.Style), null);
                foreach (var a in l.Atoms)
                {
                    var parent = Of(a.Owners, a.Owners.Length - 1);
                    if (a.Content is not { } b) continue;
                    bool block = b.Display != "inline-flex", cut = block && b.Element?.localName != "button" && ((b.Style["overflow-x"] ?? "visible") != "visible" || (b.Style["overflow-y"] ?? "visible") != "visible");
                    double up = b.Margin[0] + ((cut ? null : page.BaseOf(b, block)) ?? b.H + b.Margin[2]);
                    Put(b, new(up, b.MarginHeight, up, b.MarginHeight - up), parent);
                }
                if (l.Break is { } br) Of(br.Owners, br.Owners.Length - 1);
                var main = groups[0];
                High = main.Height;
                // The highest of them, when it is higher than the rest of the line, makes the line higher: away from the side it is aligned with.
                if (groups.Skip(1).MaxBy(g => g.Height) is { } most && most.Height > High)
                {
                    if (most.Side == "top") main.Down += most.Height - High; else main.Up += most.Height - High;
                    High = most.Height;
                }
                // A line of inline elements with nothing in them has no height.
                Empty = l.Break is null && l.Atoms.TrueForAll(a => (a.Opens || a.Closes) && a.Width == 0);
                bottom = High;
                if (Empty) High = 0;
            }
            private readonly double bottom;

            private Node Of(Box[] owners, int i) => i < 0 ? root : nodes.GetValueOrDefault(owners[i]) ?? Put(owners[i], page.Stand(owners[i].Style), Of(owners, i - 1));
            private Node Put(Box o, Standing m, Node? parent)
            {
                var g = parent?.Group ?? groups[0];
                double shift = parent?.Shift ?? 0;
                if (parent is not null && o.Style["vertical-align"] is { } v and not "baseline")
                {
                    double pixel = 1 / page.textScale, px = parent.Style.FontSize;
                    if (v is "top" or "bottom") { groups.Add(g = new() { Side = v }); shift = 0; }
                    else shift += v switch
                    {
                        "sub" => px / 5 + pixel,
                        "super" => -(px / 3 + pixel),
                        "text-top" => m.Up - parent.Text.Ascent,
                        "text-bottom" => parent.Text.Height - parent.Text.Ascent - m.Down,
                        "middle" => (m.Up - m.Down - parent.Style.FontSize * .5453) / 2,
                        _ => -(page.Length(v, page.LineHeight(o.Style), o.Style.FontSize) ?? 0)
                    };
                }
                g.Up = Math.Max(g.Up, m.Up - shift);
                g.Down = Math.Max(g.Down, m.Down + shift);
                return nodes[o] = new(m, o.Style, g, shift);
            }
            internal double Top(Box o)
            {
                var n = nodes[o];
                return n.Group.Side switch { "top" => n.Group.Up, "bottom" => bottom - n.Group.Down, _ => Up } + n.Shift - n.Text.Ascent;
            }
        }

        // Where the text of a box stands, from the top of its border box: its first line, or its last. null: it has none.
        private double? BaseOf(Box b, bool last)
        {
            if (!b.Laid) ContentHeight(b, b.W);
            bool flex = b.Display is "flex" or "inline-flex", button = !flex && b.Element?.localName == "button" && !b.Anonymous;
            if ((last ? b.Last : b.First)?.Invoke() is not { } v) return flex ? b.H : button ? b.H - b.Border[2] - b.Padding[2] : null;
            return b.Border[0] + b.Padding[0] + v + (button ? Spare(b) / 2 : 0);
        }
        // The free height in a button higher than what is in it, which it has in the middle.
        private static double Spare(Box b) => b.H - b.Vertical - b.Inside is > .01 and var free ? free : 0;

        private void SizeInline(Box b, double available)
        {
            Edges(b, available);
            double w = Declared(b, "width", available) ?? Math.Min(MaxContent(b), Math.Max(0, available - b.Margin[1] - b.Margin[3]));
            b.W = Clamp(b, "width", w, available);
            b.MarginWidth = b.W + b.Margin[1] + b.Margin[3];
            b.H = Clamp(b, "height", Declared(b, "height", null) ?? ContentHeight(b, b.W), null);
            b.MarginHeight = b.H + b.Margin[0] + b.Margin[2];
        }

        private double ContentHeight(Box b, double w)
        {
            int run = runs.Count, absolute = absolutes.Count, fragment = fragments.Count;
            bool before = measuring;
            measuring = true;
            double h = InHeight(b, Declared(b, "height", null), 0, 0, w - b.Horizontal, true);
            measuring = before;
            runs.RemoveRange(run, runs.Count - run);
            absolutes.RemoveRange(absolute, absolutes.Count - absolute);
            foreach (var (box, line) in fragments.Skip(fragment)) box.Fragments!.Remove(line);
            fragments.RemoveRange(fragment, fragments.Count - fragment);
            return h + b.Vertical;
        }

        private void PlaceInline(Box b, double x, double y)
        {
            (b.X, b.Y) = (x, y);
            double h = InHeight(b, Declared(b, "height", null), b.ContentX, b.ContentY, b.W - b.Horizontal, false);
            if (b.Style["height"] is null or "auto") b.H = Clamp(b, "height", h + b.Vertical, null);
            placed[b.Element!] = b;
        }

        // The max-content width (border box) of a box.
        private double MaxContent(Box b)
        {
            Edges(b, 0);
            if (Declared(b, "width", null) is { } declared) return declared;
            double w = 0;
            if (b.Display is "flex" or "inline-flex")
            {
                bool row = Row(b);
                var items = FlexItems(b);
                foreach (var item in items)
                {
                    double iw = MaxContent(item) + item.Margin[1] + item.Margin[3];
                    w = row ? w + iw : Math.Max(w, iw);
                }
                if (row && items.Count > 1) w += (Length(b.Style["column-gap"], 0, b.Style.FontSize) ?? 0) * (items.Count - 1);
            }
            else
            {
                var line = new List<Box>();
                foreach (var c in b.Children.Where(c => c.InFlow))
                {
                    if (c.Inline) { line.Add(c); continue; }
                    Flush();
                    double cw = MaxContent(c);
                    w = Math.Max(w, cw + c.Margin[1] + c.Margin[3]);
                }
                Flush();
                void Flush() { if (line.Count > 0) w = Math.Max(w, WidestLine(line)); line.Clear(); }
            }
            return w + b.Horizontal;
        }

        private static bool Row(Box b) => !(b.Style["flex-direction"] ?? "row").StartsWith("column", StringComparison.Ordinal);
        private static List<Box> FlexItems(Box b)
        {
            var items = new List<Box>();
            var run = new List<Box>();
            foreach (var c in b.Children)
            {
                if (!c.InFlow) continue;
                if (c.Text is not null || c.Break) { run.Add(c); continue; }
                Flush();
                items.Add(c);
            }
            Flush();
            return items;
            void Flush()
            {
                if (run.Exists(r => r.Text is null || !string.IsNullOrWhiteSpace(r.Text)))
                {
                    var box = new Box(b.Element, b.Style.Anonymous()) { Anonymous = true };
                    box.Children.AddRange(run);
                    items.Add(box);
                }
                run.Clear();
            }
        }

        // Lays out a box's content at (x, y) with content width w; returns the content height.
        private double LayoutContent(Box b, double x, double y, double w, bool measureOnly)
        {
            b.Laid = true;
            b.First = b.Last = null;
            if (b.Display is "flex" or "inline-flex") return LayoutFlex(b, x, y, w, measureOnly);
            void Stands(double? first, double? last)
            {
                if (first is { } f) b.First ??= () => f - y;
                if (last is { } t) b.Last = () => t - y;
            }
            double cy = y, margin = 0;
            var line = new List<Box>();
            foreach (var c in b.Children)
            {
                if (!c.InFlow) { c.Static = (x, cy + (line.Count > 0 ? 0 : margin)); absolutes.Add(c); continue; }
                if (c.Inline) { line.Add(c); continue; }
                Flush();
                Edges(c, w);
                double collapsed = Math.Max(margin, c.Margin[0]);
                LayoutBlock(c, x, cy + collapsed - c.Margin[0], w);
                Stands(c.Y + BaseOf(c, false), c.Y + BaseOf(c, true));
                cy += collapsed + c.H;
                margin = c.Margin[2];
            }
            Flush();
            return cy + margin - y;
            void Flush()
            {
                if (line.Exists(r => r.Text is null || !string.IsNullOrWhiteSpace(r.Text) || b.Style["white-space"] == "pre"))
                {
                    cy += margin;
                    margin = 0;
                    cy += LayoutInline(line, x, cy, w, b);
                    Stands(lineBases.First, lineBases.Last);
                }
                line.Clear();
            }
        }

        // A block-level box at margin-box origin (x, y) in available width w.
        private void LayoutBlock(Box b, double x, double y, double w, double? forcedWidth = null, double? forcedHeight = null)
        {
            Edges(b, w);
            double? declared = forcedWidth ?? Declared(b, "width", w);
            double bw = Clamp(b, "width", declared ?? w - b.Margin[1] - b.Margin[3], w), left = b.Margin[3];
            if (declared is not null && forcedWidth is null)
            {
                if (b.Auto[1] && b.Auto[3]) left = (w - bw) / 2;
                else if (b.Auto[3]) left = w - bw - b.Margin[1];
            }
            (b.X, b.Y, b.W) = (x + left, y + b.Margin[0], bw);
            double? given = forcedHeight ?? Declared(b, "height", null);
            // A min-height that is more than the content is a height the items fill and are centred in.
            if (given is null && b.Display is "flex" or "inline-flex" && b.Style["min-height"] is not null) { double high = ContentHeight(b, bw), least = Clamp(b, "height", high, null); if (least > high) given = least; }
            double content = InHeight(b, given, b.ContentX, b.ContentY, bw - b.Horizontal, false);
            b.H = Clamp(b, "height", given ?? content + b.Vertical, null);
            if (!b.Anonymous) placed[b.Element!] = b;
        }

        private sealed class FlexLine { internal readonly List<Box> Items = []; internal double Used, Cross, Free, Up; }
        private static bool Wraps(Box b) => (b.Style["flex-wrap"] ?? "").StartsWith("wrap", StringComparison.Ordinal);

        private double LayoutFlex(Box b, double x, double y, double w, bool measureOnly)
        {
            var s = b.Style;
            bool row = Row(b), reverse = (s["flex-direction"] ?? "").EndsWith("reverse", StringComparison.Ordinal), wrap = Wraps(b), up = s["flex-wrap"] == "wrap-reverse";
            double gap = Length(s[row ? "column-gap" : "row-gap"], w, s.FontSize) ?? 0, apart = Length(s[row ? "row-gap" : "column-gap"], w, s.FontSize) ?? 0;
            foreach (var c in b.Children) if (!c.InFlow) { c.Static = (x, y); absolutes.Add(c); }
            var items = FlexItems(b);
            if (!measureOnly) b.AnonymousItems = items.FindAll(i => i.Anonymous);
            // The content height, when the box has one: declared, stretched, between top and bottom.
            double? height = b.Anonymous ? null : within, size = row ? w : height;
            double limit = size ?? (!b.Anonymous && Declared(b, "max-height", null) is { } most ? Math.Max(0, most - b.Vertical) : double.PositiveInfinity);
            string side = row ? "width" : "height"; double? basisOf = row ? w : null;
            string AlignOf(Box i) => (i.Style["align-self"] is { } own && own != "auto" ? own : s["align-items"] ?? "stretch") switch
                { "first baseline" => row ? "baseline" : "flex-start", "baseline" when !row => "flex-start", "last baseline" => "flex-end", var v => v };
            foreach (var i in items)
            {
                Edges(i, w);
                string? basis = i.Style["flex-basis"];
                if (basis is "auto" or "content" || size is null && basis is not null && basis.EndsWith('%')) basis = null;
                double? content = null, own = Declared(i, side, basisOf); double edges = row ? i.Horizontal : i.Vertical;
                double Content() => content ??= row ? MaxContentIn(i, w) : ContentHeight(i, Declared(i, "width", w) ?? CrossWidth(i, w));
                i.Base = basis is not null ? Math.Max(edges, (Length(basis, size, i.Style.FontSize) ?? 0) + (i.Style["box-sizing"] == "border-box" ? 0 : edges)) : own ?? Content();
                i.Grow = HtmlCss.Number(i.Style["flex-grow"]) ?? 0;
                i.Shrink = HtmlCss.Number(i.Style["flex-shrink"]) ?? 1;
                // The automatic minimum is what the content needs, but not more than the item's own size; a box that clips has none.
                i.Maximum = Declared(i, "max-" + side, basisOf) ?? double.PositiveInfinity;
                i.Minimum = Declared(i, "min-" + side, basisOf) ?? (!i.Anonymous && (i.Style["overflow-x"] ?? "visible") != "visible" ? 0 : Math.Min(Math.Min(i.Maximum, own ?? double.PositiveInfinity), row ? MinContent(i, w) : Content()));
                i.Start = Math.Max(i.Minimum, Math.Min(i.Maximum, i.Base));
                i.MainMargin = row ? i.Margin[1] + i.Margin[3] : i.Margin[0] + i.Margin[2];
            }
            var lines = new List<FlexLine>();
            foreach (var i in items)
            {
                double outer = i.Start + i.MainMargin;
                if (lines.Count > 0 && (!wrap || lines[^1].Used + gap + outer <= limit + .01)) lines[^1].Used += gap + outer; else lines.Add(new() { Used = outer });
                lines[^1].Items.Add(i);
            }
            double main = size ?? Math.Min(limit, lines.Select(l => l.Used).Append(0).Max());
            foreach (var l in lines) l.Free = Stretch(l, main, gap);
            foreach (var i in items)
            {
                if (row) { i.W = i.Base; i.H = Clamp(i, "height", Declared(i, "height", null) ?? ContentHeight(i, i.W), null); }
                else { i.H = i.Base; i.W = Clamp(i, "width", Declared(i, "width", w) ?? CrossWidth(i, w), w); }
            }
            double Cross(Box i) => row ? i.H + i.Margin[0] + i.Margin[2] : i.W + i.Margin[1] + i.Margin[3];
            double? whole = row ? height : w;
            foreach (var l in lines) l.Cross = wrap || whole is null ? l.Items.Select(Cross).Append(0).Max() : whole.Value;
            // The items aligned by their baselines: the line is as high as they need.
            double Stood(Box i) => i.Margin[0] + (BaseOf(i, false) ?? i.H);
            bool Based(Box i) => row && AlignOf(i) == "baseline" && !i.Auto[0] && !i.Auto[2];
            foreach (var l in lines)
            {
                var on = l.Items.FindAll(Based);
                if (on.Count == 0) continue;
                l.Up = on.Max(Stood);
                if (wrap || whole is null) l.Cross = Math.Max(l.Cross, l.Up + on.Max(i => Cross(i) - Stood(i)));
            }
            double total = lines.Sum(l => l.Cross) + apart * Math.Max(0, lines.Count - 1), cross = whole ?? total;
            // Before the first and more between two, of the free room along an axis.
            static (double Before, double More) Share(string how, double free, int n) => how switch
            {
                "center" => (free / 2, 0), "flex-end" => (free, 0), _ when free <= 0 => (0, 0),
                "space-between" when n > 1 => (0, free / (n - 1)), "space-around" => (free / n / 2, free / n), "space-evenly" => (free / (n + 1), free / (n + 1)), _ => (0, 0)
            };
            // start, end, left and right are sides of the box; flex-start and flex-end turn round with the direction.
            static string Side(string how, bool turned) => how switch { "start" or "left" => turned ? "flex-end" : "flex-start", "end" or "right" => turned ? "flex-start" : "flex-end", _ => how };
            string lineUp = Side(s["align-content"] ?? "normal", up), justify = Side(s["justify-content"] ?? "flex-start", reverse); double room = cross - total;
            var (at, more) = wrap ? Share(lineUp, room, lines.Count) : (0, 0);
            if (wrap && room > 0 && (lineUp is "normal" or "stretch")) foreach (var l in lines) l.Cross += Math.Max(0, room) / lines.Count;
            int first = row ? 3 : 0, last = row ? 1 : 2, near = row ? 0 : 3, far = row ? 2 : 1;
            foreach (var l in lines)
            {
                int autos = l.Items.Sum(i => (i.Auto[first] ? 1 : 0) + (i.Auto[last] ? 1 : 0)); double each = autos > 0 && l.Free > 0 ? l.Free / autos : 0;
                var (pos, between) = each > 0 ? (0, 0) : Share(justify, l.Free, l.Items.Count); double from = up ? cross - at - l.Cross : at;
                foreach (var i in l.Items)
                {
                    string align = Side(AlignOf(i), false); bool aside = i.Auto[near] || i.Auto[far];
                    if (align is "stretch" or "normal" && !aside && i.Style[row ? "height" : "width"] is (null or "auto"))
                    {
                        if (row) i.H = Clamp(i, "height", l.Cross - i.Margin[0] - i.Margin[2], null);
                        else i.W = Clamp(i, "width", l.Cross - i.Margin[1] - i.Margin[3], w);
                    }
                    double rest = l.Cross - Cross(i), outer2 = i.Base + i.MainMargin;
                    double offset = from + (aside ? Math.Max(0, rest) * (i.Auto[near] ? i.Auto[far] ? .5 : 1 : 0) : align switch { "center" => rest / 2, "baseline" when row => l.Up - Stood(i), "flex-end" => up ? 0 : rest, _ => up ? rest : 0 });
                    pos += i.Auto[reverse ? last : first] ? each : 0;
                    double p = reverse ? main - pos - outer2 : pos;
                    i.At = row ? offset : p;
                    if (measureOnly) { }
                    else if (row) LayoutBlock(i, x + p, y + offset, w, i.W, i.H); else LayoutBlock(i, x + offset, y + p, w, i.W, i.H);
                    pos += outer2 + (i.Auto[reverse ? first : last] ? each : 0) + gap + between;
                }
                at += l.Cross + apart + more;
            }
            // It stands where an item of its first (last) line does: one aligned by its baseline, else the first of them.
            double? Of(Box? i) => i is null ? null : i.At + Stood(i);
            Box? In(FlexLine? l) => l?.Items.Find(Based) ?? l?.Items.FirstOrDefault();
            b.First = () => Of(row ? In(lines.FirstOrDefault()) : items.FirstOrDefault());
            b.Last = () => Of(row ? In(lines.LastOrDefault()) : items.LastOrDefault());
            return row ? cross : main;
        }

        // The items of one line grow or shrink to its length (Base becomes the size); returns the room that is left (less than 0: they stick out).
        private static double Stretch(FlexLine l, double main, double gap)
        {
            bool growing = l.Used < main; double room = main - gap * (l.Items.Count - 1) - l.Items.Sum(i => i.MainMargin);
            foreach (var i in l.Items) i.Size = i.Start;
            var open = l.Items.FindAll(i => (growing ? i.Grow : i.Shrink) != 0 && !(growing ? i.Base > i.Start : i.Base < i.Start));
            double Rest() => room - l.Items.Sum(i => open.Contains(i) ? i.Base : i.Size);
            double all = Rest();
            while (open.Count > 0)
            {
                double free = Rest(), sum = open.Sum(i => growing ? i.Grow : i.Shrink), off = 0;
                if (sum < 1 && Math.Abs(all * sum) < Math.Abs(free)) free = all * sum;
                double parts = growing ? sum : open.Sum(i => i.Shrink * i.Base);
                foreach (var i in open)
                {
                    double want = parts > 0 && (growing ? free > 0 : free < 0) ? i.Base + free * (growing ? i.Grow : i.Shrink * i.Base) / parts : i.Base;
                    i.Size = Math.Max(i.Minimum, Math.Min(i.Maximum, want)); off += i.Off = i.Size - want;
                }
                if (Math.Abs(off) < 1e-6) break;
                open = open.FindAll(i => off > 0 ? i.Off <= 0 : i.Off >= 0);
            }
            double left = room;
            foreach (var i in l.Items) { i.Base = i.Size; left -= i.Size; }
            return Math.Abs(left) < 1e-6 ? 0 : left;
        }

        // MaxContent and MinContent resolve percentages against 0: the box's own edges are set again after them.
        private double MaxContentIn(Box b, double w) { double v = MaxContent(b); Edges(b, w); return v; }
        private double CrossWidth(Box b, double w) { double v = MaxContentIn(b, w); return Math.Min(v, w - b.Margin[1] - b.Margin[3]); }
        private double MinContent(Box b, double w)
        {
            double m = 0;
            Walk(b);
            return Math.Min(m + b.Horizontal, MaxContentIn(b, w));
            void Walk(Box n)
            {
                if (n.Text is not null)
                {
                    bool wrap = n.Style["white-space"] is not ("nowrap" or "pre"), anywhere = wrap && (n.Style["overflow-wrap"] == "anywhere" || n.Style["word-break"] == "break-word");
                    foreach (string part in Transform(n.Text, n.Style).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                        foreach (string t in wrap ? ThreeLineBreak.Pieces(part, n.Style["word-break"]) : [part])
                            m = Math.Max(m, anywhere ? Characters(t).Max(c => WordWidth(c, n.Style)) : WordWidth(t, n.Style));
                    return;
                }
                foreach (var c in n.Children) if (c.InFlow) Walk(c);
            }
        }

        private void LayoutAbsolute(Box b, (double X, double Y, double W, double H) cb)
        {
            Edges(b, cb.W);
            var s = b.Style;
            double? left = Length(s["left"], cb.W, s.FontSize), right = Length(s["right"], cb.W, s.FontSize),
                top = Length(s["top"], cb.H, s.FontSize), bottom = Length(s["bottom"], cb.H, s.FontSize);
            double? declared = Declared(b, "width", cb.W);
            double w = declared ?? (left is { } l && right is { } r ? cb.W - l - r - b.Margin[1] - b.Margin[3]
                : Math.Min(MaxContentIn(b, cb.W), Math.Max(0, cb.W - (left ?? 0) - (right ?? 0) - b.Margin[1] - b.Margin[3])));
            w = Clamp(b, "width", w, cb.W);
            double h = Declared(b, "height", cb.H) ?? (top is { } t && bottom is { } u ? cb.H - t - u - b.Margin[0] - b.Margin[2] : ContentHeight(b, w));
            h = Clamp(b, "height", h, cb.H);
            double x = left is not null ? cb.X + left.Value : right is not null ? cb.X + cb.W - right.Value - b.Margin[1] - w - b.Margin[3] : b.Static?.X ?? cb.X;
            double y = top is not null ? cb.Y + top.Value : bottom is not null ? cb.Y + cb.H - bottom.Value - b.Margin[2] - h - b.Margin[0] : b.Static?.Y ?? cb.Y;
            LayoutBlock(b, x, y, w + b.Margin[1] + b.Margin[3], w, h);
        }

        /// <summary>The page laid out in a window of this CSS size, as the items to draw. scale: device pixels per CSS pixel.</summary>
        public IReadOnlyList<HtmlDrawItem> DisplayList(double width, double height, double scale, IHtmlTextRasterizer text)
        {
            if (textScale != scale || !ReferenceEquals(rasterizer, text)) measured.Clear();
            (viewWidth, viewHeight, textScale, rasterizer) = (width, height, scale, text);
            ParseSheets();
            var applied = rules.FindAll(r => r.Media is null || Media(r.Media));
            (runs, absolutes, fragments, placed, hits) = ([], [], [], [], []);
            if (Build(Root, new(null, [], []), null, applied) is not { } root) return [];
            root.Position = "relative";
            within = height;
            LayoutBlock(root, 0, 0, width);
            within = null;
            // Outermost first; the containing block is the nearest positioned ancestor's padding box (the viewport for fixed).
            var inlines = new Dictionary<HtmlElement, Box>();
            int seen = 0;
            Box? Inline(HtmlElement e)
            {
                for (; seen < fragments.Count; seen++) if (fragments[seen].Box.Element is { } own) inlines[own] = fragments[seen].Box;
                return inlines.GetValueOrDefault(e);
            }
            for (int k = 0; k < absolutes.Count; k++)
            {
                var b = absolutes[k];
                var containing = (0.0, 0.0, width, height);
                if (b.Position == "absolute")
                    for (var a = b.Element!.Parent; a is not null && a != Root; a = a.Parent)
                        if ((placed.GetValueOrDefault(a) ?? Inline(a)) is { } p && p.Position != "static")
                        {
                            var (x, y, w, h) = (p.X, p.Y, p.W, p.H);
                            if (double.IsNaN(x) && p.Fragments is { Count: > 0 } parts)
                            {
                                (x, y) = (parts.Values.Min(f => f.X0), parts.Values.Min(f => f.Y0));
                                (w, h) = (parts.Values.Max(f => f.X1) - x, parts.Values.Max(f => f.Y1) - y);
                            }
                            containing = (x + p.Border[3], y + p.Border[0], w - p.Border[1] - p.Border[3], h - p.Border[0] - p.Border[2]);
                            b.Within = p;
                            break;
                        }
                LayoutAbsolute(b, containing);
            }
            // Text belongs to the box that owns its line, merged per line and style.
            foreach (var r in runs)
            {
                if (r.Owner.Runs is [.., var last] && last.Line == r.Line && last.Style == r.Style && Math.Abs(last.X + last.Width - r.X) < 0.5)
                {
                    last.Text += r.Text;
                    last.Width = r.X + r.Width - last.X;
                }
                else if (!r.Space) r.Owner.Runs.Add(r);
            }
            // A button higher than what is in it has it in the middle.
            foreach (var b in placed.Values)
                if (b.Element!.localName == "button" && b.Display is not ("flex" or "inline-flex") && Spare(b) is > 0 and var free) { Shift(b, 0, free / 2); b.Y -= free / 2; }
            foreach (var b in placed.Values.Concat(fragments.Select(f => f.Box).Distinct()))
                if (b.Position == "relative" && b != root)
                {
                    var s = b.Style;
                    double dx = Length(s["left"], 0, s.FontSize) ?? -(Length(s["right"], 0, s.FontSize) ?? 0);
                    double dy = Length(s["top"], 0, s.FontSize) ?? -(Length(s["bottom"], 0, s.FontSize) ?? 0);
                    if (dx != 0 || dy != 0) Shift(b, dx, dy);
                }
            return Paint(root);
        }

        // An absolute box in b moves with it when b, or a box in b, is what it is placed in, or where it has no offset of its own.
        private static void Shift(Box b, double dx, double dy, Box? top = null)
        {
            top ??= b;
            (b.X, b.Y) = (b.X + dx, b.Y + dy);
            foreach (var r in b.Runs) (r.X, r.Y) = (r.X + dx, r.Y + dy);
            foreach (var c in b.Children.Concat(b.AnonymousItems))
            {
                if (c.InFlow) { Shift(c, dx, dy, top); continue; }
                if (c.Position == "fixed") continue;
                bool all = false;
                for (var e = c.Within?.Element; e is not null && !all; e = e.Parent) all = e == top.Element;
                double x = all || !Placed(c, "left") && !Placed(c, "right") ? dx : 0, y = all || !Placed(c, "top") && !Placed(c, "bottom") ? dy : 0;
                if (x != 0 || y != 0) Shift(c, x, y, all ? top : c);
            }
            if (b.Fragments is not null) foreach (var f in b.Fragments.Values) (f.X0, f.X1, f.Y0, f.Y1) = (f.X0 + dx, f.X1 + dx, f.Y0 + dy, f.Y1 + dy);
        }

        private static bool Placed(Box b, string side) => b.Style[side] is not (null or "auto");

        // ---------- paint ----------
        private List<(HtmlElement Element, double[] Rect, double[]? Clip)> hits = [];

        private List<HtmlDrawItem> Paint(Box root)
        {
            var list = new List<HtmlDrawItem>();
            var positioned = new List<(Box Box, double[]? Clip, double Opacity, int Z, int Order)>();
            Visit(root, null, null, 1);
            // Positioned boxes after the flow content, by z-index (one stacking context: the page).
            for (int k = 0; k < positioned.Count; k++)
            {
                var rest = positioned.Skip(k).OrderBy(p => p.Z).ThenBy(p => p.Order).ToList();
                positioned.RemoveRange(k, positioned.Count - k);
                positioned.AddRange(rest);
                Visit(positioned[k].Box, positioned[k].Clip, positioned[k].Clip, positioned[k].Opacity);
            }
            return list;

            // clip: what clips b; outer: what clips the absolute boxes in b (an overflow box clips them only when it is positioned).
            void Visit(Box b, double[]? clip, double[]? outer, double opacity)
            {
                if (b.Text is not null || b.Break) return;
                bool inline = b.Display == "inline";
                if (double.IsNaN(b.X) && !inline) return;
                var s = b.Style;
                opacity *= Math.Clamp(HtmlCss.Number(s["opacity"]) ?? 1, 0, 1);
                bool visible = s["visibility"] is not ("hidden" or "collapse"), page = b.Element is null || b.Element.localName is "html" or "body";
                // The scene is drawn under the page: its own background would hide it.
                if (visible && !page)
                    foreach (double[] r in inline ? b.Fragments?.Values.Select(f => (double[])[f.X0, f.Y0, f.X1 - f.X0, f.Y1 - f.Y0]).ToArray() ?? [] : [[b.X, b.Y, b.W, b.H]])
                    {
                        if (!b.Anonymous) Decorate(list, b, r, clip, opacity);
                        if (s["pointer-events"] != "none") hits.Add((b.Element!, r, clip));
                    }
                if (visible && b.Element?.localName == "li" && !b.Anonymous && !inline && s.Color[3] != 0) Mark(list, b, clip, opacity);
                var inner = clip;
                // The overflow of <html> and <body> is the window's: it clips nothing here.
                if (!inline && !page && ((s["overflow-x"] ?? "visible") != "visible" || (s["overflow-y"] ?? "visible") != "visible"))
                {
                    if ((s["overflow-y"] is "auto" or "scroll") && b.Inside > b.H - b.Vertical + .5) Note("overflow: " + s["overflow-y"] + " (what does not fit is cut off: nothing scrolls here)");
                    inner = [b.X + b.Border[3], b.Y + b.Border[0], b.W - b.Border[1] - b.Border[3], b.H - b.Border[0] - b.Border[2]];
                    double[] radii = Corners(s, b.W, b.H);
                    if (radii.Length > 1 || radii[0] > 0 && b.Border.Any(v => v != b.Border[0])) inner = RoundOff(inner, Within(radii, b.Border), clip, 0);
                    else
                    {
                        double left = radii[0] - b.Border[0];
                        if (left > 0) inner = [.. inner, .. inner, left, left];
                        if (clip is not null) inner = Intersect(clip, inner);
                    }
                }
                var forAbsolute = b.Position == "static" ? outer : inner;
                foreach (var r in b.Runs)
                    if (r.Style["visibility"] != "hidden" && r.Style.Color[3] != 0 && r.Text.TrimEnd(' ') is { Length: > 0 } text)
                        list.Add(new(HtmlDrawKind.Text, Round(r.X), Round(r.Y), Round(r.Width), Round(r.Height))
                            { Text = text, FontSize = Round(r.Style.FontSize), FontWeight = r.Style.FontWeight, Colors = [Tint(r.Style.Color, opacity)], Clip = inner });
                foreach (var c in b.Children.Concat(b.AnonymousItems))
                {
                    if (c.Text is not null || c.Break) continue;
                    if (c.Position == "static") Visit(c, inner, forAbsolute, opacity);
                    else positioned.Add((c, c.Position switch { "fixed" => null, "absolute" => forAbsolute, _ => inner }, opacity, (int)(HtmlCss.Number(c.Style["z-index"]) ?? 0), positioned.Count));
                }
            }
        }

        private static double[] Intersect(double[] a, double[] b)
        {
            double x = Math.Max(a[0], b[0]), y = Math.Max(a[1], b[1]);
            double w = Math.Max(0, Math.Min(a[0] + a[2], b[0] + b[2]) - x), h = Math.Max(0, Math.Min(a[1] + a[3], b[1] + b[3]) - y);
            List<double> clip = [x, y, w, h];
            // The round boxes of both; one whose corners are all outside makes no difference.
            foreach (var l in (double[][])[a, b])
                for (int k = 4; k < l.Length; k += 6)
                    if ((x < l[k] + l[k + 4] || x + w > l[k] + l[k + 2] - l[k + 4]) && (y < l[k + 1] + l[k + 5] || y + h > l[k + 1] + l[k + 3] - l[k + 5])) clip.AddRange(l[k..(k + 6)]);
            return [.. clip];
        }
        private static double Round(double v) => Math.Floor(v * 100 + 0.5) / 100;
        private static double[] Tint(double[] c, double opacity) => [Math.Floor(c[0] + 0.5), Math.Floor(c[1] + 0.5), Math.Floor(c[2] + 0.5), Round(c[3] * opacity)];

        // The radii of the box w by h: one where its corners are the same and round, else across and down of each from the top left.
        private double[] Corners(Computed s, double w, double h)
        {
            if (HtmlCss.Corners.All(p => s[p] is null)) return [0];
            double[] c = new double[8];
            for (int k = 0; k < 4; k++)
            {
                var v = HtmlCss.Split((s[HtmlCss.Corners[k]] ?? "0").Trim(), ' ');
                double p = Length(v[0], w, s.FontSize) ?? 0, q = Length(v[^1], h, s.FontSize) ?? 0;
                if (p > 0 && q > 0) (c[2 * k], c[2 * k + 1]) = (p, q);
            }
            double f = 1;
            foreach (var (sum, side) in ((double, double)[])[(c[0] + c[2], w), (c[4] + c[6], w), (c[1] + c[7], h), (c[3] + c[5], h)]) if (sum > 0) f = Math.Min(f, side / sum);
            for (int k = 0; k < 8; k++) c[k] *= f;
            return c.All(x => Math.Abs(x - c[0]) < .005) ? [c[0]] : c;
        }
        private static double[] Eight(double[] c) => c.Length > 1 ? c : [.. Enumerable.Repeat(c[0], 8)];
        // The corners inside edges of the widths e.
        private static double[] Within(double[] c, double[] e) => [.. Eight(c).Zip((double[])[e[3], e[0], e[1], e[0], e[1], e[2], e[3], e[2]], (v, d) => Math.Max(0, v - d))];
        // clip, cut to the box r with corners c of their own (more: px around r that its straight sides leave). Each corner is one of a larger round box.
        private static double[] RoundOff(double[] r, double[] c, double[]? clip, double more)
        {
            List<double> cut = [r[0] - more, r[1] - more, r[2] + 2 * more, r[3] + 2 * more];
            for (int k = 0; k < 4; k++)
                if (c[2 * k] is > 0 and var p && c[2 * k + 1] is > 0 and var q) cut.AddRange([k is 0 or 3 ? r[0] : r[0] - p, k < 2 ? r[1] : r[1] - q, r[2] + p, r[3] + q, p, q]);
            return clip is null ? [.. cut] : Intersect(clip, [.. cut]);
        }

        // The marker of a list item, outside of its box, as in ui.js.
        private void Mark(List<HtmlDrawItem> list, Box b, double[]? clip, double opacity)
        {
            var s = b.Style;
            string type = s["list-style-type"] ?? "disc";
            if (type == "none") return;
            var t = Stand(s);
            double a = Math.Floor(t.Ascent + .5), stands = b.Y + (BaseOf(b, false) ?? b.Border[0] + b.Padding[0] + t.Up);
            double[] ink = Tint(s.Color, opacity);
            if (type is "disc" or "circle" or "square")
            {
                double third = Math.Floor(a * 2 / 3), d = Math.Floor((third + 1) / 2);
                list.Add(new(type == "circle" ? HtmlDrawKind.Ring : HtmlDrawKind.Fill, Round(b.X - third - 8), Round(stands - a + Math.Floor(3 * (a - third) / 2)), d, d)
                    { Radius = type == "square" ? 0 : Round(d / 2), Borders = type == "circle" ? [1] : [], Colors = [ink], Clip = clip });
                return;
            }
            if (type != "decimal") Note($"list-style-type: {type} (drawn as decimal)");
            int n = b.Element!.parentElement is { localName: "ol" } o && int.TryParse(o.getAttribute("start"), out int start) ? start : 1;
            foreach (var item in b.Element.parentElement?.Elements.Where(c => c.localName == "li") ?? [])
            {
                if (int.TryParse(item.getAttribute("value"), out int own)) n = own;
                if (item == b.Element) break;
                n++;
            }
            string text = n + ".";
            double w = TextSize(text, s.FontSize, s.FontWeight).W;
            list.Add(new(HtmlDrawKind.Text, Round(b.X - w - SpaceWidth(s)), Round(stands - t.Ascent), Round(w), Round(t.Height))
                { Text = text, FontSize = Round(s.FontSize), FontWeight = s.FontWeight, Colors = [ink], Clip = clip });
        }
        // The colour of a side (0 top, 1 right, 2 bottom, 3 left) of a raised or sunken border, as in Chrome (ui.js: shade).
        private static double[] Shade(double[] c, string? style, int side)
        {
            if (style is not ("inset" or "outset")) return c;
            bool dark = (style == "inset") == (side is 0 or 3);
            static double Apart(double[] c, double v) => c.Take(3).Sum(x => (x - v) * (x - v));
            static double[] Times(double[] c, double k) => [.. c.Take(3).Select(x => Math.Min(255, Math.Floor(x * k * 256 / 255))), c[3]];
            static double Most(double[] c) => c.Take(3).Max() / 255;
            static double[] Light(double[] c) => Most(c) > 0 ? Times(c, Math.Min(1, Most(c) + .33) / Most(c)) : [84, 84, 84, c[3]];
            if (Apart(c, 0) <= 3072) c = Light(c); // near black: both sides lighter
            else if (dark) return Times(c, Math.Max(0, (Most(c) - .33) / Most(c)));
            return dark || Apart(c, 255) <= 1200 ? c : Light(c); // near white: no lighter
        }

        private void Decorate(List<HtmlDrawItem> list, Box b, double[] r, double[]? clip, double opacity)
        {
            var s = b.Style;
            HtmlDrawItem Item(HtmlDrawKind kind) => new(kind, Round(r[0]), Round(r[1]), Round(r[2]), Round(r[3])) { Clip = clip };
            double[] radii = Corners(s, r[2], r[3]);
            bool many = radii.Length > 1; // corners of their own: a clip cuts them
            double radius = many ? 0 : Round(radii[0]);
            var own = many ? RoundOff(r, radii, clip, 1) : clip;
            if (s.Native)
            {
                bool off = b.Style.Element!.disabled;
                list.Add(Item(HtmlDrawKind.Fill) with { Radius = 2, Colors = [Tint(off ? [217, 217, 217, .443] : Color(s["background-color"]!, s.Color)!, opacity)] });
                list.Add(Item(HtmlDrawKind.Ring) with { Radius = 2, Borders = [1], Colors = [Tint(off ? [118, 118, 118, .25] : [118, 118, 118, 1], opacity)] });
                return;
            }
            if (Color(s["background-color"] ?? "transparent", s.Color) is { } background && background[3] > 0)
                list.Add(Item(HtmlDrawKind.Fill) with { Clip = own, Radius = radius, Colors = [Tint(background, opacity)] });
            if (s["background-image"] is { } image && image != "none" && Gradient(image, s.Color) is { } g)
                list.Add(Item(HtmlDrawKind.Gradient) with { Clip = own, Radius = radius, Horizontal = g.Horizontal, Stops = [.. g.Stops.Select(t => (double[])[Round(t[0]), .. Tint(t[1..], opacity)])] });
            if (!b.Border.Any(v => v > 0)) return;
            double[][] colors = [.. HtmlCss.Sides.Select((side, k) => Shade(Color(s[$"border-{side}-color"] ?? "currentcolor", s.Color) ?? s.Color, s[$"border-{side}-style"], k))];
            if (radius > 0 && b.Border.All(v => v == b.Border[0]) && colors.All(c => c.SequenceEqual(colors[0])))
                list.Add(Item(HtmlDrawKind.Ring) with { Radius = radius, Borders = [Round(b.Border[0])], Colors = [Tint(colors[0], opacity)] });
            else if (many || radius > 0 || Enumerable.Range(0, 4).Any(k => b.Border[k] > 0 && b.Border[(k + 1) % 4] > 0 && !colors[k].SequenceEqual(colors[(k + 1) % 4])))
                list.Add(Item(HtmlDrawKind.RoundEdges) with { Borders = [.. b.Border.Select(Round)], Colors = [.. colors.Select(c => Tint(c, opacity))], Radii = [.. Eight(radii).Select(Round)] });
            else list.Add(Item(HtmlDrawKind.Edges) with { Borders = [.. b.Border.Select(Round)], Colors = [.. colors.Select(c => Tint(c, opacity))] });
        }
    }
}
