using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Engine.Rendering;

/// <summary>Focused CPU regression for Native lexing after a resident owner's wall-clock Regex timeout.
/// Pass an output JSON path followed by one or more frozen real Cook IR paths. No GPU or compiler process.</summary>
internal static class ShaderNativeLexicalChecks
{
    private const string Numbers = @"\b(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?[fF]?\b";
    private const string Identifiers = @"[A-Za-z_][A-Za-z0-9_]*";
    private const string Derivatives = @"\b(?:ddx|ddy)\s*\(";
    // The old patterns remain the differential oracle, with no test-host scheduling timeout.
    private static readonly Regex LegacyNumbers = new(Numbers, RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
    private static readonly Regex LegacyIdentifiers = new(Identifiers, RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
    private static readonly Regex LegacyDerivatives = new(Derivatives, RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
    private static readonly HashSet<string> Symbols = ["float", "float2", "float3", "float4", "uint3", "asuint", "asfloat", "all", "bool", "true", "false", "abs", "min", "max", "clamp", "saturate", "sqrt", "rsqrt", "exp", "exp2", "log", "log2", "pow", "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "floor", "ceil", "frac", "round", "trunc", "dot", "length", "normalize", "cross", "lerp", "step", "smoothstep", "sign", "ddx", "ddy"];

    public static int Main(string[] args)
    {
        if (args.Length < 2 || File.Exists(args[0]) || Directory.Exists(args[0])) return 2;
        var checks = new List<string>(); var inputs = new List<(string Path, string Sha, int NativeCount)>();
        string? failure = null; int repeatedDeclarations = 0;
        var elapsed = Stopwatch.StartNew();
        void Check(bool value, string name)
        { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        try
        {
            string[] lexicalCases = [
                "float4(p.xyz,1.0)", "p.rgba", "p + 1e-3f + .25 + 42F", "p + 1.E+2F",
                "p + .5e-4", "p + 1e+q", "p + 1.q", "p + 1.xy", "p + ١٢.٥e+٢f", "p\u200D.5e-2",
                "asfloat(2143289344)", "all((asuint(p)&2139095040)!=2139095040)?p:float4(0.0)",
                "p + unknown", "sampleTexture.Load(p.xy)", "p.xq", "p;return p", "p//comment", "p/*comment*/",
                "{p}", "#define p", "p\np", "\"p\"", "ddx(p)", "ddy\u00A0(p)", "p.ddx(p)",
                "ddx_thing(p)", "myddx(p)", "p.ddx", "p + 1e-3fUnknown",
                new string('(', 64) + "p" + new string(')', 64),
                new string('(', 65) + "p" + new string(')', 65),
                "p" + new string(' ', 4095), "p" + new string(' ', 4096)
            ];
            foreach (string expression in lexicalCases)
            {
                var function = Function(expression);
                Check(Actual(function) == LegacyDecision(function), "legacy-policy: " + Preview(expression));
            }
            var random = new Random(271828);
            string alphabet = "p0123456789eEfF._+-*/(), xyzwrgba\u0661\u200D";
            for (int i = 0; i < 128; i++)
            {
                string expression = new(Enumerable.Range(0, random.Next(1, 257))
                    .Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
                var function = Function(expression);
                Check(Actual(function) == LegacyDecision(function), "bounded lexical differential " + i);
            }
            Check(Actual(Function("p", [])) == "SHADER_NATIVE_DECLARATION", "empty Stage declaration rejects before lexing");
            Check(Actual(Function("ddx(p)", [ShaderStage.Fragment])) == "accepted", "Fragment-only derivative declaration is accepted");
            Check(Actual(Function("ddy(p)", [ShaderStage.Compute])) == "SHADER_DERIVATIVE_STAGE", "Compute derivative declaration is rejected");
            Check(Actual(Function("ddx(p)", [ShaderStage.Fragment, ShaderStage.Compute])) == "SHADER_DERIVATIVE_STAGE", "mixed derivative stages are rejected");
            Check(Actual(Function(new string('(', 65) + "p" + new string(')', 65))) == "SHADER_NATIVE_BOUNDS", "65 opening parentheses remain rejected");
            Check(Actual(Function("p" + new string(' ', 4096))) == "SHADER_NATIVE_DECLARATION", "4097 characters remain rejected before lexical matching");
            Check(Actual(Function("p.xq")) == "SHADER_NATIVE_EXPRESSION", "unsupported swizzle remains rejected");
            Check(Actual(Function("p.rgba")) == "accepted", "legal rgba swizzle remains accepted");
            Check(Actual(Function("p + hidden")) == "SHADER_NATIVE_EXPRESSION", "undeclared external symbol remains rejected");
            Check(Actual(Function("p") with { Parameters = [new("p", ShaderValueType.Float4), new("p", ShaderValueType.Float4)] })
                == "SHADER_NATIVE_SIGNATURE", "duplicate parameter declaration remains rejected");

            var derivativeGraph = new ShaderGraphBuilder();
            derivativeGraph.RegisterNative(Function("ddx(p)", [ShaderStage.Fragment]));
            Check(Reject(() => derivativeGraph.Build("derivativeFixture", derivativeGraph.Constant(Vector4.One)), "SHADER_DERIVATIVE_STAGE"),
                "Fragment derivative cannot enter a Compute program through an unused Native declaration");

            var graph = new ShaderGraphBuilder(); graph.RegisterNative(Function("p.rgba"));
            var program = graph.Build("nativeLexicalFixture", graph.Constant(Vector4.One));
            var cold = ShaderProgram.ParseJson(program.CanonicalJson);
            Check(cold.IrSha256 == program.IrSha256 && cold.CanonicalJson == program.CanonicalJson,
                "valid cold Native program retains exact canonical IR identity");
            var changed = JsonNode.Parse(program.CanonicalJson)!.AsObject();
            changed["nativeFunctions"]![0]!["expression"] = "p + forbiddenResource";
            Check(Reject(() => ShaderProgram.ParseJson(changed.ToJsonString()), "SHADER_NATIVE_EXPRESSION"),
                "cold IR cannot introduce an undeclared Native resource/symbol");
            changed["nativeFunctions"]![0]!["expression"] = "p" + new string(' ', 4096);
            Check(Reject(() => ShaderProgram.ParseJson(changed.ToJsonString()), "SHADER_NATIVE_DECLARATION"),
                "cold IR cannot bypass the pre-regex expression bound");

            foreach (string input in args.Skip(1))
            {
                string path = Path.GetFullPath(input); byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length > 16 * 1024 * 1024) throw new InvalidDataException("Frozen IR fixture exceeds 16MiB.");
                var actual = ShaderProgram.ParseJson(System.Text.Encoding.UTF8.GetString(bytes));
                var functions = actual.NativeFunctions;
                Check(functions.Length != 0, "real Cook IR contains Native expressions: " + path);
                foreach (var function in functions)
                    Check(Actual(function) == "accepted" && LegacyDecision(function) == "accepted",
                        "real Native accepted by both policies: " + function.Name);
                // Exercise repeated public validation of the real Native declarations. This
                // is not GPU timing or a proof that the former scheduling failure reproduces.
                for (int iteration = 0; iteration < 8; iteration++)
                    foreach (var function in functions)
                    { if (Actual(function) != "accepted") throw new InvalidOperationException(function.Name); repeatedDeclarations++; }
                Check(ShaderProgram.ParseJson(actual.CanonicalJson).IrSha256 == actual.IrSha256,
                    "real cold IR identity survives repeated validation: " + actual.EntryPoint);
                inputs.Add((path, Convert.ToHexStringLower(SHA256.HashData(bytes)), functions.Length));
            }
            Check(repeatedDeclarations > 0, "real declarations repeatedly validate without skipping contracts");
        }
        catch (Exception error) { failure = error.ToString(); }
        elapsed.Stop();
        string reportPath = Path.GetFullPath(args[0]); Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        using var stream = File.Create(reportPath); using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
        writer.WriteString("scope", "Focused CPU Native legacy lexical acceptance, real Cook IR, Stage/swizzle/4096-length/64-parenthesis and cold invalid-IR rejection. No GPU, shader code execution, old-timeout reproduction, whole-suite, performance or full Target claim.");
        writer.WriteNumber("count", checks.Count); writer.WriteNumber("repeatedDeclarations", repeatedDeclarations);
        writer.WriteNumber("wallMilliseconds", elapsed.Elapsed.TotalMilliseconds);
        writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartArray("inputs"); foreach (var item in inputs)
        { writer.WriteStartObject(); writer.WriteString("path", item.Path); writer.WriteString("sha256", item.Sha); writer.WriteNumber("nativeFunctions", item.NativeCount); writer.WriteEndObject(); }
        writer.WriteEndArray();
        if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
        writer.WriteEndObject(); writer.Flush();
        Console.WriteLine("Shader Native lexical checks: " + checks.Count + "; " + (failure is null ? "passed" : "failed"));
        return failure is null ? 0 : 1;
    }

    private static ShaderNativeFunction Function(string expression, ShaderStage[]? stages = null)
        => new("lexicalProbe", ShaderValueType.Float4, ShaderSemantic.None, [new("p", ShaderValueType.Float4)],
            expression, stages ?? [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]);
    private static string Actual(ShaderNativeFunction function)
    {
        try { new ShaderGraphBuilder().RegisterNative(function); return "accepted"; }
        catch (ShaderBuildException error) { return error.Diagnostic.Code; }
    }
    private static bool Reject(Action action, string code)
    { try { action(); return false; } catch (ShaderBuildException error) { return error.Diagnostic.Code == code; } }
    private static string Preview(string value) => value.Length <= 80 ? value.Replace("\n", "\\n") : value[..60] + " length=" + value.Length;
    private static string LegacyDecision(ShaderNativeFunction function)
    {
        string expression = function.Expression;
        if (expression.Length is < 1 or > 4096) return "SHADER_NATIVE_DECLARATION";
        if (expression.IndexOfAny([';', '{', '}', '#', '\n', '\r', '\\', '"', '\'']) >= 0
            || expression.Contains("//", StringComparison.Ordinal) || expression.Contains("/*", StringComparison.Ordinal))
            return "SHADER_NATIVE_EXPRESSION";
        string scrubbed = LegacyNumbers.Replace(expression, "0");
        var names = function.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (Match token in LegacyIdentifiers.Matches(scrubbed))
            if (!names.Contains(token.Value) && !Symbols.Contains(token.Value)
                && !(token.Index > 0 && scrubbed[token.Index - 1] == '.' && token.Value.All(c => "xyzwrgba".Contains(c))))
                return "SHADER_NATIVE_EXPRESSION";
        if (LegacyDerivatives.IsMatch(expression) && (function.Stages.Length != 1 || function.Stages[0] != ShaderStage.Fragment))
            return "SHADER_DERIVATIVE_STAGE";
        return expression.Count(c => c == '(') > 64 ? "SHADER_NATIVE_BOUNDS" : "accepted";
    }
}
