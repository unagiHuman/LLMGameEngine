using System.Text.RegularExpressions;

namespace Engine.Three;

public static partial class THREE
{
    public const string GLSL1 = "100";
    public const string GLSL3 = "300 es";

    /// <summary>
    /// GLSL ES 3.00 spelling for ShaderMaterial (glslVersion = THREE.GLSL3): vertex 'out' and fragment 'in' globals become
    /// varyings, and the single fragment 'out vec4' (location 0) becomes the color output. Lines are kept in place so
    /// diagnostics point at the author's line. Two to four layout(location = i) outputs (MRT) go through MultipleFragment.
    /// </summary>
    internal static partial class ThreeGlsl3
    {
        [GeneratedRegex(@"^[ \t]*#[ \t]*version\b[^\n]*", RegexOptions.Multiline)]
        private static partial Regex Version();
        // Only inspect declarations, never comments, preprocessor bodies or function parameters.
        // Masking preserves offsets so the underlying parser can report the original line.
        [GeneratedRegex(@"//[^\n]*|/\*[\s\S]*?\*/|^[ \t]*#[^\n]*|[(){}]|\b(?:in|out)\b", RegexOptions.Multiline)]
        private static partial Regex TriviaAndScopes();
        private static string Globals(string source)
        {
            var mask = source.ToCharArray();
            int depth = 0;
            foreach (Match token in TriviaAndScopes().Matches(source))
            {
                switch (token.Value)
                {
                    case "{": case "(": depth++; break;
                    case "}": case ")": depth--; break;
                    case "in": case "out":
                        if (depth != 0) mask[token.Index] = '_';
                        break;
                    default:
                        for (int i = token.Index; i < token.Index + token.Length; i++)
                            if (mask[i] is not ('\n' or '\r')) mask[i] = ' ';
                        break;
                }
            }
            return new(mask);
        }
        [GeneratedRegex(@"(?:^|(?<=[;}]))[ \t]*(?<begin>(?:smooth|centroid)[ \t]+)?(?<direction>in|out)(?:\s+(?:highp|mediump|lowp))?(?=\s+\w+\s+\w+\s*[,;\[])", RegexOptions.Multiline)]
        private static partial Regex Interface();
        [GeneratedRegex(@"(?:^|(?<=[;}]))[ \t]*(?<output>(?:layout\s*\(\s*location\s*=\s*(\d+)\s*\)\s*)?out\s+(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(\w+)\s*([;,]))", RegexOptions.Multiline)]
        private static partial Regex FragmentOut();

        private static string Varyings(string source, string direction)
        {
            source = Version().Replace(source, "");
            var globals = Globals(source);
            var result = new System.Text.StringBuilder();
            int start = 0;
            foreach (Match match in Interface().Matches(globals))
            {
                if (match.Groups["direction"].Value != direction) continue;
                int index = match.Groups["begin"].Success ? match.Groups["begin"].Index : match.Groups["direction"].Index;

                result.Append(source, start, index - start).Append(match.Groups["begin"].Value.StartsWith("centroid", StringComparison.Ordinal) ? "centroid varying" : "varying");
                start = match.Index + match.Length;
                for (int i = index; i < start; i++)
                    if (source[i] == '\n') result.Append('\n');
            }
            return start == 0 ? source : result.Append(source, start, source.Length - start).ToString();
        }

        internal static string Vertex(string source) => Varyings(source, "out");

        internal static string Fragment(string source)
        {
            source = Varyings(source, "in");
            var outputs = FragmentOut().Matches(Globals(source));
            if (outputs.Count == 0) return source;
            var output = outputs[0];
            if (outputs.Count > 1 || output.Groups[4].Value == "," || output.Groups[1].Success && output.Groups[1].Value != "0" || output.Groups[2].Value != "vec4")
                throw new Engine.Rendering.RenderContractException("THREE_GLSL3_OUTPUT",
                    "ShaderMaterial needs one out vec4 at location 0, or two to four layout(location = i) out vec4 declarations (one per line) with WebGLRenderTarget count set to the same number.");
            string name = output.Groups[3].Value;
            var declaration = output.Groups["output"];
            int first = declaration.Index, last = first + declaration.Length;
            while (first > output.Index && source[first - 1] is ' ' or '\t') first--;
            while (last < source.Length && source[last] is ' ' or '\t') last++;
            source = source.Remove(first, last - first).Insert(first, new string('\n', declaration.Value.Count(c => c == '\n')));
            return Regex.Replace(source, @"\b" + Regex.Escape(name) + @"\b", "gl_FragColor");
        }
    }
}
