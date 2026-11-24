namespace Engine.Rendering;

public static partial class MaterialEnvironmentShader
{
    private static readonly string EnvironmentBrdfSource = LoadEnvironmentBrdf("environment-brdf.slang");
    private static readonly Lazy<string> MultiscatterSource = new(() => LoadEnvironmentBrdf("environment-multiscatter.slang"));

    internal static string LoadEnvironmentBrdf(string name)
    {
        using var stream = typeof(MaterialEnvironmentShader).Assembly.GetManifestResourceStream("llmge/" + name)
            ?? throw new InvalidOperationException($"Missing environment BRDF shader resource: {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string EnvironmentBrdfExpression(string term)
        => ReadBrdfExpression(EnvironmentBrdfSource, $"environment{term}Weight");

    private static string ReadBrdfExpression(string shader, string name)
    {
        var function = shader.AsSpan(shader.IndexOf(name + "(", StringComparison.Ordinal));
        const string start = "return ";
        function = function[(function.IndexOf(start, StringComparison.Ordinal) + start.Length)..];
        return function[..function.IndexOf(';')].ToString();
    }
}
