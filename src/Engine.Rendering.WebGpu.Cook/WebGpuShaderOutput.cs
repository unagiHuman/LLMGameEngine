using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuShaderOutput
{
    public const string Recipe = "wgsl-runtime-float-bits-and-value-interpolation-validation-mask-v5";
    private const string Helper = "_engineWebGpuRuntimeFloatBitsV1";
    private const string ValidationMask = "_engineWebGpuValidationBitsV1";

    // WGSL constant evaluation rejects NaN/Inf, including literal bitcasts. User-function
    // calls are runtime expressions, so preserve the exact float bits through a u32 argument.
    // This does not replace numerical guard results or turn failed candidates into valid data.
    public static string Lower(string source, bool unifyComputeValidationMask = false)
    {
        if (unifyComputeValidationMask) source = LowerValidationMask(source);
        // Slang may retain interpolation on an ordinary value struct used by a
        // helper. WGSL permits it only on location-bearing stage interface fields.
        // Keep those real interfaces byte-exact; internal values never interpolate.
        source = Regex.Replace(source, @"\bstruct\s+\w+\s*\{[^}]*\}", structure =>
            Regex.Replace(structure.Value, @"(?<attributes>(?:\s*@\w+\([^)]*\)\s*)+)(?=\w+\s*:)", field =>
            {
                string attributes = field.Groups["attributes"].Value;
                return attributes.Contains("@location(", StringComparison.Ordinal) ? attributes
                    : Regex.Replace(attributes, @"@interpolate\([^)]*\)\s*", "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        bool used = false;
        string output = Regex.Replace(source,
            @"bitcast<f32>\(\s*\(?\s*[iu]32\(\s*(?<bits>-?(?:0x[0-9a-fA-F]+|[0-9]+))\s*\)\s*\)?\s*\)",
            match =>
            {
                string literal = match.Groups["bits"].Value;
                uint bits = literal.StartsWith("0x", StringComparison.Ordinal)
                    ? uint.Parse(literal.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    : unchecked((uint)long.Parse(literal, CultureInfo.InvariantCulture));
                if ((bits & 0x7f800000u) != 0x7f800000u) return match.Value;
                used = true;
                return Helper + "(" + bits.ToString(CultureInfo.InvariantCulture) + "u)";
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var vectors = new HashSet<int>();
        output = Regex.Replace(output,
            @"bitcast<vec(?<count>[234])<f32>>\(\s*\(?\s*vec\k<count><u32>\(\s*(?:u32\(\s*(?<bits>(?:0x[0-9a-fA-F]+|[0-9]+))\s*\)|vec\k<count><(?<integer>[iu]32)>\(\s*\k<integer>\(\s*(?<bits>-?(?:0x[0-9a-fA-F]+|[0-9]+))\s*\)\s*\))\s*\)\s*\)?\s*\)",
            match =>
            {
                string literal = match.Groups["bits"].Value;
                uint bits = literal.StartsWith("0x", StringComparison.Ordinal)
                    ? uint.Parse(literal.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    : unchecked((uint)long.Parse(literal, CultureInfo.InvariantCulture));
                if ((bits & 0x7f800000u) != 0x7f800000u) return match.Value;
                int count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture); vectors.Add(count); used = true;
                return Helper + "Vec" + count + "(vec" + count + "<u32>(" + bits.ToString(CultureInfo.InvariantCulture) + "u))";
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (!used) return source;
        if (source.Contains(Helper, StringComparison.Ordinal))
            throw new WebGpuShaderCookException("WEBGPU_OUTPUT_RESERVED", "Source uses the reserved runtime float-bit helper identifier.");
        output += "\nfn " + Helper + "(bits : u32) -> f32 { return bitcast<f32>(bits); }\n";
        foreach (int count in vectors.Order()) output += "fn " + Helper + "Vec" + count + "(bits : vec" + count + "<u32>) -> vec" + count + "<f32> { return bitcast<vec" + count + "<f32>>(bits); }\n";
        return output;
    }

    // Keep the independent Sample and When lifetimes exactly. A single private u32
    // represents the same two monotonic rejection states; all numerical checks stay live.
    // Only explicitly outlined, typed Compute programs opt in through the Cook request.
    private static string LowerValidationMask(string source)
    {
        char[] code = source.ToCharArray();
        for (int i = 0; i + 1 < code.Length; i++)
        {
            if (code[i] == '/' && code[i + 1] == '/')
            {
                while (i < code.Length && code[i] is not ('\r' or '\n')) code[i++] = ' ';
            }
            else if (code[i] == '/' && code[i + 1] == '*')
            {
                int depth = 1; code[i++] = ' '; code[i++] = ' ';
                while (depth > 0 && i < code.Length)
                {
                    if (i + 1 < code.Length && code[i] == '/' && code[i + 1] == '*')
                    { depth++; code[i++] = ' '; code[i++] = ' '; }
                    else if (i + 1 < code.Length && code[i] == '*' && code[i + 1] == '/')
                    { depth--; code[i++] = ' '; code[i++] = ' '; }
                    else { if (code[i] is not ('\r' or '\n')) code[i] = ' '; i++; }
                }
                if (depth != 0) throw Unsupported();
                i--;
            }
        }
        var tokens = Regex.Matches(new string(code),
            @"[A-Za-z_][A-Za-z0-9_]*|[0-9][A-Za-z0-9_.]*|==|!=|&&|\|\||<<|>>|\+=|-=|\*=|/=|%=|&=|\|=|\^=|\+\+|--|[^\s]",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(2))
            .Cast<Match>().ToArray();
        static int Kind(string name)
        {
            const string sample = "_engineSampleInvalid", when = "_engineWhenInvalid";
            string prefix = name.StartsWith(sample, StringComparison.Ordinal) ? sample : when;
            int kind = prefix == sample ? 1 : 2;
            if (name == prefix) return kind;
            return name.StartsWith(prefix + "_", StringComparison.Ordinal)
                && name.Length > prefix.Length + 1
                && name.AsSpan(prefix.Length + 1).IndexOfAnyExceptInRange('0', '9') < 0 ? kind : 0;
        }
        int[] scopeDepths = new int[tokens.Length]; int scopeDepth = 0;
        for (int i = 0; i < tokens.Length; i++)
        {
            scopeDepths[i] = scopeDepth;
            if (tokens[i].Value == "{") scopeDepth++;
            else if (tokens[i].Value == "}") scopeDepth--;
        }
        int[] flags = Enumerable.Range(0, tokens.Length).Where(i => Kind(tokens[i].Value) != 0).ToArray();
        // Slang can eliminate an unused validation family. Its remaining state stays byte-exact.
        if (!flags.Any(i => Kind(tokens[i].Value) == 1) || !flags.Any(i => Kind(tokens[i].Value) == 2)) return source;
        if (tokens.Any(t => t.Value == ValidationMask))
            throw new WebGpuShaderCookException("WEBGPU_VALIDATION_MASK_RESERVED", "WGSL uses the reserved unified Compute validation identifier.");

        var declarations = flags.Where(i => scopeDepths[i] == 0 && i >= 4 && i + 3 < tokens.Length
            && tokens[i - 4].Value == "var" && tokens[i - 3].Value == "<"
            && tokens[i - 2].Value == "private" && tokens[i - 1].Value == ">"
            && tokens[i + 1].Value == ":" && tokens[i + 2].Value == "bool" && tokens[i + 3].Value == ";").ToArray();
        if (declarations.Length != 2 || declarations.Count(i => Kind(tokens[i].Value) == 1) != 1
            || declarations.Count(i => Kind(tokens[i].Value) == 2) != 1)
            throw Unsupported();
        string sample = tokens[declarations.Single(i => Kind(tokens[i].Value) == 1)].Value;
        string when = tokens[declarations.Single(i => Kind(tokens[i].Value) == 2)].Value;
        if (flags.Any(i => tokens[i].Value != sample && tokens[i].Value != when)) throw Unsupported();
        var replacements = new List<(int Start, int Length, string Value)>();
        foreach (int i in declarations)
            replacements.Add((tokens[i - 4].Index, tokens[i + 3].Index + tokens[i + 3].Length - tokens[i - 4].Index,
                i == declarations[0] ? "var<private> " + ValidationMask + " : u32;" : ""));

        foreach (int i in flags.Except(declarations))
        {
            int bit = Kind(tokens[i].Value);
            if (i + 1 < tokens.Length && tokens[i + 1].Value == "=")
            {
                if (i == 0 || tokens[i - 1].Value is not ("{" or ";" or "}")
                    || i + 3 >= tokens.Length || tokens[i + 2].Value is not ("true" or "false") || tokens[i + 3].Value != ";")
                    throw Unsupported();
                string update = tokens[i + 2].Value == "true" ? " |= " + bit + "u;" : " &= " + (3 - bit) + "u;";
                replacements.Add((tokens[i].Index, tokens[i + 3].Index + tokens[i + 3].Length - tokens[i].Index, ValidationMask + update));
                continue;
            }
            // Read contexts are ordinary boolean operands. Refuse pointers, lvalues,
            // shadow declarations, compound writes and any unrecognized target spelling.
            if (i == 0 || i + 1 >= tokens.Length
                || tokens[i - 1].Value is not ("(" or "," or "!" or "&&" or "||" or "=" or "==" or "!=" or "return" or "if" or "while")
                || tokens[i + 1].Value is not (")" or "," or ";" or "&&" or "||" or "==" or "!=" or "{")) throw Unsupported();
            int following = i + 1;
            while (following < tokens.Length && tokens[following].Value == ")") following++;
            if (following < tokens.Length && tokens[following].Value is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "++" or "--")
                throw Unsupported();
            replacements.Add((tokens[i].Index, tokens[i].Length, "((" + ValidationMask + " & " + bit + "u) != 0u)"));
        }
        var output = new StringBuilder(source.Length); int copied = 0;
        foreach (var replacement in replacements.OrderBy(r => r.Start))
        {
            if (replacement.Start < copied) throw Unsupported();
            output.Append(source, copied, replacement.Start - copied).Append(replacement.Value);
            copied = replacement.Start + replacement.Length;
        }
        return output.Append(source, copied, source.Length - copied).ToString();

        static WebGpuShaderCookException Unsupported() => new("WEBGPU_VALIDATION_MASK_SYNTAX",
            "Outlined Compute validation has unsupported WGSL flag declarations, reads or writes; no normalized artifact was accepted.");
    }
}
