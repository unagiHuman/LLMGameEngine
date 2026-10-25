using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuNativePredicateReuseResult(string Source, bool Applied, int PredicateGroups, int ReusedCalls);

/// <summary>Share one exact pure domain predicate between unconditional Native calls with the same arguments.</summary>
internal static class WebGpuNativePredicateReuse
{
    // Kept short because the versioned source ABI also includes the resource-layout hash and other Cook recipes.
    public const string Recipe = "np1";
    private const string Reserved = "_engineCookPredicate";
    private const string NormalizedGuard = "all((asuint(v0)&2139095040)!=2139095040)&&all(v0>=0.0)&&all(v0<1.0)&&all((asuint(v1)&2139095040)!=2139095040)&&all(v1>0.0)&&all(v1<=1.0)";
    private sealed record Match(ShaderNativeFunction Function, int GuardStart, int GuardEnd, int DefinitionLine);
    private sealed record Call(ShaderNodeInspection Node, Match Match, int Line, string Expression);

    public static WebGpuNativePredicateReuseResult Lower(ShaderProgram program, ShaderBuildResult generated, string source)
    {
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256)
            throw Fail("The exact validated generated program is required.");
        WebGpuNativePredicateReuseResult Unchanged() => new(source, false, 0, 0);
        if (program.Stage != ShaderStage.Compute || source.Contains(Reserved, StringComparison.Ordinal)
            || program.Nodes.Any(node => node.Operation is "When" or "FoldRange" or "FoldIndex" or "FoldAccumulator"))
            return Unchanged();
        var original = generated.GeneratedSource.Split('\n');
        var lines = source.Split('\n');
        if (lines.Length != original.Length) throw Fail("The lowered typed function must retain every generated line.");
        var matches = new Dictionary<string, Match>(StringComparer.Ordinal);
        foreach (var function in program.NativeFunctions)
        {
            if (function.Parameters.Length < 2 || function.Parameters.Take(2).Any(parameter => parameter.Type != ShaderValueType.Float2
                    || parameter.Semantic != ShaderSemantic.None)) continue;
            var roles = function.Parameters.Select((parameter, index) => (parameter.Name, Role: "v" + N(index)))
                .ToDictionary(value => value.Name, value => value.Role, StringComparer.Ordinal);
            var (normalized, positions) = Normalize(function.Expression, roles);
            int guardStart = normalized.StartsWith(NormalizedGuard, StringComparison.Ordinal) ? 0
                : normalized.StartsWith("(" + NormalizedGuard, StringComparison.Ordinal) ? 1 : -1;
            if (guardStart < 0) continue;
            string remainder = normalized[(guardStart + NormalizedGuard.Length)..];
            // This is an exact leading Boolean subtree, not a substring anywhere in opaque author code.
            if (!remainder.StartsWith("?", StringComparison.Ordinal) && !remainder.StartsWith("&&", StringComparison.Ordinal)) continue;
            string header = function.ReturnType.ToString().ToLowerInvariant() + " " + function.Name + "(";
            var definitions = Enumerable.Range(0, original.Length).Where(index =>
                (original[index].StartsWith(header, StringComparison.Ordinal)
                    || original[index].StartsWith("[noinline] " + header, StringComparison.Ordinal))
                && original[index].Contains(" { return (", StringComparison.Ordinal)).ToArray();
            if (definitions.Length != 1 || lines[definitions[0]] != original[definitions[0]])
                throw Fail("A matched Native definition must retain its exact generated line.");
            matches.Add(function.Name, new(function, positions[guardStart],
                positions[guardStart + NormalizedGuard.Length - 1] + 1, definitions[0]));
        }
        var calls = new List<Call>();
        foreach (var node in program.Nodes)
        {
            if (node.Operation != "Native" || node.Name is null || !matches.TryGetValue(node.Name, out var match)) continue;
            string marker = " _engineN" + N(node.Id) + " = ";
            var maps = generated.SourceMap.Where(entry => entry.NodeId == node.Id && entry.GeneratedLineStart == entry.GeneratedLineEnd
                && lines[entry.GeneratedLineStart - 1].Contains(marker, StringComparison.Ordinal)).ToArray();
            if (maps.Length != 1) throw Fail("A Native call must have one exact mapped declaration.");
            string expression = node.Name + "(" + string.Join(',', node.Arguments.Select(argument => "_engineN" + N(argument))) + ")";
            string line = lines[maps[0].GeneratedLineStart - 1];
            // Earlier pure-value reuse can replace this call by a value; it needs no predicate evaluation.
            int count = line.Split(expression, StringSplitOptions.None).Length - 1;
            if (count == 0) continue;
            if (count != 1 || !line.EndsWith(';')) throw Fail("A Native declaration must contain exactly its expected call.");
            calls.Add(new(node, match, maps[0].GeneratedLineStart - 1, expression));
        }
        var groups = calls.GroupBy(call => (call.Node.Arguments[0], call.Node.Arguments[1]))
            .Where(group => group.Count() > 1).OrderBy(group => group.Min(call => call.Node.Id)).ToArray();
        if (groups.Length == 0) return Unchanged();
        var used = groups.SelectMany(group => group).Select(call => call.Match).DistinctBy(match => match.Function.Name).ToArray();
        var variants = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var match in used)
        {
            string name = Reserved + "Native" + N(variants.Count), argument = Reserved + "Value";
            variants.Add(match.Function.Name, name);
            // Preserve every character outside the matched Boolean prefix. In particular, deleting
            // whitespace in a suffix such as `a - -b` would change its tokenization to `a--b`.
            string variantExpression = match.Function.Expression[..match.GuardStart] + argument
                + match.Function.Expression[match.GuardEnd..];
            string definition = original[match.DefinitionLine];
            int nameStart = definition.IndexOf(" " + match.Function.Name + "(", StringComparison.Ordinal) + 1;
            int parametersEnd = definition.IndexOf(") { return (", nameStart, StringComparison.Ordinal);
            if (nameStart <= 0 || parametersEnd < 0) throw Fail("A Native definition must have the exact generated signature.");
            string signature = definition[..nameStart] + name + definition[(nameStart + match.Function.Name.Length)..parametersEnd]
                + ", bool " + argument + ")";
            // Original body and its source-map line remain available; the variant is appended on that same line.
            lines[match.DefinitionLine] += " " + signature + " { return (" + variantExpression + "); }";
        }
        int reusedCalls = 0, groupIndex = 0;
        foreach (var group in groups)
        {
            var ordered = group.OrderBy(call => call.Node.Id).ToArray();
            string predicate = Reserved + N(groupIndex++);
            string guard = Tokens(NormalizedGuard, token => token == "v0" ? "_engineN" + N(group.Key.Item1)
                : token == "v1" ? "_engineN" + N(group.Key.Item2) : token);
            // Arguments are already evaluated. This local is computed at the first original call position,
            // and is fresh for every invocation of the typed function (including wrappers that call it twice).
            lines[ordered[0].Line] = "    bool " + predicate + " = " + guard + "; " + lines[ordered[0].Line].TrimStart();
            foreach (var call in ordered)
            {
                string replacement = variants[call.Match.Function.Name] + "(" + string.Join(',', call.Node.Arguments.Select(argument => "_engineN" + N(argument)))
                    + "," + predicate + ")";
                lines[call.Line] = lines[call.Line].Replace(call.Expression, replacement, StringComparison.Ordinal);
                reusedCalls++;
            }
        }
        return new(string.Join('\n', lines), true, groups.Length, reusedCalls);
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static (string Normalized, int[] Positions) Normalize(string expression, Dictionary<string, string> roles)
    {
        var text = new StringBuilder(); var positions = new List<int>();
        foreach (System.Text.RegularExpressions.Match token in Regex.Matches(expression, @"\b[A-Za-z_][A-Za-z0-9_]*\b|\s+|.",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
        {
            if (string.IsNullOrWhiteSpace(token.Value)) continue;
            string value = roles.GetValueOrDefault(token.Value, token.Value);
            text.Append(value); positions.AddRange(Enumerable.Repeat(token.Index, value.Length));
        }
        return (text.ToString(), positions.ToArray());
    }
    private static string Tokens(string value, Func<string, string> replace) => Regex.Replace(value, @"\b[A-Za-z_][A-Za-z0-9_]*\b",
        match => replace(match.Value), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_NATIVE_PREDICATE_ABI", message);
}
