using System.Text;

namespace Engine.Rendering.WebGL2;

// ENGINE_motion: the same program again, which also writes how far each pixel moved since the last frame. The vertex shader runs
// twice: as written, and once more on the values of the last frame (attributes, uniforms, uniform blocks; textures are read as they
// are now). So whatever moves the vertices (matrices, bones, wind, buffers filled by compute) is in the motion without the page
// saying so. The second run is a copy of the text whose own global names start with "mvp_".
static class MotionShaders {
    public const string Prefix = "mvp_";
    /// <summary>A last-frame attribute has the location of the attribute + this (WebGL2 pages have 16 at most).</summary>
    public const int PreviousLocation = 16;
    /// <summary>The colour attachment that takes the motion.</summary>
    public const int Slot = 1;

    /// <summary>Data textures three.js' WebGLRenderer writes anew when an object moves: the second run reads the last frame's.</summary>
    public static readonly string[] MovingTextures = ["boneTexture"];

    readonly record struct Token(string Text, bool Word);

    static List<Token> Tokens(string s) {
        var r = new List<Token>();
        for (int i = 0; i < s.Length;) {
            char c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 2; r.Add(new(" ", false)); continue; }
            if (char.IsLetter(c) || c == '_') { int b = i; while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++; r.Add(new(s[b..i], true)); continue; }
            if (char.IsDigit(c) || c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])) { // a number with its exponent and suffix: 1.0e-4, 3u
                int b = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.' || (s[i] is '+' or '-') && (s[i - 1] is 'e' or 'E') && !s.AsSpan(b).StartsWith("0x"))) i++;
                r.Add(new(s[b..i], false)); continue;
            }
            r.Add(new(c.ToString(), false)); i++;
        }
        return r;
    }

    /// <summary>Whether the preprocessor has to run first: the text is not yet what the compiler sees (three.js' WebGLRenderer).</summary>
    public static bool HasDirectives(string source) => source.Split('\n').Any(l => l.TrimStart() is var t && (t.StartsWith("#if") || t.StartsWith("#el") || t.StartsWith("#define") || t.StartsWith("#undef")));

    /// <summary>Null when the shader cannot be doubled; why says what stands in the way. locations: the page's program's attributes.</summary>
    public static string Vertex(string source, Dictionary<string, int> locations, out string why) {
        why = null;
        if (!source.StartsWith("#version 300 es") && !source.StartsWith("#version 310 es")) { why = "only #version 300 es"; return null; }
        var head = new StringBuilder(); var body = new StringBuilder();
        foreach (var line in source.Split('\n')) {
            var t = line.TrimStart();
            if (t.StartsWith("#version") || t.StartsWith("#extension")) head.Append(line).Append('\n');
            else if (t.StartsWith("#if") || t.StartsWith("#el") || t.StartsWith("#endif") || t.StartsWith("#define") || t.StartsWith("#undef")) { why = "a preprocessor line: " + t.Trim(); return null; }
            else if (t.StartsWith('#')) body.Append('\n'); // #line, #pragma
            else body.Append(line).Append('\n');
        }
        // The global declarations, one by one.
        var tokens = Tokens(body.ToString()); var units = new List<List<Token>>(); var unit = new List<Token>(); int depth = 0;
        for (int i = 0; i < tokens.Count; i++) {
            var t = tokens[i]; unit.Add(t);
            if (t.Text is "{" or "(" or "[") depth++; else if (t.Text is "}" or ")" or "]") depth--;
            bool end = depth == 0 && (t.Text == ";" || t.Text == "}" && !Continues(tokens, i, unit));
            if (end) { units.Add(unit); unit = new(); }
        }
        var names = new HashSet<string> { "gl_Position", "gl_PointSize" };
        foreach (var u in units) { Declared(u, names); foreach (var t in u) if (t.Word && Has(u, "uniform") && MovingTextures.Contains(t.Text)) names.Add(t.Text); }
        var first = new StringBuilder(); var second = new StringBuilder("highp vec4 mvp_gl_Position;\nhighp float mvp_gl_PointSize;\n");
        foreach (var unitText in units) {
            var u = unitText;
            // An attribute without a location (WebGLRenderer) has the one the page's program gave it; one that program does not read is a variable.
            if (Top(u, "in") && !Has(u, "location") && !u.Exists(t => t.Text == "{")) {
                var own = new HashSet<string>(); Declared(u, own); int word = u.FindIndex(t => t.Word && t.Text == "in");
                if (own.Count == 1 && locations.TryGetValue(own.First(), out int at0))
                    u = [new("layout", true), new("(", false), new(" ", false), new("location", true), new(" ", false), new("=", false), new(" ", false), new(at0.ToString(), false), new(")", false), new(" ", false), .. u];
                else u = [.. u[..word], .. u[(word + 1)..]];
            }
            foreach (var t in u) first.Append(t.Text == "main" ? "mvp_now" : t.Text);
            first.Append('\n');
            int at = u.FindIndex(t => t.Word);
            if (at < 0 || u[at].Text is "precision" or "struct" || Has(u, "uniform") && u.Exists(t => t.Word && t.Text.Contains("sampler")) && !u.Exists(t => t.Word && MovingTextures.Contains(t.Text))) continue;
            bool input = Has(u, "in"), output = Has(u, "out"), function = !Has(u, "uniform") && !input && !output && u.Exists(t => t.Text == "{");
            // Not a parameter's "in" or "out": those stand inside parentheses.
            if (input || output) { input = Top(u, "in"); output = Top(u, "out"); function = !input && !output && u.Exists(t => t.Text == "{"); }
            for (int i = 0; i < u.Count; i++) {
                var t = u[i];
                if (!function && !Has(u, "uniform")) {
                    if (output && t.Text == "layout") { while (u[i].Text != ")") i++; continue; }
                    if (output && t.Text is "out" or "flat" or "smooth" or "centroid" && output) continue;
                    if (input && t.Text == "location") { // layout( location = N ) in: the last frame's comes from N + 16
                        second.Append("location = "); i++; while (u[i].Text is " " or "=" or "\t") i++;
                        second.Append(int.Parse(u[i].Text) + PreviousLocation); continue;
                    }
                }
                bool member = i > 0 && u[i - 1].Text == "."; // a component or a member of a structure
                second.Append(t.Word && !member && names.Contains(t.Text) ? Prefix + t.Text : t.Text);
            }
            second.Append('\n');
            if (input && !Has(u, "location")) { why = "an attribute without layout(location)"; return null; }
        }
        return head + first.ToString() + second +
            "out highp vec3 mvp_clipBefore;\nvoid main() { mvp_main(); mvp_now(); mvp_clipBefore = mvp_gl_Position.xyw; }\n";
    }
    /// <summary>The motion in texture coordinates, y down as three.js' uv() of a full-screen pass (and FSR, MetalFX, DLSS): where the point was = where it is + this.</summary>
    public static string Fragment(string source, out string why) {
        why = null;
        if (!source.StartsWith("#version 300 es")) { why = "only #version 300 es"; return null; }
        var tokens = Tokens(source); var text = new StringBuilder();
        foreach (var t in tokens) text.Append(t.Text == "main" ? "mvp_now" : t.Text);
        return text + $"\nin highp vec3 mvp_clipBefore;\nlayout( location = {Slot} ) out highp vec2 mvp_motion;\n" +
            "layout( constant_id = 8 ) const highp float mvp_width = 1.0;\nlayout( constant_id = 9 ) const highp float mvp_height = 1.0;\n" + // the size of the target
            "void main() { mvp_now(); mvp_motion = ( mvp_clipBefore.xy / max( mvp_clipBefore.z, 1e-5 ) * 0.5 + 0.5 - gl_FragCoord.xy / vec2( mvp_width, mvp_height ) ) * vec2( 1.0, -1.0 ); }\n";
    }
    static bool Has(List<Token> u, string word) => u.Exists(t => t.Word && t.Text == word);
    static bool Top(List<Token> u, string word) {
        int d = 0;
        foreach (var t in u) { if (t.Text is "(" or "{") d++; else if (t.Text is ")" or "}") d--; else if (d == 0 && t.Text == word) return true; }
        return false;
    }
    // After the } of a block or a structure a name or ; follows; after a function's body the next declaration.
    static bool Continues(List<Token> all, int at, List<Token> unit) {
        if (Has(unit, "uniform") || unit.Find(t => t.Word).Text == "struct") return true;
        int k = at + 1; while (k < all.Count && string.IsNullOrWhiteSpace(all[k].Text)) k++;
        return k < all.Count && all[k].Text is ";" or "," && k < all.Count; // an initializer: float a[2] = float[]( ... ) has no braces in GLSL ES
    }
    static void Declared(List<Token> u, HashSet<string> names) {
        var w = u.Where(t => !string.IsNullOrWhiteSpace(t.Text)).ToList();
        if (w.Count == 0 || w[0].Text is "precision" or "struct") return;
        if (Has(u, "uniform")) {
            if (u.Exists(t => t.Word && t.Text.Contains("sampler"))) return;
            int open = w.FindIndex(t => t.Text == "{");
            if (open > 0) { // a block: its name, the names of its members (or of the instance)
                names.Add(w[open - 1].Text);
                int close = w.FindLastIndex(t => t.Text == "}");
                if (w[close + 1].Word) { names.Add(w[close + 1].Text); return; }
                for (int i = open + 1, d = 0; i < close; i++) {
                    if (w[i].Text == "[") d++; else if (w[i].Text == "]") d--;
                    else if (d == 0 && w[i].Word && w[i + 1].Text is ";" or "[" or "," && w[i].Word) names.Add(w[i].Text);
                }
                return;
            }
        }
        int body = w.FindIndex(t => t.Text == "{"), call = w.FindIndex(t => t.Text == "(" ), equal = w.FindIndex(t => t.Text == "=");
        if (body > 0) { names.Add(w[LayoutEnd(w) is var s && call > s ? call - 1 : w.FindIndex(s, t => t.Text == "(") - 1].Text); return; }
        // variables: the word before ; , [ or = outside parentheses
        for (int i = LayoutEnd(w), d = 0; i < w.Count - 1; i++) {
            if (w[i].Text is "(" or "[") { d++; continue; } if (w[i].Text is ")" or "]") { d--; continue; }
            if (d == 0 && w[i].Word && w[i + 1].Text is ";" or "," or "[" or "=" or "(" && w[i].Word && d == 0) { names.Add(w[i].Text); if (w[i + 1].Text is "=" or "(") { int dd = 0; for (i++; i < w.Count; i++) { if (w[i].Text is "(" or "[") dd++; else if (w[i].Text is ")" or "]") dd--; else if (dd == 0 && w[i].Text == ",") break; } } }
        }
    }
    static int LayoutEnd(List<Token> w) => w[0].Text == "layout" ? w.FindIndex(t => t.Text == ")") + 1 : 0;
}
