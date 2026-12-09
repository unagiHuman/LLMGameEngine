using System.Text.RegularExpressions;

namespace Engine.Three;

public static partial class THREE
{
    public const string GLSL1 = "100";
    public const string GLSL3 = "300 es";

    /// <summary>
    /// GLSL ES 3.00 spelling for ShaderMaterial (glslVersion = THREE.GLSL3): vertex 'out' and fragment 'in' globals become
    /// varyings, and the single fragment 'out vec4' (location 0) becomes the color output. Lines are kept in place so
    /// diagnostics point at the author's line. Several fragment outputs (MRT) are rejected with THREE_GLSL3_OUTPUT.
    /// </summary>
    internal static partial class ThreeGlsl3
    {
        [GeneratedRegex(@"^[ \t]*#[ \t]*version\b[^\n]*", RegexOptions.Multiline)]
        private static partial Regex Version();
        [GeneratedRegex(@"^([ \t]*)(?:(?:smooth|centroid)[ \t]+)?out([ \t]+(?:(?:highp|mediump|lowp)[ \t]+)?\w+[ \t]+\w+[ \t]*(?:\[[^\]\n]*\])?[ \t]*;)", RegexOptions.Multiline)]
        private static partial Regex VertexOut();
        [GeneratedRegex(@"^([ \t]*)(?:(?:smooth|centroid)[ \t]+)?in([ \t]+(?:(?:highp|mediump|lowp)[ \t]+)?\w+[ \t]+\w+[ \t]*(?:\[[^\]\n]*\])?[ \t]*;)", RegexOptions.Multiline)]
        private static partial Regex FragmentIn();
        [GeneratedRegex(@"^[ \t]*(?:layout[ \t]*\([ \t]*location[ \t]*=[ \t]*(\d+)[ \t]*\)[ \t]*)?out[ \t]+(?:(?:highp|mediump|lowp)[ \t]+)?(\w+)[ \t]+(\w+)[ \t]*;[ \t]*", RegexOptions.Multiline)]
        private static partial Regex FragmentOut();

        internal static string Vertex(string source) => VertexOut().Replace(Version().Replace(source, ""), "$1varying$2");

        internal static string Fragment(string source)
        {
            source = FragmentIn().Replace(Version().Replace(source, ""), "$1varying$2");
            var outputs = FragmentOut().Matches(source);
            if (outputs.Count == 0) return source;
            if (outputs.Count > 1 || outputs[0].Groups[1].Success && outputs[0].Groups[1].Value != "0" || outputs[0].Groups[2].Value != "vec4")
                throw new Engine.Rendering.RenderContractException("THREE_GLSL3_OUTPUT",
                    "ShaderMaterial with glslVersion = THREE.GLSL3 supports one fragment output: out vec4 name; (location 0). Several outputs (MRT) are not supported.");
            string name = outputs[0].Groups[3].Value;
            source = FragmentOut().Replace(source, "");
            return Regex.Replace(source, @"\b" + Regex.Escape(name) + @"\b", "gl_FragColor");
        }
    }
}
