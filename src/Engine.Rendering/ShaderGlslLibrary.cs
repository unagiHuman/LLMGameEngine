using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

internal static class ShaderGlslLibrary
{
    internal const string Path = "llmge/noise-v1.glsl";
    internal const string GraphFunctionPrefix = "glslNoiseV1Function";

    private static readonly Lazy<Unit> Noise = new(() =>
    {
        using var stream = typeof(ShaderGlslLibrary).Assembly.GetManifestResourceStream(Path)
            ?? throw new InvalidOperationException("Missing embedded GLSL library: " + Path);
        using var reader = new StreamReader(stream);
        var unit = Parse(reader.ReadToEnd(), Path);
        return unit with { Functions = unit.Functions.Select(function => function with { Library = true }).ToArray() };
    });

    internal static string? Overload(string name, string type) => (name, type) switch
    {
        ("snoise", "vec2") => "snoise2",
        ("snoise", "vec3") => "snoise3",
        ("fbm4", "vec2") => "fbm4_2",
        ("fbm4", "vec3") => "fbm4_3",
        ("fbm6", "vec2") => "fbm6_2",
        ("fbm6", "vec3") => "fbm6_3",
        _ => null
    };

    internal static bool HasOverload(string name) => Overload(name, "vec2") is not null;

    internal static Function[] WithNoise(List<Function> authored, int tokenCount, ShaderSourceSpan include)
    {
        var unit = Noise.Value;
        if ((long)unit.TokenCount + tokenCount > TokenLimit)
            throw ShaderErrors.Fail("SHADER_GLSL_SYNTAX", "Expanded GLSL exceeds the token budget.", source: include);
        var library = unit.Functions;
        var names = library.ToDictionary(function => function.Identifier.Text, StringComparer.Ordinal);
        foreach (var function in authored)
        {
            string name = function.Identifier.Text;
            string key = Overload(name, "vec2") ?? name;
            if (names.TryGetValue(key, out var builtIn))
            {
                var a = function.Identifier.Span;
                var b = builtIn.Identifier.Span;
                throw ShaderErrors.Fail("SHADER_GLSL_INCLUDE_SYMBOL",
                    $"Authored function '{name}' at {a.File}:{a.Line} conflicts with library function '{key}' at {b.File}:{b.Line}.",
                    source: a, actual: name, hint: "Rename the authored function.");
            }
        }
        return [..authored, ..library];
    }
}
